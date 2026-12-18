namespace RoomManagement.Application.Authentication;

/// <param name="PinHash">
/// The SHA-256 hash of <c>"{cardId}:{pin}"</c> (the card id as stored: lowercase) as 64 hexadecimal characters. The API
/// never sees the PIN itself; the terminal and the web interface build this hash the same way.
/// </param>
public sealed record SetPinRequest(string PinHash);
