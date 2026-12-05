using System.Security.Cryptography;
using System.Text;

namespace McOfflineLauncher.Services;

public static class OfflineUuidGenerator
{
    /// <summary>
    /// Computes Minecraft offline player UUID (UUID v3 from MD5 of UTF-8 "OfflinePlayer:&lt;name&gt;")
    /// as a 32-character lowercase hexadecimal string without hyphens.
    /// Converts strictly in byte order without passing through System.Guid.
    /// </summary>
    public static string Generate(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName))
        {
            throw new ArgumentException("离线昵称不能为空。", nameof(playerName));
        }

        byte[] inputBytes = Encoding.UTF8.GetBytes($"OfflinePlayer:{playerName}");
        byte[] hash = MD5.HashData(inputBytes);

        // Set version to 3 (name-based MD5)
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        // Set variant to RFC 4122 (10xxxxxx)
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
