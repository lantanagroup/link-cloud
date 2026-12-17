using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LantanaGroup.Link.Nhsn.App.Bff.Persistence.Configurations;

public class OnboardingTaskConfiguration : IEntityTypeConfiguration<OnboardingTask>
{
    public const string TableName = "OnboardingTask";

    private const int FacilityIdMaxLength = 64;
    private const int TaskKeyMaxLength = 32;
    private const int StatusMaxLength = 16;

    // A SHA-256 digest as upper-case hex.
    private const int DataHashMaxLength = 64;
    private const int UpdatedByMaxLength = 256;

    public void Configure(EntityTypeBuilder<OnboardingTask> builder)
    {
        builder.ToTable(TableName, table =>
        {
            // The enum columns are stored by name, so the database refuses a name the code doesn't
            // define. Adding an enum member therefore needs a migration that widens these.
            table.HasCheckConstraint($"CK_{TableName}_TaskKey", InList("TaskKey", Enum.GetNames<OnboardingTaskKey>()));
            table.HasCheckConstraint($"CK_{TableName}_Status", InList("Status", Enum.GetNames<OnboardingTaskStatus>()));
            table.HasCheckConstraint($"CK_{TableName}_RecheckReason",
                $"[RecheckReason] IS NULL OR {InList("RecheckReason", Enum.GetNames<OnboardingTaskKey>())}");
        });

        builder.HasKey(x => x.Id).HasName($"PK_{TableName}");

        // One row per facility and task. The unique index is what makes get-or-create safe under
        // concurrency, same reasoning as OnboardingDraftConfiguration; FacilityId leads, so it also
        // serves every "all tasks for this facility" read.
        builder.HasIndex(x => new { x.FacilityId, x.TaskKey })
            .IsUnique()
            .HasDatabaseName($"UQ_{TableName}_FacilityId_TaskKey");

        builder.Property(x => x.FacilityId).HasMaxLength(FacilityIdMaxLength).IsRequired();

        // Stored by name so the table reads on its own and reordering the enum is harmless.
        builder.Property(x => x.TaskKey).HasConversion<string>().HasMaxLength(TaskKeyMaxLength).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(StatusMaxLength).IsRequired();
        builder.Property(x => x.RecheckReason).HasConversion<string>().HasMaxLength(TaskKeyMaxLength);

        builder.Property(x => x.SchemaVersion).IsRequired();
        builder.Property(x => x.WorkflowJson).IsRequired();
        builder.Property(x => x.DataHash).HasMaxLength(DataHashMaxLength);
        builder.Property(x => x.UpdatedOn).IsRequired();
        builder.Property(x => x.UpdatedBy).HasMaxLength(UpdatedByMaxLength);

        // The If-Match token. Also a concurrency token, as a backstop to the explicit comparison the
        // save makes before it calls Link.
        builder.Property(x => x.RowVersion).IsRowVersion();
    }

    private static string InList(string column, IEnumerable<string> names) =>
        $"[{column}] IN ({string.Join(", ", names.Select(name => $"N'{name}'"))})";
}
