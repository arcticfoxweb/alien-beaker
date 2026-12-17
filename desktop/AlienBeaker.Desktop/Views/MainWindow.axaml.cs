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
        if (Vm is null || sender is not Button { Tag: string addr }) return;
        await Vm.NavigateAsync(addr, "tab-switch");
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
        await Vm.SendAgentChatAsync(prompt);
        ChatScrollViewer?.ScrollToEnd();
    }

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
}
