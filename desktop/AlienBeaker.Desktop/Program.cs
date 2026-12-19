using AlienBeaker.Desktop.Nostr;
using Avalonia;

namespace AlienBeaker.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--server", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(a, "--headless-server", StringComparison.OrdinalIgnoreCase)))
        {
            return HeadlessServerRunner.RunAsync(args).GetAwaiter().GetResult();
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
