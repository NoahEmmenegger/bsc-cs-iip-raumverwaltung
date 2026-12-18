using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Auditing;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class ActivityLogEntryConfiguration : IEntityTypeConfiguration<ActivityLogEntry>
{
    public void Configure(EntityTypeBuilder<ActivityLogEntry> builder)
    {
        builder.ToTable("activity_log");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();

        builder.Property(e => e.Action).HasMaxLength(ActivityLogEntry.MaxActionLength).IsRequired();
        builder.Property(e => e.EntityType).HasMaxLength(ActivityLogEntry.MaxEntityTypeLength).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.Details).HasMaxLength(ActivityLogEntry.MaxDetailsLength);

        // No foreign key to the user on purpose: the log must outlive everything it is about.
        builder.HasIndex(e => e.OccurredAt);
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.ActorUserId);

        // The log is append-only. The InitialCreate-style migration AddBillingAndActivityLog adds a trigger that
        // refuses every UPDATE and DELETE of this table; EF cannot model triggers.
    }
}
