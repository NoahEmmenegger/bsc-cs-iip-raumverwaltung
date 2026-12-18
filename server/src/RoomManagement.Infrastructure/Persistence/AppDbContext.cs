using Microsoft.EntityFrameworkCore;
using RoomManagement.Domain.Auditing;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    /// <summary>The database sequence that numbers the invoices one after the other.</summary>
    public const string InvoiceSequence = "invoice_number_seq";

    public DbSet<User> Users => Set<User>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<OneTimeCode> OneTimeCodes => Set<OneTimeCode>();
    public DbSet<UserPin> UserPins => Set<UserPin>();
    public DbSet<UserCredential> UserCredentials => Set<UserCredential>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<ReaderApiKey> ReaderApiKeys => Set<ReaderApiKey>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<ActivityLogEntry> ActivityLog => Set<ActivityLogEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The overlap constraint on bookings needs "=" on uuid columns inside a GiST index.
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.HasSequence<long>(InvoiceSequence);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
