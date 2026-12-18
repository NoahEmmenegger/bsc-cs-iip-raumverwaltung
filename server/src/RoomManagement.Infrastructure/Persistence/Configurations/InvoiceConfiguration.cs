using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence.Configurations;

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("invoices", t =>
        {
            t.HasCheckConstraint("ck_invoices_amount_not_negative", "amount >= 0");
            t.HasCheckConstraint("ck_invoices_period_ends_after_start", "period_end > period_start");
            t.HasCheckConstraint("ck_invoices_vat_rate_range", "vat_rate >= 0 AND vat_rate <= 100");
        });

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.Number).HasMaxLength(30).IsRequired();
        builder.Property(i => i.Currency).HasMaxLength(3).IsRequired();
        builder.Property(i => i.HourlyRate).HasPrecision(10, 2);
        builder.Property(i => i.Amount).HasPrecision(12, 2);
        builder.Property(i => i.VatRate).HasPrecision(5, 2);
        builder.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);

        // An invoice is a record of money; the booking, room and user it is about cannot be removed from under it.
        builder.HasOne<Booking>().WithMany().HasForeignKey(i => i.BookingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Room>().WithMany().HasForeignKey(i => i.RoomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Restrict);

        // One invoice per booking, however many requests ask for it at once.
        builder.HasIndex(i => i.BookingId).IsUnique().HasDatabaseName(DbConstraints.InvoiceBookingUnique);
        builder.HasIndex(i => i.Number).IsUnique();
        builder.HasIndex(i => i.Sequence).IsUnique();
        builder.HasIndex(i => new { i.UserId, i.IssuedAt });
    }
}
