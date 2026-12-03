if exists (
    select 1
    from sys.indexes
    where name = 'ix_result_facility_report'
      and object_id = object_id('rubric_result')
)
drop index ix_result_facility_report on rubric_result;