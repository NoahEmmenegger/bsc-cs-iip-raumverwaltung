namespace RoomManagement.Infrastructure.Persistence;

/// <summary>Names of the database constraints that back the uniqueness and overlap rules.</summary>
internal static class DbConstraints
{
    public const string UserEmailUnique = "ix_users_email";
    public const string UserCardUnique = "ix_users_card_id";
    public const string RoomNameUnique = "ix_rooms_name_lower";
    public const string RoomReaderUnique = "ix_rooms_reader_id";
    public const string BookingNoOverlap = "ex_bookings_room_no_overlap";
    public const string OneTimeCodeUserUnique = "ix_one_time_codes_user_id";
    public const string UserPinPrimaryKey = "pk_user_pins";
    public const string UserCredentialPrimaryKey = "pk_user_credentials";
    public const string SessionPrimaryKey = "pk_sessions";
    public const string ReaderApiKeyPrimaryKey = "pk_reader_api_keys";
    public const string InvoiceBookingUnique = "ix_invoices_booking_id";
    public const string InvoiceBookingForeignKey = "fk_invoices_bookings_booking_id";
}
