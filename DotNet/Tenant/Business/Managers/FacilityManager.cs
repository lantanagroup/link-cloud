using Microsoft.EntityFrameworkCore.Storage;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Config;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Models;
using LantanaGroup.Link.Tenant.Repository.Context;
using LantanaGroup.Link.Tenant.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;

namespace LantanaGroup.Link.Tenant.Business.Managers
{
    public interface IFacilityManager
    {
        Task CreateAsync(Facility newFacility, CancellationToken cancellationToken = default);
        Task<string> UpdateAsync(System.Guid id, Facility newFacility, CancellationToken cancellationToken = default);
        Task<string> DeleteAsync(string facilityId, CancellationToken cancellationToken = default);
        Task<string> DeleteAsync(string facilityId, Guid expectedId, CancellationToken cancellationToken);
        Task<string> SoftDeleteAsync(string facilityId, CancellationToken cancellationToken = default);
        Task<string> RestoreAsync(string facilityId, CancellationToken cancellationToken = default);
        Task MeasureDefinitionExists(string reportType);

        /// <summary>
        /// Returns why a facility's NHSN org id can't be saved, or null when it can: not five digits, or the
        /// value the facility would submit under is already another facility's.
        /// </summary>
        Task<string?> FindNhsnOrgIdProblemAsync(Guid? id,
                                                string? facilityId,
                                                string? nhsnOrgId,
                                                CancellationToken cancellationToken = default);
    }

    public partial class FacilityManager : IFacilityManager
    {
        // The manager is request-scoped. A SQL replay reuses the same MeasureEval validation
        // for each report type even if schedule derivation runs again.
        private readonly Dictionary<string, Task> _measureValidations = new(StringComparer.Ordinal);

        private readonly ILogger<FacilityManager> _logger;
        private readonly HttpClient _httpClient;
        private readonly IEntityRepository<Facility> _repository;
        private readonly IFacilityQueries _queries;
        private readonly IOptions<ServiceRegistry> _serviceRegistry;
        private readonly IOptions<MeasureConfig> _measureConfig;
        private readonly IOptions<LinkTokenServiceSettings> _linkTokenServiceConfig;
        private readonly ICreateSystemToken _createSystemToken;
        private readonly IOptions<LinkBearerServiceOptions> _linkBearerServiceOptions;
        private readonly FacilityIdSettings _facilityIdSettings;
        private readonly TenantDbContext? _dbContext;

        public FacilityManager(
            ILogger<FacilityManager> logger,
            HttpClient httpClient,
            IEntityRepository<Facility> repository,
            IFacilityQueries queries,
            IOptions<ServiceRegistry> serviceRegistry,
            IOptions<MeasureConfig> measureConfig,
            IOptions<LinkTokenServiceSettings> linkTokenServiceConfig,
            ICreateSystemToken createSystemToken,
            IOptions<LinkBearerServiceOptions> linkBearerServiceOptions,
            FacilityIdSettings facilityIdSettings,
            TenantDbContext? dbContext = null)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
            _serviceRegistry = serviceRegistry ?? throw new ArgumentNullException(nameof(serviceRegistry));
            _measureConfig = measureConfig ?? throw new ArgumentNullException(nameof(measureConfig));
            _linkTokenServiceConfig =
                linkTokenServiceConfig ?? throw new ArgumentNullException(nameof(linkTokenServiceConfig));
            _createSystemToken = createSystemToken ?? throw new ArgumentNullException(nameof(createSystemToken));
            _linkBearerServiceOptions = linkBearerServiceOptions ??
                                        throw new ArgumentNullException(nameof(linkBearerServiceOptions));
            _facilityIdSettings = facilityIdSettings ?? throw new ArgumentNullException(nameof(facilityIdSettings));
            _dbContext = dbContext;
        }

