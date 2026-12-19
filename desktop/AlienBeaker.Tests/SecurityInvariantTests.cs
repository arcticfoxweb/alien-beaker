using System.Security;
using System.Text.RegularExpressions;
using AlienBeaker.Desktop.AI;
using AlienBeaker.Desktop.Backend;
using Xunit;

namespace AlienBeaker.Tests;

/// <summary>
/// Enforces Alien Browser's strict architectural security boundary:
///   1. ZERO network APIs anywhere in guest rendering, tabs, or backend host (`HttpClient` is strictly
///      confined to the isolated host-only `AI/AlienAiClient.cs`, which enforces loopback-only local AI
///      and pinned HTTPS+SHA256 model downloads).
///   2. ZERO runtime XAML loaders / raw sockets / OS shell execution anywhere in C# desktop code.
///   3. Real AlienBackendClient talks strictly over stdio pipes to compiled zero-libc desktopd and
///      rejects clearnet navigation fail-closed.
/// </summary>
public sealed class SecurityInvariantTests
{
    private static readonly (string Pattern, string Reason, string? AllowedSingleFile)[] ForbiddenApis =
    [
        (@"\bHttpClient\b", "HttpClient is strictly confined to AI/AlienAiClient.cs", "AI/AlienAiClient.cs"),
        (@"\bClientWebSocket\b", "ClientWebSocket is strictly confined to Nostr/NostrRelayBridge.cs", "Nostr/NostrRelayBridge.cs"),
        (@"\bWebClient\b", "Zero WebClient allowed in C# desktop shell", null),
        (@"\bHttpWebRequest\b", "Zero HttpWebRequest allowed in C# desktop shell", null),
        (@"\bSystem\.Net\.Sockets\b", "Zero raw sockets allowed in C# desktop shell", null),
        (@"\bTcpClient\b", "Zero raw TCP allowed in C# desktop shell", null),
        (@"\bUdpClient\b", "Zero raw UDP allowed in C# desktop shell", null),
        (@"\bAvaloniaRuntimeXamlLoader\b", "NEVER parse untrusted peer markup via AvaloniaRuntimeXamlLoader (RCE)", null),
        (@"\bAvaloniaXamlLoader\.Parse\b", "NEVER dynamically parse untrusted XAML strings (RCE)", null),
        (@"\bUseShellExecute\s*=\s*true\b", "Never invoke OS shell from desktop process host", null),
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
            var rel = Path.GetRelativePath(desktopDir, file).Replace('\\', '/');
            var text = File.ReadAllText(file);
            foreach (var (pattern, reason, allowedFile) in ForbiddenApis)
            {
                if (allowedFile is not null && string.Equals(rel, allowedFile, StringComparison.Ordinal)) continue;
                if (Regex.IsMatch(text, pattern))
                {
                    violations.Add($"{Path.GetRelativePath(root, file)} matched /{pattern}/ ({reason})");
                }
            }
        }

        Assert.True(violations.Count == 0, "Security invariant violations:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void AiClient_EnforcesLoopbackOnly_PinnedModelUrls_AndChatVsCodeParsing()
    {
        // Loopback local AI allowed
        AlienAiClient.EnsureLoopbackOnly("http://127.0.0.1:11434");
        AlienAiClient.EnsureLoopbackOnly("http://localhost:1234");
        // Non-loopback host in Local mode MUST be rejected fail-closed
        Assert.Throws<SecurityException>(() => AlienAiClient.EnsureLoopbackOnly("http://evil.example.com:11434"));
        Assert.Throws<SecurityException>(() => AlienAiClient.EnsureLoopbackOnly("http://192.168.1.5:11434"));

        // Pinned HTTPS release model download allowed; unpinned or HTTP rejected fail-closed
        AlienAiClient.EnsurePinnedModelUrl(ModelCatalog.BuiltInModels[0].DownloadUrl);
        Assert.Throws<SecurityException>(() => AlienAiClient.EnsurePinnedModelUrl("https://evil.example.com/model.gguf"));
        Assert.Throws<SecurityException>(() => AlienAiClient.EnsurePinnedModelUrl("http://github.com/arcticfoxweb/alien-browser/releases/download/v0.3.0/x.gguf"));

        // Conversational reply MUST NOT trigger code compile
        var chat = AlienAiClient.ParseAssistantReply("Hey! Ready to build a private app whenever you are.", "test");
        Assert.Null(chat.AlienCode);
        Assert.Contains("Ready to build", chat.ChatMessage);

        // Fenced alien block MUST extract code, canonicalize i64->i32 export ABI, & keep prose clean
        var build = AlienAiClient.ParseAssistantReply(
            "Built your timer app:\n\n```alien\n(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i64)) -> i64)\n(def main () -> i64 0)\n```", "test");
        Assert.Contains("(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)", build.AlienCode);
        Assert.Equal("Built your timer app:", build.ChatMessage);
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
        Assert.False(seed.Writable); // Welcome landing page MUST stay read-only so it never gets overwritten!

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
