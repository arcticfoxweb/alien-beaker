using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.ViewModels;
using AlienBeaker.Desktop.Views;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace AlienBeaker.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var root = ResolveRepoRoot();
            var backend = new AlienBackendClient(root);
            var vm = new MainWindowViewModel(backend);
            var win = new MainWindow(vm);
            win.Opened += async (_, _) => await vm.InitializeAsync();
            win.Closed += (_, _) => vm.Dispose();
            desktop.MainWindow = win;
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static string ResolveRepoRoot()
    {
        var env = Environment.GetEnvironmentVariable("ALIEN_BEAKER_ROOT");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
            return Path.GetFullPath(env);

        var exeName = OperatingSystem.IsWindows() ? "alien-beaker-desktopd.exe" : "alien-beaker-desktopd";

        // 1. Installed release bundle layout (daemon lives right next to AlienBeaker.Desktop[.exe])
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, exeName)))
            return Path.GetFullPath(AppContext.BaseDirectory);

        // 2. Dev repo checkout (walk up to ALIEN_PIN.txt)
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ALIEN_PIN.txt"))
                    || File.Exists(Path.Combine(dir.FullName, exeName)))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        return Directory.GetCurrentDirectory();
    }
}