        public async Task CreateAsync(Facility newFacility, CancellationToken cancellationToken = default)
        {
            using Activity? activity = ServiceActivitySource.Instance.StartActivity("Create Facility Configuration");

            //add id to current activity
            var currentActivity = Activity.Current;
            currentActivity?.AddTag("facility.id", newFacility.FacilityId);

            using (ServiceActivitySource.Instance.StartActivity("Validate the Facility Configuration"))
            {
                newFacility.NhsnOrgId = NormalizeNhsnOrgId(newFacility.NhsnOrgId);

                ValidateFacility(newFacility);
                await ThrowOnNhsnOrgIdProblemAsync(null, newFacility, cancellationToken);

                var facility =
                    await _repository.FirstOrDefaultAsync(f => f.FacilityId == newFacility.FacilityId,
                        cancellationToken);

                // validates facility 
                if (facility is not null)
                {
                    _logger.LogError("Facility {FacilityId} already exists",
                        HtmlInputSanitizer.Sanitize(newFacility.FacilityId));

                    throw new ApplicationException($"Facility {newFacility.FacilityId} already exists");
                }

                await ValidateSchedules(newFacility, cancellationToken);
            }

            try
            {
                using (ServiceActivitySource.Instance.StartActivity("Create the Facility Configuration Command"))
                {
                    newFacility.CreateDate = DateTime.UtcNow;
                    var generatedId = newFacility.Id == default;
                    if (generatedId)
                        newFacility.Id = Guid.NewGuid();

                    if (_dbContext is not null && _dbContext.Database.CurrentTransaction is null
                        && _dbContext.Database.CreateExecutionStrategy().RetriesOnFailure)
                    {
                        await _dbContext.ExecuteInTransactionAsync(async token =>
                        {
                            await SaveFacilityAsync(token);
                            return true;
                        }, cancellationToken, verifySucceeded: generatedId
                            ? token => _dbContext.Facilities.AsNoTracking().AnyAsync(f => f.Id == newFacility.Id, token)
                            : null);
                    }
                    else
                    {
                        await SaveFacilityAsync(cancellationToken);
                    }
                }
            }
            catch (Exception ex) when (ExecutionStrategy.Current is null || IsConstraintViolation(ex))
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex, new TagList {
                    { "service.name", TenantConstants.ServiceName },
                    { "facility", newFacility.FacilityId },
                    { "action", AuditEventType.Create },
                    { "resource", newFacility }
                });

