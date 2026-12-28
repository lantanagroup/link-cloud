-- Widens the rubric title from 256 to 600 characters, so it can hold a description of several lines:
--   rubric.title           varchar(256) NOT NULL -> varchar(600) NOT NULL
--   rubric_version.title   varchar(256) NULL     -> varchar(600) NULL
-- Widening keeps every value, and no index covers either column. The pipeline re-applies every V*.sql on each
-- deploy, so each change is guarded: it runs only while the column is still narrower than 600.

IF OBJECT_ID('rubric', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('rubric') AND name = 'title' AND max_length BETWEEN 1 AND 599)
BEGIN
    ALTER TABLE rubric ALTER COLUMN title varchar(600) NOT NULL;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('rubric_version') AND name = 'title' AND max_length BETWEEN 1 AND 599)
BEGIN
    ALTER TABLE rubric_version ALTER COLUMN title varchar(600) NULL;
END;

-- Rollback: U20261228__Widen_rubric_title.sql.
