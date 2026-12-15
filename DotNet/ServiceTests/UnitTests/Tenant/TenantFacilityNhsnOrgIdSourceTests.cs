using LantanaGroup.Link.Shared.Domain.Repositories.Implementations;
using LantanaGroup.Link.Tenant.Business;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Repository.Context;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Tenant;

[Trait("Category", "UnitTests")]
public class TenantFacilityNhsnOrgIdSourceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly TenantDbContext _context;
    private readonly TenantFacilityNhsnOrgIdSource _source;

    public TenantFacilityNhsnOrgIdSourceTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        _context = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlite(_connection)
            .Options);
        _context.Database.EnsureCreated();

        _source = new TenantFacilityNhsnOrgIdSource(new EntityRepository<Facility, TenantDbContext>(_context));
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    [Theory]
    [InlineData("17150")]
    [InlineData(null)]
    public async Task GetNhsnOrgIdAsync_KnownFacility_ReturnsItsOrgId(string? nhsnOrgId)
    {
        _context.Facilities.Add(CreateFacility("17150-hfhs", nhsnOrgId));
        await _context.SaveChangesAsync();

        Assert.Equal(nhsnOrgId, await _source.GetNhsnOrgIdAsync("17150-hfhs"));
    }

    [Fact]
    public async Task GetNhsnOrgIdAsync_UnknownFacility_ReturnsNull()
    {
        Assert.Null(await _source.GetNhsnOrgIdAsync("no-such-facility"));
    }

    private static Facility CreateFacility(string facilityId, string? nhsnOrgId)
    {
        return new Facility
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            FacilityName = "Facility",
            NhsnOrgId = nhsnOrgId,
            TimeZone = "America/Chicago",
            CreateDate = DateTime.UtcNow,
            ScheduledReports = new ScheduledReportModel { Daily = [], Weekly = [], Monthly = [] }
        };
    }
}
