-- Lets a DRAFT rubric version be soft deleted, and its semver be used again by a new version of the same rubric:
--   is_deleted             1 once the version is soft deleted. A soft deleted version is hidden from every read and
--                          from the pipeline, and its checks are soft deleted with it. Existing rows are live (0).
--   deleted_at, deleted_by when and by whom it was soft deleted. Null while the version is live.
-- (rubric_id, semver) was unique across every row (uq_rv_rubric_semver). It is now unique only among live rows, through
-- the filtered unique index uq_rv_rubric_semver_live, so a soft deleted version keeps its row and its semver can be
-- saved again. V20260728__Rubric_governance.sql skips creating uq_rv_rubric_semver once that index exists.
-- The pipeline re-applies every V*.sql on each deploy, so every statement is guarded. Statements that read a
-- column added in this script run through EXEC, so the batch compiles on a database where it was only just added.

-- needed for the filtered unique index uq_rv_rubric_semver_live, sqlcmd defaults this to OFF
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'is_deleted')
BEGIN
    ALTER TABLE rubric_version ADD is_deleted bit NOT NULL
        CONSTRAINT df_rubric_version_is_deleted DEFAULT 0;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'deleted_at')
BEGIN
    ALTER TABLE rubric_version ADD deleted_at datetimeoffset(6) NULL;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('rubric_version') AND name = 'deleted_by')
BEGIN
    ALTER TABLE rubric_version ADD deleted_by varchar(128) NULL;
END;

-- The old rule goes first: while it is there, a soft deleted version's semver cannot be saved again.
IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.key_constraints
               WHERE name = 'uq_rv_rubric_semver' AND parent_object_id = OBJECT_ID('rubric_version'))
BEGIN
    ALTER TABLE rubric_version DROP CONSTRAINT uq_rv_rubric_semver;
END;

-- One live version per (rubric_id, semver). Soft deleted rows are left out, so any number of them may share it.
IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = 'uq_rv_rubric_semver_live' AND object_id = OBJECT_ID('rubric_version'))
BEGIN
    EXEC('CREATE UNIQUE NONCLUSTERED INDEX uq_rv_rubric_semver_live
          ON rubric_version (rubric_id, semver)
          WHERE is_deleted = 0');
END;

-- Rollback: U20261223__Add_rubric_version_soft_delete.sql.