                throw new ApplicationException($"Facility {newFacility.FacilityId} failed to create. " + ex.Message);
            }

            async Task SaveFacilityAsync(CancellationToken token)
            {
                await _repository.AddAsync(newFacility, token);
                await _repository.SaveChangesAsync(token);
            }
        }

        public async Task<string> UpdateAsync(Guid id, Facility newFacility,
            CancellationToken cancellationToken = default)
        {
            Facility? existingFacility;

            using Activity? activity = ServiceActivitySource.Instance.StartActivity("Update Facility Configuration");

            //add id to current activity
            var currentActivity = Activity.Current;

            currentActivity?.AddTag("facility.id", newFacility.FacilityId);

            using (ServiceActivitySource.Instance.StartActivity("Validate the Facility Configuration"))
            {
                existingFacility = await _repository.GetAsync(id, cancellationToken);

                newFacility.NhsnOrgId = NormalizeNhsnOrgId(newFacility.NhsnOrgId);

                ValidateFacility(newFacility);
                await ThrowOnNhsnOrgIdProblemAsync(id, newFacility, cancellationToken);

                var foundFacility =
                    await _repository.FirstOrDefaultAsync(f => f.FacilityId == newFacility.FacilityId,
                        cancellationToken);

                if (foundFacility != null && foundFacility.Id != id)
                {
                    _logger.LogError("Facility {FacilityId} already exists",
                        HtmlInputSanitizer.Sanitize(newFacility.FacilityId));

                    throw new ApplicationException(
                        $"Facility {newFacility.FacilityId} already exists under another ID: {foundFacility.Id}");
                }

                await ValidateSchedules(newFacility, cancellationToken);
            }


            try
            {
                using (ServiceActivitySource.Instance.StartActivity("Update the Facility Command"))
                {
                    if (existingFacility is not null)
                    {
                        if (existingFacility.FacilityId != newFacility.FacilityId)
                        {
                            throw new ApplicationException("Cannot change the FacilityId of a facility.");
                        }

                        existingFacility.FacilityName = newFacility.FacilityName;
                        existingFacility.NhsnOrgId = newFacility.NhsnOrgId;
                        existingFacility.TimeZone = newFacility.TimeZone;
                        existingFacility.IsTest = newFacility.IsTest;
                        existingFacility.VendorVersionId = newFacility.VendorVersionId;
                        existingFacility.ScheduledReports.Daily = newFacility.ScheduledReports.Daily;
                        existingFacility.ScheduledReports.Weekly = newFacility.ScheduledReports.Weekly;
                        existingFacility.ScheduledReports.Monthly = newFacility.ScheduledReports.Monthly;
                        _repository.Update(existingFacility);
                        await _repository.SaveChangesAsync(cancellationToken);
                    }
                    else
                    {
                        throw new ApplicationException($"Facility with ID {id} not found.");
                    }
                }
            }
            catch (Exception ex) when (ExecutionStrategy.Current is null || IsConstraintViolation(ex))
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex, new TagList
                {
                    { "service.name", TenantConstants.ServiceName },
                    { "facility", newFacility.FacilityId },
                    { "action", AuditEventType.Update },
                    { "resource", newFacility }
                });
                throw new ApplicationException($"Facility {newFacility.FacilityId} failed to update. " + ex.Message);
            }

            return id.ToString();
        }

        public Task<string> DeleteAsync(string facilityId, CancellationToken cancellationToken = default)
            => DeleteAsync(facilityId, expectedId: null, cancellationToken);

        public Task<string> DeleteAsync(string facilityId, Guid expectedId, CancellationToken cancellationToken)
            => DeleteAsync(facilityId, (Guid?)expectedId, cancellationToken);

        private async Task<string> DeleteAsync(string facilityId, Guid? expectedId, CancellationToken cancellationToken)
        {
            Facility? existingFacility;

            using Activity? activity = ServiceActivitySource.Instance.StartActivity("Delete Facility Configuration");

            var currentActivity = Activity.Current;

            currentActivity?.AddTag("facility.id", facilityId);

            // validate facility exists
            using (ServiceActivitySource.Instance.StartActivity("Validate the Facility Configuration"))
            {
                existingFacility =
                    await _repository.FirstOrDefaultAsync(f => f.FacilityId == facilityId, cancellationToken);

                if (existingFacility is null || (expectedId.HasValue && existingFacility.Id != expectedId))
                {
                    _logger.LogError("Facility with Id: {FacilityId} Not Found",
                        HtmlInputSanitizer.Sanitize(facilityId));
                    throw new ApplicationException($"Facility with Id: {facilityId} Not Found");
                }
            }

            try
            {
                using (ServiceActivitySource.Instance.StartActivity("Delete the Facility Configuration Command"))
                {
                    _repository.Remove(existingFacility);
                    await _repository.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex) when (ExecutionStrategy.Current is null || IsConstraintViolation(ex))
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex, new TagList
                {
                    { "service.name", TenantConstants.ServiceName },
                    { "facility", facilityId },
                    { "action", AuditEventType.Delete },
                    { "resource", existingFacility }
                });
                throw new ApplicationException($"Facility {facilityId} failed to delete. " + ex.Message);
            }

            return facilityId;
        }

        private static bool IsConstraintViolation(Exception exception) =>
            exception is Microsoft.EntityFrameworkCore.DbUpdateException
            { InnerException: Microsoft.Data.SqlClient.SqlException { Number: 547 or 2601 or 2627 } };

        public Task MeasureDefinitionExists(string reportType)
            => MeasureDefinitionExists(reportType, CancellationToken.None);

        private async Task MeasureDefinitionExists(string reportType, CancellationToken cancellationToken)
        {
            if (_measureConfig.Value.CheckIfMeasureExists)
            {
                if (String.IsNullOrEmpty(_serviceRegistry.Value.MeasureServiceUrl))
                    throw new ApplicationException(
                        $"MeasureEval service configuration from \"ServiceRegistry.MeasureServiceUrl\" is missing");


                var requestUrl = new Uri(new Uri(_serviceRegistry.Value.MeasureServiceUrl),
                    $"api/measureeval/measure-definition/{HtmlInputSanitizer.SanitizeAndRemove(reportType)}");

                //get link token
                if (!_linkBearerServiceOptions.Value.AllowAnonymous)
                {
                    //TODO: add method to get key that includes looking at redis for future use case
                    if (_linkTokenServiceConfig.Value.SigningKey is null)
                        throw new Exception("Link Token Service Signing Key is missing.");

                    var token = await _createSystemToken.ExecuteAsync(_linkTokenServiceConfig.Value.SigningKey, 2);
                    _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                var response = await _httpClient.GetAsync(requestUrl, cancellationToken);

                // check respone status code
                if (!response.IsSuccessStatusCode)
                {
                    throw new ApplicationException($"Report Type {reportType} is not setup in MeasureEval service.");
                }
            }
        }

        public async Task<string> SoftDeleteAsync(string facilityId, CancellationToken cancellationToken = default)
        {
            Facility? existingFacility;

            using Activity? activity =
                ServiceActivitySource.Instance.StartActivity("Soft Delete Facility Configuration");
            var currentActivity = Activity.Current;
            currentActivity?.AddTag("facility.id", facilityId);

            // Validate the facility exists
            using (ServiceActivitySource.Instance.StartActivity("Validate the Facility Configuration"))
            {
                existingFacility =
                    await _repository.FirstOrDefaultAsync(f => f.FacilityId == facilityId, cancellationToken);
                if (existingFacility is null)
                {
                    _logger.LogError("Facility with Id: {FacilityId} Not Found",
                        HtmlInputSanitizer.Sanitize(facilityId));
                    throw new ApplicationException($"Facility with Id: {facilityId} Not Found");
                }
            }

            try
            {
                using (ServiceActivitySource.Instance.StartActivity("Mark Facility as Soft Deleted"))
                {
                    existingFacility.IsDeleted = true;
                    existingFacility.ModifyDate = DateTime.UtcNow; // optional: track deletion timestamp
                    _repository.Update(existingFacility);
                    await _repository.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex, new TagList
                {
                    { "service.name", TenantConstants.ServiceName },
                    { "facility", facilityId },
                    { "action", AuditEventType.Delete },
                    { "resource", existingFacility }
                });

                throw new ApplicationException($"Facility {facilityId} failed to soft delete. " + ex.Message);
            }

            return facilityId;
        }

        public async Task<string> RestoreAsync(string facilityId, CancellationToken cancellationToken = default)
        {
            Facility? existingFacility;

            using Activity? activity =
                ServiceActivitySource.Instance.StartActivity("Restore Facility Configuration");
            var currentActivity = Activity.Current;
            currentActivity?.AddTag("facility.id", facilityId);

            // Validate the facility exists
            using (ServiceActivitySource.Instance.StartActivity("Validate the Facility Configuration"))
            {
                existingFacility =
                    await _repository.FirstOrDefaultAsync(f => f.FacilityId == facilityId, cancellationToken);
                if (existingFacility is null)
                {
                    _logger.LogError("Facility with Id: {FacilityId} Not Found",
                        HtmlInputSanitizer.Sanitize(facilityId));
                    throw new ApplicationException($"Facility with Id: {facilityId} Not Found");
                }

                if (!existingFacility.IsDeleted)
                {
                    _logger.LogWarning("Facility with Id: {FacilityId} is not deleted",
                        HtmlInputSanitizer.Sanitize(facilityId));
                    throw new ApplicationException($"Facility with Id: {facilityId} is not deleted");
                }
            }

            try
            {
                using (ServiceActivitySource.Instance.StartActivity("Mark Facility as Restored"))
                {
                    existingFacility.IsDeleted = false;
                    existingFacility.ModifyDate = DateTime.UtcNow;
                    _repository.Update(existingFacility);
                    await _repository.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex, new TagList
                {
                    { "service.name", TenantConstants.ServiceName },
                    { "facility", facilityId },
                    { "action", AuditEventType.Restore },
                    { "resource", existingFacility }
                });

                throw new ApplicationException($"Facility {facilityId} failed to restore. " + ex.Message);
            }

            return facilityId;
        }


        private void ValidateFacility(Facility facility)
        {
            StringBuilder validationErrors = new StringBuilder();

            if (string.IsNullOrWhiteSpace(facility.FacilityId))
            {
                validationErrors.AppendLine("FacilityId must be entered.");
            }
            else
            {
                // FacilityId format validation based on settings
                if (_facilityIdSettings == null)
                {
                    validationErrors.AppendLine("FacilityIdSettings not configured.");
                }
                else if (_facilityIdSettings.NumericOnlyFacilityId)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(facility.FacilityId, @"^\d{1,5}$"))
                        validationErrors.AppendLine("Facility ID must be numeric and up to 5 digits.");
                }
                else
                {
                    // Allow alphanumeric and hyphens only
                    if (!System.Text.RegularExpressions.Regex.IsMatch(facility.FacilityId, @"^[a-zA-Z0-9-]+$"))
                        validationErrors.AppendLine("Facility ID must be alphanumeric (letters, numbers, hyphens).");
                }
            }

            if (string.IsNullOrWhiteSpace(facility.FacilityName))
            {
                validationErrors.AppendLine("FacilityName must be entered.");
            }

            if (facility.NhsnOrgId is not null && !FiveDigitNhsnOrgId().IsMatch(facility.NhsnOrgId))
            {
                validationErrors.AppendLine("NHSN Org ID must be exactly 5 digits.");
            }

            // Checked here rather than left to the lookup below. An absent timezone reaches
            // FindSystemTimeZoneById as "" or null, which answers with "Timezone Not Found: " or an
            // ArgumentNullException the caller sees as a 500 - neither of which names the field.
            if (string.IsNullOrWhiteSpace(facility.TimeZone))
            {
                validationErrors.AppendLine("Timezone is required.");
            }

            if (!string.IsNullOrEmpty(validationErrors.ToString()))
            {
                throw new ApplicationException(validationErrors.ToString());
            }

            // validate timezones
            try
            {
                // Try to find the time zone based on the ID stored in the facility object
                TimeZoneInfo timeZoneInfo = TimeZoneInfo.FindSystemTimeZoneById(facility.TimeZone);

                _logger.LogInformation("Time zone found: {StandardName}", timeZoneInfo.StandardName);

                // verify the id of the time zone is IANA format
                if (!timeZoneInfo.HasIanaId)
                {
                    _logger.LogError(
                        "Incorrect Timezone format: {TimeZone} (Time zones should be in IANA format for example: America/Chicago)",
                        facility.TimeZone.SanitizeForLog());
                    throw new ApplicationException("Incorrect Timezone format: " + facility.TimeZone +
                                                   " (Time zones should be in IANA format for example: America/Chicago)");
                }
            }
            catch (TimeZoneNotFoundException)
            {
                _logger.LogError("The time zone ID '{TimeZone}' was not found on this system.",
                                 facility.TimeZone.SanitizeForLog());
                throw new ApplicationException("Timezone Not Found: " + facility.TimeZone);
            }
            catch (InvalidTimeZoneException)
            {
                _logger.LogError("Invalid Timezone: {TimeZone}", facility.TimeZone.SanitizeForLog());
                throw new ApplicationException("Invalid Timezone: " + facility.TimeZone);
            }
        }

        private async Task ValidateSchedules(Facility facility, CancellationToken cancellationToken)
        {
            List<string> reportTypes = new List<string>();
            reportTypes.AddRange(facility.ScheduledReports.Monthly);
            reportTypes.AddRange(facility.ScheduledReports.Daily);
            reportTypes.AddRange(facility.ScheduledReports.Weekly);

            HashSet<string> duplicates = FindDuplicates(reportTypes);
            if (duplicates.Count > 0)
            {
                _logger.LogError("Duplicate entries found: {Duplicates}", string.Join(", ", duplicates));
                throw new ApplicationException("Duplicate entries found: " + string.Join(", ", duplicates));
            }

            // validate report types exist
            foreach (var reportType in reportTypes)
            {
                if (ExecutionStrategy.Current is null)
                {
                    await MeasureDefinitionExists(reportType, cancellationToken);
                }
                else
                {
                    if (!_measureValidations.TryGetValue(reportType, out var validation))
                    {
                        validation = MeasureDefinitionExists(reportType, cancellationToken);
                        _measureValidations.Add(reportType, validation);
                    }

                    await validation;
                }
            }
        }

        public async Task<string?> FindNhsnOrgIdProblemAsync(Guid? id,
                                                             string? facilityId,
                                                             string? nhsnOrgId,
                                                             CancellationToken cancellationToken = default)
        {
            nhsnOrgId = NormalizeNhsnOrgId(nhsnOrgId);

            if (nhsnOrgId is not null && !FiveDigitNhsnOrgId().IsMatch(nhsnOrgId))
            {
                return "NHSN Org ID must be exactly 5 digits.";
            }

            // What the facility submits under: its org id, or its facility id when it has none. Two
            // facilities resolving to the same value would submit, and enroll in DMRP, as one.
            var submitsAs = nhsnOrgId ?? facilityId;
            if (string.IsNullOrWhiteSpace(submitsAs))
            {
                return null;
            }

            var taken = await _repository.AnyAsync(f => f.Id != id &&
                                                        ((f.NhsnOrgId != null && f.NhsnOrgId == submitsAs) ||
                                                         (f.NhsnOrgId == null && f.FacilityId == submitsAs)),
                                                   cancellationToken);

            return taken
                ? $"Another facility already submits under NHSN Org ID {submitsAs}."
                : null;
        }

        private async Task ThrowOnNhsnOrgIdProblemAsync(Guid? id, Facility facility, CancellationToken cancellationToken)
        {
            var problem = await FindNhsnOrgIdProblemAsync(id, facility.FacilityId, facility.NhsnOrgId, cancellationToken);
            if (problem is not null)
            {
                throw new ApplicationException(problem);
            }
        }

        // [0-9] rather than \d, which also matches non-ASCII digits.
        [System.Text.RegularExpressions.GeneratedRegex("^[0-9]{5}$")]
        private static partial System.Text.RegularExpressions.Regex FiveDigitNhsnOrgId();

        private static string? NormalizeNhsnOrgId(string? nhsnOrgId)
        {
            if (string.IsNullOrWhiteSpace(nhsnOrgId))
            {
                return null;
            }

            return nhsnOrgId.Trim();
        }

        private static HashSet<string> FindDuplicates(List<string> list)
        {
            HashSet<string> uniqueItems = new HashSet<string>();
            HashSet<string> duplicates = new HashSet<string>();

            foreach (string item in list)
            {
                if (!uniqueItems.Add(item))
                {
                    duplicates.Add(item);
                }
            }

            return duplicates;
        }
    }
}
