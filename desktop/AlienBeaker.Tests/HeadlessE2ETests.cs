using System.Diagnostics;
using System.Text;
using System.Text.Json;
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
            // 1. Boot & open default forkable Welcome landing page (.b32.i2p — read-only!)
            await vm.InitializeAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(vm.ActiveTab);
            var seedAddr = vm.ActiveTab!.DriveAddr;
            Assert.EndsWith(".b32.i2p", seedAddr);
            Assert.Equal(60, seedAddr.Length);
            Assert.False(vm.ActiveTab.Writable); // Welcome page MUST be read-only!
            Assert.Contains("Welcome to Alien Browser", vm.ActiveTab.Aml);
            Assert.Contains("I2P:", vm.I2pStatusText);
            Assert.Contains("127.0.0.1:7656", vm.I2pStatusTooltip);
            Assert.True(vm.IsAgentTabActive);
            Assert.Single(vm.ChatMessages);

            // Typing casual chat ("yo") with no model loaded MUST reply conversationally & NEVER overwrite Welcome!
            if (!vm.IsRealLlmReadyWithoutDownload)
            {
                await vm.SendAgentChatAsync("yo");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(seedAddr, vm.ActiveTab.DriveAddr);
                Assert.Contains("Welcome to Alien Browser", vm.ActiveTab.Aml);
                Assert.Equal(3, vm.ChatMessages.Count);
            }

            // Capture screenshot #1: First-launch Welcome Landing Page + Model Picker Ready!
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
            await vm.DispatchWasmEventAsync("btn:How Privacy Works");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("PRIVACY & SECURITY", vm.ActiveTab.Aml);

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

            // 5. Offline Quick Starter: Explain + Dark I2P Chat starter -> real wasm32 compile -> live repaint!
            await vm.SendAgentChatAsync("Explain this app");
            await vm.RunQuickStarterAsync("Build a dark theme encrypted i2p chat");
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.HasBanner, $"Unexpected error banner: {vm.BannerText}");
            Assert.Equal(2, vm.ActiveTab.Gen);
            Assert.True(vm.ActiveTab.WasmBytes > 15_000);
            Assert.Equal("dark-encrypted-chat", vm.ActiveTab.Template);
            Assert.Contains("CAP-I2P-MSG", vm.ActiveTab.Aml);
            Assert.Contains("Send Encrypted .b32.i2p DM", vm.ActiveTab.Aml);
            Assert.True(vm.ChatMessages.Count >= 5);

            // Verify real AOSOPFS1 crash-atomic persistence on shared build/drives/ directory
            var seededDir = Path.Combine(root, "build", "drives", forkAddr);
            Assert.True(Directory.Exists(seededDir), $"Expected AOSOPFS1 seed directory: {seededDir}");
            Assert.True(Directory.GetFiles(seededDir).Length >= 1);

            // Verify native Avalonia controls rendered the mutated dark chat app & interactive WASM button works
            var viewport = win.FindControl<ContentControl>("AppViewport");
            Assert.NotNull(viewport);
            var guestBtn = viewport!.GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, "Send Encrypted .b32.i2p DM"));
            Assert.Single(viewport.GetVisualDescendants().OfType<TextBox>());

            await vm.DispatchWasmEventAsync((string)guestBtn.Tag!);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Action confirmed (Send Encrypted .b32.i2p DM)", vm.ActiveTab.Aml);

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
            Assert.Equal("RAW PIXELS", vm.RenderModeButtonLabel);
            Assert.Single(viewport.GetVisualDescendants().OfType<Image>());

            // 7. Verify 4-Mode Tactical Model Picker opens & switches cleanly (Built-In / Ollama / Cloud API / MCP)
            vm.UsePixelMode = false;
            vm.SidebarTabIndex = 0;
            vm.IsModelPickerOpen = true;
            vm.SelectAiProvider(AlienBeaker.Desktop.AI.AiProviderKind.BuiltInLocal);
            Dispatcher.UIThread.RunJobs();
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using (var pickerFrame = win.CaptureRenderedFrame())
            {
                Assert.NotNull(pickerFrame);
                var pickerPath = Path.Combine(root, "build", "desktop_model_picker.png");
                pickerFrame!.Save(pickerPath);
                Assert.True(new FileInfo(pickerPath).Length > 5_000);
            }
            vm.SelectAiProvider(AlienBeaker.Desktop.AI.AiProviderKind.LocalServer);
            Assert.True(vm.IsProviderLocalServer);
            vm.SelectAiProvider(AlienBeaker.Desktop.AI.AiProviderKind.CloudApi);
            Assert.True(vm.IsProviderCloudApi);
            vm.SelectAiProvider(AlienBeaker.Desktop.AI.AiProviderKind.BuiltInLocal);
            vm.IsModelPickerOpen = false;

            // 7b. Open PAIR MOBILE tactical overlay with a real generated QR code & capture screenshot
            vm.LoadOfflinePairingPreview(
                "K7M9-P2QX",
                "alien://pair?v=1&pk=79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798&relay=wss%3A%2F%2Frelay.damus.io&secret=deadbeef0123456789abcdef&name=Workstation");
            Dispatcher.UIThread.RunJobs();
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using (var pairFrame = win.CaptureRenderedFrame())
            {
                Assert.NotNull(pairFrame);
                var pairPath = Path.Combine(root, "build", "desktop_pair_mobile.png");
                pairFrame!.Save(pairPath);
                Assert.True(new FileInfo(pairPath).Length > 5_000);
            }
            vm.IsPairModalOpen = false;

            // 7c. Open EXPORT APP tactical overlay -> run REAL 1-click AlienTouch Wave-3 export -> capture screenshot!
            vm.IsExportModalOpen = true;
            var expRes = await vm.ExportActiveAppToMobileAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(expRes.Ok, $"Native mobile export failed: {expRes.Error}");
            Assert.True(expRes.AndroidFiles.Count >= 10, $"Expected Android Gradle Compose project, got {expRes.AndroidFiles.Count}");
            Assert.True(expRes.IosFiles.Count >= 6, $"Expected iOS Swift 6 SwiftUI project, got {expRes.IosFiles.Count}");
            Assert.True(File.Exists(Path.Combine(expRes.OutputDir, "android", "app", "build.gradle.kts")));
            Assert.True(File.Exists(Path.Combine(expRes.OutputDir, "ios", "Package.swift")));
            Assert.True(File.Exists(expRes.TouchAlnPath));
            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using (var expFrame = win.CaptureRenderedFrame())
            {
                Assert.NotNull(expFrame);
                var expPath = Path.Combine(root, "build", "desktop_export_mobile.png");
                expFrame!.Save(expPath);
                Assert.True(new FileInfo(expPath).Length > 5_000);
            }
            vm.IsExportModalOpen = false;

            // 8. Switch to Source (.aln) tab & verify broken .aln catches compiler error cleanly
            vm.SidebarTabIndex = 1;
            Assert.True(vm.IsSourceTabActive);
            vm.SourceAlnText = "(def broken () -> i64 undefined_xyz)";
            await vm.HotReloadSourceAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasBanner);
            Assert.Contains("undefined_xyz", vm.BannerText);

            // 9. Switch to MCP Setup tab
            vm.SidebarTabIndex = 2;
            Assert.True(vm.IsMcpTabActive);
            Assert.Contains("alien-browser-mcp", vm.McpConfigSnippet);
            Assert.Contains("SKILL.md", vm.SkillPackHint);
        }
        finally
        {
            win.Close();
        }
    }

    [AvaloniaFact]
    public async Task ExternalMcpAndIdeDiskSave_AutomaticallyHotReloadOpenBrowserWindow()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        await using var backend = new AlienBackendClient(root);
        using var vm = new MainWindowViewModel(backend);
        var win = new MainWindow(vm);
        win.Show();

        try
        {
            await vm.InitializeAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(vm.ActiveTab);
            var seedAddr = vm.ActiveTab!.DriveAddr;

            // 1. Simulate an EXTERNAL user agent (Claude Code / Cursor) calling standalone `build/alien-beaker-mcp`
            var mcpBin = Path.Combine(root, "build", "alien-beaker-mcp");
            Assert.True(File.Exists(mcpBin), $"Missing MCP binary at {mcpBin}");

            var skillChatAln = await File.ReadAllTextAsync(
                Path.Combine(root, "skills", "alien-browser", "examples", "dark_i2p_chat.aln"));

            // Fork & hot_reload_and_seed via separate external MCP process!
            var mcpOut = await RunExternalMcpAsync(root, mcpBin,
            [
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0", id = 1, method = "tools/call",
                    @params = new
                    {
                        name = "fork_drive",
                        arguments = new { src_addr = seedAddr, new_name = "cursor_ext_app", key_seed = "ext-mcp-hotreload-key-1" },
                    },
                }),
            ]);

            using var forkDoc = JsonDocument.Parse(mcpOut[0]);
            var forkText = forkDoc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
            using var forkInner = JsonDocument.Parse(forkText);
            var extForkAddr = forkInner.RootElement.GetProperty("fork_addr").GetString()!;

            // Now external MCP compiles & seeds dark_i2p_chat.aln -> writes build/drives/<extForkAddr>/slot_*.aosopfs!
            await RunExternalMcpAsync(root, mcpBin,
            [
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0", id = 1, method = "tools/call",
                    @params = new
                    {
                        name = "fork_drive",
                        arguments = new { src_addr = seedAddr, new_name = "cursor_ext_app", key_seed = "ext-mcp-hotreload-key-1" },
                    },
                }),
                JsonSerializer.Serialize(new
                {
                    jsonrpc = "2.0", id = 2, method = "tools/call",
                    @params = new
                    {
                        name = "hot_reload_and_seed",
                        arguments = new
                        {
                            drive_addr = extForkAddr,
                            new_version = "0.2.1-cursor",
                            new_aln = skillChatAln,
                            event_input = "from-external-claude",
                        },
                    },
                }),
            ]);

            // Wait up to 4s for the open window's FileSystemWatcher to auto-detect & live hot-reload!
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline)
            {
                Dispatcher.UIThread.RunJobs();
                if (vm.ActiveTab?.DriveAddr == extForkAddr && vm.ActiveTab.Aml.Contains("Encrypted .b32.i2p Chat Room"))
                    break;
                await Task.Delay(50);
            }

            Assert.Equal(extForkAddr, vm.ActiveTab?.DriveAddr);
            Assert.Contains("Encrypted .b32.i2p Chat Room", vm.ActiveTab!.Aml);
            Assert.Contains(vm.ChatMessages, m => m.Body.Contains("Live hot-reloaded"));

            // 2. Now simulate a human dev hitting Ctrl+S on `build/drives/<extForkAddr>/app.aln` in VS Code / Vim!
            await Task.Delay(700); // allow internal ignore window to clear
            var notesAln = await File.ReadAllTextAsync(
                Path.Combine(root, "skills", "alien-browser", "examples", "p2p_notes_vault.aln"));
            var diskAlnPath = Path.Combine(root, "build", "drives", extForkAddr, "app.aln");
            await File.WriteAllTextAsync(diskAlnPath, notesAln);

            deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                Dispatcher.UIThread.RunJobs();
                if (vm.ActiveTab?.Aml.Contains("Private P2P Notes Vault") == true)
                    break;
                await Task.Delay(50);
            }

            Assert.True(vm.ActiveTab!.Aml.Contains("Private P2P Notes Vault"),
                $"Expected Notes Vault AML; banner='{vm.BannerText}' telemetry='{vm.TelemetryText}' aml='{vm.ActiveTab.Aml[..Math.Min(120, vm.ActiveTab.Aml.Length)]}'");
            Assert.Contains(vm.ChatMessages, m => m.Body.Contains("Detected save to `app.aln`"));
        }
        finally
        {
            win.Close();
        }
    }

    private static async Task<List<string>> RunExternalMcpAsync(string repoRoot, string mcpBin, string[] lines)
    {
        var psi = new ProcessStartInfo
        {
            FileName = mcpBin,
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("--call");
        psi.ArgumentList.Add("xa-cli-main");

        using var proc = Process.Start(psi)!;
        foreach (var ln in lines)
            await proc.StandardInput.WriteLineAsync(ln);
        proc.StandardInput.Close();

        var stdout = await proc.StandardOutput.ReadToEndAsync();
        await proc.WaitForExitAsync();
        Assert.Equal(0, proc.ExitCode);
        return stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    [AvaloniaFact]
    public async Task RealBrowserShellTabs_NewSwitchClose_AndBackForwardHistory()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        await using var backend = new AlienBackendClient(root);
        using var vm = new MainWindowViewModel(backend);
        var win = new MainWindow(vm);
        win.Show();

        try
        {
            await vm.InitializeAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.Single(vm.Tabs);
            Assert.Equal("TABS 1/8", vm.TabSlotSummary);
            Assert.Equal(0, vm.ActiveTab!.SlotIdx);
            var tab0Id = vm.ActiveTab.TabId;
            var seedAddr = vm.ActiveTab.DriveAddr;

            // Open a real 2nd isolated BrowserShell slot via [+] New Tab
            await vm.NewTabAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, vm.Tabs.Count);
            Assert.Equal("TABS 2/8", vm.TabSlotSummary);
            Assert.Equal(1, vm.ActiveTab!.SlotIdx);
            var tab1Id = vm.ActiveTab.TabId;
            Assert.NotEqual(tab0Id, tab1Id);

            // Fork inside Tab 1 -> spawns 3rd BrowserShell slot (S2)
            await vm.ForkActiveDriveAsync("tactical_notes", "tab-test-fork-seed");
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.Tabs.Count >= 3);
            var forkAddr = vm.ActiveTab!.DriveAddr;
            Assert.NotEqual(seedAddr, forkAddr);

            // Switch back to Tab 0 (S0) and verify Back/Forward navigation within Tab 0
            await vm.SwitchTabByIdAsync(tab0Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(tab0Id, vm.ActiveTab!.TabId);
            Assert.Equal(0, vm.ActiveTab.SlotIdx);

            await vm.NavigateAsync(forkAddr, "nav-to-fork");
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.CanGoBack);
            Assert.Equal(forkAddr, vm.ActiveTab.DriveAddr);

            await vm.GoBackAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(seedAddr, vm.ActiveTab.DriveAddr);
            Assert.True(vm.CanGoForward);

            await vm.GoForwardAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(forkAddr, vm.ActiveTab.DriveAddr);

            // Close Tab 1 (S1) and verify tab strip shrinks cleanly
            var beforeClose = vm.Tabs.Count;
            await vm.CloseTabByIdAsync(tab1Id);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(beforeClose - 1, vm.Tabs.Count);
        }
        finally
        {
            win.Close();
        }
    }

    [AvaloniaFact]
    public async Task RealBuiltInLlamaServer_ConversesNormallyOnYo_AndBuildsCustomBlackjackAppLive()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        var gguf = Path.Combine(root, "build", "models", "alien-coder-1.5b-q4_k_m.gguf");
        if (!File.Exists(gguf))
            return; // Optional local-weights E2E test; runs whenever trained 1.5B GGUF is present

        await using var backend = new AlienBackendClient(root);
        using var vm = new MainWindowViewModel(backend);
        vm.SelectBuiltInModel("alien-coder-1.5b");
        var win = new MainWindow(vm);
        win.Show();

        try
        {
            await vm.InitializeAsync();
            Dispatcher.UIThread.RunJobs();

            var seedAddr = vm.ActiveTab!.DriveAddr;
            Assert.False(vm.ActiveTab.Writable);
            Assert.Contains("Welcome to Alien Browser", vm.ActiveTab.Aml);

            // 1. Casual chat ("yo") through REAL trained 1.5B GGUF -> conversational reply, Welcome NEVER touched!
            await vm.SendAgentChatAsync("yo");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(seedAddr, vm.ActiveTab.DriveAddr);
            Assert.Single(vm.Tabs);
            Assert.Contains("Welcome to Alien Browser", vm.ActiveTab.Aml);
            Assert.True(vm.IsLocalEngineRunning);
            Assert.False(vm.ChatMessages.Last().IsError, vm.ChatMessages.Last().Body);

            // 2. Real custom app build -> auto-clones Welcome -> compiles real zero-import .wasm -> renders live!
            await vm.SendAgentChatAsync("Build a dark blackjack game table app with hit and stand buttons");
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.HasBanner, $"Unexpected compiler banner: {vm.BannerText}");
            Assert.False(vm.ChatMessages.Last().IsError, vm.ChatMessages.Last().Body);
            Assert.Equal(2, vm.Tabs.Count); // Welcome kept intact in Tab 1; new Blackjack app in Tab 2!
            Assert.NotEqual(seedAddr, vm.ActiveTab.DriveAddr);
            Assert.True(vm.ActiveTab.Writable);
            Assert.True(vm.ActiveTab.WasmBytes > 15_000);
            Assert.Contains("Blackjack", vm.ActiveTab.Aml, StringComparison.OrdinalIgnoreCase);

            win.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using var frame = win.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame!.Save(Path.Combine(root, "build", "desktop_real_ai_blackjack.png"));
        }
        finally
        {
            win.Close();
        }
    }
}
