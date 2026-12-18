namespace RoomManagement.Application.Common;

/// <summary>Who is doing the work that is being saved right now, for the activity log.</summary>
public interface ICurrentActor
{
    /// <summary>The logged-in user of the current request; null if there is none, as at a room's terminal or in a background job.</summary>
    Guid? UserId { get; }
}
