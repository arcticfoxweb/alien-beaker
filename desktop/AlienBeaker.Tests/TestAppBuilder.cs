using AlienBeaker.Desktop;
using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(AlienBeaker.Tests.TestAppBuilder))]

namespace AlienBeaker.Tests;

public sealed class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
            })
            .WithInterFont();
}
