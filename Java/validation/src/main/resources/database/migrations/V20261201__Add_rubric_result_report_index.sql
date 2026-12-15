-- Retention (LEGLINK-1215) deletes a report's rubric results by report id. Without an index on that column every
-- report's delete scans the whole table.
--
-- The index is on report_id alone, unlike the other tables' (facility_id, report_id): the REST endpoint can save a
-- rubric result that has a report id and no facility id, and those rows must be found too.
--
-- V20260903 dropped ix_result_facility_report because nothing queried by report then. This index has a different
-- name on purpose: the scripts are re-applied on each deploy, so reusing the old name would have V20260903 drop the
-- index and this script rebuild it every time.
IF OBJECT_ID('rubric_result', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = 'ix_rubric_result_report_id'
                     AND object_id = OBJECT_ID('rubric_result'))
BEGIN
    CREATE INDEX ix_rubric_result_report_id ON rubric_result (report_id);
END;

-- Rollback: U20261201__Add_rubric_result_report_index.sql.
