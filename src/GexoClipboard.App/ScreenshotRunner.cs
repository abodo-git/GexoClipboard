using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
