if exists (
    select 1
    from sys.indexes
    where name = 'ix_rubric_result_facility_report_patient'
      and object_id = object_id('rubric_result')
)
drop index ix_rubric_result_facility_report_patient on rubric_result;