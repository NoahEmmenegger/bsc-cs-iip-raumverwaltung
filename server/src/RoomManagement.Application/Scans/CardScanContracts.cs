namespace RoomManagement.Application.Scans;

/// <summary>Sent by a room's NFC reader; <paramref name="CardId"/> is the id of the card that was held to it.</summary>
public sealed record CardScanRequest(string CardId);

public enum ScanDenialReason
{
    /// <summary>No user has this card.</summary>
    UserUnknown,

    UserInactive,

    /// <summary>The user has not defined a PIN yet (in the web interface), so there is nothing to ask for.</summary>
    PinNotSet,

    RoomInactive,
}

/// <summary>
/// Outcome of holding a card to a reader, shaped for the terminal: <see cref="Granted"/> means "go on and ask for the
/// PIN". It tells nothing about the user; their name comes with the PIN entry.
/// </summary>
public sealed record CardScanResult(bool Granted, ScanDenialReason? Reason, Guid RoomId)
{
    public static CardScanResult Grant(Guid roomId) => new(true, null, roomId);

    public static CardScanResult Deny(ScanDenialReason reason, Guid roomId) => new(false, reason, roomId);
}
