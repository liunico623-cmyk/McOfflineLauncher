using System.Security.Cryptography;
using System.Text;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class OfflineUuidGeneratorTests
{
    [Fact]
    public void Generate_KnownUsernameNotch_MatchesJavaUuidV3ByteOrder()
    {
        // Standard Minecraft offline UUID for "Notch":
        // MD5("OfflinePlayer:Notch") with version=3 & RFC4122 variant -> b50ad385-829d-3141-a216-7e7d7539ba7f
        string uuid = OfflineUuidGenerator.Generate("Notch");

        Assert.Equal(32, uuid.Length);
        Assert.DoesNotContain("-", uuid);
        Assert.Equal("b50ad385829d3141a2167e7d7539ba7f", uuid);
    }

    [Fact]
    public void Generate_SetsVersion3AndRfc4122Variant_WithoutGuidEndianSwap()
    {
        string name = "测试玩家_Steve123";
        string uuid = OfflineUuidGenerator.Generate(name);

        Assert.Equal(32, uuid.Length);
        Assert.Equal('3', uuid[12]); // Version 3 nibble
        Assert.Contains(uuid[16], new[] { '8', '9', 'a', 'b' }); // RFC 4122 variant nibble

        // Verify byte-by-byte order differs from System.Guid(byte[]) endianness swap
        byte[] raw = MD5.HashData(Encoding.UTF8.GetBytes($"OfflinePlayer:{name}"));
        raw[6] = (byte)((raw[6] & 0x0F) | 0x30);
        raw[8] = (byte)((raw[8] & 0x3F) | 0x80);

        string wrongGuidHex = new Guid(raw).ToString("N");
        Assert.NotEqual(wrongGuidHex, uuid);
        Assert.Equal(Convert.ToHexString(raw).ToLowerInvariant(), uuid);
    }

    [Fact]
    public void Generate_EmptyName_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => OfflineUuidGenerator.Generate("   "));
    }
}
