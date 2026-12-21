-- Undo V20261214__Add_numeric_scoring.sql. Drop the index first since it includes score_value.
IF OBJECT_ID('rubric_result', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'ix_rubric_result_rv_requested_at'
                 AND object_id = OBJECT_ID('rubric_result'))
BEGIN
    DROP INDEX ix_rubric_result_rv_requested_at ON rubric_result;
END;

IF OBJECT_ID('rubric_result', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('rubric_result') AND name = 'score_value')
BEGIN
    ALTER TABLE rubric_result DROP COLUMN score_value;
END;

IF OBJECT_ID('rubric_check', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('rubric_check') AND name = 'weight')
BEGIN
    ALTER TABLE rubric_check DROP COLUMN weight;
END;
