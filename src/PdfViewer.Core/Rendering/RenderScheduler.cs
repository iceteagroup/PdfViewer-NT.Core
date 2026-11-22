// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;

namespace PdfEngine.Rendering;

/// <summary>
/// A rendered tile (or page preview, or thumbnail): the pixels from PDFium, and the image the UI framework made of
/// them (<see cref="HostImage"/>), created on the UI thread the first time it is drawn.
/// </summary>
public sealed class PdfTile
{
    internal PdfTile(PdfTileKey key, int version, PdfBitmap bitmap)
    {
        Key = key;
        Version = version;
        Bitmap = bitmap;
        Bytes = (long)bitmap.Stride * bitmap.Height;
    }

    public PdfTileKey Key { get; }

    /// <summary>The page content version the tile shows (a newer one is rendered after a change).</summary>
    public int Version { get; }

    /// <summary>The pixels; released (null) once <see cref="HostImage"/> is set and <see cref="KeepBitmap"/> is false.</summary>
    public PdfBitmap? Bitmap { get; private set; }

    public int Width => Key.Width;
    public int Height => Key.Height;

    internal long Bytes { get; }
    internal long LastUsed;

    /// <summary>Keeps <see cref="Bitmap"/> after the host image is made (for hosts that need the pixels again).</summary>
    public static bool KeepBitmap { get; set; }

    /// <summary>The image of the UI framework (a Bitmap, an ImageSource...), disposed with the tile when it is IDisposable.</summary>
    public object? HostImage { get; private set; }

    /// <summary>Returns the host image, creating it from the pixels the first time.</summary>
    public T GetHostImage<T>(Func<PdfBitmap, T> create) where T : class
    {
        if (HostImage is T image)
            return image;
        if (Bitmap == null)
            throw new InvalidOperationException("The tile's pixels were released.");
        image = create(Bitmap);
        HostImage = image;
        if (!KeepBitmap)
            Bitmap = null;
        return image;
    }

    internal void Release()
    {
        (HostImage as IDisposable)?.Dispose();
        HostImage = null;
        Bitmap = null;
    }
}

/// <summary>What a tile shows: a region of a page at a scale and rotation, or the whole page (preview, thumbnail).</summary>
public readonly record struct PdfTileKey(int PageIndex, PdfTileKind Kind, int ScaleKey, int Rotation, int X, int Y, int Width, int Height)
{
    public double Scale => ScaleKey / 10000.0;

    public static int ToScaleKey(double scale) => (int)Math.Round(scale * 10000);
}

public enum PdfTileKind
{
    /// <summary>A region of a page at the zoom of the view.</summary>
    Tile,
    /// <summary>The whole page, small, drawn stretched while tiles are being rendered.</summary>
    Preview,
    /// <summary>The whole page for the thumbnails panel.</summary>
    Thumbnail,
}

/// <summary>
/// Renders tiles on a background thread, most important first, and caches them (least recently used tiles are
/// dropped past a memory budget). Results are handed to the UI thread with <see cref="IPdfViewHost.Post"/>.
/// </summary>
internal sealed class RenderScheduler : IDisposable
{
    private readonly IPdfViewHost _host;
    private readonly object _queueLock = new();
    private readonly List<(PdfTileKey Key, int Version, int Priority)> _queue = new();
    private readonly HashSet<PdfTileKey> _queued = new();
    private readonly Dictionary<PdfTileKey, PdfTile> _cache = new();
    private readonly Thread _thread;
    private readonly AutoResetEvent _wake = new(false);
    private PdfDocument? _document;
    private int _generation;
    private bool _disposed;
    private long _bytes;
    private long _clock;
    private long _frameStart;

    public RenderScheduler(IPdfViewHost host)
    {
        _host = host;
        _thread = new Thread(Run) { IsBackground = true, Name = "PdfViewer renderer" };
        _thread.Start();
    }

    /// <summary>The memory the cached tiles may use (bytes).</summary>
    public long Budget { get; set; } = 256L * 1024 * 1024;

    public PdfRenderFlags Flags { get; set; } = PdfRenderFlags.Default;

    /// <summary>Raised on the UI thread when a tile was rendered.</summary>
    public event Action<PdfTile>? TileRendered;

    public PdfDocument? Document
    {
        get => _document;
        set
        {
            lock (_queueLock)
            {
                _document = value;
                _generation++;
                _queue.Clear();
                _queued.Clear();
            }
            Clear();
        }
    }

