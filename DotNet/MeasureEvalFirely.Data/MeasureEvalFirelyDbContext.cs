using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LantanaGroup.Link.MeasureEvalFirely.Data;

public class MeasureEvalFirelyDbContext(DbContextOptions<MeasureEvalFirelyDbContext> options) : DbContext(options)
{
    public DbSet<MeasureDefinition> MeasureDefinitions => Set<MeasureDefinition>();

    public DbSet<MeasureLibrary> MeasureLibraries => Set<MeasureLibrary>();

    public DbSet<PatientEvaluationStatus> PatientEvaluationStatuses => Set<PatientEvaluationStatus>();

    public DbSet<PatientEvaluationReport> PatientEvaluationReports => Set<PatientEvaluationReport>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MeasureDefinition>(entity =>
        {
            entity.Property(measure => measure.Id).HasMaxLength(200);
            entity.Property(measure => measure.SourceHash).HasMaxLength(64);
            entity.HasMany(measure => measure.Libraries)
                  .WithOne()
                  .HasForeignKey(library => library.MeasureDefinitionId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeasureLibrary>(entity =>
        {
            entity.HasKey(library => new { library.MeasureDefinitionId, library.Name });
            entity.Property(library => library.Name).HasMaxLength(200);
            entity.Property(library => library.Version).HasMaxLength(100);
            entity.Property(library => library.TranslatorVersion).HasMaxLength(50);
            entity.Property(library => library.TranslatorOptions).HasMaxLength(500);
        });

        modelBuilder.Entity<PatientEvaluationStatus>(entity =>
        {
            entity.Property(status => status.FacilityId).HasMaxLength(200);
            entity.Property(status => status.CorrelationId).HasMaxLength(200);
            entity.Property(status => status.PatientId).HasMaxLength(200);
            entity.Property(status => status.ReportableEvent).HasMaxLength(50);
            entity.HasIndex(status => new { status.FacilityId, status.CorrelationId }).IsUnique();
            entity.HasMany(status => status.Reports)
                  .WithOne()
                  .HasForeignKey(report => report.StatusId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PatientEvaluationReport>(entity =>
        {
            entity.Property(report => report.ReportType).HasMaxLength(200);
            entity.Property(report => report.Frequency).HasMaxLength(50);
            entity.Property(report => report.ReportTrackingId).HasMaxLength(200);
        });
    }

    // SQL Server returns dates without a kind. The measurement period must stay UTC.
    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value,
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

/// <summary>
/// Used by <c>dotnet ef</c> only. The connection string is needed for <c>database update</c>, not to add a migration.
/// </summary>
public class MeasureEvalFirelyDbContextFactory : IDesignTimeDbContextFactory<MeasureEvalFirelyDbContext>
{
    public MeasureEvalFirelyDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DatabaseConnection");
        return new MeasureEvalFirelyDbContext(
            new DbContextOptionsBuilder<MeasureEvalFirelyDbContext>().UseSqlServer(connectionString).Options);
    }
}
