using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Threading;
using GexoClipboard.Core;
using GexoClipboard.Store;

namespace GexoClipboard.App;

/// <summary>
/// What the palette shows: the newest rows, narrowed as he types. The search runs on the
/// reader connection, and typing is debounced by one dispatcher tick so a fast typist
/// does not queue a query per character.
/// </summary>
public sealed class PaletteViewModel : IDisposable
{
    private readonly ItemStore _store;
    private readonly DispatcherTimer _debounce;
    private string _query = string.Empty;
    private int _selectedIndex = -1;
    private bool _disposed;

    public PaletteViewModel(ItemStore store, int pageSize = 100)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        PageSize = pageSize;
        _debounce = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Refresh();
        };
    }

    public ObservableCollection<ItemRecord> Rows { get; } = new();

    public int PageSize { get; }

    public string Query
    {
        get => _query;
        set
        {
            if (_query == value) return;
            _query = value ?? string.Empty;
            _debounce.Stop();
            _debounce.Start();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value) return;
            _selectedIndex = value;
        }
    }

    public ItemRecord? Selected =>
        _selectedIndex >= 0 && _selectedIndex < Rows.Count ? Rows[_selectedIndex] : Rows.FirstOrDefault();

    public void Refresh()
    {
        var rows = string.IsNullOrWhiteSpace(_query)
            ? _store.Recent(PageSize)
            : _store.Search(_query, PageSize);

        Rows.Clear();
        foreach (var row in rows) Rows.Add(row);
        SelectedIndex = Rows.Count > 0 ? 0 : -1;
    }

    public static string Describe(ItemRecord row)
    {
        string kind = ItemKinds.Name(row.Kind) switch
        {
            "text" => "text",
            "files" => "files",
            "html" => "rich text",
            "url" => "link",
            "image" => "image",
            _ => "item",
        };
        string when = DateTimeOffset.FromUnixTimeMilliseconds(row.CreatedAtMs).ToLocalTime().ToString("ddd HH:mm");
        string source = string.IsNullOrEmpty(row.SourceExe) ? "unknown" : row.SourceExe;
        return $"{kind} · {source} · {when}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounce.Stop();
    }
}
