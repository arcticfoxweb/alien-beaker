using AlienBeaker.Desktop.AI;
using AlienBeaker.Desktop.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AlienBeaker.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel vm) : this()
    {
        DataContext = vm;
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button { Tag: int tabId }) return;
        await Vm.SwitchTabByIdAsync(tabId);
    }

    private async void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button { Tag: int tabId }) return;
        await Vm.CloseTabByIdAsync(tabId);
    }

    private async void OnNewTabClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.NewTabAsync();
    }

    private async void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.GoBackAsync();
    }

    private async void OnForwardClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.GoForwardAsync();
    }

    private async void OnReloadClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.ReloadAsync();
    }

    private async void OnGoClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.NavigateAsync(Vm.AddressBarText, "omnibox-go");
    }

    private async void OnOmniboxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm is not null)
        {
            await Vm.NavigateAsync(Vm.AddressBarText, "omnibox-enter");
        }
    }

    private async void OnForkClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.ForkActiveDriveAsync();
    }

    private void OnToggleRenderModeClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.UsePixelMode = !Vm.UsePixelMode;
    }

    private void OnToggleDrawerClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.IsDrawerOpen = !Vm.IsDrawerOpen;
    }

    private void OnSelectAgentTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.SidebarTabIndex = 0;
    }

    private void OnSelectSourceTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.SidebarTabIndex = 1;
    }

    private void OnSelectMcpTab(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.SidebarTabIndex = 2;
    }

    private async void OnQuickPromptClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button { Tag: string prompt }) return;
        await Vm.RunQuickStarterAsync(prompt);
        ChatScrollViewer?.ScrollToEnd();
    }

    private void OnToggleModelPickerClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.IsModelPickerOpen = !Vm.IsModelPickerOpen;
    }

    private async void OnQuickDownloadAiClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.DownloadOrStartBuiltInModelAsync();
        ChatScrollViewer?.ScrollToEnd();
    }

    private void OnCancelDownloadClick(object? sender, RoutedEventArgs e) => Vm?.CancelModelDownload();
    private void OnStopLocalEngineClick(object? sender, RoutedEventArgs e) => Vm?.StopBuiltInEngine();

    private void OnSelectBuiltInMode(object? sender, RoutedEventArgs e) => Vm?.SelectAiProvider(AiProviderKind.BuiltInLocal);
    private void OnSelectLocalServerMode(object? sender, RoutedEventArgs e) => Vm?.SelectAiProvider(AiProviderKind.LocalServer);
    private void OnSelectCloudApiMode(object? sender, RoutedEventArgs e) => Vm?.SelectAiProvider(AiProviderKind.CloudApi);
    private void OnSelectMcpMode(object? sender, RoutedEventArgs e) => Vm?.SelectAiProvider(AiProviderKind.ExternalMcp);

    private void OnPickModel15B(object? sender, RoutedEventArgs e) => Vm?.SelectBuiltInModel("alien-coder-1.5b");
    private void OnPickModelCustom(object? sender, RoutedEventArgs e) => Vm?.SelectBuiltInModel("custom");

    private void OnPresetOllama(object? sender, RoutedEventArgs e) => Vm?.ApplyLocalServerPreset("http://127.0.0.1:11434", "qwen2.5-coder:7b");
    private void OnPresetLmStudio(object? sender, RoutedEventArgs e) => Vm?.ApplyLocalServerPreset("http://127.0.0.1:1234", "local-model");
    private void OnPresetLlamaCpp(object? sender, RoutedEventArgs e) => Vm?.ApplyLocalServerPreset("http://127.0.0.1:8080", "local-model");
    private async void OnScanLocalModelsClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.ScanLocalServerModelsAsync();
    }
    private void OnSaveLocalServerClick(object? sender, RoutedEventArgs e) => Vm?.SaveLocalServerConfig();

    private void OnPresetOpenRouter(object? sender, RoutedEventArgs e) => Vm?.SelectCloudPreset(CloudApiPreset.OpenRouter);
    private void OnPresetOpenAi(object? sender, RoutedEventArgs e) => Vm?.SelectCloudPreset(CloudApiPreset.OpenAI);
    private void OnPresetAnthropic(object? sender, RoutedEventArgs e) => Vm?.SelectCloudPreset(CloudApiPreset.Anthropic);
    private void OnPresetGemini(object? sender, RoutedEventArgs e) => Vm?.SelectCloudPreset(CloudApiPreset.Gemini);
    private void OnSaveCloudApiClick(object? sender, RoutedEventArgs e) => Vm?.SaveCloudApiConfig();

    private async void OnAgentPromptKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm is not null)
        {
            await Vm.SendAgentChatAsync();
            ChatScrollViewer?.ScrollToEnd();
        }
    }

    private async void OnPromptMutateClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.SendAgentChatAsync();
        ChatScrollViewer?.ScrollToEnd();
    }

    private async void OnHotReloadSourceClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await Vm.HotReloadSourceAsync();
    }

    private async void OnCopyMcpConfigClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb is not null)
            await cb.SetTextAsync(Vm.McpConfigSnippet);
        Vm.NotifyMcpConfigCopied();
    }

    private void OnTogglePairModalClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.IsPairModalOpen = !Vm.IsPairModalOpen;
    }

    private void OnClosePairModalClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.IsPairModalOpen = false;
    }

    private async void OnToggleMobileBridgeClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.ToggleMobileBridgeAsync();
    }

    private async void OnRefreshPairCodeClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.RefreshPairingCodeAsync();
    }

    private async void OnApplyNostrRelaysClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.ApplyNostrRelaysAsync();
    }

    private async void OnCopyPairUriClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || string.IsNullOrWhiteSpace(Vm.PairUriText)) return;
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb is not null)
            await cb.SetTextAsync(Vm.PairUriText);
        Vm.NotifyPairUriCopied();
    }

    private async void OnRevokePairedDeviceClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button { Tag: string pubKey }) return;
        await Vm.RevokePairedDeviceAsync(pubKey);
    }

    private void OnToggleExportModalClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.IsExportModalOpen = !Vm.IsExportModalOpen;
    }

    private void OnCloseExportModalClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) Vm.IsExportModalOpen = false;
    }

    private void OnSelectExportBoth(object? sender, RoutedEventArgs e) => Vm?.SelectExportTarget("both");
    private void OnSelectExportAndroid(object? sender, RoutedEventArgs e) => Vm?.SelectExportTarget("android");
    private void OnSelectExportIos(object? sender, RoutedEventArgs e) => Vm?.SelectExportTarget("ios");
    private void OnSelectExportEject(object? sender, RoutedEventArgs e) => Vm?.SelectExportMode("eject");
    private void OnSelectExportCodegen(object? sender, RoutedEventArgs e) => Vm?.SelectExportMode("codegen");

    private async void OnRunNativeExportClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.ExportActiveAppToMobileAsync();
    }

    private async void OnCopyExportPathClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || string.IsNullOrWhiteSpace(Vm.ExportOutputDir)) return;
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb is not null)
            await cb.SetTextAsync(Vm.ExportOutputDir);
        Vm.NotifyExportPathCopied();
    }
}
