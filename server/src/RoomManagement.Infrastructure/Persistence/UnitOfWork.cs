using Microsoft.EntityFrameworkCore;
using Npgsql;
using RoomManagement.Application.Common;

namespace RoomManagement.Infrastructure.Persistence;

internal sealed class UnitOfWork(AppDbContext db, IClock clock, ICurrentActor currentActor) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken, Guid? verifiedActorUserId = null)
    {
        try
        {
            // In the same save, so the log and the change it describes stand or fall together.
            ActivityRecorder.Record(db, clock.UtcNow, verifiedActorUserId ?? currentActor.UserId);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // The row was changed (or removed) by another request after it was loaded; see OneTimeCodeConfiguration.
            throw new DataConflictException(
                "concurrent_update", "The data was changed by another request at the same time.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: DbConstraints.InvoiceBookingForeignKey,
        })
        {
            // An invoice is a record of money, so the booking behind it is kept.
            throw new DataConflictException(
                "booking_invoiced", "This booking has an invoice and cannot be deleted.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation,
        } postgresException)
        {
            throw ToConflict(postgresException, ex);
        }
    }

    private static DataConflictException ToConflict(PostgresException postgresException, Exception inner) =>
        postgresException.ConstraintName switch
        {
            DbConstraints.UserEmailUnique => new("user_email_taken", "A user with this email already exists.", inner),
            DbConstraints.UserCardUnique => new("card_in_use", "This card is already assigned to another user.", inner),
            DbConstraints.RoomNameUnique => new("room_name_taken", "A room with this name already exists.", inner),
            DbConstraints.RoomReaderUnique => new("reader_in_use", "This reader is already assigned to another room.", inner),
            DbConstraints.InvoiceBookingUnique => new("invoice_exists", "This booking has already been invoiced.", inner),
            DbConstraints.BookingNoOverlap => new("booking_overlap", "The room is already booked during this time.", inner),
            DbConstraints.OneTimeCodeUserUnique => new(
                "concurrent_update", "Another code was issued for this user at the same time.", inner),
            DbConstraints.UserPinPrimaryKey => new(
                "concurrent_update", "Another PIN was defined for this user at the same time.", inner),
            DbConstraints.UserCredentialPrimaryKey => new(
                "concurrent_update", "Another password was defined for this user at the same time.", inner),
            DbConstraints.ReaderApiKeyPrimaryKey => new(
                "concurrent_update", "Another API key was created for this reader at the same time.", inner),
            _ => new("data_conflict", "The change conflicts with existing data.", inner),
        };
}
