using AlienBeaker.Desktop.Backend;
using AlienBeaker.Desktop.Rendering;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace AlienBeaker.Tests;

public sealed class AmlRendererTests
{
    private const string SampleDarkWhistleAml =
        "(aml 1 (head (title \"I2P Whistleblower Box\") (caps none) " +
        "(theme (style p (bg #09090b) (fg #fafafa) (pad 12px)))) " +
        "(view (page :style p (h1 \"Zero-Knowledge Tip Box\") " +
        "(p \"Payload (14 B): tip-42.b32.i2p\") (btn \"Submit Report\"))))";

    [AvaloniaFact]
    public void NativeRenderer_ParsesAndRendersWhitelistControls_AndDispatchesButtonEvent()
    {
        var doc = AmlParser.Parse(SampleDarkWhistleAml);
        Assert.Equal("I2P Whistleblower Box", doc.Title);
        Assert.Equal("none", doc.Caps);
        Assert.True(doc.Styles.ContainsKey("p"));
        Assert.Equal("#09090b", doc.Styles["p"].BgHex);

        string? receivedEvent = null;
        var view = AmlSafeRenderer.RenderNative(doc, ev => receivedEvent = ev);

        var win = new Window { Width = 640, Height = 400, Content = view };
        win.Show();

        var texts = win.GetVisualDescendants().OfType<SelectableTextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Zero-Knowledge Tip Box", texts);
        Assert.Contains("Payload (14 B): tip-42.b32.i2p", texts);

        var btn = win.GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal("Submit Report", btn.Content);
        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("btn:Submit Report", receivedEvent);

        win.Close();
    }

    [AvaloniaFact]
    public async Task PixelBufferRenderer_DecodesRealAlienBrowserShellPng()
    {
        var root = SecurityInvariantTests.FindRepoRoot();
        await using var client = new AlienBackendClient(root);
        var drives = await client.ListDrivesAsync();
        var snap = await client.OpenDriveAsync(drives.Drives[0].DriveAddr, "pixel-toggle-check");

        var (view, bmp) = AmlSafeRenderer.RenderPixelBuffer(snap.PngB64);
        using (bmp)
        {
            Assert.True(bmp.PixelSize.Width >= 600);
            Assert.True(bmp.PixelSize.Height >= 300);
            Assert.IsType<Border>(view);
        }
    }

    [Theory]
    [InlineData("(aml 1 (head (title \"Evil\")) (view (page (script \"alert(1)\"))))")]
    [InlineData("(aml 1 (head (title \"Evil\")) (view (page (extern-c \"system\"))))")]
    [InlineData("(aml 1 (head (title \"Evil\")) (view (page (iframe \"https://evil.com\"))))")]
    [InlineData("(aml 1 (head (title \"Evil\")) (view (page :onclick \"pwn()\" (p \"hi\"))))")]
    [InlineData("(aml 1 (head (title \"Evil\")) (view (page (p \"unterminated))]")]
    [InlineData("(aml 2 (head (title \"WrongVer\")) (view (page (p \"hi\"))))")]
    public void AdversarialAml_RejectedFailClosed(string malicious)
    {
        Assert.Throws<AmlParseException>(() => AmlParser.Parse(malicious));
    }

    [Fact]
    public void AdversarialAml_DeepNestingAndOversizedPayload_RejectedFailClosed()
    {
        // Depth bomb (> 16 nested vboxes)
        var deep = "(aml 1 (head (title \"Bomb\")) (view (page "
            + string.Concat(Enumerable.Repeat("(vbox ", 24))
            + "(p \"boom\")"
            + string.Concat(Enumerable.Repeat(")", 24))
            + ")))";
        Assert.Throws<AmlParseException>(() => AmlParser.Parse(deep));

        // Oversized string (> 4096 chars)
        var huge = $"(aml 1 (head (title \"Huge\")) (view (page (p \"{new string('A', 5000)}\"))))";
        Assert.Throws<AmlParseException>(() => AmlParser.Parse(huge));

        // Bogus color injection ignored safely (never crashes, never accepted)
        var badColor = "(aml 1 (head (title \"Color\") (theme (style p (bg \"javascript:alert(1)\") (fg #123456)))) (view (page :style p (p \"ok\"))))";
        var doc = AmlParser.Parse(badColor);
        Assert.Null(doc.Styles["p"].BgHex);
        Assert.Equal("#123456", doc.Styles["p"].FgHex);
    }
}
