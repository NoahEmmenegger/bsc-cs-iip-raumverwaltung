using System.Security.Cryptography;
using System.Text;

namespace RoomManagement.Application.Tests;

/// <summary>What a terminal does with a PIN. The API never does this: it only ever sees the hash.</summary>
public static class TestPin
{
    /// <summary>The hash a terminal sends: SHA-256 of <c>"{cardId}:{pin}"</c> in lowercase hexadecimal.</summary>
    public static string Hash(string cardId, string pin) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{cardId}:{pin}")));
}
