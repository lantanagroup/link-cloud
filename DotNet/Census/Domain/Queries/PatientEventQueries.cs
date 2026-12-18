using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Enums;
using LantanaGroup.Link.Census.Domain.Context;
using LantanaGroup.Link.Shared.Application.Enums; // Important for SQL functions
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.EntityFrameworkCore;
using LantanaGroup.Link.Shared.Application.Extensions;
using System.Linq.Expressions;
using System.Reflection;
using Expression = System.Linq.Expressions.Expression;
using PatientEvent = LantanaGroup.Link.Census.Domain.Entities.POI.PatientEvent;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Census.Domain.Queries;

public interface IPatientEventQueries
{
    Task<PatientEvent> GetLatestEventByFacilityAndPatientId(
        string facilityId,
        string patientId,
        CancellationToken cancellationToken);

    Task<IEnumerable<PatientEvent>> GetPatientEvents(
        string facilityId,
        string? correlationId = default,
        DateTime? startDate = default,
        DateTime? endDate = default,
        CancellationToken cancellationToken = default);

    Task<PagedConfigModel<PatientEventModel>> GetPagedPatientEvents(
        string facilityId,
        string? correlationId = default,
        DateTime? startDate = default,
        DateTime? endDate = default,
        string? sortBy = default,
        SortOrder? sortOrder = default,
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default);

    Task<PatientEventModel> GetPatientEventById(
        string id,
        CancellationToken cancellationToken);

    /// <returns>The events that were deleted, so a caller can say whose visit it was. Empty when the visit had none.</returns>
    Task<IReadOnlyList<PatientEvent>> DeletePatientEventByCorrelationId(
        string correlationId,
        CancellationToken cancellationToken);

    Task<bool> AdtEventExists(
        string facilityId,
        string patientId,
        EventType eventType,
        DateTime eventDate,
        string? visitId,
        CancellationToken cancellationToken);

    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);
    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken);
    Task<TResult> ExecuteSerializableAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken);
}

public class PatientEventQueries : IPatientEventQueries
{
    private readonly CensusContext _context;

    public PatientEventQueries(CensusContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }



    public async Task<IReadOnlyList<PatientEvent>> DeletePatientEventByCorrelationId(string correlationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            throw new ArgumentException("Correlation ID cannot be null or empty.", nameof(correlationId));
        }

