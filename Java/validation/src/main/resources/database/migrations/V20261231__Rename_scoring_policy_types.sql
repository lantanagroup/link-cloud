-- Renames the scoring policy types in stored rubric versions to the names the service reads now:
--   piqi-check-scorecard             -> piqi-check-status
--   piqi-dimension-scorecard         -> piqi-dimension-status
--   piqi-numeric-check-scorecard     -> piqi-check-score
--   piqi-numeric-dimension-scorecard -> piqi-dimension-score
-- The service does not accept the old names: a stored version that has one is scored as piqi-dimension-status
-- whatever it asked for, and its definition is refused when it is sent back.
--
-- The type is stored twice, on its own in scoring_policy_json and within definition_json. Only that one value is
-- changed; the rest of each text stays as it was saved. Versions of every status are changed, soft deleted ones too.
-- checksum, updated_at and updated_by are left alone: nobody edited the version, and its lifecycle events and results
-- refer to it by that checksum. It stays the checksum of the definition as it was registered, so a draft sent again
-- unchanged counts as changed and needs a new dry run.
--
-- The pipeline re-applies every V*.sql on each deploy: a row that has a new name already is not touched again.
-- needed to update a table with a filtered index (uq_rv_rubric_semver_live), sqlcmd defaults this to OFF
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
BEGIN
    -- CASE, not AND: SQL Server may test the conditions of an AND in any order, and JSON_VALUE fails on text that
    -- is not JSON
    UPDATE v
    SET scoring_policy_json = JSON_MODIFY(v.scoring_policy_json, '$.type', t.new_name)
    FROM rubric_version v
             JOIN (VALUES ('piqi-check-scorecard', 'piqi-check-status'),
                          ('piqi-dimension-scorecard', 'piqi-dimension-status'),
                          ('piqi-numeric-check-scorecard', 'piqi-check-score'),
                          ('piqi-numeric-dimension-scorecard', 'piqi-dimension-score')) t (old_name, new_name)
                  ON t.old_name = CASE WHEN ISJSON(v.scoring_policy_json) = 1
                                           THEN JSON_VALUE(v.scoring_policy_json, '$.type') END;

    UPDATE v
    SET definition_json = JSON_MODIFY(v.definition_json, '$.scoringPolicy.type', t.new_name)
    FROM rubric_version v
             JOIN (VALUES ('piqi-check-scorecard', 'piqi-check-status'),
                          ('piqi-dimension-scorecard', 'piqi-dimension-status'),
                          ('piqi-numeric-check-scorecard', 'piqi-check-score'),
                          ('piqi-numeric-dimension-scorecard', 'piqi-dimension-score')) t (old_name, new_name)
                  ON t.old_name = CASE WHEN ISJSON(v.definition_json) = 1
                                           THEN JSON_VALUE(v.definition_json, '$.scoringPolicy.type') END;
END;

-- Rollback: U20261231__Rename_scoring_policy_types.sql.
