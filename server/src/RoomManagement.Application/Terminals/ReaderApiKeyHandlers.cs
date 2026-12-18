using RoomManagement.Application.Common;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Terminals;

/// <summary>A new API key of a scanner. The server cannot show it a second time.</summary>
public sealed record ReaderApiKeyDto(string ReaderId, string ApiKey, DateTimeOffset CreatedAt)
{
    public override string ToString() => $"ReaderApiKeyDto {{ ReaderId = {ReaderId}, ApiKey = *** }}";
}

internal static class ReaderApiKeyErrors
{
    public static Error InvalidKey() => Error.Unauthorized("invalid_api_key", "The API key is not valid.");

    public static Error NotOwnRoom() => Error.Forbidden("forbidden", "A scanner can only book its own room.");

    public static Error NotFound(string? readerId) =>
        Error.NotFound("api_key_not_found", $"Reader '{readerId}' has no API key.");
}

/// <summary>
/// Creates the API key of a scanner, replacing its previous one. The reader does not have to be assigned to a room
/// yet, so a scanner can be set up before it is mounted.
/// </summary>
public sealed class CreateReaderApiKeyHandler(IReaderApiKeyRepository apiKeys, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<ReaderApiKeyDto>> HandleAsync(string? readerId, CancellationToken cancellationToken)
    {
        if (!ReaderId.TryCreate(readerId, out var id, out var invalid))
            return Error.Validation(new Dictionary<string, string[]> { ["ReaderId"] = [invalid] });

        var now = clock.UtcNow;
        string key;
        var apiKey = await apiKeys.GetByReaderIdAsync(id, cancellationToken);
        if (apiKey is null)
        {
            apiKey = ReaderApiKey.Issue(id, now, out key);
            apiKeys.Add(apiKey);
        }
        else
        {
            apiKey.Renew(now, out key);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new ReaderApiKeyDto(id.Value, key, apiKey.CreatedAt);
    }
}

/// <summary>Removes the API key of a scanner, e.g. when the device is lost; it can no longer book.</summary>
public sealed class RemoveReaderApiKeyHandler(IReaderApiKeyRepository apiKeys, IUnitOfWork unitOfWork)
{
    public async Task<Result> HandleAsync(string? readerId, CancellationToken cancellationToken)
    {
        if (!ReaderId.TryCreate(readerId, out var id, out _)
            || await apiKeys.GetByReaderIdAsync(id, cancellationToken) is not { } apiKey)
            return ReaderApiKeyErrors.NotFound(readerId);

        apiKeys.Remove(apiKey);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}

/// <summary>Tells which scanner an API key belongs to.</summary>
public sealed class AuthenticateReaderHandler(IReaderApiKeyRepository apiKeys)
{
    public async Task<Result<ReaderId>> HandleAsync(string? key, CancellationToken cancellationToken)
    {
        if (!ReaderApiKey.IsWellFormedKey(key))
            return ReaderApiKeyErrors.InvalidKey();

        var apiKey = await apiKeys.GetByKeyHashAsync(ReaderApiKey.HashKey(key), cancellationToken);

        return apiKey is null ? ReaderApiKeyErrors.InvalidKey() : apiKey.ReaderId;
    }
}
