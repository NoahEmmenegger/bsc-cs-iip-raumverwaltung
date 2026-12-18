using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions");

        // Only the hash of the token is stored, and it is what a request is looked up by.
        builder.HasKey(s => s.TokenHash).HasName(DbConstraints.SessionPrimaryKey);
        builder.Property(s => s.TokenHash).HasMaxLength(Session.TokenHashLength).ValueGeneratedNever();

        // A session is meaningless without its user.
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => s.UserId);

        // Expired sessions are deleted by this column.
        builder.HasIndex(s => s.ExpiresAt);
    }
}
