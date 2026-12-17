namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

// Where the MRN Rules task takes its sample patients from (v4 mrn.src). Decides whether a change to
// Server Connection or the Patient of Interest List resets MRN Rules: uploaded patient ids don't
// depend on either. Sent and stored by name; never rename or reorder members.
public enum MrnSampleSource
{
    Census,
    Upload
}
