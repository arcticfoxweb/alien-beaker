using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.ViewModels;
using AlienBeaker.Desktop.Views;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace AlienBeaker.Tests;

/// <summary>
/// Full zero-mock Avalonia.Headless.XUnit E2E test suite booting the real Alien Browser MainWindow
/// wired directly over stdio JSON-RPC to the compiled zero-libc desktop daemon.
/// </summary>
public sealed class HeadlessE2ETests
{
    [AvaloniaFact]
    public async Task FullDesktopWorkflow_WelcomeLanding_BlockClearnet_Fork_AgentChat_TogglePixels_AndCaptureScreenshots()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        await using var backend = new AlienBackendClient(root);
        using var vm = new MainWindowViewModel(backend);
        var win = new MainWindow(vm);
        win.Show();

        try
        {
            // 1. Boot & open default forkable Welcome landing page (.b32.i2p)
            await vm.InitializeAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(vm.ActiveTab);
            var seedAddr = vm.ActiveTab!.DriveAddr;
            Assert.EndsWith(".b32.i2p", seedAddr);
            Assert.Equal(60, seedAddr.Length);
            Assert.Contains("Welcome to Alien Browser", vm.ActiveTab.Aml);
            Assert.Contains("127.0.0.1:7656", vm.I2pStatusText);
            Assert.True(vm.IsAgentTabActive);
            Assert.Single(vm.ChatMessages);

            // Capture screenshot #1: First-launch Welcome Landing Page + Cursor-style Agent Chat!
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using (var welcomeFrame = win.CaptureRenderedFrame())
            {
                Assert.NotNull(welcomeFrame);
                var welcomePath = Path.Combine(root, "build", "desktop_welcome.png");
                welcomeFrame!.Save(welcomePath);
                Assert.True(new FileInfo(welcomePath).Length > 5_000);
            }

            // 2. Test interactive button inside the Welcome landing page WASM app!
            await vm.DispatchWasmEventAsync("btn:Inspect 3 Sandbox Capabilities");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Active Sandbox Capabilities (3 ONLY)", vm.ActiveTab.Aml);

            // 3. Clearnet URL MUST be rejected fail-closed with explicit security banner
            await vm.NavigateAsync("https://example.com");
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasBanner);
            Assert.Contains("CLEARNET BLOCKED", vm.BannerText);

            // 4. Return to Welcome page, Fork into a writable local app, then use Agent Chat!
            await vm.NavigateAsync(seedAddr, "return-to-welcome");
            Assert.False(vm.HasBanner);

            await vm.ForkActiveDriveAsync("shadow_chat_ui", "headless-e2e-fork-key");
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(vm.ActiveTab);
            var forkAddr = vm.ActiveTab!.DriveAddr;
            Assert.NotEqual(seedAddr, forkAddr);
            Assert.EndsWith(".b32.i2p", forkAddr);
            Assert.True(vm.ActiveTab.Writable);
            Assert.True(vm.Tabs.Count >= 2);

            // 5. Cursor-style Agent Chat: Explain + Dark I2P Chat mutation -> real wasm32 compile -> live repaint!
            await vm.SendAgentChatAsync("Explain this app");
            await vm.SendAgentChatAsync("Build a dark theme encrypted i2p chat");
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.HasBanner, $"Unexpected error banner: {vm.BannerText}");
            Assert.Equal(2, vm.ActiveTab.Gen);
            Assert.True(vm.ActiveTab.WasmBytes > 15_000);
            Assert.Equal("dark-encrypted-chat", vm.ActiveTab.Template);
            Assert.Contains("CAP-I2P-MSG", vm.ActiveTab.Aml);
            Assert.Contains("Send Encrypted .b32.i2p DM", vm.ActiveTab.Aml);
            Assert.True(vm.ChatMessages.Count >= 5);

            // Verify real AOSOPFS1 crash-atomic persistence on disk
            var seededDir = Path.Combine(root, "build", "desktop_seed", forkAddr);
            Assert.True(Directory.Exists(seededDir), $"Expected AOSOPFS1 seed directory: {seededDir}");
            Assert.True(Directory.GetFiles(seededDir).Length >= 1);

            // Verify native Avalonia controls rendered the mutated dark chat app & interactive WASM button works
            var viewport = win.FindControl<ContentControl>("AppViewport");
            Assert.NotNull(viewport);
            var guestBtn = viewport!.GetVisualDescendants().OfType<Button>().Single();
            Assert.Equal("Send Encrypted .b32.i2p DM", guestBtn.Content);

            await vm.DispatchWasmEventAsync((string)guestBtn.Tag!);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("btn:Send Encrypted .b32.i2p DM", vm.ActiveTab.Aml);

            // Capture screenshot #2: Post-Agent-Chat mutated Dark I2P Chat + full Cursor chat history!
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using (var frame = win.CaptureRenderedFrame())
            {
                Assert.NotNull(frame);
                var previewPath = Path.Combine(root, "build", "desktop_preview.png");
                frame!.Save(previewPath);
                Assert.True(new FileInfo(previewPath).Length > 5_000);
            }

            // 6. Toggle live to Alien BrowserShell PNG pixel-blit mode & verify Image control renders
            vm.UsePixelMode = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("View: Alien Pixels", vm.RenderModeButtonLabel);
            Assert.Single(viewport.GetVisualDescendants().OfType<Image>());

            // 7. Switch to Source (.aln) tab & verify broken .aln catches compiler error cleanly
            vm.UsePixelMode = false;
            vm.SidebarTabIndex = 1;
            Assert.True(vm.IsSourceTabActive);
            vm.SourceAlnText = "(def broken () -> i64 undefined_xyz)";
            await vm.HotReloadSourceAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasBanner);
            Assert.Contains("undefined_xyz", vm.BannerText);

            // 8. Switch to MCP Setup tab
            vm.SidebarTabIndex = 2;
            Assert.True(vm.IsMcpTabActive);
            Assert.Contains("alien-browser-mcp", vm.McpConfigSnippet);
        }
        finally
        {
            win.Close();
        }
    }
}