    /// <summary>Drops every cached tile (UI thread).</summary>
    public void Clear()
    {
        foreach (PdfTile tile in _cache.Values)
            tile.Release();
        _cache.Clear();
        _bytes = 0;
    }

    /// <summary>Drops the cached tiles of a page except the previews and thumbnails (UI thread).</summary>
    public void ClearPage(int pageIndex, bool all)
    {
        var remove = new List<PdfTileKey>();
        foreach (var pair in _cache)
        {
            if (pair.Key.PageIndex == pageIndex && (all || pair.Key.Kind == PdfTileKind.Tile))
                remove.Add(pair.Key);
        }
        foreach (PdfTileKey key in remove)
            Remove(key);
    }

    /// <summary>A cached tile (UI thread), or null.</summary>
    public PdfTile? Get(PdfTileKey key)
    {
        if (_cache.TryGetValue(key, out PdfTile? tile))
        {
            tile.LastUsed = ++_clock;
            return tile;
        }
        return null;
    }

    /// <summary>Starts a new list of requests (each paint makes one; requests not made again are dropped).</summary>
    public void BeginRequests()
    {
        _frameStart = _clock;
        lock (_queueLock)
        {
            _queue.Clear();
            _queued.Clear();
        }
    }

    /// <summary>Asks for a tile; lower priorities render first.</summary>
    public void Request(PdfTileKey key, int version, int priority)
    {
        lock (_queueLock)
        {
            if (_queued.Add(key))
                _queue.Add((key, version, priority));
        }
    }

    /// <summary>Lets the worker start on the requests.</summary>
    public void EndRequests()
    {
        lock (_queueLock)
        {
            if (_queue.Count > 0)
            {
                _queue.Sort((a, b) => a.Priority.CompareTo(b.Priority));
                _wake.Set();
            }
        }
    }

    private void Run()
    {
        while (true)
        {
            _wake.WaitOne();
            while (true)
            {
                PdfTileKey key;
                int version, generation;
                PdfDocument? document;
                lock (_queueLock)
                {
                    if (_disposed)
                        return;
                    if (_queue.Count == 0)
                        break;
                    (key, version, _) = _queue[0];
                    _queue.RemoveAt(0);
                    _queued.Remove(key);
                    generation = _generation;
                    document = _document;
                }
                if (document == null || document.IsDisposed || key.PageIndex >= document.PageCount)
                    continue;
                PdfBitmap bitmap;
                try
                {
                    PdfPage page = document.GetPage(key.PageIndex);
                    bitmap = key.Kind == PdfTileKind.Tile
                        ? PdfRenderer.Render(page, key.Scale, key.Rotation, key.X, key.Y, key.Width, key.Height, Flags)
                        : PdfRenderer.Render(page, key.Scale, key.Rotation, 0, 0, key.Width, key.Height, Flags);
                }
                catch (Exception e) when (e is PdfException or ObjectDisposedException)
                {
                    continue;
                }
                var tile = new PdfTile(key, version, bitmap);
                _host.Post(() =>
                {
                    if (generation != _generation || _disposed)
                        return;
                    Add(tile);
                    TileRendered?.Invoke(tile);
                });
            }
        }
    }

    private void Add(PdfTile tile)
    {
        if (_cache.TryGetValue(tile.Key, out PdfTile? old))
        {
            if (old.Version > tile.Version)
                return;
            Remove(tile.Key);
        }
        tile.LastUsed = ++_clock;
        _cache[tile.Key] = tile;
        _bytes += tile.Bytes;
        if (_bytes > Budget)
            Trim();
    }

    private void Remove(PdfTileKey key)
    {
        if (_cache.Remove(key, out PdfTile? tile))
        {
            _bytes -= tile.Bytes;
            tile.Release();
        }
    }

    private void Trim()
    {
        var tiles = new List<PdfTile>(_cache.Values);
        tiles.Sort((a, b) => a.LastUsed.CompareTo(b.LastUsed));
        foreach (PdfTile t in tiles)
        {
            if (_bytes <= Budget * 3 / 4)
                break;
            // What the last paint drew stays.
            if (t.LastUsed > _frameStart)
                continue;
            Remove(t.Key);
        }
    }

    public void Dispose()
    {
        lock (_queueLock)
        {
            _disposed = true;
            _queue.Clear();
        }
        _wake.Set();
        Clear();
    }
}
