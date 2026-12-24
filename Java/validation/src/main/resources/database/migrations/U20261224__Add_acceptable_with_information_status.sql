-- Reverts V20261224__Add_acceptable_with_information_status.sql.
--
-- The earlier version of the service cannot read 'ACCEPTABLE_WITH_INFORMATION', so stored values go back to
-- 'ACCEPTABLE', which is what that version would have recorded, before the constraints that forbid it are put back.
if object_id('rubric_result') is not null
begin
    if exists (select 1 from sys.check_constraints where name = 'ck_rubric_result_status')
        alter table rubric_result drop constraint ck_rubric_result_status;

    update rubric_result set status = 'ACCEPTABLE' where status = 'ACCEPTABLE_WITH_INFORMATION';
    update rubric_result
    set score_json = replace(score_json, '"ACCEPTABLE_WITH_INFORMATION"', '"ACCEPTABLE"')
    where score_json like '%"ACCEPTABLE[_]WITH[_]INFORMATION"%';

    if not exists (select 1
                   from sys.check_constraints cc
                            join sys.columns col on col.object_id = cc.parent_object_id and col.column_id = cc.parent_column_id
                   where cc.parent_object_id = object_id('rubric_result')
                     and col.name = 'status')
        alter table rubric_result
            add constraint ck_rubric_result_status
                check (status in ('ACCEPTABLE', 'ACCEPTABLE_WITH_WARNINGS', 'UNACCEPTABLE', 'INCONCLUSIVE'));
end;

if object_id('rubric_version') is not null
begin
    if exists (select 1 from sys.check_constraints where name = 'ck_rubric_version_dry_run_status')
        alter table rubric_version drop constraint ck_rubric_version_dry_run_status;

    update rubric_version set dry_run_status = 'ACCEPTABLE' where dry_run_status = 'ACCEPTABLE_WITH_INFORMATION';

    if not exists (select 1
                   from sys.check_constraints cc
                            join sys.columns col on col.object_id = cc.parent_object_id and col.column_id = cc.parent_column_id
                   where cc.parent_object_id = object_id('rubric_version')
                     and col.name = 'dry_run_status')
        alter table rubric_version
            add constraint ck_rubric_version_dry_run_status
                check (dry_run_status in ('ACCEPTABLE', 'ACCEPTABLE_WITH_WARNINGS', 'UNACCEPTABLE', 'INCONCLUSIVE'));
end;
