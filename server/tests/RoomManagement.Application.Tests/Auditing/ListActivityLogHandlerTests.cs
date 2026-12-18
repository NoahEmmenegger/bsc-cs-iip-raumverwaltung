using RoomManagement.Application.Auditing;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Auditing;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Auditing;

public class ListActivityLogHandlerTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeActivityLogRepository _log = new();

    private ListActivityLogHandler Handler() => new(_log, new ListActivityLogQueryValidator());

    private static readonly Actor Manager = new(Guid.NewGuid(), UserRole.FacilityManager);

    private ActivityLogEntry Add(int minute, string action, string type, string id, Guid? actor = null)
    {
        var entry = ActivityLogEntry.Create(T0.AddMinutes(minute), actor, action, type, id);
        _log.Items.Add(entry);
        return entry;
    }

    [Fact]
    public async Task List_ForAnAdmin_ReturnsTheNewestFirst()
    {
        var older = Add(0, "booking.created", "Booking", "1");
        var newer = Add(5, "booking.cancelled", "Booking", "1");

        var result = await Handler().HandleAsync(new ListActivityLogQuery(), TestActors.Admin, Ct);

        Assert.Equal([newer.Id, older.Id], result.Value.Select(e => e.Id));
    }

    [Fact]
    public async Task List_ForAFacilityManager_IsForbidden()
    {
        var result = await Handler().HandleAsync(new ListActivityLogQuery(), Manager, Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }

    [Fact]
    public async Task List_WithoutALogin_NeedsOne()
    {
        var result = await Handler().HandleAsync(new ListActivityLogQuery(), null, Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
    }

    [Fact]
    public async Task List_FiltersByEntityTypeIgnoringCase_Entity_Actor_AndTime()
    {
        var actor = Guid.NewGuid();
        Add(0, "booking.created", "Booking", "1");
        var wanted = Add(10, "invoice.paid", "Invoice", "7", actor);
        Add(20, "invoice.paid", "Invoice", "8");

        var byType = await Handler().HandleAsync(new ListActivityLogQuery(EntityType: "invoice"), TestActors.Admin, Ct);
        var byEntity = await Handler().HandleAsync(new ListActivityLogQuery(EntityId: "7"), TestActors.Admin, Ct);
        var byActor = await Handler().HandleAsync(new ListActivityLogQuery(ActorUserId: actor), TestActors.Admin, Ct);
        var byTime = await Handler().HandleAsync(
            new ListActivityLogQuery(From: T0.AddMinutes(5), To: T0.AddMinutes(15)), TestActors.Admin, Ct);

        Assert.Equal(2, byType.Value.Count);
        Assert.Equal(wanted.Id, Assert.Single(byEntity.Value).Id);
        Assert.Equal(wanted.Id, Assert.Single(byActor.Value).Id);
        Assert.Equal(wanted.Id, Assert.Single(byTime.Value).Id);
    }

    [Fact]
    public async Task List_BlankFilters_AreIgnored()
    {
        Add(0, "booking.created", "Booking", "1");

        var result = await Handler().HandleAsync(new ListActivityLogQuery(EntityType: " ", EntityId: ""), TestActors.Admin, Ct);

        Assert.Single(result.Value);
    }

    [Fact]
    public async Task List_StopsAtTheLimit_AndAssumesADefault()
    {
        for (var i = 0; i < ListActivityLogQuery.DefaultLimit + 5; i++)
            Add(i, "booking.created", "Booking", i.ToString());

        var limited = await Handler().HandleAsync(new ListActivityLogQuery(Limit: 3), TestActors.Admin, Ct);
        var byDefault = await Handler().HandleAsync(new ListActivityLogQuery(), TestActors.Admin, Ct);

        Assert.Equal(3, limited.Value.Count);
        Assert.Equal(ListActivityLogQuery.DefaultLimit, byDefault.Value.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(ListActivityLogQuery.MaxLimit + 1)]
    public async Task List_LimitOutOfRange_IsAValidationError(int limit)
    {
        var result = await Handler().HandleAsync(new ListActivityLogQuery(Limit: limit), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    [Fact]
    public async Task List_ToBeforeFrom_IsAValidationError()
    {
        var result = await Handler().HandleAsync(new ListActivityLogQuery(From: T0, To: T0.AddMinutes(-1)), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }
}
