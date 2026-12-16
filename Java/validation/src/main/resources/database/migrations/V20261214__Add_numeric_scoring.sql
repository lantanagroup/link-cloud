-- Numeric scoring (piqi-numeric-check-scorecard, piqi-numeric-dimension-scorecard).
-- rubric_result.score_value is the 0-100 score. It is null for the other policy types and when nothing could be
-- scored; existing rows are not backfilled. The index is for score trends per rubric version.
-- rubric_check.weight keeps each check's weight so the definition reads back as registered. null means 1.
-- The pipeline re-applies every V*.sql on each deploy, so every statement is guarded.
IF OBJECT_ID('rubric_result', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns
                   WHERE object_id = OBJECT_ID('rubric_result') AND name = 'score_value')
BEGIN
    ALTER TABLE rubric_result ADD score_value decimal(5,2) NULL;
END;

-- EXEC so the batch still compiles when score_value was only added above.
IF OBJECT_ID('rubric_result', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = 'ix_rubric_result_rv_requested_at'
                     AND object_id = OBJECT_ID('rubric_result'))
BEGIN
    EXEC('CREATE INDEX ix_rubric_result_rv_requested_at ON rubric_result (rubric_version_id, requested_at) INCLUDE (score_value)');
END;

IF OBJECT_ID('rubric_check', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns
                   WHERE object_id = OBJECT_ID('rubric_check') AND name = 'weight')
BEGIN
    ALTER TABLE rubric_check ADD weight int NULL;
END;

-- Rollback: U20261214__Add_numeric_scoring.sql.