        bool isInMemory = _context.Database.ProviderName?.Contains("InMemory", StringComparison.OrdinalIgnoreCase) == true;
        if (isInMemory)
        {
            return await DeletePatientEventByCorrelationIdInMemory(correlationId, cancellationToken);
        }
        else
        {
            return await DeletePatientEventByCorrelationIdBatch(correlationId, cancellationToken);
        }
    }

    private async Task<IReadOnlyList<PatientEvent>> DeletePatientEventByCorrelationIdInMemory(string correlationId, CancellationToken cancellationToken)
    {
        var entities = await _context.PatientEvents
            .Where(x => x.CorrelationId == correlationId)
            .ToListAsync(cancellationToken);
        _context.PatientEvents.RemoveRange(entities);
        await _context.SaveChangesAsync(cancellationToken);
        return entities;
    }

    private async Task<IReadOnlyList<PatientEvent>> DeletePatientEventByCorrelationIdBatch(string correlationId, CancellationToken cancellationToken)
    {
        //loaded once here rather than enumerated by RemoveRange, so the same rows can be handed back.
        var entities = await _context.PatientEvents
            .Where(x => x.CorrelationId == correlationId)
            .ToListAsync(cancellationToken);
        _context.PatientEvents.RemoveRange(entities);
        await _context.SaveChangesAsync(cancellationToken);
        return entities;
    }

    public async Task<PatientEvent> GetLatestEventByFacilityAndPatientId(string facilityId, string patientId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
        {
            throw new ArgumentException("Facility ID cannot be null or empty.", nameof(facilityId));
        }

        if (string.IsNullOrWhiteSpace(patientId))
        {
            throw new ArgumentException("Patient ID cannot be null or empty.", nameof(patientId));
        }

        return await _context.PatientEvents
            .Where(x => x.FacilityId == facilityId && x.SourcePatientId == patientId)
            .OrderByDescending(x => x.EventDate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedConfigModel<PatientEventModel>> GetPagedPatientEvents(
        string facilityId,
        string? correlationId = default,
        DateTime? startDate = default,
        DateTime? endDate = default,
        string? sortBy = default,
        SortOrder? sortOrder = default,
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default)
    {
        var query = GetPatientQuery(facilityId, correlationId, startDate, endDate);

        query = sortOrder switch
        {
            SortOrder.Ascending => query.OrderBy(SetSortBy<PatientEvent>(sortBy)),
            SortOrder.Descending => query.OrderByDescending(SetSortBy<PatientEvent>(sortBy)),
            _ => query
        };

        // Apply pagination
        var total = await query.CountAsync();
        var pagedRecords = query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(PatientEventModel.FromDomain)
            .ToList();

        return new PagedConfigModel<PatientEventModel>
        {
            Metadata = new PaginationMetadata
            {
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = total,
                TotalPages = countPages(total, pageSize),
            },
            Records = pagedRecords
        };
    }

    public async Task<IEnumerable<PatientEvent>> GetPatientEvents(
        string facilityId,
        string? correlationId = default,
        DateTime? startDate = default,
        DateTime? endDate = default,
        CancellationToken cancellationToken = default)
    {
        var combinedQuery = GetPatientQuery(facilityId, correlationId, startDate, endDate);

        return await combinedQuery.ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Whether this ADT message was already recorded, identified by its patient, type, message date/time (MSH-7) and visit.
    /// </summary>
    public async Task<bool> AdtEventExists(string facilityId, string patientId, EventType eventType, DateTime eventDate, string? visitId, CancellationToken cancellationToken)
    {
        return await _context.PatientEvents.AnyAsync(x =>
            x.FacilityId == facilityId
            && x.SourcePatientId == patientId
            && x.SourceType == SourceType.ADT
            && x.EventType == eventType
            && x.EventDate == eventDate
            && x.SourceVisitId == visitId,
            cancellationToken);
    }

    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
        => _context.ExecuteInTransactionAsync(operation, cancellationToken);

    public Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
        => _context.ExecuteInTransactionAsync(operation, cancellationToken);

    public Task<TResult> ExecuteSerializableAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
        => _context.ExecuteInTransactionAsync(operation, cancellationToken,
            isolationLevel: _context.Database.IsSqlServer() ? System.Data.IsolationLevel.Serializable : null);

    public async Task<PatientEventModel> GetPatientEventById(string id, CancellationToken cancellationToken)
    {
        var patientEvent = await _context.PatientEvents.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return patientEvent is null ? null : PatientEventModel.FromDomain(patientEvent);
    }

    #region Private Methods
    private Expression<Func<T, object>> SetSortBy<T>(string? sortBy)
    {
        var type = typeof(T);
        var inputSortBy = sortBy?.Trim();
        string sortKey = "Id"; // default

        if (!string.IsNullOrEmpty(inputSortBy))
        {
            var prop = type.GetProperty(inputSortBy, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop != null)
            {
                sortKey = prop.Name;
            }
        }

        var parameter = Expression.Parameter(type, "p");
        var property = Expression.Property(parameter, sortKey);
        var converted = Expression.Convert(property, typeof(object));
        return Expression.Lambda<Func<T, object>>(converted, parameter);
    }

    private IQueryable<PatientEvent> GetPatientQuery(string facilityId, string? correlationId, DateTime? startDate, DateTime? endDate)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
        {
            throw new ArgumentException("Facility ID cannot be null or empty.", nameof(facilityId));
        }

        var query = _context.PatientEvents.AsQueryable();
        query = query.Where(x => x.FacilityId == facilityId);

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            query = query.Where(x => x.CorrelationId == correlationId);
        }

        // For regular events or as a fallback, filter by CreateDate
        var baseQuery = query;

        if (startDate.HasValue && startDate != default)
        {
            baseQuery = baseQuery.Where(x => x.EventDate >= startDate.Value);
        }

        if (endDate.HasValue && endDate != default)
        {
            baseQuery = baseQuery.Where(x => x.EventDate <= endDate.Value);
        }

        // Create specific queries for FHIR events with date filtering
        var queries = new List<IQueryable<PatientEvent>>();

        // Add the base query for non-FHIR events
        queries.Add(baseQuery.Where(x =>
            x.EventType != EventType.FHIRListAdmit &&
            x.EventType != EventType.FHIRListDischarge));

        // Add query for FHIRListAdmit events
        var admitQuery = query.Where(x => x.EventType == EventType.FHIRListAdmit);

        if (startDate.HasValue && startDate != default)
        {
            admitQuery = admitQuery.Where(x => x.EventDate >= startDate.Value);
        }

        if (endDate.HasValue && endDate != default)
        {
            admitQuery = admitQuery.Where(x => x.EventDate <= endDate.Value);
        }

        queries.Add(admitQuery);

        // Add query for FHIRListDischarge events
        var dischargeQuery = query.Where(x => x.EventType == EventType.FHIRListDischarge);

        if (startDate.HasValue && startDate != default)
        {
            dischargeQuery = dischargeQuery.Where(x => x.EventDate >= startDate.Value);
        }

        if (endDate.HasValue && endDate != default)
        {
            dischargeQuery = dischargeQuery.Where(x => x.EventDate <= endDate.Value);
        }

        queries.Add(dischargeQuery);

        // Combine all the queries using Union
        var combinedQuery = queries[0];
        for (int i = 1; i < queries.Count; i++)
        {
            combinedQuery = combinedQuery.Union(queries[i]);
        }

        return combinedQuery;
    }

    private int countPages(int totalRecords, int recordsPerPage)
    {
        return (totalRecords / recordsPerPage) + (totalRecords % recordsPerPage > 0 ? 1 : 0);
    }
    #endregion
}
