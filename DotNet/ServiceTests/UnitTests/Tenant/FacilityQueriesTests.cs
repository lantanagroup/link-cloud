using System.Text.Json;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Tenant.Business.Models;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Repository.Context;
using Microsoft.EntityFrameworkCore;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Tenant
{
    [Trait("Category", "UnitTests")]
    public class FacilityQueriesTests
    {
        private TenantDbContext _context;
        private Mock<IEntityRepository<Facility>> _mockRepository;
        private FacilityQueries _queries;
        private List<Facility> _sampleFacilities;

        public FacilityQueriesTests()
        {
            var builder = new DbContextOptionsBuilder<TenantDbContext>();
            builder.UseInMemoryDatabase(Guid.NewGuid().ToString());
            var options = builder.Options;

            _context = new TenantDbContext(options);
            _mockRepository = new Mock<IEntityRepository<Facility>>();

            _queries = new FacilityQueries(_context, _mockRepository.Object);

            // Sample data
            _sampleFacilities = new List<Facility>
            {
                new Facility
                {
                    Id = Guid.NewGuid(),
                    FacilityId = "FAC001",
                    FacilityName = "Facility One",
                    TimeZone = "UTC",
                    ScheduledReports = new ScheduledReportModel
                    {
                        Daily = new string[] { "ReportA" },
                        Weekly = new string[] { "ReportB" },
                        Monthly = new string[] { "ReportC" }
                    },
                    CreateDate = DateTime.UtcNow
                },
                new Facility
                {
                    Id = Guid.NewGuid(),
                    FacilityId = "FAC002",
                    FacilityName = "Facility Two",
                    TimeZone = "EST",
                    ScheduledReports = new ScheduledReportModel
                    {
                        Daily = new string[] { "ReportD" },
                        Weekly = new string[] { "ReportE" },
                        Monthly = new string[] { "ReportF" }
                    },
                    CreateDate = DateTime.UtcNow
                },
                new Facility
                {
                    Id = Guid.NewGuid(),
                    FacilityId = "FAC003",
                    FacilityName = "Another Facility One",
                    TimeZone = "PST",
                    ScheduledReports = new ScheduledReportModel
                    {
                        Daily = Array.Empty<string>(),
                        Weekly = Array.Empty<string>(),
                        Monthly = Array.Empty<string>()
                    },
                    CreateDate = DateTime.UtcNow
                }
            };

            _context.Facilities.AddRange(_sampleFacilities);
            _context.SaveChanges();
        }

        [Fact]
        public async Task IsTest_defaults_false_and_round_trips()
        {
            var untouched = await _queries.GetAsync("FAC001");
            Assert.NotNull(untouched);
            Assert.Equal(false, untouched!.IsTest);

            var marked = new Facility
            {
                Id = Guid.NewGuid(),
                FacilityId = "TEST1",
                FacilityName = "Test Facility",
                TimeZone = "UTC",
                IsTest = true,
                ScheduledReports = new ScheduledReportModel
                {
                    Daily = Array.Empty<string>(),
                    Weekly = Array.Empty<string>(),
                    Monthly = Array.Empty<string>()
                },
                CreateDate = DateTime.UtcNow
            };
            _context.Facilities.Add(marked);
            await _context.SaveChangesAsync();

            var loaded = await _queries.GetAsync("TEST1");
            Assert.NotNull(loaded);
            Assert.Equal(true, loaded!.IsTest);

            var flags = await _queries.FlagsAsync(["FAC001", "TEST1", "missing"], CancellationToken.None);
            Assert.Contains(flags, flag => flag.FacilityId == "TEST1" && flag.IsTest);
            Assert.Contains(flags, flag => flag.FacilityId == "FAC001" && !flag.IsTest);
            Assert.DoesNotContain(flags, flag => flag.FacilityId == "missing");

            var onlyTest = await _queries.PagedSearchAsync(new FacilitySearchModel { IsTest = true }, pageSize: 20);
            Assert.Contains(onlyTest.Records, record => record.FacilityId == "TEST1");
            Assert.DoesNotContain(onlyTest.Records, record => record.FacilityId == "FAC001");
        }

        [Fact]
        public void FacilityModel_json_leaves_a_missing_is_test_unset()
        {
            var omitted = JsonSerializer.Deserialize<FacilityModel>("{}");
            Assert.NotNull(omitted);
            Assert.Null(omitted!.IsTest);

            var cleared = JsonSerializer.Deserialize<FacilityModel>("{\"isTest\":false}");
            Assert.Equal(false, cleared!.IsTest);

            var json = JsonSerializer.Serialize(new FacilityModel { FacilityId = "TEST1", IsTest = true });
            Assert.Contains("\"isTest\":true", json, StringComparison.Ordinal);
            var roundTrip = JsonSerializer.Deserialize<FacilityModel>(json);
            Assert.NotNull(roundTrip);
            Assert.Equal(true, roundTrip!.IsTest);
            Assert.Equal("TEST1", roundTrip.FacilityId);
        }

        [Fact]
        public async Task GetAsync_ById_ReturnsFacility_WhenExists()
        {
            var facility = _sampleFacilities[0];
            var result = await _queries.GetAsync(facility.Id);

            Assert.NotNull(result);
            Assert.Equal(facility.Id, result.Id);
            Assert.Equal(facility.FacilityId, result.FacilityId);
            Assert.Equal(facility.FacilityName, result.FacilityName);
        }

        [Fact]
        public async Task GetAsync_ById_ReturnsNull_WhenNotExists()
        {
            var result = await _queries.GetAsync(Guid.NewGuid());
            Assert.Null(result);
        }

        [Fact]
        public async Task GetAsync_ByFacilityId_ReturnsFacility_WhenExists()
        {
            var facility = _sampleFacilities[0];
            var result = await _queries.GetAsync(facility.FacilityId);

            Assert.NotNull(result);
            Assert.Equal(facility.FacilityId, result.FacilityId);
        }

        [Fact]
        public async Task GetAsync_ByFacilityIdAndName_ReturnsFacility_WhenExists()
        {
            var facility = _sampleFacilities[0];
            var result = await _queries.GetAsync(facility.FacilityId, facility.FacilityName);

            Assert.NotNull(result);
            Assert.Equal(facility.FacilityId, result.FacilityId);
            Assert.Equal(facility.FacilityName, result.FacilityName);
        }

        [Fact]
        public async Task GetAsync_ByFacilityIdAndName_ReturnsNull_WhenNameMismatch()
        {
            var facility = _sampleFacilities[0];
            var result = await _queries.GetAsync(facility.FacilityId, "Wrong Name");
            Assert.Null(result);
        }

        [Fact]
        public async Task SearchAsync_WithNoCriteria_ReturnsAllFacilities()
        {
            var model = new FacilitySearchModel();
            var results = await _queries.SearchAsync(model);

            Assert.Equal(3, results.Count);
        }

        [Fact]
        public async Task SearchAsync_ById_ReturnsMatchingFacilities()
        {
            var facility = _sampleFacilities[0];
            var model = new FacilitySearchModel { Id = facility.Id };
            var results = await _queries.SearchAsync(model);

            Assert.Single(results);
            Assert.Equal(facility.Id, results[0].Id);
        }

        [Fact]
        public async Task SearchAsync_ByFacilityId_ReturnsMatchingFacilities()
        {
            var facility = _sampleFacilities[0];
            var model = new FacilitySearchModel { FacilityId = facility.FacilityId };
            var results = await _queries.SearchAsync(model);

            Assert.Single(results);
            Assert.Equal(facility.FacilityId, results[0].FacilityId);
        }

        [Fact]
        public async Task SearchAsync_ByFacilityNameExact_ReturnsMatchingFacilities()
        {
            var facility = _sampleFacilities[0];
            var model = new FacilitySearchModel { FacilityName = facility.FacilityName, PartialMatch = false };
            var results = await _queries.SearchAsync(model);

            Assert.Single(results);
            Assert.Equal(facility.FacilityName, results[0].FacilityName);
        }

        [Fact]
        public async Task SearchAsync_ByPartialFacilityName_ReturnsMatchingFacilities()
        {
            var model = new FacilitySearchModel { FacilityName = "Facility One", PartialMatch = true };
            var results = await _queries.SearchAsync(model);

            Assert.Equal(2, results.Count); // "Facility One" and "Another Facility One"
        }

        [Fact]
        public async Task SearchAsync_PartialMatch_MatchesOnFacilityId()
        {
            // The term is a fragment of the id only — no facility is named "FAC002".
            var model = new FacilitySearchModel { FacilityName = "FAC002", PartialMatch = true };
            var results = await _queries.SearchAsync(model);

            Assert.Single(results);
            Assert.Equal("FAC002", results[0].FacilityId);
        }

        [Fact]
        public async Task SearchAsync_PartialMatch_MatchesFragmentOfFacilityId()
        {
            var model = new FacilitySearchModel { FacilityName = "FAC00", PartialMatch = true };
            var results = await _queries.SearchAsync(model);

            Assert.Equal(3, results.Count);
        }

        [Fact]
        public async Task SearchAsync_PartialMatch_UnionsNameAndIdMatches()
        {
            // Seed a facility that carries the term in its id while its name does not, so the
            // term matches two facilities by name and this one by id. Each test gets its own
            // in-memory database, so this row is invisible to the other tests.
            _context.Facilities.Add(new Facility
            {
                Id = Guid.NewGuid(),
                FacilityId = "One-Site",
                FacilityName = "Riverside",
                TimeZone = "UTC",
                ScheduledReports = new ScheduledReportModel
                {
                    Daily = Array.Empty<string>(),
                    Weekly = Array.Empty<string>(),
                    Monthly = Array.Empty<string>()
                },
                CreateDate = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();

            var model = new FacilitySearchModel { FacilityName = "One", PartialMatch = true };
            var results = await _queries.SearchAsync(model);

            Assert.Equal(3, results.Count);
            Assert.Contains(results, f => f.FacilityId == "FAC001");   // by name, "Facility One"
            Assert.Contains(results, f => f.FacilityId == "FAC003");   // by name, "Another Facility One"
            Assert.Contains(results, f => f.FacilityId == "One-Site"); // by id only
        }

        [Fact]
        public async Task SearchAsync_WithoutPartialMatch_DoesNotMatchFacilityId()
        {
            // Exact-name lookups must not start matching ids, or GetAsync's SingleOrDefault
            // could suddenly see more than one row.
            var model = new FacilitySearchModel { FacilityName = "FAC002" };
            var results = await _queries.SearchAsync(model);

            Assert.Empty(results);
        }

        [Fact]
        public async Task PagedSearchAsync_PartialName_ReturnsMatches()
        {
            // Regression: the paged endpoint used exact name matching, so a partial term typed
            // into the dashboard search box returned nothing while the autocomplete found it.
            var searchModel = new FacilitySearchModel { FacilityName = "Facility", PartialMatch = true };

            var result = await _queries.PagedSearchAsync(searchModel, pageSize: 10, pageNumber: 1);

            Assert.Equal(3, result.Records.Count);
            Assert.Equal(3, result.Metadata.TotalCount);
        }

        [Fact]
        public async Task SearchAsync_Combination_ReturnsMatchingFacilities()
        {
            var facility = _sampleFacilities[0];
            var model = new FacilitySearchModel { FacilityId = facility.FacilityId, FacilityName = "Facility", PartialMatch = true };
            var results = await _queries.SearchAsync(model);

            Assert.Single(results);
            Assert.Equal(facility.FacilityId, results[0].FacilityId);
        }

        [Fact]
        public async Task PagedSearchAsync_WithNoCriteria_ReturnsPagedFacilities()
        {
            var searchModel = new FacilitySearchModel();
            var pageSize = 2;
            var pageNumber = 1;
            var sortBy = "FacilityId";
            var sortOrder = SortOrder.Ascending;

            var result = await _queries.PagedSearchAsync(searchModel, sortBy, sortOrder, pageSize, pageNumber);

            Assert.Equal(2, result.Records.Count);
            Assert.Equal(_sampleFacilities.Count, result.Metadata.TotalCount);
            Assert.Equal(pageSize, result.Metadata.PageSize);
            Assert.Equal(pageNumber, result.Metadata.PageNumber);
            Assert.Equal("FAC001", result.Records[0].FacilityId); // Assuming ascending sort by FacilityId
            Assert.Equal("FAC002", result.Records[1].FacilityId);
        }

        [Fact]
        public async Task PagedSearchAsync_WithCriteria_ReturnsMatchingPagedFacilities()
        {
            var facility = _sampleFacilities[0];
            var searchModel = new FacilitySearchModel { Id = facility.Id, FacilityId = "FAC001", FacilityName = "One", PartialMatch = true };
            var pageSize = 1;
            var pageNumber = 1;

            var result = await _queries.PagedSearchAsync(searchModel, pageSize: pageSize, pageNumber: pageNumber);

            Assert.NotNull(result);
            Assert.Single(result.Records);
            Assert.Equal(facility.Id, result.Records[0].Id);
            Assert.Equal(facility.FacilityId, result.Records[0].FacilityId);
            Assert.Equal(facility.FacilityName, result.Records[0].FacilityName);
        }

        [Fact]
        public async Task PagedSearchAsync_MapsToModelCorrectly()
        {
            var facility = _sampleFacilities[0];
            var searchModel = new FacilitySearchModel { Id = facility.Id };
            var pageSize = 1;
            var pageNumber = 1;

            var result = await _queries.PagedSearchAsync(searchModel, pageSize: pageSize, pageNumber: pageNumber);

            var model = result.Records[0];
            Assert.Equal(facility.Id, model.Id);
            Assert.Equal(facility.FacilityId, model.FacilityId);
            Assert.Equal(facility.FacilityName, model.FacilityName);
        }

        [Fact]
        public async Task PagedSearchAsync_TiedNames_PagesStablyById()
        {
            var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
            var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
            var third = Guid.Parse("00000000-0000-0000-0000-000000000003");
            Add(first, "tie-c", "Same Name", nhsnOrgId: null);
            Add(third, "tie-a", "Same Name", nhsnOrgId: null);
            Add(second, "tie-b", "Same Name", nhsnOrgId: null);
            await _context.SaveChangesAsync();

            var search = new FacilitySearchModel { FacilityName = "Same Name", PartialMatch = true };
            var page1 = await _queries.PagedSearchAsync(search, sortBy: "FacilityName", sortOrder: SortOrder.Ascending, pageSize: 2, pageNumber: 1);
            var rest = await _queries.PagedSearchAsync(search, sortBy: "FacilityName", sortOrder: SortOrder.Ascending, pageSize: 2, pageNumber: 2);
            var descending = await _queries.PagedSearchAsync(search, sortBy: "FacilityName", sortOrder: SortOrder.Descending, pageSize: 2, pageNumber: 1);

            Assert.Equal(3, page1.Metadata.TotalCount);
            Assert.Equal(new[] { "tie-c", "tie-b" }, page1.Records.Select(row => row.FacilityId).ToArray());
            Assert.Equal(new[] { "tie-a" }, rest.Records.Select(row => row.FacilityId).ToArray());
            var seen = page1.Records.Select(row => row.FacilityId).Concat(rest.Records.Select(row => row.FacilityId)).ToArray();
            Assert.Equal(3, seen.Distinct(StringComparer.Ordinal).Count());
            // The id tie-breaker stays ascending when the name sort is reversed.
            Assert.Equal(new[] { "tie-c", "tie-b" }, descending.Records.Select(row => row.FacilityId).ToArray());
        }

        [Fact]
        public async Task PagedSearchAsync_TiedOrgIds_SortsAscendingAndDescendingThenById()
        {
            var low = Guid.Parse("00000000-0000-0000-0000-00000000000a");
            var high = Guid.Parse("00000000-0000-0000-0000-00000000000b");
            Add(low, "org-null-low", "Org Sort", nhsnOrgId: null);
            Add(high, "org-null-high", "Org Sort", nhsnOrgId: null);
            Add(Guid.Parse("00000000-0000-0000-0000-00000000000c"), "org-10000", "Org Sort", nhsnOrgId: "10000");
            Add(Guid.Parse("00000000-0000-0000-0000-00000000000d"), "org-20000", "Org Sort", nhsnOrgId: "20000");
            await _context.SaveChangesAsync();

            var search = new FacilitySearchModel { FacilityName = "Org Sort", PartialMatch = true };
            var ascending = await _queries.PagedSearchAsync(search, sortBy: "NhsnOrgId", sortOrder: SortOrder.Ascending, pageSize: 10, pageNumber: 1);
            var descending = await _queries.PagedSearchAsync(search, sortBy: "NhsnOrgId", sortOrder: SortOrder.Descending, pageSize: 10, pageNumber: 1);

            Assert.Equal(new[] { "org-null-low", "org-null-high", "org-10000", "org-20000" }, ascending.Records.Select(row => row.FacilityId).ToArray());
            Assert.Equal(new[] { "org-20000", "org-10000", "org-null-low", "org-null-high" }, descending.Records.Select(row => row.FacilityId).ToArray());
        }

        [Fact]
        public async Task PagedSearchAsync_OrgIdFragment_FindsTheFacility()
        {
            Add(Guid.NewGuid(), "org-match", "General", nhsnOrgId: "17150");
            Add(Guid.NewGuid(), "org-other", "General Other", nhsnOrgId: "99999");
            await _context.SaveChangesAsync();

            var result = await _queries.PagedSearchAsync(
                new FacilitySearchModel { FacilityName = "715", PartialMatch = true },
                pageSize: 10,
                pageNumber: 1);

            Assert.Equal("org-match", Assert.Single(result.Records).FacilityId);
        }

        [Fact]
        public async Task PagedSearchAsync_IncludeDeletedAndIsTest_FilterThePage()
        {
            Add(Guid.NewGuid(), "live-real", "Filter Row", isDeleted: false, isTest: false);
            Add(Guid.NewGuid(), "live-test", "Filter Row", isDeleted: false, isTest: true);
            Add(Guid.NewGuid(), "gone-real", "Filter Row", isDeleted: true, isTest: false);
            await _context.SaveChangesAsync();

            var search = new FacilitySearchModel { FacilityName = "Filter Row", PartialMatch = true };
            var active = await _queries.PagedSearchAsync(search, pageSize: 10, includeDeleted: false);
            var withDeleted = await _queries.PagedSearchAsync(search, pageSize: 10, includeDeleted: true);
            var tests = await _queries.PagedSearchAsync(new FacilitySearchModel { FacilityName = "Filter Row", PartialMatch = true, IsTest = true }, pageSize: 10);

            Assert.DoesNotContain(active.Records, row => row.FacilityId == "gone-real");
            Assert.Contains(withDeleted.Records, row => row.FacilityId == "gone-real");
            Assert.Equal("live-test", Assert.Single(tests.Records).FacilityId);
        }

        [Fact]
        public async Task PagedSearchAsync_VendorId_ReturnsOnlyThatVendorsFacilities()
        {
            // The filter is on the vendor, not the version, so both of Epic's versions count.
            var epic = AddVendorVersion("Epic");
            var epicNewer = AddVendorVersion("Epic", epic.Vendor);
            var cerner = AddVendorVersion("Cerner");
            Add(Guid.NewGuid(), "epic-one", "Vendor Row", vendorVersionId: epic.Id);
            Add(Guid.NewGuid(), "epic-two", "Vendor Row", vendorVersionId: epicNewer.Id);
            Add(Guid.NewGuid(), "cerner-one", "Vendor Row", vendorVersionId: cerner.Id);
            Add(Guid.NewGuid(), "no-vendor", "Vendor Row");
            await _context.SaveChangesAsync();

            var result = await _queries.PagedSearchAsync(
                new FacilitySearchModel { Vendor = new VendorModel { Id = epic.VendorId } },
                sortOrder: SortOrder.Ascending,
                pageSize: 10);

            Assert.Equal(["epic-one", "epic-two"], result.Records.Select(row => row.FacilityId));
            Assert.All(result.Records, row => Assert.Equal(epic.VendorId, row.Vendor!.Id));
            Assert.Equal(2, result.Metadata.TotalCount);
        }

        [Fact]
        public async Task PagedSearchAsync_VendorWithNoFacilities_ReturnsAnEmptyPage()
        {
            var unused = AddVendorVersion("Unused");
            await _context.SaveChangesAsync();

            var result = await _queries.PagedSearchAsync(
                new FacilitySearchModel { Vendor = new VendorModel { Id = unused.VendorId } },
                pageSize: 10);

            Assert.Empty(result.Records);
            Assert.Equal(0, result.Metadata.TotalCount);
            Assert.Equal(0, result.Metadata.TotalPages);
        }

        [Fact]
        public async Task FlagsAsync_ReturnsOrgIdAndName_AndSkipsAMissingId()
        {
            Add(Guid.NewGuid(), "flagged", "Flagged Hospital", nhsnOrgId: "17150", isTest: true);
            await _context.SaveChangesAsync();

            var flags = await _queries.FlagsAsync(["flagged", "missing"], CancellationToken.None);

            var flag = Assert.Single(flags);
            Assert.Equal("flagged", flag.FacilityId);
            Assert.True(flag.IsTest);
            Assert.Equal("17150", flag.NhsnOrgId);
            Assert.Equal("Flagged Hospital", flag.FacilityName);
        }

        // LEGLINK-2108: a soft-deleted facility's reports can outlive it, so the row is still returned,
        // and says so. A caller offering a rerun has nothing else to tell it apart from a live facility.
        [Fact]
        public async Task FlagsAsync_ReturnsASoftDeletedFacility_MarkedDeleted()
        {
            Add(Guid.NewGuid(), "live", "Live Hospital");
            Add(Guid.NewGuid(), "closed", "Closed Hospital", nhsnOrgId: "17151", isDeleted: true);
            await _context.SaveChangesAsync();

            var flags = await _queries.FlagsAsync(["live", "closed"], CancellationToken.None);

            Assert.Equal(2, flags.Count);
            Assert.False(flags.Single(flag => flag.FacilityId == "live").IsDeleted);
            var closed = flags.Single(flag => flag.FacilityId == "closed");
            Assert.True(closed.IsDeleted);
            Assert.Equal("17151", closed.NhsnOrgId);
            Assert.Equal("Closed Hospital", closed.FacilityName);
        }

        private VendorVersion AddVendorVersion(string vendorName, Vendor? vendor = null)
        {
            vendor ??= new Vendor { Id = Guid.NewGuid(), Name = vendorName };
            var version = new VendorVersion
            {
                Id = Guid.NewGuid(),
                VendorId = vendor.Id,
                Vendor = vendor,
                Version = $"version-{Guid.NewGuid():N}"
            };
            _context.VendorVersions.Add(version);
            return version;
        }

        private void Add(Guid id, string facilityId, string name, string? nhsnOrgId = null, bool isDeleted = false, bool isTest = false, Guid? vendorVersionId = null)
        {
            _context.Facilities.Add(new Facility
            {
                Id = id,
                FacilityId = facilityId,
                FacilityName = name,
                NhsnOrgId = nhsnOrgId,
                IsDeleted = isDeleted,
                IsTest = isTest,
                VendorVersionId = vendorVersionId,
                TimeZone = "UTC",
                ScheduledReports = new ScheduledReportModel
                {
                    Daily = Array.Empty<string>(),
                    Weekly = Array.Empty<string>(),
                    Monthly = Array.Empty<string>()
                },
                CreateDate = DateTime.UtcNow
            });
        }
    }
}