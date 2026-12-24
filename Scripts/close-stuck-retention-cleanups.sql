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
--   - It leaves DataAcquisition's Pending results alone. They do not refuse a manual run while DataAcquisition
--     is not in Retention:Participants.
--   - It does not touch ReportSchedule. The reports in these cleanups stay PendingDeletion (downloads and
--     reruns refused, never selected again) until the retry in LEGLINK-1217 exists.
--   - It writes no audit events for the closed results.
--   - A reply that still arrives later is applied normally: Completed replaces the hand-recorded failure.
--
-- Run it once with @Apply = 0 to see the counts (everything is rolled back), then with @Apply = 1 to commit.
-- Read result 1 before committing: a large NeverSent count means Report could not publish the requests, and
-- new cleanups will get stuck the same way until that is fixed.

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Apply     bit            = 0;                                          -- 0 = preview only, 1 = commit
DECLARE @OlderThan datetimeoffset = DATEADD(HOUR, -24, SYSDATETIMEOFFSET());    -- leave newer cleanups alone
DECLARE @Now       datetimeoffset = SWITCHOFFSET(SYSDATETIMEOFFSET(), '+00:00');
DECLARE @Prefix    nvarchar(200)  = N'Closed by hand on ' + CONVERT(nvarchar(10), @Now, 23) + N': ';

-- Created outside the transaction, so that a rolled-back preview can still drop them.
CREATE TABLE #Services ([ServiceName] nvarchar(100) NOT NULL PRIMARY KEY);
INSERT INTO #Services ([ServiceName]) VALUES (N'Report'), (N'MeasureEval'), (N'Validation');

CREATE TABLE #Stuck ([Id] uniqueidentifier NOT NULL PRIMARY KEY, [StatusBefore] nvarchar(50) NOT NULL);

BEGIN TRANSACTION;

-- The cleanups to close. The lock makes a completion that Report is applying right now wait for this script.
INSERT INTO #Stuck ([Id], [StatusBefore])
SELECT c.[Id], c.[Status]
FROM [RetentionCleanup] c WITH (UPDLOCK, HOLDLOCK)
WHERE c.[InitiatedBy] IN (N'Scheduled', N'Manual')
  AND c.[InitiatedDateTime] < @OlderThan
  AND EXISTS (SELECT 1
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

-- 3. Recalculate each cleanup's status. Every one of them now has at least one Failed result.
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

-- 5. What still refuses a manual run afterwards: the same rule as RetentionRunQuery.FindActiveAsync with the
--    default participants. No rows means the next manual request is accepted. Rows here are cleanups newer
--    than @OlderThan that are still waiting for a reply.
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
DROP TABLE #Services;
