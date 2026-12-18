using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public class MigrationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task MigrateDatabase_OnAnEmptyDatabase_CreatesTheSchemaAndLogsNoWarningsOrErrors()
    {
        var logs = new List<LogEntry>();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(new ListLoggerProvider(logs)));
        services.AddInfrastructure(await postgres.CreateEmptyDatabaseAsync());
        await using var provider = services.BuildServiceProvider();

        await provider.MigrateDatabaseAsync();

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.Users.ToListAsync()); // the tables exist
        Assert.Empty(logs.Where(log => log.Level >= LogLevel.Warning).Select(log => log.ToString()));
    }

    [Fact]
    public async Task MigrateDatabase_RunTwice_ChangesNothing()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(await postgres.CreateEmptyDatabaseAsync());
        await using var provider = services.BuildServiceProvider();

        await provider.MigrateDatabaseAsync();
        await provider.MigrateDatabaseAsync();

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task UpgradingADatabaseWithUsers_KeepsThemWithoutACard()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(await postgres.CreateEmptyDatabaseAsync());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();

        // A deployment from before users had a card id already holds users.
        var migrations = db.Database.GetMigrations().ToList();
        var cardMigration = migrations.FindIndex(m => m.EndsWith("_AddUserCardId", StringComparison.Ordinal));
        Assert.True(cardMigration > 0, "The AddUserCardId migration is missing.");
        await migrator.MigrateAsync(migrations[cardMigration - 1]);
        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO users (id, email, display_name, role, is_active, created_at) VALUES ({userId}, 'jan@example.com', 'Jan', 'Admin', true, {DateTimeOffset.UtcNow})");

        await migrator.MigrateAsync();

        var user = await db.Users.AsNoTracking().SingleAsync();
        Assert.Equal(userId, user.Id);
        Assert.Equal("Jan", user.DisplayName);
        Assert.Equal(UserRole.Admin, user.Role);
        Assert.Null(user.CardId);
    }

    [Fact]
    public async Task UpgradingADatabaseWithBookings_KeepsThem_WithoutACheckOut()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(await postgres.CreateEmptyDatabaseAsync());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();

        // A deployment from before bookings could be checked out already holds a checked-in booking.
        var migrations = db.Database.GetMigrations().ToList();
        var pinMigration = migrations.FindIndex(m => m.EndsWith("_AddPinAndCheckOut", StringComparison.Ordinal));
        Assert.True(pinMigration > 0, "The AddPinAndCheckOut migration is missing.");
        await migrator.MigrateAsync(migrations[pinMigration - 1]);
        var (userId, roomId, bookingId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var start = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO users (id, email, display_name, role, is_active, created_at) VALUES ({userId}, 'jan@example.com', 'Jan', 'Admin', true, {start})");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO rooms (id, name, building, floor, capacity, reader_id, is_active) VALUES ({roomId}, 'H2.301', 'Campus', 3, 24, 'reader-1', true)");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO bookings (id, room_id, user_id, starts_at, ends_at, status, checked_in_at) VALUES ({bookingId}, {roomId}, {userId}, {start}, {start.AddHours(1)}, 'CheckedIn', {start})");

        await migrator.MigrateAsync();

        var booking = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal(bookingId, booking.Id);
        Assert.Equal(BookingStatus.CheckedIn, booking.Status);
        Assert.Equal(start, booking.CheckedInAt);
        Assert.Null(booking.CheckedOutAt);
        Assert.Empty(await db.UserPins.ToListAsync()); // the new table exists, and nobody has a PIN yet
    }

    [Fact]
    public async Task UpgradingADatabaseWithUsers_KeepsThem_WithoutAPasswordOrASession()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(await postgres.CreateEmptyDatabaseAsync());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var migrator = db.GetService<IMigrator>();

        // A deployment from before the web login already holds users, created with POST /users.
        var migrations = db.Database.GetMigrations().ToList();
        var loginMigration = migrations.FindIndex(m => m.EndsWith("_AddCredentialsAndSessions", StringComparison.Ordinal));
        Assert.True(loginMigration > 0, "The AddCredentialsAndSessions migration is missing.");
        await migrator.MigrateAsync(migrations[loginMigration - 1]);
        var userId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO users (id, email, display_name, role, is_active, created_at) VALUES ({userId}, 'admin@example.com', 'Admin', 'Admin', true, {DateTimeOffset.UtcNow})");

        await migrator.MigrateAsync();

        var user = await db.Users.AsNoTracking().SingleAsync();
        Assert.Equal(userId, user.Id);
        Assert.Equal(UserRole.Admin, user.Role);
        Assert.Empty(await db.UserCredentials.ToListAsync()); // the new tables exist, and nobody has a password yet
        Assert.Empty(await db.Sessions.ToListAsync());
    }

    private sealed record LogEntry(LogLevel Level, string Category, string Message)
    {
        public override string ToString() => $"{Level} {Category}: {Message}";
    }

    private sealed class ListLoggerProvider(List<LogEntry> entries) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, entries);

        public void Dispose()
        {
        }
    }

    private sealed class ListLogger(string category, List<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (entries)
                entries.Add(new LogEntry(logLevel, category, formatter(state, exception)));
        }
    }
}
