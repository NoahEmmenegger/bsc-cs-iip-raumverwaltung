using RoomManagement.Application.Common;

namespace RoomManagement.Api.Authentication;

/// <summary>The logged-in user of the current request, for the activity log.</summary>
internal sealed class HttpCurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    public Guid? UserId => accessor.HttpContext?.User.GetActor()?.UserId;
}
