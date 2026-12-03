-- Supports report-scoped rubric result retrieval, including
-- optional patient filtering for VaaS execution verification.

if not exists (
    select 1
    from sys.indexes
    where name = 'ix_result_facility_report'
      and object_id = object_id('rubric_result')
)
create index ix_result_facility_report
    on rubric_result (facility_id, report_id, patient_id);