-- Close stuck retention cleanups by hand, so that a manual retention run is no longer refused with 409.
-- Database: link-report. Context: LEGLINK-1247 / LEGLINK-1305.
--
-- What it does, for every Scheduled or Manual cleanup created before @OlderThan that still has a Pending result
-- from Report, MeasureEval or Validation (the services whose Pending results refuse a manual run):
--   1. Records each of those Pending results as Failed with 0 records, the way Report itself records a reply
--      that never came (RetentionCleanupRules.ApplyMissing).
--   2. Recalculates the cleanup's Status the way RetentionCleanupRules.CalculateStatus does: Partial when any
--      result completed, otherwise Failed.
--
-- What it does not do:
--   - It deletes nothing and re-sends nothing. No clinical data is removed.
--   - It leaves the Pending results of every other service alone, DataAcquisition's included, unless
--     @EveryService is 1. They do not refuse a manual run while that service is not in Retention:Participants.
--   - It does not touch ReportSchedule. The reports in these cleanups stay PendingDeletion (downloads and
--     reruns refused, never selected again) until the retry in LEGLINK-1217 exists.
--   - It writes no audit events for the closed results.
--
-- A reply that still arrives after the script has run:
--   - Completed replaces the hand-recorded failure.
--   - Failed is ignored unless the service finished after the script ran, so its error message and record
--     count are not stored (RetentionCleanupRules.ApplyReply).
--   - A late Completed reply can leave no audit event for what that service deleted. While another result of
--     the same report stays Failed, the report's outcome does not change, and only a changed outcome is
--     audited (RetentionAuditEvents.ChangedReportOutcomes).
--
-- Before you run it:
--   - Check Retention:Participants on the deployed Report service. The script assumes the default list, which
--     applies when that key is not set: Report, MeasureEval and Validation. If the deployed list is different,
--     change #Services below to match it. Otherwise the script leaves the other services' Pending results
--     open, and result 5 can return no rows while a manual run is still refused.
--   - While the configured list is invalid, Report counts the Pending results of every service. Set
--     @EveryService to 1 to close those as well, for example before a test that makes the list invalid on
--     purpose. Cleanups created before DataAcquisition left the default list still have a Pending
--     DataAcquisition result, which no service answers.
--   - Pick a time with little retention activity, for the preview as well as for the commit. The preview runs
--     the same updates and holds the same locks until it rolls back. Until the script ends, Report waits
--     before it applies a retention completion to one of these cleanups, and it can wait before it records a
--     new cleanup, so a scheduled check or a manual run can stall for as long as the script runs.
--
-- Run it once with @Apply = 0 to see the counts (everything is rolled back), then with @Apply = 1 to commit.
-- Read result 1 before committing: a large NeverSent count means Report could not publish the requests, and
-- new cleanups will get stuck the same way until that is fixed.
-- Running it again is safe: it only ever changes Pending results, so what it closed before stays as it is.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Each statement has to read what is committed when it starts; see where #Stuck is filled.
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

-- Inside a transaction that is already open, the COMMIT at the end would save nothing and the locks would stay
-- held, while the output still said "Committed.". Implicit transactions open one at the first CREATE TABLE.
IF @@TRANCOUNT > 0 OR (@@OPTIONS & 2) = 2
BEGIN
    DECLARE @Refused nvarchar(400) =
        N'Nothing was run. This session has an open transaction or has implicit transactions on. '
        + N'Commit or roll back the open transaction, run SET IMPLICIT_TRANSACTIONS OFF, and run the script again.';
    RAISERROR(@Refused, 16, 1);
    RETURN;
END

DECLARE @Apply     bit            = 0;                                          -- 0 = preview only, 1 = commit
DECLARE @EveryService bit         = 0;                                          -- 1 = close every service's results
DECLARE @OlderThan datetimeoffset = DATEADD(HOUR, -24, SYSDATETIMEOFFSET());    -- leave newer cleanups alone
DECLARE @Now       datetimeoffset = SWITCHOFFSET(SYSDATETIMEOFFSET(), '+00:00');
DECLARE @Prefix    nvarchar(200)  = N'Closed by hand on ' + CONVERT(nvarchar(10), @Now, 23) + N': ';

-- Created outside the transaction, so that a rolled-back preview can still drop them.
-- The services whose Pending results refuse a manual run. Keep this the same as Retention:Participants on the
-- deployed Report service; the list here is the default.
CREATE TABLE #Services ([ServiceName] nvarchar(100) NOT NULL PRIMARY KEY);
INSERT INTO #Services ([ServiceName]) VALUES (N'Report'), (N'MeasureEval'), (N'Validation');

