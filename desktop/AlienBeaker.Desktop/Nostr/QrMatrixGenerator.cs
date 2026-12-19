using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using QRCoder;

namespace AlienBeaker.Desktop.Nostr;

/// <summary>
/// Pure-managed offline QR matrix renderer (zero external APIs, zero System.Drawing/GDI+).
/// Produces both crisp 0px Avalonia WriteableBitmaps for desktop modals and UTF-8 terminal QR codes for `--server`.
/// </summary>
public static class QrMatrixGenerator
{
    public static bool[,] GenerateMatrix(string payload)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        int n = rows.Count;
        var mat = new bool[n, n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                mat[y, x] = rows[y][x];
        return mat;
    }

    public static WriteableBitmap RenderAvaloniaBitmap(string payload, int pixelsPerModule = 6, int quietZone = 2)
    {
        var mat = GenerateMatrix(payload);
        int n = mat.GetLength(0);
        int totalModules = n + quietZone * 2;
        int sizePx = totalModules * pixelsPerModule;

        var bmp = new WriteableBitmap(
            new PixelSize(sizePx, sizePx),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Opaque);

        using var fb = bmp.Lock();
        var buf = new byte[fb.RowBytes * sizePx];

        // Crisp high-contrast off-white background (#f4f6f8) with matte obsidian modules (#07090b)
        // for instant camera QR scanning in dark tactical HUDs.
        for (int my = 0; my < totalModules; my++)
        {
            for (int mx = 0; mx < totalModules; mx++)
            {
                int sy = my - quietZone;
                int sx = mx - quietZone;
                bool dark = sy >= 0 && sy < n && sx >= 0 && sx < n && mat[sy, sx];
                byte b = dark ? (byte)0x0b : (byte)0xf8;
                byte g = dark ? (byte)0x09 : (byte)0xf6;
                byte r = dark ? (byte)0x07 : (byte)0xf4;

                for (int py = 0; py < pixelsPerModule; py++)
                {
                    int rowOff = (my * pixelsPerModule + py) * fb.RowBytes;
                    for (int px = 0; px < pixelsPerModule; px++)
                    {
                        int off = rowOff + (mx * pixelsPerModule + px) * 4;
                        buf[off] = b;
                        buf[off + 1] = g;
                        buf[off + 2] = r;
                        buf[off + 3] = 0xFF;
                    }
                }
            }
        }

        Marshal.Copy(buf, 0, fb.Address, buf.Length);
        return bmp;
    }

    public static string RenderTerminalAscii(string payload)
    {
        var mat = GenerateMatrix(payload);
        int n = mat.GetLength(0);
        var sb = new StringBuilder();
        for (int y = -1; y <= n; y += 2)
        {
            for (int x = -1; x <= n; x++)
            {
                bool top = y >= 0 && y < n && x >= 0 && x < n && mat[y, x];
                bool bot = (y + 1) >= 0 && (y + 1) < n && x >= 0 && x < n && mat[y + 1, x];
                sb.Append((top, bot) switch
                {
                    (true, true) => ' ',
                    (true, false) => '▄',
                    (false, true) => '▀',
                    (false, false) => '█',
                });
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
