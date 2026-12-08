using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;

namespace LantanaGroup.Link.Report.Data
{
    public interface IDatabase
    {
        IEntityRepository<ReportSchedule> ReportScheduledRepository { get; set; }
        IEntityRepository<ReportEntry> ReportEntryRepository { get; set; }
        IEntityRepository<ReportPopulation> ReportPopulationRepository { get; set; }
        IEntityRepository<ReportResource> ReportResourceRepository { get; set; }
        IEntityRepository<GroupPopulation> GroupPopulationRepository { get; set; }
        IEntityRepository<MeasureReportPopulation> MeasureReportPopulationRepository { get; set; }

        Task SaveChangesAsync(CancellationToken cancellationToken = default);
    }

    public class Database : IDatabase
    {
        protected ReportDbContext DbContext { get; set; }

        public IEntityRepository<ReportSchedule> ReportScheduledRepository { get; set; }
        public IEntityRepository<ReportEntry> ReportEntryRepository { get; set; }
        public IEntityRepository<ReportPopulation> ReportPopulationRepository { get; set; }
        public IEntityRepository<ReportResource> ReportResourceRepository { get; set; }
        public IEntityRepository<GroupPopulation> GroupPopulationRepository { get; set; }
        public IEntityRepository<MeasureReportPopulation> MeasureReportPopulationRepository { get; set; }

        public Database(ReportDbContext context,
            IEntityRepository<ReportSchedule> reportScheduledRepository,
            IEntityRepository<ReportEntry> reportEntryRepository,
            IEntityRepository<ReportPopulation> reportPopulationRepository,
            IEntityRepository<ReportResource> reportResourceRepository,
            IEntityRepository<GroupPopulation> groupPopulationRepository,
            IEntityRepository<MeasureReportPopulation> measureReportPopulationRepository)
        {
            DbContext = context;

            ReportScheduledRepository = reportScheduledRepository;
            ReportEntryRepository = reportEntryRepository;
            ReportPopulationRepository = reportPopulationRepository;
            ReportResourceRepository = reportResourceRepository;
            GroupPopulationRepository = groupPopulationRepository;
            MeasureReportPopulationRepository = measureReportPopulationRepository;
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
