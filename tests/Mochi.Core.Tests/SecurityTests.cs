using System.Net;
using Mochi.Core.Security;

namespace Mochi.Core.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void SecretBoxRoundTripsAndRejectsCorruptedData()
    {
        var box = new SecretBox();
        var protectedValue = box.Protect("sk-test-123456");
        Assert.NotEqual("sk-test-123456", protectedValue);
        Assert.True(box.TryUnprotect(protectedValue, out var plaintext, out var error));
        Assert.Equal("sk-test-123456", plaintext);
        Assert.Null(error);

        Assert.False(box.TryUnprotect("not-valid-base64!!!", out var bad, out var badError));
        Assert.Equal("", bad);
        Assert.NotNull(badError);
    }

    [Fact]
    public async Task PathGuardBlocksTraversalAndSymlinkEscapes()
    {
        using var root = new TempDir();
        var work = root.Child("work");
        var outside = root.Child("outside");
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(outside);
        var secretFile = Path.Combine(outside, "secret.txt");
        File.WriteAllText(secretFile, "secret");

        var guard = new PathGuard(work);
        Assert.True(guard.IsInsideAllowedRoots("a/b.txt"));
        Assert.False(guard.IsInsideAllowedRoots("../outside/secret.txt"));
        Assert.True(PathGuard.IsDiskRoot(Path.GetPathRoot(work)!));

        // 目录联接（junction）在 Windows 上无需管理员或开发者模式即可创建，稳定覆盖逃逸检测。
        var junctionPath = Path.Combine(work, "junction-out");
        var mklink = await Mochi.Core.Tools.ProcessExecutor.RunAsync("cmd.exe", ["/c", "mklink", "/J", junctionPath, outside], work, TimeSpan.FromSeconds(5));
        Assert.Equal(0, mklink.ExitCode);
        Assert.False(guard.IsInsideAllowedRoots(junctionPath));
        Assert.False(guard.IsInsideAllowedRoots(Path.Combine(junctionPath, "secret.txt")));
        Assert.True(PathGuard.IsLinkReparsePoint(junctionPath));
        Assert.False(PathGuard.IsLinkReparsePoint(work));
        Assert.False(PathGuard.IsLinkReparsePoint(secretFile));

        var linkPath = Path.Combine(work, "link.txt");
        try
        {
            File.CreateSymbolicLink(linkPath, secretFile);
            Assert.False(guard.IsInsideAllowedRoots(linkPath));
            Assert.True(PathGuard.IsLinkReparsePoint(linkPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 非开发者模式可能不允许创建文件符号链接，目录联接已覆盖重解析点校验。
        }
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("172.16.5.4", true)]
    [InlineData("192.168.1.10", true)]
    [InlineData("198.51.100.5", true)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fc00::1", true)]
    [InlineData("64:ff9b::1.2.3.4", true)]
    [InlineData("64:ff9b:1::1", true)]
    [InlineData("2002:c0a8:0101::", true)]
    [InlineData("2001:db8::1", true)]
    [InlineData("100::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("1.1.1.1", false)]
    public void NetworkGuardFiltersDisallowedAddresses(string ip, bool expectedBlocked)
    {
        var address = IPAddress.Parse(ip);
        Assert.Equal(expectedBlocked, NetworkGuard.IsDisallowedAddress(address));
    }

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("http://localhost:8080", true)]
    [InlineData("file:///c:/windows/win.ini", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void NetworkGuardAllowsOnlyHttpAndHttpsSchemes(string url, bool expected)
    {
        Assert.Equal(expected, NetworkGuard.IsHttpOrHttps(url, out _));
    }
}
