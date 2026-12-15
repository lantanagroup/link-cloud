-- Undo V20261207__Add_rubric_check_counts.sql. The index goes before the column it covers.
IF OBJECT_ID('result', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'ix_result_facility_id_report_id_check_id'
                 AND object_id = OBJECT_ID('result'))
BEGIN
    DROP INDEX ix_result_facility_id_report_id_check_id ON result;
END;

IF OBJECT_ID('result', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('result') AND name = 'check_id')
BEGIN
    ALTER TABLE result DROP COLUMN check_id;
END;

IF OBJECT_ID('report_category_count', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('report_category_count') AND name = 'guidance')
BEGIN
    ALTER TABLE report_category_count DROP COLUMN guidance;
END;
