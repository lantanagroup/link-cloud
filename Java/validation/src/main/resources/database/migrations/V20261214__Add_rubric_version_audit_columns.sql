-- Gives each rubric version its own title, owner and last-change audit, for the rubric list's search and the
-- version detail screen:
--   title, owner           the version's own title and owner, copied from its definition when it is saved.
--                           Nullable: a version saved without them, or one with no stored definition, has none.
--   updated_at, updated_by when and by whom the version's definition last changed. A save that leaves the
--                           definition unchanged does not move them. Set to created_at/created_by on creation.
-- Existing rows are backfilled: title and owner from the stored definition, updated_at/updated_by from
-- created_at/created_by (the real last change of older drafts was not recorded).
-- The pipeline re-applies every V*.sql on each deploy, so every statement is guarded. Statements that read a
-- column added in this script run through EXEC, so the batch compiles on a database where it was only just added.

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'title')
BEGIN
    ALTER TABLE rubric_version ADD title varchar(256) NULL;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'owner')
BEGIN
    ALTER TABLE rubric_version ADD owner varchar(128) NULL;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'updated_at')
BEGIN
    ALTER TABLE rubric_version ADD updated_at datetimeoffset(6) NULL;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'updated_by')
BEGIN
    ALTER TABLE rubric_version ADD updated_by varchar(128) NULL;
END;

-- Backfill. Each update only touches rows still missing the value, so a re-run changes nothing.
-- ISJSON guards JSON_VALUE against a definition that is not valid JSON.
IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
BEGIN
    EXEC('UPDATE rubric_version
          SET title = LEFT(JSON_VALUE(definition_json, ''$.title''), 256),
              owner = LEFT(JSON_VALUE(definition_json, ''$.owner''), 128)
          WHERE title IS NULL AND owner IS NULL
            AND definition_json IS NOT NULL AND ISJSON(definition_json) = 1
            AND (JSON_VALUE(definition_json, ''$.title'') IS NOT NULL
                 OR JSON_VALUE(definition_json, ''$.owner'') IS NOT NULL)');

    EXEC('UPDATE rubric_version
          SET updated_at = created_at, updated_by = created_by
          WHERE updated_at IS NULL');
END;

-- Every row has updated_at now, and the application sets it on every insert.
IF EXISTS (SELECT 1 FROM sys.columns
           WHERE object_id = OBJECT_ID('rubric_version') AND name = 'updated_at' AND is_nullable = 1)
BEGIN
    EXEC('ALTER TABLE rubric_version ALTER COLUMN updated_at datetimeoffset(6) NOT NULL');
END;

-- The rubric list sorts rubrics by the newest updated_at among their versions.
IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = 'ix_rubric_version_rubric_id_updated_at'
                     AND object_id = OBJECT_ID('rubric_version'))
BEGIN
    EXEC('CREATE INDEX ix_rubric_version_rubric_id_updated_at ON rubric_version (rubric_id, updated_at)');
END;

-- Rollback: U20261214__Add_rubric_version_audit_columns.sql.
