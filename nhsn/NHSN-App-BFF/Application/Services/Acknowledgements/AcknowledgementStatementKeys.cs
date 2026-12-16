namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Acknowledgements;

// The statement each Acknowledgement row attests to, stored in Acknowledgement.StatementKey. The
// UI holds the statement text under the same keys, so these values never change.
public static class AcknowledgementStatementKeys
{
    public const string CensusAccuracy = "census-accuracy";
    public const string ReportAccuracy = "report-accuracy";
}
