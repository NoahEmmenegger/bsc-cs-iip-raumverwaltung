namespace RoomManagement.Domain.Users;

public enum UserRole
{
    Member = 0,
    Admin = 1,

    /// <summary>Manages the rooms and their readers and looks after everyone's bookings.</summary>
    FacilityManager = 2,
}
