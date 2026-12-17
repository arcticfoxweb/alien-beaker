using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AlienBeaker.Desktop.Rendering;

/// <summary>
/// Dual-mode safe renderer for Alien-Beaker sandboxed `.b32.i2p` apps:
///   Mode 1 (`RenderNative`): Maps strictly the 7 whitelisted AML tags (`page`, `h1`, `p`, `btn`,
///     `input`, `vbox`, `hbox`) onto native Avalonia controls with zero XAML loader / reflection.
///   Mode 2 (`RenderPixelBuffer`): Blits the raw PNG framebuffer produced by Alien's `BrowserShell`
///     into a native Avalonia `Bitmap`.
/// </summary>
public static class AmlSafeRenderer
{
    public const int MaxPngBytes = 2 * 1024 * 1024; // 2 MiB hard decode cap

    private static readonly IBrush DefaultBg = new SolidColorBrush(Color.Parse("#0d1117"));
    private static readonly IBrush DefaultFg = new SolidColorBrush(Color.Parse("#e6edf3"));
    private static readonly IBrush AccentBg = new SolidColorBrush(Color.Parse("#1f6feb"));
    private static readonly IBrush AccentFg = new SolidColorBrush(Color.Parse("#ffffff"));
    private static readonly IBrush InputBg = new SolidColorBrush(Color.Parse("#161b22"));
    private static readonly IBrush BorderCol = new SolidColorBrush(Color.Parse("#30363d"));

    public static Control RenderNative(string rawAml, Action<string> onEvent)
    {
        var doc = AmlParser.Parse(rawAml);
        return RenderNative(doc, onEvent);
    }

    public static Control RenderNative(AmlDocument doc, Action<string> onEvent)
    {
        var defaultStyle = doc.Root.StyleName is not null && doc.Styles.TryGetValue(doc.Root.StyleName, out var st)
            ? st
            : null;
        var inheritedFg = ParseBrush(defaultStyle?.FgHex) ?? DefaultFg;
        return BuildControl(doc.Root, doc.Styles, inheritedFg, onEvent);
    }

    public static (Control View, Bitmap Bitmap) RenderPixelBuffer(string pngBase64)
    {
        if (string.IsNullOrWhiteSpace(pngBase64))
            throw new InvalidDataException("Empty PNG framebuffer from Alien backend.");

        var bytes = Convert.FromBase64String(pngBase64);
        if (bytes.Length < 24 || bytes.Length > MaxPngBytes)
            throw new InvalidDataException($"PNG framebuffer size {bytes.Length} B outside safe bounds.");
        // Verify PNG magic signature (89 50 4E 47 0D 0A 1A 0A) before decoding
        if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
            throw new InvalidDataException("Invalid PNG signature in framebuffer.");

        using var ms = new MemoryStream(bytes, writable: false);
        var bmp = new Bitmap(ms);
        var img = new Image
        {
            Source = bmp,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        var frame = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#090d12")),
            BorderBrush = BorderCol,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = new ScrollViewer { Content = img },
        };
        return (frame, bmp);
    }

    public static Control RenderErrorBanner(string headline, string detail)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#2d1117")),
            BorderBrush = new SolidColorBrush(Color.Parse("#f85149")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = headline,
                        FontSize = 18,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#ff7b72")),
                    },
                    new SelectableTextBlock
                    {
                        Text = detail,
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Color.Parse("#f0f6fc")),
                    },
                },
            },
        };
    }

    private static Control BuildControl(
        AmlNode node,
        IReadOnlyDictionary<string, AmlStyle> styles,
        IBrush inheritedFg,
        Action<string> onEvent)
    {
        styles.TryGetValue(node.StyleName ?? string.Empty, out var st);
        var bg = ParseBrush(st?.BgHex);
        var fg = ParseBrush(st?.FgHex) ?? inheritedFg;
        var pad = st?.PaddingPx ?? 16;

        switch (node.Tag)
        {
            case "page":
            {
                var stack = new StackPanel { Spacing = 12 };
                foreach (var child in node.Children)
                    stack.Children.Add(BuildControl(child, styles, fg, onEvent));

                return new Border
                {
                    Background = bg ?? DefaultBg,
                    BorderBrush = BorderCol,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(pad),
                    Child = new ScrollViewer { Content = stack },
                };
            }
            case "vbox":
            {
                var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 10 };
                foreach (var child in node.Children)
                    panel.Children.Add(BuildControl(child, styles, fg, onEvent));
                return bg is not null
                    ? new Border { Background = bg, Padding = new Thickness(pad), CornerRadius = new CornerRadius(6), Child = panel }
                    : panel;
            }
            case "hbox":
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                foreach (var child in node.Children)
                    panel.Children.Add(BuildControl(child, styles, fg, onEvent));
                return bg is not null
                    ? new Border { Background = bg, Padding = new Thickness(pad), CornerRadius = new CornerRadius(6), Child = panel }
                    : panel;
            }
            case "h1":
                return new SelectableTextBlock
                {
                    Text = node.Text,
                    FontSize = 22,
                    FontWeight = FontWeight.Bold,
                    Foreground = fg,
                    TextWrapping = TextWrapping.Wrap,
                };
            case "p":
                return new SelectableTextBlock
                {
                    Text = node.Text,
                    FontSize = 14,
                    Foreground = fg,
                    TextWrapping = TextWrapping.Wrap,
                };
            case "btn":
            {
                var payload = !string.IsNullOrWhiteSpace(node.Id) ? $"btn:{node.Id}" : $"btn:{node.Text}";
                var btn = new Button
                {
                    Content = string.IsNullOrWhiteSpace(node.Text) ? "Action" : node.Text,
                    Background = bg ?? AccentBg,
                    Foreground = AccentFg,
                    Padding = new Thickness(14, 8),
                    CornerRadius = new CornerRadius(6),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Tag = payload,
                };
                btn.Click += (_, _) => onEvent(payload);
                return btn;
            }
            case "input":
            {
                var tb = new TextBox
                {
                    Watermark = string.IsNullOrWhiteSpace(node.Text) ? "Type input..." : node.Text,
                    MaxLength = 512,
                    Background = InputBg,
                    Foreground = DefaultFg,
                    BorderBrush = BorderCol,
                    CornerRadius = new CornerRadius(6),
                };
                tb.KeyDown += (_, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.Enter)
                        onEvent(tb.Text ?? string.Empty);
                };
                return tb;
            }
            default:
                throw new AmlParseException($"Renderer refused unwhitelisted tag '{node.Tag}'.");
        }
    }

    private static IBrush? ParseBrush(string? hex)
    {
        if (!AmlParser.IsValidHexColor(hex)) return null;
        return new SolidColorBrush(Color.Parse(hex!));
    }
}
