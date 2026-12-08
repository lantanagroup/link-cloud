using LantanaGroup.Link.Normalization.Application.Models.Operations.Business;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business.Manager;
using LantanaGroup.Link.Normalization.Application.Operations;
using LantanaGroup.Link.Normalization.Domain.Entities;
using LantanaGroup.Link.Normalization.Domain.Queries;
using LantanaGroup.Link.Normalization.Domain.Services;

namespace LantanaGroup.Link.Normalization.Domain.Managers;

public interface IVendorVersionOperationPresetManager
{
    Task<VendorVersionOperationPresetModel> Create(CreateVendorVersionOperationPresetModel model, CancellationToken cancellationToken = default);
    Task Delete(Guid vendorVersionId, Guid presetId, CancellationToken cancellationToken = default);
}

public class VendorVersionOperationPresetManager : IVendorVersionOperationPresetManager
{
    private readonly IDatabase _database;
    private readonly IOperationManager _operationManager;
    private readonly IVendorVersionOperationPresetQueries _presetQueries;
    private readonly IVendorVersionResolver _vendorVersionResolver;
    private readonly IOperationSequenceQueries _operationSequenceQueries;

    public VendorVersionOperationPresetManager(
        IDatabase database,
        IOperationManager operationManager,
        IVendorVersionOperationPresetQueries presetQueries,
        IVendorVersionResolver vendorVersionResolver,
        IOperationSequenceQueries operationSequenceQueries)
    {
        _database = database;
        _operationManager = operationManager;
        _presetQueries = presetQueries;
        _vendorVersionResolver = vendorVersionResolver;
        _operationSequenceQueries = operationSequenceQueries;
    }

    public async Task<VendorVersionOperationPresetModel> Create(CreateVendorVersionOperationPresetModel model, CancellationToken cancellationToken = default)
    {
        var operationResourceType = await _database.OperationResourceTypes.GetAsync(model.OperationResourceTypeId, cancellationToken);
        if (operationResourceType == null)
        {
            throw new InvalidOperationException("The operation resource type no longer exists.");
        }

        var operation = await _database.Operations.GetAsync(operationResourceType.OperationId, cancellationToken);
        if (operation == null)
        {
            throw new InvalidOperationException("The operation no longer exists.");
        }

        if (operation.OperationType == OperationType.HSLOCMap.ToString())
        {
            throw new InvalidOperationException("HSLOC Map operations cannot be assigned to vendors.");
        }

        await _vendorVersionResolver.ResolveAsync([model.VendorVersionId], cancellationToken);

        var presetId = Guid.NewGuid();
        await _database.ExecuteInTransactionAsync(async token =>
        {
            await _operationSequenceQueries.LockOperationAsync(operation.Id, token);
            var mappingStillExists = await _database.OperationResourceTypes.AnyAsync(
                map => map.Id == model.OperationResourceTypeId,
                token);
            if (!mappingStillExists)
            {
                throw new InvalidOperationException("The operation resource type no longer exists.");
            }

            await _database.VendorVersionOperationPresets.AddAsync(new VendorVersionOperationPreset
            {
                Id = presetId,
                VendorVersionId = model.VendorVersionId,
                OperationResourceTypeId = model.OperationResourceTypeId,
                CreateDate = DateTime.UtcNow
            }, token);
            await _database.SaveChangesAsync(token);
            await _operationSequenceQueries.InvalidateFacilitiesAsync(
                await _operationSequenceQueries.FacilitiesReferencingOperationAsync(operation.Id, token),
                token);
            return presetId;
        }, cancellationToken, verifySucceeded: token => _database.VendorVersionOperationPresets.AnyAsync(
            candidate => candidate.Id == presetId, token));

        return (await _presetQueries.Get(presetId, cancellationToken))!;
    }

    public async Task Delete(Guid vendorVersionId, Guid presetId, CancellationToken cancellationToken = default)
    {
        await _database.ExecuteInTransactionAsync(async token =>
        {
            var preset = await _database.VendorVersionOperationPresets.SingleOrDefaultAsync(candidate =>
                candidate.Id == presetId && candidate.VendorVersionId == vendorVersionId, token);

            if (preset == null)
            {
                return;
            }

            var operationResourceType = await _database.OperationResourceTypes.GetAsync(preset.OperationResourceTypeId, token);
            if (operationResourceType == null)
            {
                return;
            }

            await _operationSequenceQueries.LockOperationAsync(operationResourceType.OperationId, token);
            var operationPresets = await _database.VendorVersionOperationPresets.FindAsync(candidate =>
                candidate.OperationResourceTypeId == preset.OperationResourceTypeId, token);
            if (operationPresets.All(candidate => candidate.Id != preset.Id))
            {
                return;
            }

            if (operationPresets.Count == 1)
            {
                await _operationManager.DeleteOperation(new DeleteOperationModel
                {
                    OperationId = operationResourceType.OperationId,
                    VendorVersionId = vendorVersionId
                }, token);
                return;
            }

            _database.VendorVersionOperationPresets.Remove(preset);
            await _database.SaveChangesAsync(token);
            await _operationSequenceQueries.InvalidateFacilitiesAsync(
                await _operationSequenceQueries.FacilitiesReferencingOperationAsync(operationResourceType.OperationId, token),
                token);
        }, cancellationToken);
    }
}