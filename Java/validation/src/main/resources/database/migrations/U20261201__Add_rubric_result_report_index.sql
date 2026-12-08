-- Undo V20261201__Add_rubric_result_report_index.sql.
IF OBJECT_ID('rubric_result', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'ix_rubric_result_report_id'
                 AND object_id = OBJECT_ID('rubric_result'))
BEGIN
    DROP INDEX ix_rubric_result_report_id ON rubric_result;
END;
