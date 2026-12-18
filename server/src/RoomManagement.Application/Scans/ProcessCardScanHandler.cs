using FluentValidation;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Scans;

/// <summary>
/// Handles a card being held to a room's reader. Only the card is identified: the room comes from the reader, the user
/// from the card id, and the answer says whether the terminal can go on and ask for the PIN. Nothing is checked in or
/// changed here; that follows after the PIN.
/// </summary>
public sealed class ProcessCardScanHandler(
    IRoomRepository rooms,
    IUserRepository users,
    IUserPinRepository pins,
    IValidator<CardScanRequest> validator)
{
    /// <returns>
    /// A validation error if the card id is malformed, a failed result (not found) if no room has this reader,
    /// otherwise a granted or denied <see cref="CardScanResult"/>.
    /// </returns>
    public async Task<Result<CardScanResult>> HandleAsync(
        string? readerId, CardScanRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        if (!ReaderId.TryCreate(readerId, out var id, out _))
            return RoomErrors.ReaderNotFound(readerId);

        var room = await rooms.GetByReaderIdAsync(id, cancellationToken);
        if (room is null)
            return RoomErrors.ReaderNotFound(readerId);
        if (!room.IsActive)
            return CardScanResult.Deny(ScanDenialReason.RoomInactive, room.Id);

        var user = await users.GetByCardIdAsync(CardId.Create(request.CardId), cancellationToken);
        if (user is null)
            return CardScanResult.Deny(ScanDenialReason.UserUnknown, room.Id);
        if (!user.IsActive)
            return CardScanResult.Deny(ScanDenialReason.UserInactive, room.Id);

        if (await pins.GetByUserIdAsync(user.Id, cancellationToken) is null)
            return CardScanResult.Deny(ScanDenialReason.PinNotSet, room.Id);

        return CardScanResult.Grant(room.Id);
    }
}
