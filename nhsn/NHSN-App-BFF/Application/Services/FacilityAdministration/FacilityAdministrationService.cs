using System.Linq;
using System.Xml;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.FacilityAdministration;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Persistence;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.FacilityAdministration;

public class FacilityAdministrationService : IFacilityAdministrationService
{
    private readonly NhsnAppDbContext _dbContext;
    private readonly INhsnUserContext _userContext;
    private readonly IFacilityWriteLock _writeLock;
    private readonly IFacilityGateway _facilityGateway;
    private readonly IFhirConfigurationGateway _fhirConfigurationGateway;
    private readonly IQueryDispatchGateway _queryDispatchGateway;
    private readonly IFacilityHostGuard _facilityHostGuard;

    public FacilityAdministrationService(
        NhsnAppDbContext dbContext,
        INhsnUserContext userContext,
        IFacilityWriteLock writeLock,
        IFacilityGateway facilityGateway,
        IFhirConfigurationGateway fhirConfigurationGateway,
        IQueryDispatchGateway queryDispatchGateway,
        IFacilityHostGuard facilityHostGuard)
    {
        _dbContext = dbContext;
        _userContext = userContext;
        _writeLock = writeLock;
        _facilityGateway = facilityGateway;
        _fhirConfigurationGateway = fhirConfigurationGateway;
        _queryDispatchGateway = queryDispatchGateway;
        _facilityHostGuard = facilityHostGuard;
    }

