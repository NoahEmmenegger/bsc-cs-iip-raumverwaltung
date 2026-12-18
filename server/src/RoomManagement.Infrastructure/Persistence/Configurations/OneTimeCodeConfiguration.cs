using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class OneTimeCodeConfiguration : IEntityTypeConfiguration<OneTimeCode>
{
    public void Configure(EntityTypeBuilder<OneTimeCode> builder)
    {
        builder.ToTable("one_time_codes");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.CodeHash).HasMaxLength(OneTimeCode.CodeHashLength).IsRequired();

        // A code is meaningless without its user.
        builder.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);

        // A user has at most one code: issuing a new one replaces the old one.
        builder.HasIndex(c => c.UserId).IsUnique().HasDatabaseName(DbConstraints.OneTimeCodeUserUnique);

        // xmin is the PostgreSQL system column that changes whenever a row is updated. EF compares it when saving, so
        // two requests that change the same code (for example two uses of it) cannot both succeed: the second gets a
        // DbUpdateConcurrencyException, which UnitOfWork turns into a DataConflictException. No column is created.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();
    }
}
