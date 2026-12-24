-- Lets rubric_result.status and rubric_version.dry_run_status hold 'ACCEPTABLE_WITH_INFORMATION': the result passes,
-- and has INFORMATION findings to read.
--
-- Both check constraints were created without a name, so they have whatever name the database gave them. Every check
-- constraint on those columns that does not allow the new status is dropped, and one with a known name is added in its
-- place. Existing rows keep their status.
-- The pipeline re-applies every V*.sql on each deploy, so each step is guarded and a second run changes nothing.
if object_id('rubric_result') is not null
begin
    declare @drop_rubric_result_status_checks nvarchar(max) = N'';

    select @drop_rubric_result_status_checks = @drop_rubric_result_status_checks
        + N'alter table rubric_result drop constraint ' + quotename(cc.name) + N';'
    from sys.check_constraints cc
             join sys.columns col on col.object_id = cc.parent_object_id and col.column_id = cc.parent_column_id
    where cc.parent_object_id = object_id('rubric_result')
      and col.name = 'status'
      and cc.definition not like '%ACCEPTABLE[_]WITH[_]INFORMATION%';

    if len(@drop_rubric_result_status_checks) > 0
        exec sp_executesql @drop_rubric_result_status_checks;

    if not exists (select 1
                   from sys.check_constraints cc
                            join sys.columns col on col.object_id = cc.parent_object_id and col.column_id = cc.parent_column_id
                   where cc.parent_object_id = object_id('rubric_result')
                     and col.name = 'status')
        alter table rubric_result
            add constraint ck_rubric_result_status
                check (status in ('ACCEPTABLE', 'ACCEPTABLE_WITH_INFORMATION', 'ACCEPTABLE_WITH_WARNINGS', 'UNACCEPTABLE', 'INCONCLUSIVE'));
end;

if object_id('rubric_version') is not null
begin
    declare @drop_rubric_version_dry_run_status_checks nvarchar(max) = N'';

    select @drop_rubric_version_dry_run_status_checks = @drop_rubric_version_dry_run_status_checks
        + N'alter table rubric_version drop constraint ' + quotename(cc.name) + N';'
    from sys.check_constraints cc
             join sys.columns col on col.object_id = cc.parent_object_id and col.column_id = cc.parent_column_id
    where cc.parent_object_id = object_id('rubric_version')
      and col.name = 'dry_run_status'
      and cc.definition not like '%ACCEPTABLE[_]WITH[_]INFORMATION%';

    if len(@drop_rubric_version_dry_run_status_checks) > 0
        exec sp_executesql @drop_rubric_version_dry_run_status_checks;

    if not exists (select 1
                   from sys.check_constraints cc
                            join sys.columns col on col.object_id = cc.parent_object_id and col.column_id = cc.parent_column_id
                   where cc.parent_object_id = object_id('rubric_version')
                     and col.name = 'dry_run_status')
        alter table rubric_version
            add constraint ck_rubric_version_dry_run_status
                check (dry_run_status in ('ACCEPTABLE', 'ACCEPTABLE_WITH_INFORMATION', 'ACCEPTABLE_WITH_WARNINGS', 'UNACCEPTABLE', 'INCONCLUSIVE'));
end;

-- Rollback: U20261224__Add_acceptable_with_information_status.sql.
