-- Reverts V20261231__Rename_scoring_policy_types.sql, for a version of the service from before the rename, which knows
-- the scoring policy types only by their old names. Versions registered under the new names get the old ones too.
-- needed to update a table with a filtered index (uq_rv_rubric_semver_live), sqlcmd defaults this to OFF
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
BEGIN
    UPDATE v
    SET scoring_policy_json = JSON_MODIFY(v.scoring_policy_json, '$.type', t.old_name)
    FROM rubric_version v
             JOIN (VALUES ('piqi-check-scorecard', 'piqi-check-status'),
                          ('piqi-dimension-scorecard', 'piqi-dimension-status'),
                          ('piqi-numeric-check-scorecard', 'piqi-check-score'),
                          ('piqi-numeric-dimension-scorecard', 'piqi-dimension-score')) t (old_name, new_name)
                  ON t.new_name = CASE WHEN ISJSON(v.scoring_policy_json) = 1
                                           THEN JSON_VALUE(v.scoring_policy_json, '$.type') END;

    UPDATE v
    SET definition_json = JSON_MODIFY(v.definition_json, '$.scoringPolicy.type', t.old_name)
    FROM rubric_version v
             JOIN (VALUES ('piqi-check-scorecard', 'piqi-check-status'),
                          ('piqi-dimension-scorecard', 'piqi-dimension-status'),
                          ('piqi-numeric-check-scorecard', 'piqi-check-score'),
                          ('piqi-numeric-dimension-scorecard', 'piqi-dimension-score')) t (old_name, new_name)
                  ON t.new_name = CASE WHEN ISJSON(v.definition_json) = 1
                                           THEN JSON_VALUE(v.definition_json, '$.scoringPolicy.type') END;
END;
