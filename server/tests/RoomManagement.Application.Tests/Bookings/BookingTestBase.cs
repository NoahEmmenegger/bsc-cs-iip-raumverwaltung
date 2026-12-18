using RoomManagement.Application.Authentication;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Bookings;

/// <summary>Shared fakes and seed helpers; xUnit creates a fresh instance for every test.</summary>
public abstract class BookingTestBase
{
    protected static readonly CancellationToken Ct = CancellationToken.None;
    protected static readonly DateTimeOffset Start = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    protected static readonly DateTimeOffset End = Start.AddHours(1);

    protected FakeRoomRepository Rooms { get; } = new();
    protected FakeUserRepository Users { get; } = new();
    protected FakeBookingRepository Bookings { get; } = new();
    protected FakeUserPinRepository Pins { get; } = new();
    protected FakeUserCredentialRepository Credentials { get; } = new();
    protected FakeSessionRepository Sessions { get; }
    protected FakeUnitOfWork UnitOfWork { get; } = new();
    protected FakeClock Clock { get; } = new(Start);

    /// <summary>The real hasher, with so few rounds that a test does not wait for it.</summary>
    protected Pbkdf2PasswordHasher Hasher { get; } = new(iterations: 10);

    protected BookingTestBase()
    {
        Sessions = new FakeSessionRepository(Users);
    }

    /// <summary>Signs and checks terminal tickets like the application does, with a key that is the same in every test.</summary>
    protected HmacTerminalTicketService Tickets { get; } = new(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());

    protected Room SeedRoom(string name = "H2.301", string? reader = "reader-1", bool active = true)
    {
        var room = Room.Create(name, "Campus Rotkreuz", 3, 24);
        if (reader is not null) room.AssignReader(ReaderId.Create(reader));
        if (!active) room.Deactivate();
        Rooms.Add(room);
        return room;
    }

    /// <summary>Seeds a user who holds a card, which is how a reader recognizes them; its id is random unless given.</summary>
    protected User SeedUser(
        string email = "jan@example.com", string displayName = "Jan", bool active = true, string? card = null)
    {
        var user = User.Create(email, displayName, UserRole.Member, Start);
        user.AssignCard(CardId.Create(card ?? $"card-{Guid.NewGuid():N}"));
        if (!active) user.Deactivate();
        Users.Add(user);
        return user;
    }

    /// <summary>Gives the user a PIN, as it is stored after they defined it (the user must hold a card).</summary>
    protected UserPin SeedPin(User user, string pin = "1234")
    {
        var userPin = UserPin.Create(user.Id, TestPin.Hash(user.CardId!.Value, pin), Start);
        Pins.Add(userPin);
        return userPin;
    }

    /// <summary>Gives the user a password, so that they can log in.</summary>
    protected UserCredential SeedCredential(User user, string password = "correct horse")
    {
        var credential = UserCredential.Create(user.Id, Hasher.Hash(password), Start);
        Credentials.Add(credential);
        return credential;
    }

    /// <summary>Seeds a <see cref="BookingStatus.Booked"/> booking; defaults to [<see cref="Start"/>, <see cref="End"/>).</summary>
    protected Booking SeedBooking(Room room, User user, DateTimeOffset? start = null, DateTimeOffset? end = null)
    {
        var booking = Booking.Create(room.Id, user.Id, start ?? Start, end ?? End);
        Bookings.Add(booking);
        return booking;
    }
}
