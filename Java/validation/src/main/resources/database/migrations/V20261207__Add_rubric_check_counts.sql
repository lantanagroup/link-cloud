-- Rubric engine findings are counted per check, the check id standing in for the category. A count carries the
-- check's failure message as its guidance, and a saved finding carries its check id so the screen's drill-down can
-- list a check's findings. Both columns are nullable: legacy categories and legacy findings have neither.
-- The pipeline re-applies every V*.sql on each deploy, so every statement is guarded.
-- See dev-docs/validation-category-counts.md.
IF OBJECT_ID('report_category_count', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns
                   WHERE object_id = OBJECT_ID('report_category_count') AND name = 'guidance')
BEGIN
    ALTER TABLE report_category_count ADD guidance varchar(max) NULL;
END;

IF OBJECT_ID('result', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('result') AND name = 'check_id')
BEGIN
    ALTER TABLE result ADD check_id varchar(128) NULL;
END;

-- EXEC, so the batch compiles on a database where check_id was only just added.
IF OBJECT_ID('result', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = 'ix_result_facility_id_report_id_check_id'
                     AND object_id = OBJECT_ID('result'))
BEGIN
    EXEC('CREATE INDEX ix_result_facility_id_report_id_check_id ON result (facility_id, report_id, check_id)');
END;

-- Rollback: U20261207__Add_rubric_check_counts.sql.
