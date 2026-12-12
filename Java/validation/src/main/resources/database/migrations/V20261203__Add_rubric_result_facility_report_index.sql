-- Supports report-scoped rubric result retrieval, including
-- optional patient filtering for VaaS execution verification.
--
-- Use a distinct index name because V20260903 drops the historical
-- ix_result_facility_report index when migrations are reapplied.

if not exists (
    select 1
    from sys.indexes
    where name = 'ix_rubric_result_facility_report_patient'
      and object_id = object_id('rubric_result')
)
create index ix_rubric_result_facility_report_patient
    on rubric_result (facility_id, report_id, patient_id);