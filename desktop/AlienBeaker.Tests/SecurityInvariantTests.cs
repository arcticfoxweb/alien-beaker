using System.Text.RegularExpressions;
using AlienBeaker.Desktop.Backend;
using Xunit;

namespace AlienBeaker.Tests;

/// <summary>
/// Enforces Alien-Beaker's hard architectural security boundary:
///   1. ZERO clearnet / network APIs in C# desktop code (all networking stays inside Alien -> loopback i2pd)
///   2. ZERO runtime XAML loaders / dynamic reflection RCE surfaces in C# desktop code
///   3. Real AlienBackendClient communicates strictly over stdio pipes with build/alien-beaker-desktopd
/// </summary>
public sealed class SecurityInvariantTests
{
    private static readonly (string Pattern, string Reason)[] ForbiddenApis =
    [
        (@"\bHttpClient\b", "Zero clearnet networking allowed in C# desktop shell"),
        (@"\bWebClient\b", "Zero clearnet networking allowed in C# desktop shell"),
        (@"\bHttpWebRequest\b", "Zero clearnet networking allowed in C# desktop shell"),
        (@"\bSystem\.Net\.Sockets\b", "Zero raw sockets allowed in C# desktop shell"),
        (@"\bTcpClient\b", "Zero raw TCP allowed in C# desktop shell"),
        (@"\bUdpClient\b", "Zero raw UDP allowed in C# desktop shell"),
        (@"\bAvaloniaRuntimeXamlLoader\b", "NEVER parse untrusted peer markup via AvaloniaRuntimeXamlLoader (RCE)"),
        (@"\bAvaloniaXamlLoader\.Parse\b", "NEVER dynamically parse untrusted XAML strings (RCE)"),
        (@"\bUseShellExecute\s*=\s*true\b", "Never invoke OS shell from desktop process host"),
    ];

    internal static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ALIEN_PIN.txt")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Alien-Beaker repository root (ALIEN_PIN.txt).");
    }

    [Fact]
    public void DesktopSource_ContainsZeroForbiddenNetworkOrRuntimeXamlApis()
    {
        var root = FindRepoRoot();
        var desktopDir = Path.Combine(root, "desktop", "AlienBeaker.Desktop");
        Assert.True(Directory.Exists(desktopDir), $"Missing desktop source directory: {desktopDir}");

        var csFiles = Directory.GetFiles(desktopDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        Assert.NotEmpty(csFiles);

        var violations = new List<string>();
        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var (pattern, reason) in ForbiddenApis)
            {
                if (Regex.IsMatch(text, pattern))
                {
                    violations.Add($"{Path.GetRelativePath(root, file)} matched /{pattern}/ ({reason})");
                }
            }
        }

        Assert.True(violations.Count == 0, "Security invariant violations:\n" + string.Join("\n", violations));
    }

    [Fact]
    public async Task AlienBackendClient_TalksOverStdioToRealAlienDaemon_AndRejectsClearnet()
    {
        var root = FindRepoRoot();
        await using var client = new AlienBackendClient(root);
        client.Start();
        Assert.True(client.IsRunning);

        var drives = await client.ListDrivesAsync();
        Assert.True(drives.Ok);
        Assert.NotEmpty(drives.Drives);
        var seed = drives.Drives[0];
        Assert.EndsWith(".b32.i2p", seed.DriveAddr);
        Assert.Equal(60, seed.DriveAddr.Length);

        var status = await client.GetI2pStatusAsync();
        Assert.True(status.Ok);
        Assert.Equal("127.0.0.1", status.SamHost);
        Assert.Equal("DENIED", status.ClearnetPolicy);

        // Clearnet URL MUST be rejected fail-closed by the Alien backend
        var ex = await Assert.ThrowsAsync<BackendRpcException>(() => client.OpenDriveAsync("https://example.com"));
        Assert.Contains("ERR_CLEARNET_DENIED", ex.Message);

        // Valid .b32.i2p drive MUST run zero-import WASM & return valid AML + PNG
        var snap = await client.OpenDriveAsync(seed.DriveAddr, "csharp-security-smoke");
        Assert.True(snap.Ok);
        Assert.Contains("csharp-security-smoke", snap.Aml);
        Assert.True(snap.PngBytes > 200);
        Assert.StartsWith("iVBOR", snap.PngB64);
    }
}
