using McOfflineLauncher.Models;
using McOfflineLauncher.Services;
using Xunit;

namespace McOfflineLauncher.Tests;

public sealed class JavaSelectorTests
{
    private static JavaInfo MakeJava(int major, string version, string path, bool is64Bit = true) => new()
    {
        MajorVersion = major,
        VersionString = version,
        JavaExePath = path,
        Is64Bit = is64Bit,
        Architecture = is64Bit ? "64位" : "32位"
    };

    [Fact]
    public void SelectBest_PrefersExact64BitMatch_AndPrefersJdkOverNestedJre()
    {
        var javas = new List<JavaInfo>
        {
            MakeJava(25, "25.0.5", @"C:\Java\jdk-25\bin\java.exe"),
            MakeJava(21, "21.0.13", @"C:\Java\jdk-21\bin\java.exe"),
            MakeJava(8, "1.8.0_512", @"C:\Java\jdk-8\jre\bin\java.exe"),
            MakeJava(8, "1.8.0_512", @"C:\Java\jdk-8\bin\java.exe"),
            MakeJava(17, "17.0.21", @"C:\Java\jdk-17-x86\bin\java.exe", is64Bit: false)
        };

        Assert.Equal(@"C:\Java\jdk-25\bin\java.exe", JavaSelector.SelectBest(javas, 25)?.JavaExePath);
        Assert.Equal(@"C:\Java\jdk-21\bin\java.exe", JavaSelector.SelectBest(javas, 21)?.JavaExePath);
        Assert.Equal(@"C:\Java\jdk-8\bin\java.exe", JavaSelector.SelectBest(javas, 8)?.JavaExePath);
        // For Java 17, only 32-bit Java 17 exists -> prefers closest higher 64-bit (Java 21)
        Assert.Equal(@"C:\Java\jdk-21\bin\java.exe", JavaSelector.SelectBest(javas, 17)?.JavaExePath);
    }

    [Fact]
    public void SelectBest_WhenRequiredIsHigherThanAllInstalled_PicksHighest64Bit()
    {
        var javas = new List<JavaInfo>
        {
            MakeJava(8, "1.8.0", @"C:\Java\jdk-8\bin\java.exe"),
            MakeJava(17, "17.0.21", @"C:\Java\jdk-17\bin\java.exe")
        };

        Assert.Equal(17, JavaSelector.SelectBest(javas, 21)?.MajorVersion);
    }

    [Fact]
    public void SelectBest_EmptyList_ReturnsNull()
    {
        Assert.Null(JavaSelector.SelectBest([], 21));
    }
}
