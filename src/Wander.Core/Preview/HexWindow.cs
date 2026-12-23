namespace Wander.Core.Preview;

/// <summary>
/// The part of a file the hex view holds: pages of <see cref="PageSize"/>
/// bytes around what is on screen, at most <see cref="Capacity"/> of them,
/// the one used longest ago dropped first. A file of any size scrolls
/// in the memory of a few pages; nothing reads it whole.
/// </summary>
public sealed class HexWindow {
    public const int PageSize = 64 * 1024;

    public const int Capacity = 8;

    private readonly Dictionary<long, byte[]> _pages = [];

    /// <summary>Page numbers, the most recently used last.</summary>
    private readonly List<long> _used = [];


    public HexWindow(long length) {
        Length = length;
    }


    public long Length { get; }

    public int Count => _pages.Count;


    /// <summary>The page that holds byte <paramref name="offset"/>.</summary>
    public static long PageOf(long offset) {
        return offset / PageSize;
    }

    /// <summary>Pages of bytes <c>[first, first + count)</c>, within the file, that are not held.</summary>
    public IReadOnlyList<long> Missing(long first, long count) {
        var missing = new List<long>();
        long end = Math.Min(Length, first + count);
        if (first < 0 || end <= first) {
            return missing;
        }

        for (long page = PageOf(first); page <= PageOf(end - 1); page++) {
            if (!_pages.ContainsKey(page)) {
                missing.Add(page);
            }
        }

        return missing;
    }

    /// <summary>Holds a page read from the file; the least recently used one goes past <see cref="Capacity"/>.</summary>
    public void Put(long page, byte[] bytes) {
        _pages[page] = bytes;
        Touch(page);
        while (_used.Count > Capacity) {
            _pages.Remove(_used[0]);
            _used.RemoveAt(0);
        }
    }

    public bool Has(long page) {
        return _pages.ContainsKey(page);
    }

    /// <summary>The byte at <paramref name="offset"/>, when its page is held.</summary>
    public bool TryGet(long offset, out byte value) {
        value = 0;
        if (offset < 0 || offset >= Length || !_pages.TryGetValue(PageOf(offset), out byte[]? bytes)) {
            return false;
        }

        int at = (int)(offset % PageSize);
        if (at >= bytes.Length) {
            return false;
        }

        value = bytes[at];

        return true;
    }

    /// <summary>
    /// Marks the pages of <c>[first, first + count)</c> as just used, so the
    /// ones on screen are the last to go.
    /// </summary>
    public void Use(long first, long count) {
        long end = Math.Min(Length, first + count);
        if (first < 0 || end <= first) {
            return;
        }

        for (long page = PageOf(first); page <= PageOf(end - 1); page++) {
            if (_pages.ContainsKey(page)) {
                Touch(page);
            }
        }
    }

    private void Touch(long page) {
        _used.Remove(page);
        _used.Add(page);
    }
}