    public async Task<FacilitySummaryResponse?> UpdateFacilityOnboardingAsync(string facilityId, UpdateFacilityOnboardingRequest request, CancellationToken cancellationToken = default)
    {
        if (!_userContext.IsFacilityAdmin)
        {
            throw new InvalidOperationException("FACADMIN is required to update facility onboarding.");
        }

        if (!string.Equals(facilityId, _userContext.RequireFacilityId(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Facility onboarding may only be updated for the authenticated facility context.");
        }

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var facility = await _dbContext.Facilities.SingleOrDefaultAsync(x => x.FacilityId == facilityId, cancellationToken);
        if (facility is null)
        {
            return null;
        }

        ApplyOnboardingFlag(facility, request.IsOnboarded);
        facility.LastModifiedOn = DateTime.UtcNow;
        facility.LastModifiedBy = _userContext.ExternalUserId;
        await _dbContext.SaveChangesAsync(cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        return new FacilitySummaryResponse
        {
            Id = facility.Id,
            FacilityId = facility.FacilityId,
            IsOnboarded = facility.IsOnboarded
        };
    }

    // A facility that was never complete is left alone entirely.
    private static void ApplyOnboardingFlag(NhsnFacility facility, bool isOnboarded)
    {
        if (isOnboarded)
        {
            facility.OnboardingStatus = OnboardingStatus.Complete;
            facility.CompletedOn ??= DateTime.UtcNow;
            return;
        }

        if (facility.OnboardingStatus == OnboardingStatus.Complete)
        {
            facility.OnboardingStatus = OnboardingStatus.InProgress;
            facility.CompletedOn = null;
        }
    }

    private static bool HasRealDomain(string host)
    {
        var normalized = host.EndsWith('.') ? host[..^1] : host;
        var labels = normalized.Split('.');
        return labels.Length >= 2 && labels.All(label => label.Length > 0);
    }

    private static bool IsValidFhirServerUrl(string? value)
    {
        // IsWellFormedUriString rejects what TryCreate alone doesn't: unescaped characters like '<'
        // or '[' that TryCreate silently re-encodes instead of refusing. Data Acquisition's own FHIR
        // List validation enforces the same rule - matching it here means a bad URL is caught at
        // this step's save instead of surfacing later, when Census carries it forward.
        if (!Uri.IsWellFormedUriString(value, UriKind.Absolute) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var parsedBaseUrl) ||
            (parsedBaseUrl.Scheme != Uri.UriSchemeHttp && parsedBaseUrl.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var host = parsedBaseUrl.Host;
        return host == "localhost" || Uri.CheckHostName(host) switch
        {
            UriHostNameType.IPv4 or UriHostNameType.IPv6 => true,
            UriHostNameType.Dns => HasRealDomain(host),
            _ => false
        };
    }

    public async Task<FhirServerInfoResponse?> UpdateFhirServerInfoAsync(string facilityId, UpdateFhirServerInfoRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsValidFhirServerUrl(request.FhirServerBaseUrl))
        {
            // InvalidFhirConfigurationException, not InvalidOperationException: this one needs a
            // translated message on the frontend (see OnboardingProvider's SAVE_ERROR_CODE_KEYS),
            // which requires a status/errorCode a registered exception handler actually produces.
            throw new InvalidFhirConfigurationException(
                facilityId,
                "invalidFhirServerBaseUrl",
                "FhirServerBaseUrl must be a valid absolute URL using http or https with a real host.");
        }

        // The connection test refuses these too, but nothing makes a caller run it before saving.
        if (await _facilityHostGuard.IsBlockedAsync(new Uri(request.FhirServerBaseUrl).IdnHost, cancellationToken))
        {
            throw new InvalidFhirConfigurationException(
                facilityId,
                "invalidFhirServerBaseUrl",
                "FhirServerBaseUrl must not point to an internal address.");
        }

        if (request.MaxConcurrentRequests < 1)
        {
            throw new InvalidOperationException("MaxConcurrentRequests must be 1 or greater.");
        }

        if (request.MaxRetries is < 0 or > 10)
        {
            throw new InvalidOperationException("MaxRetries must be between 0 and 10.");
        }

        if (request.LagHours is < 0 or > 23)
        {
            throw new InvalidOperationException("Lag hours must be between 0 and 23.");
        }

        if (request.LagMinutes is < 0 or > 59)
        {
            throw new InvalidOperationException("Lag minutes must be between 0 and 59.");
        }

        if (request.LagDays < 0)
        {
            throw new InvalidOperationException("Lag days must be 0 or greater.");
        }

        var minPullTime = ParsePullTime(request.MinAcquisitionPullTime, "MinAcquisitionPullTime");
        var maxPullTime = ParsePullTime(request.MaxAcquisitionPullTime, "MaxAcquisitionPullTime");

        // Both blank means no pull-time window. Only one set isn't a window at all - Data
        // Acquisition's IsWithinAcquisitionWindow compares against the missing side, which never
        // matches - so it's rejected rather than saved as a configuration that silently never pulls.
        if (minPullTime.HasValue != maxPullTime.HasValue)
        {
            throw new InvalidOperationException("MinAcquisitionPullTime and MaxAcquisitionPullTime must both be set or both be left blank.");
        }

        var facility = await _facilityGateway.GetAsync(facilityId, cancellationToken);
        if (facility is null)
        {
            return null;
        }

        await _fhirConfigurationGateway.SaveAsync(new FhirConfigurationSave
        {
            FacilityId = facilityId,
            FhirServerBaseUrl = request.FhirServerBaseUrl,
            MaxConcurrentRequests = request.MaxConcurrentRequests,
            MaxRetries = request.MaxRetries,
            MinAcquisitionPullTime = minPullTime,
            MaxAcquisitionPullTime = maxPullTime,
            TimeZone = facility.TimeZone
        }, cancellationToken);

        var lagDuration = BuildLagDuration(request.LagDays, request.LagHours, request.LagMinutes);
        await _queryDispatchGateway.SetLagDurationAsync(facilityId, lagDuration, cancellationToken);

        return new FhirServerInfoResponse
        {
            FhirServerBaseUrl = request.FhirServerBaseUrl,
            MaxConcurrentRequests = request.MaxConcurrentRequests,
            MaxRetries = request.MaxRetries,
            MinAcquisitionPullTime = request.MinAcquisitionPullTime,
            MaxAcquisitionPullTime = request.MaxAcquisitionPullTime,
            LagDays = request.LagDays,
            LagHours = request.LagHours,
            LagMinutes = request.LagMinutes
        };
    }

    public async Task<ConnectionResult> TestFhirConnectionAsync(string fhirServerBaseUrl, CancellationToken cancellationToken = default)
    {
        if (!IsValidFhirServerUrl(fhirServerBaseUrl))
        {
            return new ConnectionResult { Success = false, MessageKey = "fhirServerInfo.messages.invalidBaseUrl" };
        }

        var probe = await _fhirConfigurationGateway.TestConnectionAsync(fhirServerBaseUrl, cancellationToken);

        return new ConnectionResult
        {
            Success = probe.IsConnected,
            MessageKey = probe.IsConnected ? "fhirServerInfo.messages.testSuccess" : "fhirServerInfo.messages.testFailure"
        };
    }

    internal static (int Days, int Hours, int Minutes) ParseLagDuration(string? duration)
    {
        if (string.IsNullOrWhiteSpace(duration))
        {
            return (0, 0, 0);
        }

        try
        {
            var timeSpan = XmlConvert.ToTimeSpan(duration);
            return (timeSpan.Days, timeSpan.Hours, timeSpan.Minutes);
        }
        catch (FormatException)
        {
            return (0, 0, 0);
        }
    }

    private static string BuildLagDuration(int days, int hours, int minutes) =>
        XmlConvert.ToString(new TimeSpan(days, hours, minutes, 0));

    private static TimeSpan? ParsePullTime(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!TimeSpan.TryParseExact(value, @"hh\:mm", System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed < TimeSpan.Zero || parsed >= TimeSpan.FromDays(1))
        {
            throw new InvalidOperationException($"{fieldName} must be a valid 24-hour time in HH:MM format.");
        }

        return parsed;
    }
}
