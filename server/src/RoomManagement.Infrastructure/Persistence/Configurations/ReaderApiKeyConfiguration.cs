using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class ReaderApiKeyConfiguration : IEntityTypeConfiguration<ReaderApiKey>
{
    public void Configure(EntityTypeBuilder<ReaderApiKey> builder)
    {
        builder.ToTable("reader_api_keys");

        // A reader has at most one key, so the reader id is the key. There is no foreign key to a room on purpose: a
        // reader exists apart from the room it is mounted at, if any.
        builder.HasKey(k => k.ReaderId).HasName(DbConstraints.ReaderApiKeyPrimaryKey);
        builder.Property(k => k.ReaderId)
            .HasConversion(readerId => readerId.Value, value => ReaderId.Create(value))
            .HasMaxLength(ReaderId.MaxLength)
            .ValueGeneratedNever();

        builder.Property(k => k.KeyHash).HasMaxLength(ReaderApiKey.KeyHashLength).IsRequired();

        // A request of a scanner is looked up by the hash of its key.
        builder.HasIndex(k => k.KeyHash).IsUnique();
    }
}
