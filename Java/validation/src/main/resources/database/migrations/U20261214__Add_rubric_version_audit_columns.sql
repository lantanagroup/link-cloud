-- Undo V20261214__Add_rubric_version_audit_columns.sql. The index goes before the column it covers.
IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'ix_rubric_version_rubric_id_updated_at'
                 AND object_id = OBJECT_ID('rubric_version'))
BEGIN
    DROP INDEX ix_rubric_version_rubric_id_updated_at ON rubric_version;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'updated_by')
BEGIN
    ALTER TABLE rubric_version DROP COLUMN updated_by;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'updated_at')
BEGIN
    ALTER TABLE rubric_version DROP COLUMN updated_at;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'owner')
BEGIN
    ALTER TABLE rubric_version DROP COLUMN owner;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'title')
BEGIN
    ALTER TABLE rubric_version DROP COLUMN title;
END;
