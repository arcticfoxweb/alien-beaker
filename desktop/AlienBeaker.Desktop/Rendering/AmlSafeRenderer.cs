using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AlienBeaker.Desktop.Rendering;

/// <summary>
/// Dual-mode safe tactical renderer for Alien Browser sandboxed `.b32.i2p` apps:
///   Mode 1 (`RenderNative`): Maps strictly the 7 whitelisted AML tags (`page`, `h1`, `p`, `btn`,
///     `input`, `vbox`, `hbox`) onto sharp, hard-edged Avalonia controls with zero XAML loader / reflection.
///   Mode 2 (`RenderPixelBuffer`): Blits the raw PNG framebuffer produced by Alien's `BrowserShell`
///     into a native Avalonia `Bitmap`.
/// </summary>
public static class AmlSafeRenderer
{
    public const int MaxPngBytes = 2 * 1024 * 1024; // 2 MiB hard decode cap

    private static readonly FontFamily MonoFont = new("Monospace");
    private static readonly IBrush DefaultBg = new SolidColorBrush(Color.Parse("#090c10"));
    private static readonly IBrush DefaultFg = new SolidColorBrush(Color.Parse("#d8e0e7"));
    private static readonly IBrush HeadingFg = new SolidColorBrush(Color.Parse("#f0b849"));
    private static readonly IBrush SubHeadingFg = new SolidColorBrush(Color.Parse("#56c77e"));
    private static readonly IBrush CardAccentBorder = new SolidColorBrush(Color.Parse("#d99b26"));
    private static readonly IBrush StatusAccentBorder = new SolidColorBrush(Color.Parse("#3fa364"));
    private static readonly IBrush AccentBg = new SolidColorBrush(Color.Parse("#1b1508"));
    private static readonly IBrush AccentBorder = new SolidColorBrush(Color.Parse("#d99b26"));
    private static readonly IBrush AccentFg = new SolidColorBrush(Color.Parse("#f0b849"));
    private static readonly IBrush InputBg = new SolidColorBrush(Color.Parse("#0c1014"));
    private static readonly IBrush BorderCol = new SolidColorBrush(Color.Parse("#222b33"));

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
            Background = DefaultBg,
            BorderBrush = BorderCol,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(10),
            Child = new ScrollViewer { Content = img },
        };
        return (frame, bmp);
    }

    public static Control RenderErrorBanner(string headline, string detail)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1b0b0b")),
            BorderBrush = new SolidColorBrush(Color.Parse("#d94040")),
            BorderThickness = new Thickness(3, 1, 1, 1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(14),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"!! {headline}",
                        FontFamily = MonoFont,
                        FontSize = 15,
                        FontWeight = FontWeight.Bold,
                        Foreground = new SolidColorBrush(Color.Parse("#f26b6b")),
                    },
                    new SelectableTextBlock
                    {
                        Text = detail,
                        FontFamily = MonoFont,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Color.Parse("#e6d4d4")),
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
                    CornerRadius = new CornerRadius(0),
                    Padding = new Thickness(pad),
                    Child = new ScrollViewer { Content = stack },
                };
            }
            case "vbox":
            case "vstack":
            case "box":
            {
                var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 8 };
                foreach (var child in node.Children)
                    panel.Children.Add(BuildControl(child, styles, fg, onEvent));
                if (bg is null) return panel;

                var isStatus = string.Equals(node.StyleName, "status", StringComparison.OrdinalIgnoreCase);
                var isAccent = string.Equals(node.StyleName, "card", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(node.StyleName, "step", StringComparison.OrdinalIgnoreCase);
                var borderBrush = isStatus ? StatusAccentBorder : (isAccent ? BorderCol : BorderCol);
                var leftRail = isStatus ? StatusAccentBorder : (isAccent ? CardAccentBorder : null);

                if (leftRail is not null)
                {
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3,*") };
                    var rail = new Border { Background = leftRail };
                    Grid.SetColumn(rail, 0);
                    var inner = new Border { Padding = new Thickness(pad), Child = panel };
                    Grid.SetColumn(inner, 1);
                    grid.Children.Add(rail);
                    grid.Children.Add(inner);
                    return new Border
                    {
                        Background = bg,
                        BorderBrush = borderBrush,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(0),
                        Child = grid,
                    };
                }

                return new Border
                {
                    Background = bg,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(pad),
                    CornerRadius = new CornerRadius(0),
                    Child = panel,
                };
            }
            case "hbox":
            case "hstack":
            {
                var panel = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (var child in node.Children)
                {
                    var ctrl = BuildControl(child, styles, fg, onEvent);
                    ctrl.Margin = new Thickness(0, 0, 8, 8);
                    panel.Children.Add(ctrl);
                }
                return bg is not null
                    ? new Border
                    {
                        Background = bg,
                        BorderBrush = BorderCol,
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(pad),
                        CornerRadius = new CornerRadius(0),
                        Child = panel,
                    }
                    : panel;
            }
            case "h1":
                return new SelectableTextBlock
                {
                    Text = node.Text,
                    FontFamily = MonoFont,
                    FontSize = 21,
                    FontWeight = FontWeight.Bold,
                    Foreground = st?.FgHex is not null ? fg : HeadingFg,
                    TextWrapping = TextWrapping.Wrap,
                };
            case "h2":
                return new SelectableTextBlock
                {
                    Text = node.Text,
                    FontFamily = MonoFont,
                    FontSize = 13,
                    FontWeight = FontWeight.Bold,
                    Foreground = st?.FgHex is not null ? fg : HeadingFg,
                    TextWrapping = TextWrapping.Wrap,
                };
            case "h3":
                return new SelectableTextBlock
                {
                    Text = node.Text,
                    FontFamily = MonoFont,
                    FontSize = 12,
                    FontWeight = FontWeight.Bold,
                    Foreground = st?.FgHex is not null ? fg : SubHeadingFg,
                    TextWrapping = TextWrapping.Wrap,
                };
            case "p":
                return new SelectableTextBlock
                {
                    Text = node.Text,
                    FontFamily = MonoFont,
                    FontSize = 13,
                    Foreground = fg,
                    TextWrapping = TextWrapping.Wrap,
                };
            case "btn":
            {
                var payload = !string.IsNullOrWhiteSpace(node.Id) ? $"btn:{node.Id}" : $"btn:{node.Text}";
                var btn = new Button
                {
                    Content = string.IsNullOrWhiteSpace(node.Text) ? "ACTION" : node.Text,
                    FontFamily = MonoFont,
                    FontSize = 12,
                    FontWeight = FontWeight.Bold,
                    Background = bg ?? AccentBg,
                    Foreground = AccentFg,
                    BorderBrush = AccentBorder,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 8),
                    CornerRadius = new CornerRadius(0),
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
                    Watermark = string.IsNullOrWhiteSpace(node.Text) ? "input..." : node.Text,
                    MaxLength = 512,
                    FontFamily = MonoFont,
                    FontSize = 12,
                    Background = InputBg,
                    Foreground = DefaultFg,
                    BorderBrush = BorderCol,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(0),
                };
                tb.KeyDown += (_, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.Enter)
                    {
                        var clean = (tb.Text ?? string.Empty).Replace("\"", "'").Replace("\\", "/").Trim();
                        if (!string.IsNullOrEmpty(clean))
                            onEvent(clean);
                    }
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
