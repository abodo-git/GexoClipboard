using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// The palette: a borderless window with a search box and the list. It takes focus so he
/// can type, and it hands focus back to the window he came from when it closes
/// (section 9.1). The layout is built here rather than in XAML so the whole window is one
/// file with no generated code in the way.
/// </summary>
public sealed class PaletteWindow : Window
{
    private readonly PaletteViewModel _model;
    private readonly Action<ItemRecord?> _onPick;
    private readonly TextBox _search;
    private readonly TextBlock _placeholder;
    private readonly ListBox _list;
    private readonly TextBlock _footer;

    public PaletteWindow(PaletteViewModel model, Action<ItemRecord?> onPick)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _onPick = onPick;

        Title = "GexoClipboard";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 620;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x22));
        Foreground = Brushes.White;

        _search = new TextBox
        {
            FontSize = 16,
            Padding = new Thickness(10, 8, 10, 8),
            Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x30)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            CaretBrush = Brushes.White,
        };
        _search.TextChanged += (_, _) =>
        {
            _model.Query = _search.Text;
            _placeholder.Visibility = string.IsNullOrEmpty(_search.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };

        // Says what typing does, not what the box is: he never has to click it, so the line
        // that matters is that he can just type. It disappears the moment there is text.
        _placeholder = new TextBlock
        {
            Text = "اكتب عشان تدور",
            FontSize = 16,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x86)),
            IsHitTestVisible = false,
            FlowDirection = FlowDirection.RightToLeft,
        };

        _list = new ListBox
        {
            ItemsSource = _model.Rows,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        _list.ItemTemplate = BuildItemTemplate();
        _list.SelectionChanged += (_, _) => _model.SelectedIndex = _list.SelectedIndex;

        _footer = new TextBlock
        {
            Text = "Enter copy · Esc close · typing searches",
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA6)),
            Margin = new Thickness(10, 4, 10, 6),
            FontSize = 11,
        };

        var searchRow = new Grid();
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_placeholder);

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(searchRow, 0);
        Grid.SetRow(_list, 1);
        Grid.SetRow(_footer, 2);
        layout.Children.Add(searchRow);
        layout.Children.Add(_list);
        layout.Children.Add(_footer);
        Content = layout;

        PreviewKeyDown += OnKeyDown;
    }

    public PaletteViewModel Model => _model;

    /// <summary>Places the window on the primary monitor, shows it and focuses the search box.</summary>
    public void ShowNearCursor()
    {
        Rect area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + Math.Max(40, (area.Height - Height) / 3);
        Show();
        Activate();
        _search.Focus();
        _search.SelectAll();
    }

    /// <summary>
    /// Shows the palette and returns the milliseconds until it is laid out and rendered.
    /// The data path was measured at 0.2 ms; everything above that is Windows and WPF.
    /// </summary>
    public double ShowAndMeasure()
    {
        var stopwatch = Stopwatch.StartNew();
        ShowNearCursor();
        UpdateLayout();
        _list.UpdateLayout();
        Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        stopwatch.Stop();
        return stopwatch.Elapsed.TotalMilliseconds;
    }

    /// <summary>Forces a layout pass without showing the window, for the startup warm-up.</summary>
    public void WarmLayout()
    {
        var size = new System.Windows.Size(
            double.IsNaN(Width) ? 720 : Width,
            double.IsNaN(Height) ? 520 : Height);
        Measure(size);
        Arrange(new System.Windows.Rect(size));
        UpdateLayout();
    }

    public void FocusSearch() => _search.Focus();

    public void Pick() => _onPick(_model.Selected);

    public void Cancel() => _onPick(null);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Cancel();
                e.Handled = true;
                break;
            case Key.Enter:
                Pick();
                e.Handled = true;
                break;
            case Key.Down:
                if (_list.SelectedIndex < _list.Items.Count - 1) _list.SelectedIndex++;
                e.Handled = true;
                break;
            case Key.Up:
                if (_list.SelectedIndex > 0) _list.SelectedIndex--;
                e.Handled = true;
                break;
            case Key.Delete:
                // Deleting an entry is a write; the shell asks the host to do it.
                DeleteRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    public event EventHandler? DeleteRequested;

    private static DataTemplate BuildItemTemplate()
    {
        var template = new DataTemplate();
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(8, 6, 8, 6));

        var thumb = new FrameworkElementFactory(typeof(Image));
        thumb.SetValue(FrameworkElement.WidthProperty, 32.0);
        thumb.SetValue(FrameworkElement.HeightProperty, 32.0);
        thumb.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        thumb.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(ItemRecord.Thumb))
        {
            Converter = new ThumbnailConverter(),
        });
        panel.AppendChild(thumb);

        var texts = new FrameworkElementFactory(typeof(StackPanel));
        var preview = new FrameworkElementFactory(typeof(TextBlock));
        preview.SetValue(TextBlock.FontSizeProperty, 13.0);
        preview.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        preview.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(ItemRecord.Preview)));
        var meta = new FrameworkElementFactory(typeof(TextBlock));
        meta.SetValue(TextBlock.FontSizeProperty, 10.5);
        meta.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA6)));
        meta.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(".")
        {
            Converter = new MetaConverter(),
        });
        texts.AppendChild(preview);
        texts.AppendChild(meta);
        panel.AppendChild(texts);

        template.VisualTree = panel;
        return template;
    }
}

/// <summary>Rows carry a PNG thumbnail; the list draws it as an image and nothing else.</summary>
internal sealed class ThumbnailConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } bytes) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

internal sealed class MetaConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        value is ItemRecord row ? PaletteViewModel.Describe(row) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}
