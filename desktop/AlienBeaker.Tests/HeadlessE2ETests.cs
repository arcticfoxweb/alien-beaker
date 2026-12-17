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
/// Full zero-mock Avalonia.Headless.XUnit E2E test suite booting the real MainWindow
/// wired directly over stdio JSON-RPC to the compiled zero-libc `build/alien-beaker-desktopd` binary.
/// </summary>
public sealed class HeadlessE2ETests
{
    [AvaloniaFact]
    public async Task FullDesktopWorkflow_Open_BlockClearnet_Fork_PromptMutate_TogglePixels_AndCaptureScreenshot()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        await using var backend = new AlienBackendClient(root);
        using var vm = new MainWindowViewModel(backend);
        var win = new MainWindow(vm);
        win.Show();

        try
        {
            // 1. Boot & open default seeded .b32.i2p drive
            await vm.InitializeAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(vm.ActiveTab);
            var seedAddr = vm.ActiveTab!.DriveAddr;
            Assert.EndsWith(".b32.i2p", seedAddr);
            Assert.Equal(60, seedAddr.Length);
            Assert.Contains("Alien-Beaker WASM", vm.ActiveTab.Aml);
            Assert.Contains("127.0.0.1:7656", vm.I2pStatusText);

            // 2. Clearnet URL MUST be rejected fail-closed with explicit security banner
            await vm.NavigateAsync("https://example.com");
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasBanner);
            Assert.Contains("CLEARNET BLOCKED", vm.BannerText);

            // 3. Re-open seed drive, then Fork into a fresh writable local .b32.i2p drive
            await vm.NavigateAsync(seedAddr, "return-to-seed");
            Assert.False(vm.HasBanner);

            await vm.ForkActiveDriveAsync("shadow_chat_ui", "headless-e2e-fork-key");
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(vm.ActiveTab);
            var forkAddr = vm.ActiveTab!.DriveAddr;
            Assert.NotEqual(seedAddr, forkAddr);
            Assert.EndsWith(".b32.i2p", forkAddr);
            Assert.True(vm.ActiveTab.Writable);
            Assert.True(vm.Tabs.Count >= 2);

            // 4. Vibe-Prompt mutation via pure-Alien offline Q8_0+LoRA -> real wasm32 compile -> live repaint!
            vm.VibePromptText = "Build a dark theme encrypted i2p chat";
            await vm.PromptMutateAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.HasBanner, $"Unexpected error banner: {vm.BannerText}");
            Assert.Equal(2, vm.ActiveTab.Gen);
            Assert.True(vm.ActiveTab.WasmBytes > 15_000);
            Assert.Equal("dark-encrypted-chat", vm.ActiveTab.Template);
            Assert.Contains("CAP-I2P-MSG", vm.ActiveTab.Aml);
            Assert.Contains("Send Encrypted .b32.i2p DM", vm.ActiveTab.Aml);

            // Verify real AOSOPFS1 crash-atomic persistence on disk
            var seededDir = Path.Combine(root, "build", "desktop_seed", forkAddr);
            Assert.True(Directory.Exists(seededDir), $"Expected AOSOPFS1 seed directory: {seededDir}");
            Assert.True(Directory.GetFiles(seededDir).Length >= 1);

            // 5. Verify native Avalonia controls rendered the mutated dark chat app & interactive WASM button works
            var viewport = win.FindControl<ContentControl>("AppViewport");
            Assert.NotNull(viewport);
            var renderedTexts = viewport!.GetVisualDescendants()
                .OfType<SelectableTextBlock>()
                .Select(t => t.Text ?? string.Empty)
                .ToList();
            Assert.Contains(renderedTexts, t => t.Contains("CAP-I2P-MSG"));

            var guestBtn = viewport.GetVisualDescendants().OfType<Button>().Single();
            Assert.Equal("Send Encrypted .b32.i2p DM", guestBtn.Content);

            // Round-trip interactive button event directly into zero-import Alien WASM
            await vm.DispatchWasmEventAsync((string)guestBtn.Tag!);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("btn:Send Encrypted .b32.i2p DM", vm.ActiveTab.Aml);

            // 6. Capture REAL headless Avalonia Skia window screenshot -> build/desktop_preview.png
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using var frame = win.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var previewPath = Path.Combine(root, "build", "desktop_preview.png");
            frame!.Save(previewPath);
            var previewInfo = new FileInfo(previewPath);
            Assert.True(previewInfo.Exists && previewInfo.Length > 5_000,
                $"Expected >5 KB desktop preview PNG, got {previewInfo.Length} B");

            // 7. Toggle live to Alien BrowserShell PNG pixel-blit mode & verify Image control renders
            vm.UsePixelMode = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("View: Alien Pixels", vm.RenderModeButtonLabel);
            Assert.Single(viewport.GetVisualDescendants().OfType<Image>());

            // 8. Verify broken .aln source edit catches compiler error cleanly without crashing browser
            vm.UsePixelMode = false;
            vm.SourceAlnText = "(def broken () -> i64 undefined_xyz)";
            await vm.HotReloadSourceAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasBanner);
            Assert.Contains("undefined_xyz", vm.BannerText);
        }
        finally
        {
            win.Close();
        }
    }
}
