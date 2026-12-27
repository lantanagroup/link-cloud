namespace LantanaGroup.Link.Nhsn.App.Bff.Settings;

public static class NhsnAppConstants
{
    public const string ServiceName = "NHSNAppBFF";

    #region File downloads

    public static class ContentTypes
    {
        public const string Csv = "text/csv";
        public const string Zip = "application/zip";
    }

    public static class CsvFormat
    {
        public const string Extension = ".csv";
        public const string FormulaGuard = "'";
        public const string FormulaTriggers = "=+-@\t\r";
        public const string LineEnding = "\r\n";
        public const char Quote = '"';
        public const char Separator = ',';
        public const string SpecialCharacters = ",\"\r\n";
    }

    #endregion

    #region Query plans

    // The query plan type DataAcquisition matches for ad hoc and test report requests, and so the one
    // a facility must have. See ReportingService.GetQueryPlanAsync for why it is not "Adhoc".
    public const string OperationalQueryPlanType = "Discharge";

    #endregion

    #region Static assets

    public const string StaticAssetsDirectory = "StaticAssets";

    // Under StaticAssets: one MeasureEval measure definition bundle per file, named by its dQM id.
    public const string MeasureDefinitionsDirectory = "measure-definitions";

    #endregion

    #region Localization

    public const string DefaultLocale = "en-US";
    public const string DefaultLocalizationDirectory = "Localization";

    #endregion

    #region Worksheets

    public const string WorksheetTextDirectory = "worksheets";
    public const string WorksheetTextExtension = ".json";
    public const string LocaleQueryParameter = "locale";
    public const string InvalidLocaleMessage = "The requested locale is not valid.";

    public const string WorksheetMetaSheet = "_meta";
    public const string WorksheetMetaLocaleKey = "locale";
    public const string WorksheetMetaKeyColumn = "A";
    public const string WorksheetMetaValueColumn = "B";

    public static class WorksheetTextIds
    {
        public const string FullWorksheetEpic = "full-worksheet-epic";
        public const string FullWorksheetCerner = "full-worksheet-cerner";
    }

    public static class WorksheetTabs
    {
        public const string ServerInfo = "server_info";
        public const string PatientsOfInterest = "patient_of_interest";
        public const string Hsloc = "HSLOC";
        public const string EncounterMappings = "encounter_mappings";
        public const string FacilityIdentity = "facility_identity";
    }

    public const string HslocCodesSheet = "_hslocCodes";

    #endregion

    #region Auto-enrolled measure

    // The measure every facility is enrolled in automatically. The measure name is what DMRP reports and
    // the measure picker shows; the dQM is the measure definition's id in MeasureEval, which also names
    // its bundle file under StaticAssets. All three match generate-test-report-seeding.md, so an
    // enrollment made by hand and one made automatically find the same mapping.
    public const string AchMonthlyMeasureName = "NHSN Acute Care Hospital Monthly Initial Population";
    public const string AchMonthlyDqm = "NHSNAcuteCareHospitalMonthlyInitialPopulation";
    public const string AchMonthlyComponent = "MSC";

    #endregion

    #region Facility provisioning steps

    // The step names written to the log when a part of FacilityProvisioningService runs or fails.
    public const string MeasureEnrollmentStep = "measure enrollment";
    public const string QueryPlanSeedStep = "query plan seed";

    #endregion

    #region Onboarding task fields

    public static class Shared
    {
        public const string Code = "code";
        public const string Mappings = "mappings";
        public const string System = "system";
    }

    public static class Encounter
    {
        public const string CodeSystems = "codeSystems";
        public const string Display = "display";
        public const string EncounterType = "encounterType";
    }

    public static class Facility
    {
        public const string FacilityName = "facilityName";
        public const string TimeZone = "timeZone";
        public const string Vendor = "vendor";
    }

    public static class Hsloc
    {
        public const string HslocCode = "hslocCode";
        public const string IdentifierSystem = "identifierSystem";
        public const string IdentifierValue = "identifierValue";
        public const string SourceCode = "sourceCode";
        public const string SourceDisplay = "sourceDisplay";
    }

    public static class Identity
    {
        public const string Alias = "alias";
        public const string CustomFhirPath = "customFhirPath";
        public const string LocationIdentifiers = "locationIdentifiers";
        public const string LocationTypes = "locationTypes";
        public const string ManagingOrganizationIds = "managingOrganizationIds";
        public const string Method = "method";
    }

    public static class Mrn
    {
        public const string ChangeOtherText = "changeOtherText";
        public const string ChangeTypes = "changeTypes";
        public const string Element = "element";
        public const string MultipleMrnOtherText = "multipleMrnOtherText";
        public const string MultipleMrnTypes = "multipleMrnTypes";
        public const string OtherTermUsed = "otherTermUsed";
        public const string Rule = "rule";
        public const string Rules = "rules";
        public const string UserFacingIdentifierNames = "userFacingIdentifierNames";
        public const string Value = "value";
        public const string VarianceOtherText = "varianceOtherText";
        public const string VarianceTypes = "varianceTypes";
    }

    public static class MrnRules
    {
        public const string Absent = "absent";
        public const string EqualsOperator = "equals";
        public const string GreaterThan = "greater_than";
        public const string LessThan = "less_than";
        public const string MustBePresent = "must_be_present";
        public const string OtherOption = "other";
        public const string PeriodEndElement = "periodEnd";
        public const string PeriodStartElement = "periodStart";
    }

    public static class Poi
    {
        public const string AcquisitionFrequency = "acquisitionFrequency";
        public const string ExportAllFileName = "census-results-all-lists.zip";
        public const string ExportFileNamePrefix = "census-";
        public static readonly IReadOnlyList<string> ExportHeaders = ["FHIR patient ID", "Last name", "First name"];
        public const string ExportHeadersGroup = "poiExport";
        public const string ExportLocalizationNamespace = "onboarding";
        public static readonly IReadOnlyList<string> ExportHeaderKeys = ["id", "lastName", "firstName"];
        public const string ExportAllFilesFileName = "census-results-all-files.zip";
        public const string ExportAdmitDateHeaderKey = "admitDate";
        public const string ExportAdmitDateHeader = "Admit date";
        public const string ExportAdmitDateFormat = "yyyy-MM-ddTHH:mm:ss";
        public const string PatientListIds = "patientListIds";
        public const string SftpHost = "sftpHost";
        public const string SftpPort = "sftpPort";
        public const string SftpRemoteDirectory = "sftpRemoteDirectory";
        public const int DefaultSftpPort = 22;
        public const string RootRemoteDirectory = "/";
        public const bool DefaultRemoveFilesAfterProcessing = true;
        public const char PatientNameSeparator = ',';
        public const char PatientNameWordSeparator = ' ';
        public const string SnapshotCacheKeyPrefix = "census-snapshot";
        public const int SnapshotLifetimeMinutes = 30;
        public const string SftpFilesCacheKeyPrefix = "sftp-files";
        public const int SftpFilesLifetimeMinutes = 30;
        public const string CensusFileNamePattern = "lantana_census_extract_*.dat";
    }

    public static class Server
    {
        public const string LagDuration = "lagDuration";
        public const string MaxConcurrentRequests = "maxConcurrentRequests";
        public const string MaxPullTime = "maxAcquisitionPullTime";
        public const string MaxRetries = "maxRetries";
        public const string MinPullTime = "minAcquisitionPullTime";
        public const string Url = "fhirServerBaseUrl";
    }

    #endregion
}
