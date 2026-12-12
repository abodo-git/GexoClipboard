using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// Renders the palette to a PNG without showing it on screen, so the README can carry a picture
/// of the real window instead of a drawing of one. Only used to produce documentation.
/// </summary>
internal static class ScreenshotRunner
{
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
                var model = new PaletteViewModel(store);
                model.Refresh();
                var window = new PaletteWindow(model, _ => { })
                {
                    ShowInTaskbar = false,
                    ShowActivated = false,
                };
                var helper = new System.Windows.Interop.WindowInteropHelper(window);
                helper.EnsureHandle();
                window.WarmLayout();
                window.UpdateLayout();

                var root = (FrameworkElement)window.Content;
                int width = (int)Math.Ceiling(root.ActualWidth > 0 ? root.ActualWidth : 720);
                int height = (int)Math.Ceiling(root.ActualHeight > 0 ? root.ActualHeight : 520);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(outPath)) encoder.Save(stream);
                Console.WriteLine($"screenshot_written={outPath} width={width} height={height}");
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
