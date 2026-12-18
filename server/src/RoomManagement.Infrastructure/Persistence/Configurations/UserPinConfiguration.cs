using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class UserPinConfiguration : IEntityTypeConfiguration<UserPin>
{
    public void Configure(EntityTypeBuilder<UserPin> builder)
    {
        builder.ToTable("user_pins");

        // A user has at most one PIN, so the user id is the key.
        builder.HasKey(p => p.UserId).HasName(DbConstraints.UserPinPrimaryKey);
        builder.Property(p => p.UserId).ValueGeneratedNever();

        builder.Property(p => p.PinHash).HasMaxLength(UserPin.PinHashMaxLength).IsRequired();

        // A PIN is meaningless without its user.
        builder.HasOne<User>().WithOne().HasForeignKey<UserPin>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);

        // xmin is the PostgreSQL system column that changes whenever a row is updated. EF compares it when saving, so
        // two requests that check the same PIN at the same moment cannot both record their attempt: the second gets a
        // DbUpdateConcurrencyException, which UnitOfWork turns into a DataConflictException. Guesses made in parallel
        // therefore cannot get past the limit on wrong attempts. No column is created.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();
    }
}
