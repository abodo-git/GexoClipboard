using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GexoClipboard.Core;
using GexoClipboard.Platform;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// Renders the palette to a PNG for the README, without showing it on screen where anyone could
/// see it: the window is created at -20000,-20000, never activated, and closed again. It has to
/// be shown off screen rather than merely created, because a window that was never shown has
/// never laid its content out and renders as a blank rectangle.
/// </summary>
internal static class ScreenshotRunner
{
    /// <summary>
    /// Documentation only: an empty palette photographs as a blank box. These are made-up
    /// entries with no personal data in them, added only when the store is empty, so the picture
    /// shows what a real history looks like: a URL, a file path, a line of code and a picture.
    /// </summary>
    private static void SeedForThePicture(ItemStore store)
    {
        if (store.Count() > 0) return;

        var service = new CaptureService(store, Array.Empty<string>());
        var samples = new (ItemKind Kind, string Body)[]
        {
            (ItemKind.Url, "https://github.com/abodo-git/GexoClipboard"),
            (ItemKind.Text, "Notes from the Thursday review: ship the palette, then the audit."),
            (ItemKind.Files, "C:\\Users\\me\\Documents\\quarterly-report.xlsx"),
            (ItemKind.Text, "dotnet publish src\\GexoClipboard.App -c Release -r win-x64 -o publish"),
            (ItemKind.Text, "Cairo, 14:30, the third floor room, bring the printed sheet."),
        };
        foreach (var (kind, body) in samples)
        {
            service.Accept(new ClipboardFacts { SourceExe = "readme.exe" }, () => new CapturedItem
            {
                Kind = kind,
                Body = body,
                Preview = body,
                SourceExe = "readme.exe",
            });
        }

        // One picture, so the list shows a thumbnail rather than only text.
        var dib = new byte[40 + 4 * 64 * 64];
        BitConverter.GetBytes(40).CopyTo(dib, 0);
        BitConverter.GetBytes(64).CopyTo(dib, 4);
        BitConverter.GetBytes(64).CopyTo(dib, 8);
        BitConverter.GetBytes((short)1).CopyTo(dib, 12);
        BitConverter.GetBytes((short)32).CopyTo(dib, 14);
        BitConverter.GetBytes(dib.Length - 40).CopyTo(dib, 20);
        for (int i = 0; i < 64 * 64; i++)
        {
            int x = i % 64, y = i / 64;
            dib[40 + i * 4 + 0] = (byte)(40 + y * 2);
            dib[40 + i * 4 + 1] = (byte)(120 + x);
            dib[40 + i * 4 + 2] = (byte)(200 - x);
            dib[40 + i * 4 + 3] = 0xFF;
        }

        var encoded = DibImage.TryEncode(dib);
        if (encoded is null) return;
        service.Accept(new ClipboardFacts { SourceExe = "readme.exe" }, () => new CapturedItem
        {
            Kind = ItemKind.Image,
            Preview = "screenshot 64x64",
            ImagePng = encoded.Png,
            Thumb = encoded.Thumbnail,
            ImageWidth = encoded.Width,
            ImageHeight = encoded.Height,
            SourceExe = "readme.exe",
        });
    }

    public static int Run(StorePaths paths, string outPath)
    {
        int result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            try
            {
                using var store = new ItemStore(paths);
                store.Initialize();
                SeedForThePicture(store);
                var model = new PaletteViewModel(store);
                model.Refresh();
                var window = new PaletteWindow(model, _ => { })
                {
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStyle = WindowStyle.None,
                    Left = -20000,
                    Top = -20000,
                };
                window.Show();
                window.UpdateLayout();

                // One dispatcher pass at ContextIdle, so the layout and the render have actually
                // happened before the pixels are taken.
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(
                    DispatcherPriority.ContextIdle,
                    new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                window.UpdateLayout();

                int width = (int)Math.Ceiling(window.ActualWidth > 0 ? window.ActualWidth : 720);
                int height = (int)Math.Ceiling(window.ActualHeight > 0 ? window.ActualHeight : 520);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(outPath)) encoder.Save(stream);

                Console.WriteLine($"screenshot_written={outPath} width={width} height={height} bytes={new FileInfo(outPath).Length}");
                model.Dispose();
                window.Close();
                result = 0;
            }
            catch (Exception error)
            {
                Console.WriteLine($"screenshot_failed={error.GetType().Name}: {error.Message}");
                result = 1;
            }
            app.Shutdown();
        };
        app.Run();
        return result;
    }
}
