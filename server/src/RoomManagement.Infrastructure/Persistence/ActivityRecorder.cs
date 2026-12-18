using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using RoomManagement.Domain.Auditing;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Infrastructure.Persistence;

/// <summary>
/// Writes the activity log. It looks at what is about to be saved and adds an entry for every relevant change of a
/// booking, an invoice, a room or a user. Because it works on the changes themselves, in the same transaction, no
/// handler can change one of these and forget the log, and an entry exists only if the change was really saved.
/// </summary>
/// <remarks>Passwords, PINs, sessions, one-time codes and API keys are not logged: they are secrets, not activity.</remarks>
internal static class ActivityRecorder
{
    public static void Record(AppDbContext db, DateTimeOffset now, Guid? actorUserId)
    {
        // Entries() detects the changes first; the list is copied because adding log entries changes the tracker.
        var entries = db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        foreach (var entry in entries)
        {
            foreach (var (action, entityType, entityId, details) in Describe(entry))
                db.ActivityLog.Add(ActivityLogEntry.Create(now, actorUserId, action, entityType, entityId, details));
        }
    }

    private static IEnumerable<(string Action, string EntityType, string EntityId, string? Details)> Describe(EntityEntry entry) =>
        entry.Entity switch
        {
            Booking booking => DescribeBooking(entry, booking),
            Invoice invoice => DescribeInvoice(entry, invoice),
            Room room => DescribeRoom(entry, room),
            User user => DescribeUser(entry, user),
            _ => [],
        };

    private static IEnumerable<(string, string, string, string?)> DescribeBooking(EntityEntry entry, Booking booking)
    {
        const string type = nameof(Booking);
        var id = booking.Id.ToString();
        var who = $"room {booking.RoomId}, user {booking.UserId}";

        switch (entry.State)
        {
            case EntityState.Added:
                yield return ("booking.created", type, id, $"{who}, {Time(booking.Start)} to {Time(booking.End)}");
                break;
            case EntityState.Deleted:
                yield return ("booking.deleted", type, id, $"{who}, status {booking.Status}");
                break;
            case EntityState.Modified:
                var status = entry.Property(nameof(Booking.Status));
                if (status.IsModified && !Equals(status.OriginalValue, status.CurrentValue))
                {
                    var action = booking.Status switch
                    {
                        BookingStatus.CheckedIn => "booking.checked_in",
                        BookingStatus.CheckedOut => "booking.checked_out",
                        BookingStatus.Cancelled => "booking.cancelled",
                        _ => "booking.status_changed",
                    };
                    var end = entry.Property(nameof(Booking.End));
                    var endNote = end.IsModified && !Equals(end.OriginalValue, end.CurrentValue)
                        ? $", end moved from {Time((DateTimeOffset)end.OriginalValue!)} to {Time(booking.End)}"
                        : "";
                    yield return (action, type, id, $"{who}, {status.OriginalValue} to {status.CurrentValue}{endNote}");
                }

                break;
        }
    }

    private static IEnumerable<(string, string, string, string?)> DescribeInvoice(EntityEntry entry, Invoice invoice)
    {
        const string type = nameof(Invoice);
        var id = invoice.Id.ToString();

        if (entry.State == EntityState.Added)
        {
            yield return ("invoice.issued", type, id,
                $"{invoice.Number}, {invoice.Currency} {invoice.Amount:0.00}, booking {invoice.BookingId}, user {invoice.UserId}");
        }
        else if (entry.State == EntityState.Modified)
        {
            var status = entry.Property(nameof(Invoice.Status));
            if (status.IsModified && !Equals(status.OriginalValue, status.CurrentValue))
            {
                var action = invoice.Status switch
                {
                    PaymentStatus.Paid => "invoice.paid",
                    PaymentStatus.Cancelled => "invoice.cancelled",
                    PaymentStatus.Open => "invoice.reopened",
                    _ => "invoice.status_changed",
                };
                yield return (action, type, id, $"{invoice.Number}, {status.OriginalValue} to {status.CurrentValue}");
            }
        }
    }

    private static IEnumerable<(string, string, string, string?)> DescribeRoom(EntityEntry entry, Room room)
    {
        const string type = nameof(Room);
        var id = room.Id.ToString();

        if (entry.State == EntityState.Added)
        {
            yield return ("room.created", type, id, $"{room.Name}, {room.Building}");
            yield break;
        }

        if (entry.State != EntityState.Modified)
            yield break;

        var any = false;
        var active = entry.Property(nameof(Room.IsActive));
        if (Changed(active))
        {
            any = true;
            yield return (room.IsActive ? "room.activated" : "room.deactivated", type, id, room.Name);
        }

        var rate = entry.Property(nameof(Room.HourlyRate));
        if (Changed(rate))
        {
            any = true;
            yield return ("room.rate_changed", type, id, $"{room.Name}, CHF/h {rate.OriginalValue:0.00} to {room.HourlyRate:0.00}");
        }

        var reader = entry.Property(nameof(Room.ReaderId));
        if (Changed(reader))
        {
            any = true;
            yield return ("room.reader_changed", type, id,
                $"{room.Name}, reader {reader.OriginalValue ?? "none"} to {reader.CurrentValue ?? "none"}");
        }

        if (!any)
            yield return ("room.updated", type, id, room.Name);
    }

    private static IEnumerable<(string, string, string, string?)> DescribeUser(EntityEntry entry, User user)
    {
        const string type = nameof(User);
        var id = user.Id.ToString();

        if (entry.State == EntityState.Added)
        {
            yield return ("user.created", type, id, $"{user.Email}, {user.Role}");
            yield break;
        }

        if (entry.State != EntityState.Modified)
            yield break;

        var active = entry.Property(nameof(User.IsActive));
        if (Changed(active))
            yield return (user.IsActive ? "user.activated" : "user.deactivated", type, id, user.Email);

        var role = entry.Property(nameof(User.Role));
        if (Changed(role))
            yield return ("user.role_changed", type, id, $"{user.Email}, {role.OriginalValue} to {role.CurrentValue}");

        // The card number itself is not written to the log.
        var card = entry.Property(nameof(User.CardId));
        if (Changed(card))
            yield return (card.CurrentValue is null ? "user.card_removed" : "user.card_assigned", type, id, user.Email);
    }

    private static bool Changed(PropertyEntry property) =>
        property.IsModified && !Equals(property.OriginalValue, property.CurrentValue);

    private static string Time(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'");
}
