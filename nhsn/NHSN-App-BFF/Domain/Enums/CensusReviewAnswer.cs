namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

// The reviewer's answer after a census pull on the Patient of Interest List task. Only Valid lets the
// task complete. Sent and stored by name; never rename or reorder members.
public enum CensusReviewAnswer
{
    Valid,
    DoesNotMatch,
    NeedsApprover
}
