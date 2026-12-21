using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using FacilityCounts = LantanaGroup.Link.Shared.Application.Models.Tenant.FacilityCounts;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Tenant.Business.Models;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Repository.Context;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using System.Reflection;

namespace LantanaGroup.Link.Tenant.Business.Queries
{
    public interface IFacilityQueries
    {
        Task<FacilityModel?> GetAsync(Guid id, CancellationToken cancellationToken = default);

        Task<FacilityModel?> GetAsync(string facilityId, string? facilityName = null,
            CancellationToken cancellationToken = default, bool includeDeleted = false);

        Task<List<FacilityModel>> SearchAsync(FacilitySearchModel model, CancellationToken cancellationToken = default,
            bool includeDeleted = false);

        Task<PagedConfigModel<FacilityModel>> PagedSearchAsync(FacilitySearchModel model,
            string sortBy = "FacilityId", SortOrder sortOrder = SortOrder.Descending, int pageSize = 10,
            int pageNumber = 1, bool includeDeleted = false, CancellationToken cancellationToken = default);

        Task<FacilityCounts> CountAsync(IReadOnlyCollection<string>? facilityIds, CancellationToken cancellationToken = default);

        Task<List<FacilitySummary>> SummariesAsync(string? search, bool includeDeleted, CancellationToken cancellationToken = default);

        Task<List<FacilityFlag>> FlagsAsync(IReadOnlyCollection<string> facilityIds, CancellationToken cancellationToken = default);
    }

    public class FacilityQueries : IFacilityQueries
    {
        private readonly TenantDbContext _context;
        private readonly IEntityRepository<Facility> _entityRepository;

        public FacilityQueries(TenantDbContext context, IEntityRepository<Facility> repository)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _entityRepository = repository;
        }

        public async Task<FacilityModel?> GetAsync(Guid id, CancellationToken cancellationToken = default)
        {
            return (await SearchAsync(new FacilitySearchModel { Id = id }, cancellationToken)).SingleOrDefault();
        }

        public async Task<FacilityModel?> GetAsync(string facilityId, string? facilityName = null,
            CancellationToken cancellationToken = default, bool includeDeleted = false)
        {
            return (await SearchAsync(new FacilitySearchModel { FacilityId = facilityId, FacilityName = facilityName },
                cancellationToken, includeDeleted)).SingleOrDefault();
        }

        public async Task<List<FacilityModel>> SearchAsync(FacilitySearchModel model,
            CancellationToken cancellationToken = default, bool includeDeleted = false)
        {
            var result = await PagedSearchAsync(model, pageSize: int.MaxValue, includeDeleted: includeDeleted, cancellationToken: cancellationToken);
            return result.Records;
        }

