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
        foreach (var envKey in new[] { "ALIEN_BROWSER_ROOT", "ALIEN_BEAKER_ROOT" })
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
                return Path.GetFullPath(env);
        }

        var daemonNames = OperatingSystem.IsWindows()
            ? new[] { "alien-browser-desktopd.exe", "alien-beaker-desktopd.exe" }
            : new[] { "alien-browser-desktopd", "alien-beaker-desktopd" };

        foreach (var exeName in daemonNames)
        {
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, exeName)))
                return Path.GetFullPath(AppContext.BaseDirectory);
        }

        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ALIEN_PIN.txt"))
                    || daemonNames.Any(n => File.Exists(Path.Combine(dir.FullName, n))))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        return Directory.GetCurrentDirectory();
    }
}