-- Every service that has a result, which is what Report counts while Retention:Participants is invalid.
IF @EveryService = 1
    INSERT INTO #Services ([ServiceName])
    SELECT DISTINCT p.[ServiceName]
    FROM [RetentionCleanupParticipant] p
    WHERE NOT EXISTS (SELECT 1 FROM #Services sv WHERE sv.[ServiceName] = p.[ServiceName]);

CREATE TABLE #Locked ([Id] uniqueidentifier NOT NULL PRIMARY KEY);
CREATE TABLE #Stuck ([Id] uniqueidentifier NOT NULL PRIMARY KEY, [StatusBefore] nvarchar(50) NOT NULL);

BEGIN TRANSACTION;

-- Lock the candidate cleanups first, in a statement of its own. Report takes the same lock before it applies a
-- completion (RetentionCleanupManager.LockCleanupAsync), so this waits for a completion that is being applied
-- and makes any later one wait for this script.
INSERT INTO #Locked ([Id])
SELECT c.[Id]
FROM [RetentionCleanup] c WITH (UPDLOCK, HOLDLOCK)
WHERE c.[InitiatedBy] IN (N'Scheduled', N'Manual')
  AND c.[InitiatedDateTime] < @OlderThan;

-- The cleanups to close. Their results are read only now, in a second statement: with snapshot reads
-- (READ_COMMITTED_SNAPSHOT) a statement sees the rows as they were when it started. Read in the statement
-- above, the results would be as they were before the wait for the lock, and a completion committed during
-- that wait would be missed.
INSERT INTO #Stuck ([Id], [StatusBefore])
SELECT c.[Id], c.[Status]
FROM #Locked l
JOIN [RetentionCleanup] c ON c.[Id] = l.[Id]
WHERE EXISTS (SELECT 1
              FROM [RetentionCleanupParticipant] p
              JOIN #Services sv               ON sv.[ServiceName] = p.[ServiceName]
              JOIN [RetentionCleanupResult] r ON r.[RetentionCleanupParticipantId] = p.[Id]
              WHERE p.[RetentionCleanupId] = c.[Id]
                AND r.[Status] = N'Pending');

-- 1. What will be closed, by service.
SELECT p.[ServiceName],
       COUNT(DISTINCT p.[RetentionCleanupId])                          AS [Cleanups],
       COUNT(*)                                                        AS [PendingResults],
       SUM(CASE WHEN r.[LastSentDateTime] IS NULL THEN 1 ELSE 0 END)   AS [NeverSent],
       MIN(c.[InitiatedDateTime])                                      AS [OldestCleanup],
       MAX(c.[InitiatedDateTime])                                      AS [NewestCleanup]
FROM #Stuck s
JOIN [RetentionCleanup] c            ON c.[Id] = s.[Id]
JOIN [RetentionCleanupParticipant] p ON p.[RetentionCleanupId] = s.[Id]
JOIN #Services sv                    ON sv.[ServiceName] = p.[ServiceName]
JOIN [RetentionCleanupResult] r      ON r.[RetentionCleanupParticipantId] = p.[Id]
WHERE r.[Status] = N'Pending'
GROUP BY p.[ServiceName]
ORDER BY p.[ServiceName];

-- 2. Close the pending results.
UPDATE r
SET r.[Status]            = N'Failed',
    r.[RecordsAffected]   = 0,
    r.[ErrorMessage]      = @Prefix + CASE
                                WHEN r.[LastSentDateTime] IS NULL
                                    THEN N'the request was never sent, and nothing re-sends it yet (LEGLINK-1217).'
                                ELSE N'no reply was received, and nothing re-sends the request yet (LEGLINK-1217).'
                            END,
    r.[CompletedDateTime] = @Now
FROM [RetentionCleanupResult] r
JOIN [RetentionCleanupParticipant] p ON p.[Id] = r.[RetentionCleanupParticipantId]
JOIN #Services sv                    ON sv.[ServiceName] = p.[ServiceName]
JOIN #Stuck s                        ON s.[Id] = p.[RetentionCleanupId]
WHERE r.[Status] = N'Pending';

DECLARE @ResultsClosed int = @@ROWCOUNT;

-- 3. Recalculate each cleanup's status. Every one of them had a Pending result while it was locked, which
--    step 2 recorded as Failed, so the status is Partial or Failed and never Completed.
UPDATE c
SET c.[Status] = CASE
                     WHEN EXISTS (SELECT 1
                                  FROM [RetentionCleanupParticipant] p
                                  JOIN [RetentionCleanupResult] r ON r.[RetentionCleanupParticipantId] = p.[Id]
                                  WHERE p.[RetentionCleanupId] = c.[Id]
                                    AND r.[Status] = N'Completed')
                         THEN N'Partial'
                     ELSE N'Failed'
                 END
FROM [RetentionCleanup] c
JOIN #Stuck s ON s.[Id] = c.[Id];

-- 4. The outcome.
SELECT (SELECT COUNT(*) FROM #Stuck)  AS [CleanupsClosed],
       @ResultsClosed                 AS [ResultsClosed];

SELECT s.[StatusBefore], c.[Status] AS [StatusAfter], COUNT(*) AS [Cleanups]
FROM #Stuck s
JOIN [RetentionCleanup] c ON c.[Id] = s.[Id]
GROUP BY s.[StatusBefore], c.[Status]
ORDER BY s.[StatusBefore], c.[Status];

-- 5. What still refuses a manual run afterwards: the same rule as RetentionRunQuery.FindActiveAsync, for the
--    services in #Services. No rows means the next manual request is accepted, provided #Services matches
--    Retention:Participants on the deployed Report service. Rows here are cleanups newer than @OlderThan that
--    are still waiting for a reply.
SELECT p.[ServiceName],
       COUNT(DISTINCT c.[Id])     AS [CleanupsStillActive],
       COUNT(*)                   AS [PendingResults],
       MIN(c.[InitiatedDateTime]) AS [OldestCleanup],
       MAX(c.[InitiatedDateTime]) AS [NewestCleanup]
FROM [RetentionCleanup] c
JOIN [RetentionCleanupParticipant] p ON p.[RetentionCleanupId] = c.[Id]
JOIN #Services sv                    ON sv.[ServiceName] = p.[ServiceName]
JOIN [RetentionCleanupResult] r      ON r.[RetentionCleanupParticipantId] = p.[Id]
WHERE c.[InitiatedBy] <> N'SingleReport'
  AND c.[Status] <> N'Completed'
  AND r.[Status] = N'Pending'
GROUP BY p.[ServiceName]
ORDER BY p.[ServiceName];

-- The script cannot read Report's configuration, so the output says which services result 5 covered, and names
-- any other service that still has Pending results on a cleanup that could refuse a manual run.
DECLARE @Checked nvarchar(max) =
    (SELECT STRING_AGG(CAST([ServiceName] AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY [ServiceName])
     FROM #Services);

DECLARE @Others nvarchar(max) =
    (SELECT STRING_AGG(CAST(o.[ServiceName] AS nvarchar(max)) + N' (' + o.[PendingResults] + N')', N', ')
                WITHIN GROUP (ORDER BY o.[ServiceName])
     FROM (SELECT p.[ServiceName], CAST(COUNT(*) AS nvarchar(20)) AS [PendingResults]
           FROM [RetentionCleanup] c
           JOIN [RetentionCleanupParticipant] p ON p.[RetentionCleanupId] = c.[Id]
           JOIN [RetentionCleanupResult] r      ON r.[RetentionCleanupParticipantId] = p.[Id]
           WHERE c.[InitiatedBy] <> N'SingleReport'
             AND c.[Status] <> N'Completed'
             AND r.[Status] = N'Pending'
             AND NOT EXISTS (SELECT 1 FROM #Services sv WHERE sv.[ServiceName] = p.[ServiceName])
           GROUP BY p.[ServiceName]) o);

IF @EveryService = 1
    PRINT N'Result 5 covers every service that has a result: ' + @Checked + N'.';
ELSE
    PRINT N'Result 5 covers only these services: ' + @Checked + N'. It is complete only if '
        + N'Retention:Participants on the deployed Report service lists the same services.';

IF @Others IS NOT NULL
    PRINT N'Warning: Pending results also exist for ' + @Others + N'. They refuse a manual run if that service '
        + N'is in Retention:Participants.';

IF @Apply = 1
BEGIN
    COMMIT TRANSACTION;
    PRINT 'Committed.';
END
ELSE
BEGIN
    ROLLBACK TRANSACTION;
    PRINT 'Preview only: rolled back. Set @Apply = 1 to commit.';
END

DROP TABLE #Stuck;
DROP TABLE #Locked;
DROP TABLE #Services;
