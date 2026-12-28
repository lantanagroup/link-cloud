-- Undo V20261228__Widen_rubric_title.sql: both title columns go back to 256 characters. A title longer than 256 is
-- cut to its first 256 characters first, since the column cannot be narrowed while a value would not fit. The
-- version's definition_json keeps the whole title.

IF OBJECT_ID('rubric', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('rubric') AND name = 'title' AND max_length > 256)
BEGIN
    UPDATE rubric SET title = LEFT(title, 256) WHERE LEN(title) > 256;
    ALTER TABLE rubric ALTER COLUMN title varchar(256) NOT NULL;
END;

IF OBJECT_ID('rubric_version', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns
               WHERE object_id = OBJECT_ID('rubric_version') AND name = 'title' AND max_length > 256)
BEGIN
    UPDATE rubric_version SET title = LEFT(title, 256) WHERE LEN(title) > 256;
    ALTER TABLE rubric_version ALTER COLUMN title varchar(256) NULL;
END;
