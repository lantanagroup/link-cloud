namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

public static class DownloadConstants
{
    #region Content types

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    #endregion

    #region Download names

    public const string FullWorksheetName = "full_worksheet.xlsx";
    public const string ServerConnectionWorksheetName = "set_up_server_connection.xlsx";
    public const string HslocWorksheetName = "HSLOC_mappings.xlsx";
    public const string EncounterWorksheetName = "encounter_mappings.xlsx";
    public const string PatientsOfInterestWorksheetName = "patient_of_interest.xlsx";
    public const string FacilityIdentityWorksheetName = "facility_identity.xlsx";

    #endregion

    #region Worksheet ids

    public static class WorksheetIds
    {
        public const string Full = "full";
        public const string ServerConnection = "server-connection";
        public const string HslocMappings = "hsloc-mappings";
        public const string EncounterMappings = "encounter-mappings";
        public const string PatientsOfInterest = "patients-of-interest";
        public const string FacilityIdentity = "facility-identity";
    }

    #endregion

    #region Stored full worksheets (StaticAssets/worksheets)

    public const string WorksheetsDirectory = "worksheets";
    public const string EpicFullWorksheet = "full_worksheet_epic.xlsx";
    public const string CernerFullWorksheet = "full_worksheet_cerner.xlsx";

    #endregion

    #region Problem titles

    public const string VendorNotSelectedTitle = "Select an EHR vendor before downloading.";
    public const string DownloadUnavailableTitle = "This download is unavailable right now.";
    public const string InvalidWorksheetTextTitle = "Invalid worksheet text";
    public const string HslocCodesEmptyTitle = "Normalization returned no active HSLOC codes; the worksheets were left unchanged.";
    public const string HslocCodesUnavailableTitle = "The worksheets' HSLOC codes could not be updated right now.";

    #endregion
}
