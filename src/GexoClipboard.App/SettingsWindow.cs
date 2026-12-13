using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GexoClipboard.Core;
using GexoClipboard.Platform;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// Settings: the hotkey with a live test, the ignore list, the store size, and cleanup
/// with the preview that has to come before anything is deleted (section 12.2).
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly AppHost _host;
    private readonly TextBox _hotkey;
    private readonly TextBlock _hotkeyResult;
    private readonly TextBox _ignoreList;
    private readonly CheckBox _warm;
    private readonly CheckBox _autostart;
    private readonly TextBlock _sizes;

    public SettingsWindow(AppHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));

        Title = "GexoClipboard settings";
        Width = 560;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22));
        Foreground = Brushes.White;

        var panel = new StackPanel { Margin = new Thickness(16) };

        panel.Children.Add(Label("Hotkey"));
        _hotkey = new TextBox { Text = host.Settings.Hotkey, FontSize = 14, Padding = new Thickness(6) };
        panel.Children.Add(_hotkey);

        var testButton = new Button { Content = "Test this combination", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
        testButton.Click += (_, _) => TestHotkey();
        panel.Children.Add(testButton);

        _hotkeyResult = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 12),
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA6)),
            Text = host.Hotkeys.Live is { } live
                ? $"Live now: {live.Describe()}"
                : "Nothing armed yet.",
        };
        panel.Children.Add(_hotkeyResult);

        panel.Children.Add(Label("Programs never captured (one per line)"));
        _ignoreList = new TextBox
        {
            Text = string.Join(Environment.NewLine, host.Settings.IgnoreList),
            AcceptsReturn = true,
            Height = 120,
            FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        panel.Children.Add(_ignoreList);

        _warm = new CheckBox
        {
            Content = "Create the palette at startup, so the first press of the day is not slow "
                      + "(about 0.16 s at login; helps most just after a reboot)",
            IsChecked = host.Settings.WarmPaletteOnStart,
            Margin = new Thickness(0, 8, 0, 12),
            Foreground = Brushes.White,
        };
        panel.Children.Add(_warm);

        _autostart = new CheckBox
        {
            Content = "Start with Windows (a shortcut in your Startup folder)",
            IsChecked = Autostart.IsEnabled(),
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = Brushes.White,
        };
        panel.Children.Add(_autostart);

        panel.Children.Add(Label("Store"));
        _sizes = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 12),
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA6)),
        };
        panel.Children.Add(_sizes);

        if (_host.StartupSweep is { Skipped: true } sweep)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"At startup the images folder held {sweep.ImageFilesOnDisk:N0} pictures but the database "
                       + "had no entries, so nothing was deleted. That usually means the database was lost, and "
                       + "the pictures are still there.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0xB0, 0x60)),
            });
        }
        UpdateSizes();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Button("Save", Save));
        buttons.Children.Add(Button("Clear history", ClearHistory));
        buttons.Children.Add(Button("Close", Close));
        panel.Children.Add(buttons);

        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Margin = new Thickness(0, 10, 0, 4),
        FontWeight = FontWeights.SemiBold,
    };

    private static Button Button(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 5, 10, 5) };
        button.Click += (_, _) => action();
        return button;
    }

    private void TestHotkey()
    {
        if (!HotkeyBinding.TryParse(_hotkey.Text, out var binding, out string? error))
        {
            _hotkeyResult.Text = error;
            return;
        }

        var result = _host.Hotkeys.Arm(binding);
        _hotkeyResult.Text = result.Message;
        if (result.Live is { } live)
        {
            _host.Settings.Hotkey = live.Describe();
        }
    }

    private void Save()
    {
        if (HotkeyBinding.TryParse(_hotkey.Text, out var binding, out string? error))
        {
            _host.Settings.Hotkey = binding.Describe();
        }
        else
        {
            _hotkeyResult.Text = error;
        }

        _host.Settings.WarmPaletteOnStart = _warm.IsChecked == true;
        if (_autostart.IsChecked == true) Autostart.Enable(out _);
        else Autostart.Disable(out _);
        _host.Settings.IgnoreList = _ignoreList.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        _host.Settings.Save(_host.Paths);
        Close();
    }

    /// <summary>
    /// Clear history: the preview first, in the same dialog that asks, with the count, the
    /// bytes and the boundary. Nothing is deleted unless he says yes.
    /// </summary>
    private void ClearHistory()
    {
        var engine = new CleanupEngine(_host.Store);
        var preview = engine.Preview(new CleanupRequest(CleanupMode.ByAge,
            OlderThanMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000));

        if (preview.Empty)
        {
            MessageBox.Show("There is nothing to clear.", "GexoClipboard", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string oldest = preview.Oldest is { } o ? $"{o.Preview} ({DateTimeOffset.FromUnixTimeMilliseconds(o.CreatedAtMs).ToLocalTime():g})" : "none";
        string newest = preview.Newest is { } n ? $"{n.Preview} ({DateTimeOffset.FromUnixTimeMilliseconds(n.CreatedAtMs).ToLocalTime():g})" : "none";
        string message =
            $"Delete {preview.Count:N0} entries, freeing about {preview.Bytes / 1024.0 / 1024.0:F1} MB " +
            $"({preview.ImageBytes / 1024.0 / 1024.0:F1} MB of images).\n\n" +
            $"Oldest that will go: {oldest}\nNewest that will go: {newest}\n\n" +
            "Pinned entries are kept.";

        var answer = MessageBox.Show(message, "Clear history", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        var result = engine.Apply(preview);
        MessageBox.Show($"Deleted {result.Deleted:N0} entries.", "GexoClipboard", MessageBoxButton.OK, MessageBoxImage.Information);
        UpdateSizes();
    }

    private void UpdateSizes()
    {
        var stats = _host.Store.Stats();
        _sizes.Text = $"{stats.Items:N0} entries ({stats.TextItems:N0} text, {stats.ImageItems:N0} images), " +
                      $"{stats.PinnedItems:N0} pinned.\nDatabase {stats.DatabaseBytes / 1024.0 / 1024.0:F1} MB, " +
                      $"images {stats.ImageBytes / 1024.0 / 1024.0:F1} MB in {stats.ImageFiles:N0} files.";
    }
}
