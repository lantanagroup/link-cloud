using LantanaGroup.Link.Normalization.Application.Models.Operations.Business;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business.Query;
using LantanaGroup.Link.Normalization.Domain.Entities;
using LantanaGroup.Link.Normalization.Domain.Services;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Requests;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using TenantVendorVersionModel = LantanaGroup.Link.Shared.Application.Models.Tenant.VendorVersionModel;

namespace LantanaGroup.Link.Normalization.Domain.Queries
{
    public interface IHSLOCQueries
    {
        Task<List<HSLOC>> GetAll(bool includeInactive = false, CancellationToken cancellationToken = default);
        Task<IReadOnlyDictionary<string, Guid>> GetActiveLookup(CancellationToken cancellationToken = default);
        Task<PagedConfigModel<HSLOC>> Search(string? search, bool includeInactive, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    }

    public class HSLOCQueries : IHSLOCQueries
    {
        private readonly NormalizationDbContext _dbContext;
        private readonly IHSLOCLookupCache _lookupCache;

        public HSLOCQueries(NormalizationDbContext dbContext, IHSLOCLookupCache lookupCache)
        {
            _dbContext = dbContext;
            _lookupCache = lookupCache;
        }

        public Task<IReadOnlyDictionary<string, Guid>> GetActiveLookup(CancellationToken cancellationToken = default) =>
            _lookupCache.GetActiveLookup(_dbContext, cancellationToken);

        public async Task<List<HSLOC>> GetAll(bool includeInactive = false, CancellationToken cancellationToken = default)
        {
            var query = _dbContext.HSLOCS.AsQueryable();

            if (!includeInactive)
            {
                query = query.Where(h => h.IsActive);
            }

            return await query.ToListAsync(cancellationToken);
        }

        public async Task<PagedConfigModel<HSLOC>> Search(string? search, bool includeInactive, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
        {
            var query = _dbContext.HSLOCS.AsNoTracking();

            if (!includeInactive)
            {
                query = query.Where(h => h.IsActive);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(h =>
                    h.HSLOCCode.Contains(term) ||
                    h.CDCCode.Contains(term) ||
                    h.ShortDescription.Contains(term) ||
                    h.LongDescription.Contains(term));
            }

            pageSize = Math.Clamp(pageSize, 1, PagingRequest.MaximumPageSize);
            pageNumber = Math.Max(pageNumber, 1);

            var count = await query.CountAsync(cancellationToken);
            var records = await query
                .OrderBy(h => h.HSLOCCode)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return new PagedConfigModel<HSLOC>(records, new PaginationMetadata(pageSize, pageNumber, count));
        }
    }
}
