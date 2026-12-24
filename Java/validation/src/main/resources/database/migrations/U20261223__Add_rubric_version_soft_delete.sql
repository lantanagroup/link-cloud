-- Undo V20261223__Add_rubric_version_soft_delete.sql.
-- Every soft deleted version is removed for good, its checks first. The code this goes back to has no soft delete:
-- a soft deleted version left in place would show again as a live draft once is_deleted is dropped, and one whose
-- semver was saved again would stop (rubric_id, semver) from being unique across every row again. Their DELETED
-- events stay in the rubric history.

-- needed for the filtered unique index uq_rv_rubric_semver_live, sqlcmd defaults this to OFF
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'uq_rv_rubric_semver_live' AND object_id = OBJECT_ID('rubric_version'))
BEGIN
    DROP INDEX uq_rv_rubric_semver_live ON rubric_version;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'is_deleted')
BEGIN
    EXEC('DELETE FROM rubric_check
          WHERE rubric_version_id IN (SELECT rubric_version_id FROM rubric_version WHERE is_deleted = 1);

          DELETE FROM rubric_version WHERE is_deleted = 1;');
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.key_constraints
                   WHERE name = 'uq_rv_rubric_semver' AND parent_object_id = OBJECT_ID('rubric_version'))
BEGIN
    ALTER TABLE rubric_version ADD CONSTRAINT uq_rv_rubric_semver UNIQUE (rubric_id, semver);
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'deleted_by')
BEGIN
    ALTER TABLE rubric_version DROP COLUMN deleted_by;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'deleted_at')
BEGIN
    ALTER TABLE rubric_version DROP COLUMN deleted_at;
END;

-- is_deleted has a default constraint, which goes first. It has a known name when this script's V added the column,
-- and a name the database chose when Hibernate added it, so it is found by its column rather than by its name.
IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'is_deleted')
BEGIN
    DECLARE @drop_is_deleted_default nvarchar(max) = N'';

    SELECT @drop_is_deleted_default = @drop_is_deleted_default
        + N'ALTER TABLE rubric_version DROP CONSTRAINT ' + QUOTENAME(dc.name) + N';'
    FROM sys.default_constraints dc
    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID('rubric_version') AND c.name = 'is_deleted';

    EXEC sp_executesql @drop_is_deleted_default;

    ALTER TABLE rubric_version DROP COLUMN is_deleted;
END;
