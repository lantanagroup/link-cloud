using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Normalization.Domain.Entities;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Normalization.Domain
{
    public interface IDatabase
    {
        Task SaveChangesAsync();
        Task SaveChangesAsync(CancellationToken cancellationToken);
        IEntityRepository<Operation> Operations { get; set; }
        IEntityRepository<OperationSequence> OperationSequences { get; set; }
        IEntityRepository<ResourceType> ResourceTypes { get; set; }
        IEntityRepository<OperationResourceType> OperationResourceTypes { get; set; }
        IEntityRepository<VendorVersionOperationPreset> VendorVersionOperationPresets { get; set; }

        bool HasActiveTransaction { get; }
        void Detach(object entity);
        Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);
        Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? verifySucceeded = null);
    }

    public class Database : IDatabase
    {
        private readonly NormalizationDbContext _dbContext;
        public IEntityRepository<Operation> Operations { get; set; }
        public IEntityRepository<OperationSequence> OperationSequences { get; set; }
        public IEntityRepository<ResourceType> ResourceTypes { get; set; }
        public IEntityRepository<OperationResourceType> OperationResourceTypes { get; set; }
        public IEntityRepository<VendorVersionOperationPreset> VendorVersionOperationPresets { get; set; }

        public Database(NormalizationDbContext dbContext,
            IEntityRepository<Operation> operations,
            IEntityRepository<OperationSequence> operationSequences,
            IEntityRepository<ResourceType> resourceTypes,
            IEntityRepository<OperationResourceType> operationResourceTypeMaps,
            IEntityRepository<VendorVersionOperationPreset> vendorOperationPresets)
        {
            _dbContext = dbContext;
            Operations = operations;
            OperationSequences = operationSequences;
            ResourceTypes = resourceTypes;
            OperationResourceTypes = operationResourceTypeMaps;
            VendorVersionOperationPresets = vendorOperationPresets;
        }

        public bool HasActiveTransaction => _dbContext.Database.CurrentTransaction != null;

        public void Detach(object entity)
        {
            var entry = _dbContext.Entry(entity);
            if (entry.State != EntityState.Detached)
            {
                entry.State = EntityState.Detached;
            }
        }

        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
            => _dbContext.ExecuteInTransactionAsync(operation, cancellationToken);

        public Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken, Func<CancellationToken, Task<bool>>? verifySucceeded = null)
            => _dbContext.ExecuteInTransactionAsync(operation, cancellationToken, verifySucceeded);

        public Task SaveChangesAsync()
        {
            return SaveChangesAsync(CancellationToken.None);
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