        public async Task<PagedConfigModel<FacilityModel>> PagedSearchAsync(
            FacilitySearchModel model,
            string sortBy = "FacilityId",
            SortOrder sortOrder = SortOrder.Descending,
            int pageSize = 10,
            int pageNumber = 1,
            bool includeDeleted = false,
            CancellationToken cancellationToken = default)
        {
            var query = _context.Facilities.AsNoTracking().AsQueryable();

            query = query.Where(f => includeDeleted || !f.IsDeleted);

            if (!string.IsNullOrEmpty(model.FacilityId))
            {
                query = query.Where(f => f.FacilityId == model.FacilityId);
            }

            if (!string.IsNullOrEmpty(model.FacilityName))
            {
                if (model.PartialMatch == true)
                {
                    // A free-text term matches any identifying field, so a partial name, id or
                    // NHSN org id all find the facility. Null-guarded because the columns are
                    // nullable in the database.
                    var term = model.FacilityName;
                    query = query.Where(f =>
                        (f.FacilityName != null && f.FacilityName.Contains(term)) ||
                        (f.FacilityId != null && f.FacilityId.Contains(term)) ||
                        (f.NhsnOrgId != null && f.NhsnOrgId.Contains(term)));
                }
                else
                    query = query.Where(f => f.FacilityName == model.FacilityName);
            }

            if (!string.IsNullOrEmpty(model.TimeZone))
            {
                query = query.Where(f => f.TimeZone == model.TimeZone);
            }

            if (model.Vendor != null)
            {
                if(model.Vendor.Id != null)
                    query = query.Where(f => f.VendorVersion!.Vendor!.Id == model.Vendor.Id);
                else if(!string.IsNullOrEmpty(model.Vendor.Name))
                    query = query.Where(f => f.VendorVersion!.Vendor!.Name == model.Vendor.Name);
            }

            if (model.Id != null)
            {
                query = query.Where(f => f.Id == model.Id);
            }

            if (model.IsTest is bool isTest)
            {
                query = query.Where(f => f.IsTest == isTest);
            }

            var total = await query.CountAsync(cancellationToken);

            // Id is the tie-breaker in both directions. Many facilities share a null NHSN org id
            // or the same name, and a sort with no second key does not keep a stable page.
            query = sortOrder switch
            {
                SortOrder.Ascending => query.OrderBy(SetSortBy<Facility>(sortBy)).ThenBy(f => f.Id),
                SortOrder.Descending => query.OrderByDescending(SetSortBy<Facility>(sortBy)).ThenBy(f => f.Id),
                _ => query
            };

            var facilities = await query
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(f => new FacilityModel
                {
                    Id = f.Id,
                    FacilityId = f.FacilityId,
                    FacilityName = f.FacilityName,
                    NhsnOrgId = f.NhsnOrgId,
                    TimeZone = f.TimeZone,
                    IsDeleted = f.IsDeleted,
                    IsTest = f.IsTest,
                    VendorVersionId = f.VendorVersion!.Id,
                    Vendor = new VendorModel()
                    {
                        Id = f.VendorVersion.Vendor!.Id,
                        Name = f.VendorVersion.Vendor.Name,
                        Authentication = f.VendorVersion.Vendor.Authentication
                    },
                    ScheduledReports = new TenantScheduledReportConfig
                    {
                        Daily = f.ScheduledReports.Daily,
                        Weekly = f.ScheduledReports.Weekly,
                        Monthly = f.ScheduledReports.Monthly
                    },
                }).ToListAsync(cancellationToken);

            return new PagedConfigModel<FacilityModel>
            {
                Metadata = new PaginationMetadata
                {
                    PageNumber = pageNumber,
                    PageSize = pageSize,
                    TotalCount = total,
                    TotalPages = (long)Math.Ceiling((double)total / pageSize),
                },
                Records = facilities
            };
        }

        public Task<FacilityCounts> CountAsync(
            IReadOnlyCollection<string>? facilityIds,
            CancellationToken cancellationToken = default) =>
            FacilityCountQuery.ExecuteAsync(_context.Facilities.AsNoTracking(), facilityIds, cancellationToken);

        public async Task<List<FacilitySummary>> SummariesAsync(
            string? search,
            bool includeDeleted,
            CancellationToken cancellationToken = default)
        {
            var query = _context.Facilities.AsNoTracking().Where(facility => includeDeleted || !facility.IsDeleted);
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(facility => facility.FacilityName != null && facility.FacilityName.Contains(search));
            }

            return await query
                .Select(facility => new FacilitySummary
                {
                    FacilityId = facility.FacilityId,
                    FacilityName = facility.FacilityName,
                    IsTest = facility.IsTest,
                    IsDeleted = facility.IsDeleted
                })
                .ToListAsync(cancellationToken);
        }

        public async Task<List<FacilityFlag>> FlagsAsync(
            IReadOnlyCollection<string> facilityIds,
            CancellationToken cancellationToken = default)
        {
            if (facilityIds.Count == 0)
                return [];

            return await _context.Facilities.AsNoTracking()
                .Where(facility => facilityIds.Contains(facility.FacilityId))
                .Select(facility => new FacilityFlag
                {
                    FacilityId = facility.FacilityId,
                    IsTest = facility.IsTest,
                    IsDeleted = facility.IsDeleted,
                    NhsnOrgId = facility.NhsnOrgId,
                    FacilityName = facility.FacilityName
                })
                .ToListAsync(cancellationToken);
        }

        private Expression<Func<T, object>> SetSortBy<T>(string? sortBy)
        {
            var type = typeof(T);
            var inputSortBy = sortBy?.Trim();
            string sortKey = "Id"; // default

            if (!string.IsNullOrEmpty(inputSortBy))
            {
                var prop = type.GetProperty(inputSortBy,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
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
    }
}