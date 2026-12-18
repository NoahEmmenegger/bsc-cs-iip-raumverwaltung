namespace RoomManagement.Api.Authentication;

/// <summary>Reads <c>Authorization: Bearer …</c>, with which a room's scanner sends its API key.</summary>
internal static class BearerToken
{
    private const string Scheme = "Bearer";

    /// <summary>The token of a bearer authorization (empty if it names none), or null if the request has no such header.</summary>
    public static string? From(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            return null;
        if (header.Length > Scheme.Length && header[Scheme.Length] != ' ')
            return null;

        return header[Scheme.Length..].Trim();
    }
}
