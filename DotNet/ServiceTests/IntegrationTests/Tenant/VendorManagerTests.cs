using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Repository.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Tenant;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class VendorManagerTests : IDisposable
{
    private readonly IServiceScope _scope;
    private readonly IVendorManager _vendorManager;
    private readonly TenantDbContext _dbContext;
    private readonly Mock<INormalizationServiceClient> _normalizationServiceClient;

    public VendorManagerTests(TenantIntegrationTestFixture fixture)
    {
        _scope = fixture.ServiceProvider.CreateScope();
        var serviceProvider = _scope.ServiceProvider;

        _vendorManager = serviceProvider.GetRequiredService<IVendorManager>();
        _dbContext = serviceProvider.GetRequiredService<TenantDbContext>();
        _normalizationServiceClient = serviceProvider.GetRequiredService<Mock<INormalizationServiceClient>>();
        _normalizationServiceClient.Reset();
    }

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task DeleteVendorVersion_WhenReferencedByNormalization_ThrowsAndRetainsVersion()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        ConfigureNormalizationReferences(vendorVersion.Id);

        await Assert.ThrowsAsync<VendorVersionInUseException>(() => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.NotNull(await RetainedVersionAsync(vendorVersion.Id));
    }

    [Fact]
    public async Task DeleteVendor_WhenVersionIsReferencedByNormalization_ThrowsAndRetainsVendor()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        ConfigureNormalizationReferences(vendorVersion.Id);

        await Assert.ThrowsAsync<VendorVersionInUseException>(() => _vendorManager.DeleteVendorAsync(vendorVersion.VendorId));

        Assert.NotNull(await RetainedVendorAsync(vendorVersion.VendorId));
    }

    [Fact]
    public async Task DeleteVendorVersion_WhenNormalizationHasNoReferences_DeletesVersion()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        _normalizationServiceClient
            .Setup(client => client.GetVendorVersionOperationPresetsAsync(vendorVersion.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<List<NormalizationVendorVersionOperationPresetApiModel>>
            {
                StatusCode = StatusCodes.Status200OK,
                Body = []
            });

        await _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id);

        Assert.Null(await _dbContext.VendorVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(version => version.Id == vendorVersion.Id));
    }

    [Fact]
    public async Task DeleteVendorVersion_WhenAFacilityUsesIt_ThrowsAndRetainsVersion()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        await CreateFacilityAsync(vendorVersion.Id);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        await Assert.ThrowsAsync<VendorVersionInUseException>(() => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.NotNull(await RetainedVersionAsync(vendorVersion.Id));
    }

    /// <summary>
    /// A soft-deleted facility keeps its VendorVersionId, so the row still holds the foreign key and
    /// the delete would still be refused by the database.
    /// </summary>
    [Fact]
    public async Task DeleteVendorVersion_WhenOnlyASoftDeletedFacilityUsesIt_ThrowsAndRetainsVersion()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        await CreateFacilityAsync(vendorVersion.Id, isDeleted: true);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        await Assert.ThrowsAsync<VendorVersionInUseException>(() => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.NotNull(await RetainedVersionAsync(vendorVersion.Id));
    }

    [Fact]
    public async Task DeleteVendorVersion_WhenAFacilityUsesIt_SkipsTheNormalizationCall()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        await CreateFacilityAsync(vendorVersion.Id);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        await Assert.ThrowsAsync<VendorVersionInUseException>(() => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        _normalizationServiceClient.Verify(
            client => client.GetVendorVersionOperationPresetsAsync(It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// A count alone leaves an administrator hunting, and a soft-deleted facility cannot be found in
    /// the UI at all - so the refusal names each facility and says which of them is deleted.
    /// </summary>
    [Fact]
    public async Task DeleteVendorVersion_WhenFacilitiesUseIt_NamesThemInTheRefusal()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        var live = await CreateFacilityAsync(vendorVersion.Id);
        var softDeleted = await CreateFacilityAsync(vendorVersion.Id, isDeleted: true);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        var exception = await Assert.ThrowsAsync<VendorVersionInUseException>(
            () => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.Contains("is in use by 2 facility configurations", exception.Message);
        Assert.Contains(live.FacilityId, exception.Message);
        Assert.Contains(softDeleted.FacilityId, exception.Message);
        Assert.Contains($"{softDeleted.FacilityId} ({softDeleted.FacilityName}, deleted)", exception.Message);
    }

    /// <summary>
    /// Five is the boundary the cap is set at: at five every facility is named and nothing is
    /// summarised, so the administrator has the whole list to work from.
    /// </summary>
    [Fact]
    public async Task DeleteVendorVersion_WhenFiveFacilitiesUseIt_NamesEveryOneOfThem()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        var facilities = await CreateFacilitiesAsync(vendorVersion.Id, 5);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        var exception = await Assert.ThrowsAsync<VendorVersionInUseException>(
            () => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.Contains("is in use by 5 facility configurations", exception.Message);
        Assert.All(facilities, facility => Assert.Contains(facility.FacilityId, exception.Message));
        Assert.DoesNotContain("more", exception.Message);
    }

    /// <summary>
    /// The sixth facility is what starts the overflow: this message reaches the client on Problem
    /// Details `detail`, so the names are capped at five and the rest are summarised - while the
    /// count stays exact, because it is the number the administrator has to clear.
    /// </summary>
    [Theory]
    [InlineData(6, 1)]
    [InlineData(7, 2)]
    [InlineData(23, 18)]
    public async Task DeleteVendorVersion_WhenMoreThanFiveFacilitiesUseIt_NamesFiveAndCountsTheRest(
        int facilityCount,
        int summarised)
    {
        var vendorVersion = await CreateVendorVersionAsync();
        var facilities = await CreateFacilitiesAsync(vendorVersion.Id, facilityCount);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        var exception = await Assert.ThrowsAsync<VendorVersionInUseException>(
            () => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.Contains($"is in use by {facilityCount} facility configurations", exception.Message);
        Assert.Contains($"and {summarised} more", exception.Message);

        //the named five are the first five in FacilityId order, which is the order the refusal reads
        //them in - not whichever five the database happened to return.
        Assert.All(facilities.Take(5), facility => Assert.Contains(facility.FacilityId, exception.Message));
        Assert.All(facilities.Skip(5), facility => Assert.DoesNotContain(facility.FacilityId, exception.Message));
    }

    /// <summary>
    /// The refusal reaches an administrator who picked a version off a list by its vendor and version,
    /// so that is what it names them by; the id identifies the row for the log line, not for them.
    /// </summary>
    [Fact]
    public async Task DeleteVendorVersion_WhenAFacilityUsesIt_NamesTheVendorAndVersionRatherThanTheId()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        var vendorName = await VendorNameAsync(vendorVersion.VendorId);
        await CreateFacilityAsync(vendorVersion.Id);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        var exception = await Assert.ThrowsAsync<VendorVersionInUseException>(
            () => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.StartsWith(
            $"Version '{vendorVersion.Version}' of vendor '{vendorName}' is in use by 1 facility configuration",
            exception.Message);
        Assert.DoesNotContain(vendorVersion.Id.ToString(), exception.Message);
        Assert.DoesNotContain(vendorVersion.VendorId.ToString(), exception.Message);
    }

    /// <summary>
    /// A vendor delete is refused by the same foreign key, so its message has to be about the vendor
    /// the caller asked to delete - naming the facilities, and which version each one holds.
    /// </summary>
    [Fact]
    public async Task DeleteVendor_WhenAFacilityUsesOneOfItsVersions_NamesTheFacilityAndVersion()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        var vendorName = await VendorNameAsync(vendorVersion.VendorId);
        var facility = await CreateFacilityAsync(vendorVersion.Id);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        var exception = await Assert.ThrowsAsync<VendorVersionInUseException>(
            () => _vendorManager.DeleteVendorAsync(vendorVersion.VendorId));

        //the vendor by name: the id is in the log line, and means nothing to whoever reads this.
        Assert.Contains($"Vendor '{vendorName}' is in use by 1 facility configuration", exception.Message);
        Assert.Contains($"{facility.FacilityId} ({facility.FacilityName}, version {vendorVersion.Version})", exception.Message);
        Assert.DoesNotContain(vendorVersion.Id.ToString(), exception.Message);
        Assert.DoesNotContain(vendorVersion.VendorId.ToString(), exception.Message);
    }

    /// <summary>
    /// Deleting the vendor cascades to its versions, so a facility holding one of them fails the same
    /// foreign key.
    /// </summary>
    [Fact]
    public async Task DeleteVendor_WhenAFacilityUsesOneOfItsVersions_ThrowsAndRetainsVendor()
    {
        var vendorVersion = await CreateVendorVersionAsync();
        await CreateFacilityAsync(vendorVersion.Id);
        ConfigureNoNormalizationReferences(vendorVersion.Id);

        await Assert.ThrowsAsync<VendorVersionInUseException>(() => _vendorManager.DeleteVendorAsync(vendorVersion.VendorId));

        Assert.NotNull(await RetainedVendorAsync(vendorVersion.VendorId));
        Assert.NotNull(await RetainedVersionAsync(vendorVersion.Id));
    }

    /// <summary>
    /// The pre-checks cannot close the window between themselves and the delete: here the facility
    /// is assigned while Normalization is being asked, so the database is what refuses the delete.
    /// It still has to reach the caller as a conflict rather than a 500.
    /// </summary>
    [Fact]
    public async Task DeleteVendorVersion_WhenAFacilityIsAssignedAfterTheChecks_ThrowsAndRetainsVersion()
    {
        var vendorVersion = await CreateVendorVersionAsync();

        _normalizationServiceClient
            .Setup(client => client.GetVendorVersionOperationPresetsAsync(vendorVersion.Id, null, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await CreateFacilityAsync(vendorVersion.Id);
                return new LinkApiResponse<List<NormalizationVendorVersionOperationPresetApiModel>>
                {
                    StatusCode = StatusCodes.Status200OK,
                    Body = []
                };
            });

        var exception = await Assert.ThrowsAsync<VendorVersionInUseException>(
            () => _vendorManager.DeleteVendorVersionAsync(vendorVersion.Id));

        Assert.Contains("still referenced", exception.Message);
        Assert.NotNull(await _dbContext.VendorVersions.AsNoTracking()
            .SingleOrDefaultAsync(version => version.Id == vendorVersion.Id));
    }

    [Fact]
    public async Task CreateVendor_WithAuthentication_PersistsSigningKeySecretId()
    {
        var created = await _vendorManager.CreateVendorAsync(new VendorModel
        {
            Name = $"Vendor-{Guid.NewGuid():N}",
            Authentication = new VendorAuthenticationSettings { SigningKeySecretId = "epic-signing-key" }
        });

        var persisted = await _dbContext.Vendors
            .AsNoTracking()
            .SingleAsync(v => v.Id == created.Id);

        Assert.Equal("epic-signing-key", persisted.Authentication?.SigningKeySecretId);
    }

    [Fact]
    public async Task UpdateVendor_WithAuthentication_PersistsSigningKeySecretId()
    {
        var vendor = await CreateVendorAsync();

        await _vendorManager.UpdateVendorAsync(vendor.Id, new VendorModel
        {
            Id = vendor.Id,
            Name = vendor.Name,
            Authentication = new VendorAuthenticationSettings { SigningKeySecretId = "epic-signing-key" }
        });

        var persisted = await _dbContext.Vendors
            .AsNoTracking()
            .SingleAsync(v => v.Id == vendor.Id);

        Assert.Equal("epic-signing-key", persisted.Authentication?.SigningKeySecretId);
    }

    [Fact]
    public async Task UpdateVendor_WithoutAuthentication_LeavesTheConfiguredSecretIdIntact()
    {
        var vendor = await CreateVendorAsync();
        await _vendorManager.UpdateVendorAsync(vendor.Id, new VendorModel
        {
            Name = vendor.Name,
            Authentication = new VendorAuthenticationSettings { SigningKeySecretId = "epic-signing-key" }
        });

        await _vendorManager.UpdateVendorAsync(vendor.Id, new VendorModel { Name = $"Renamed-{Guid.NewGuid():N}" });

        var persisted = await _dbContext.Vendors
            .AsNoTracking()
            .SingleAsync(v => v.Id == vendor.Id);

        Assert.Equal("epic-signing-key", persisted.Authentication?.SigningKeySecretId);
    }

    /// <summary>
    /// A create refuses a name another vendor has, and a rename has to as well: otherwise two
    /// vendors end up indistinguishable in every list that shows them by name.
    /// </summary>
    [Fact]
    public async Task UpdateVendor_ToANameAnotherVendorHas_ThrowsAndKeepsItsOwnName()
    {
        var taken = await CreateVendorAsync();
        var vendor = await CreateVendorAsync();
        var originalName = vendor.Name;

        var exception = await Assert.ThrowsAsync<VendorNameInUseException>(
            () => _vendorManager.UpdateVendorAsync(vendor.Id, new VendorModel { Name = taken.Name }));

        Assert.Contains(taken.Name, exception.Message);
        Assert.Equal(originalName, await VendorNameAsync(vendor.Id));
    }

    /// <summary>
    /// The refusal is about the name alone, so nothing else in the same request is saved either.
    /// </summary>
    [Fact]
    public async Task UpdateVendor_ToANameAnotherVendorHas_DoesNotSaveTheAuthenticationEither()
    {
        var taken = await CreateVendorAsync();
        var vendor = await CreateVendorAsync();

        //read now: the helper's vendor is the instance this context tracks, so its Name would
        //follow an assignment the manager made.
        var originalName = vendor.Name;

        await Assert.ThrowsAsync<VendorNameInUseException>(
            () => _vendorManager.UpdateVendorAsync(vendor.Id, new VendorModel
            {
                Name = taken.Name,
                Authentication = new VendorAuthenticationSettings { SigningKeySecretId = "epic-signing-key" }
            }));

        //saved again through the same context, as a later request in the same scope would: a
        //refusal that had already assigned the new values would write them here.
        await _dbContext.SaveChangesAsync();

        var persisted = await _dbContext.Vendors
            .AsNoTracking()
            .SingleAsync(v => v.Id == vendor.Id);

        Assert.Equal(originalName, persisted.Name);
        Assert.Null(persisted.Authentication);
    }

    /// <summary>
    /// Duplicates made before the rule existed are still there. A save that keeps the name is not a
    /// rename, so either of them can still be edited - and renamed apart, which is how the
    /// duplicate gets fixed.
    /// </summary>
    [Fact]
    public async Task UpdateVendor_KeepingANameItAlreadySharesWithAnother_StillSaves()
    {
        var first = await CreateVendorAsync();
        var second = new Vendor { Id = Guid.NewGuid(), Name = first.Name };
        await _dbContext.Vendors.AddAsync(second);
        await _dbContext.SaveChangesAsync();

        await _vendorManager.UpdateVendorAsync(second.Id, new VendorModel
        {
            Name = second.Name,
            Authentication = new VendorAuthenticationSettings { SigningKeySecretId = "epic-signing-key" }
        });

        var renamedApart = $"Renamed-{Guid.NewGuid():N}";
        await _vendorManager.UpdateVendorAsync(second.Id, new VendorModel { Name = renamedApart });

        var persisted = await _dbContext.Vendors
            .AsNoTracking()
            .SingleAsync(v => v.Id == second.Id);

        Assert.Equal(renamedApart, persisted.Name);
        Assert.Equal("epic-signing-key", persisted.Authentication?.SigningKeySecretId);
    }

    [Fact]
    public async Task SaveChanges_AfterMutatingAuthenticationInPlace_PersistsTheChange()
    {
        var vendor = await CreateVendorAsync();
        await _vendorManager.UpdateVendorAsync(vendor.Id, new VendorModel
        {
            Name = vendor.Name,
            Authentication = new VendorAuthenticationSettings { SigningKeySecretId = "original-key" }
        });

        var tracked = await _dbContext.Vendors.SingleAsync(v => v.Id == vendor.Id);
        tracked.Authentication!.SigningKeySecretId = "rotated-key";
        await _dbContext.SaveChangesAsync();

        _dbContext.ChangeTracker.Clear();
        var persisted = await _dbContext.Vendors
            .AsNoTracking()
            .SingleAsync(v => v.Id == vendor.Id);

        Assert.Equal("rotated-key", persisted.Authentication?.SigningKeySecretId);
    }

    /// <summary>
    /// Facilities whose ids sort in the order they were created, so a test can say which five of them
    /// the refusal had room to name.
    /// </summary>
    private async Task<List<Facility>> CreateFacilitiesAsync(Guid vendorVersionId, int count)
    {
        var prefix = $"boundary-{Guid.NewGuid():N}";
        var facilities = Enumerable.Range(1, count)
            .Select(index => new Facility
            {
                Id = Guid.NewGuid(),
                FacilityId = $"{prefix}-{index:D3}",
                FacilityName = "Boundary Facility",
                TimeZone = "America/Chicago",
                VendorVersionId = vendorVersionId,
                ScheduledReports = new ScheduledReportModel
                {
                    Daily = [],
                    Weekly = [],
                    Monthly = []
                }
            })
            .ToList();

        await _dbContext.Facilities.AddRangeAsync(facilities);
        await _dbContext.SaveChangesAsync();

        return facilities;
    }

    /// <summary>
    /// Retention has to be read from the database. The fixture helpers add their rows through this
    /// same context, so they stay tracked, and the manager deletes with ExecuteDeleteAsync, which
    /// does not tell the change tracker: FindAsync would hand back the tracked instance without
    /// querying at all, and the assertion would hold whether or not the row survived.
    /// </summary>
    private async Task<VendorVersion?> RetainedVersionAsync(Guid vendorVersionId) =>
        await _dbContext.VendorVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(version => version.Id == vendorVersionId);

    private async Task<Vendor?> RetainedVendorAsync(Guid vendorId) =>
        await _dbContext.Vendors
            .AsNoTracking()
            .SingleOrDefaultAsync(vendor => vendor.Id == vendorId);

    private async Task<string> VendorNameAsync(Guid vendorId) =>
        await _dbContext.Vendors
            .AsNoTracking()
            .Where(vendor => vendor.Id == vendorId)
            .Select(vendor => vendor.Name)
            .SingleAsync();

    private async Task<Vendor> CreateVendorAsync()
    {
        var vendor = new Vendor
        {
            Id = Guid.NewGuid(),
            Name = $"Vendor-{Guid.NewGuid():N}"
        };

        await _dbContext.Vendors.AddAsync(vendor);
        await _dbContext.SaveChangesAsync();

        return vendor;
    }

    private async Task<VendorVersion> CreateVendorVersionAsync()
    {
        var vendor = new Vendor
        {
            Id = Guid.NewGuid(),
            Name = $"Vendor-{Guid.NewGuid():N}"
        };
        var vendorVersion = new VendorVersion
        {
            Id = Guid.NewGuid(),
            VendorId = vendor.Id,
            Version = "test"
        };

        await _dbContext.Vendors.AddAsync(vendor);
        await _dbContext.VendorVersions.AddAsync(vendorVersion);
        await _dbContext.SaveChangesAsync();

        return vendorVersion;
    }

    private async Task<Facility> CreateFacilityAsync(Guid vendorVersionId, bool isDeleted = false)
    {
        var facility = new Facility
        {
            Id = Guid.NewGuid(),
            FacilityId = $"facility-{Guid.NewGuid():N}",
            FacilityName = "Vendor Version Delete Test Facility",
            TimeZone = "America/Chicago",
            IsDeleted = isDeleted,
            VendorVersionId = vendorVersionId,
            ScheduledReports = new ScheduledReportModel
            {
                Daily = [],
                Weekly = [],
                Monthly = []
            }
        };

        await _dbContext.Facilities.AddAsync(facility);
        await _dbContext.SaveChangesAsync();

        return facility;
    }

    private void ConfigureNoNormalizationReferences(Guid vendorVersionId)
    {
        _normalizationServiceClient
            .Setup(client => client.GetVendorVersionOperationPresetsAsync(vendorVersionId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<List<NormalizationVendorVersionOperationPresetApiModel>>
            {
                StatusCode = StatusCodes.Status200OK,
                Body = []
            });
    }

    private void ConfigureNormalizationReferences(Guid vendorVersionId)
    {
        _normalizationServiceClient
            .Setup(client => client.GetVendorVersionOperationPresetsAsync(vendorVersionId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<List<NormalizationVendorVersionOperationPresetApiModel>>
            {
                StatusCode = StatusCodes.Status200OK,
                Body =
                [
                    new NormalizationVendorVersionOperationPresetApiModel
                    {
                        Id = Guid.NewGuid(),
                        VendorVersionId = vendorVersionId,
                        OperationResourceTypeId = Guid.NewGuid()
                    }
                ]
            });
    }
}