using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class UserCredentialConfiguration : IEntityTypeConfiguration<UserCredential>
{
    public void Configure(EntityTypeBuilder<UserCredential> builder)
    {
        builder.ToTable("user_credentials");

        // A user has at most one password, so the user id is the key. Kept apart from users, so the secret is not in
        // every user query.
        builder.HasKey(c => c.UserId).HasName(DbConstraints.UserCredentialPrimaryKey);
        builder.Property(c => c.UserId).ValueGeneratedNever();

        builder.Property(c => c.PasswordHash).HasMaxLength(UserCredential.PasswordHashMaxLength).IsRequired();

        // A password is meaningless without its user.
        builder.HasOne<User>().WithOne().HasForeignKey<UserCredential>(c => c.UserId).OnDelete(DeleteBehavior.Cascade);

        // xmin is the PostgreSQL system column that changes whenever a row is updated. EF compares it when saving, so
        // two requests that check the same password at the same moment cannot both record their attempt: the second
        // gets a DbUpdateConcurrencyException, which UnitOfWork turns into a DataConflictException. Guesses made in
        // parallel therefore cannot get past the limit on wrong attempts. No column is created.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();
    }
}
