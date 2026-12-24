namespace TNagy.Webwright.Internal;

/// <summary>The routes of a page or a context.</summary>
internal sealed class RouteTable
{
    private readonly List<Entry> _entries = new();

    public bool IsEmpty
    {
        get
        {
            lock (_entries)
            {
                return _entries.Count == 0;
            }
        }
    }

    public void Add(UrlMatcher matcher, Func<Route, Task> handler, int? times)
    {
        if (times is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(times), "Times must be at least 1.");
        }

        lock (_entries)
        {
            _entries.Add(new Entry(this, matcher, handler, times));
        }
    }

    /// <summary>Removes by the pattern's source object and handler; null matches anything.</summary>
    public void Remove(object? pattern, Func<Route, Task>? handler)
    {
        lock (_entries)
        {
            _entries.RemoveAll(e =>
                (pattern is null || Same(e.Matcher.Source, pattern)) && (handler is null || e.Handler == handler));
        }
    }

    // Two Regex objects with the same pattern and options are the same pattern.
    private static bool Same(object first, object second) =>
        first is System.Text.RegularExpressions.Regex a && second is System.Text.RegularExpressions.Regex b
            ? a.ToString() == b.ToString() && a.Options == b.Options
            : first.Equals(second);

    /// <summary>Adds the matching routes, newest first.</summary>
    public void Collect(string url, List<Entry> into)
    {
        Entry[] entries;
        lock (_entries)
        {
            entries = _entries.ToArray();
        }

        // Matched outside the lock: predicates are user code.
        for (var i = entries.Length - 1; i >= 0; i--)
        {
            if (entries[i].Matcher.Matches(url))
            {
                into.Add(entries[i]);
            }
        }
    }

    internal sealed class Entry(RouteTable table, UrlMatcher matcher, Func<Route, Task> handler, int? times)
    {
        private int? _remaining = times;

        public UrlMatcher Matcher { get; } = matcher;

        public Func<Route, Task> Handler { get; } = handler;

        /// <summary>Counts one use. False when the route has none left.</summary>
        public bool TryUse()
        {
            lock (table._entries)
            {
                if (_remaining is null)
                {
                    return true;
                }

                if (_remaining == 0)
                {
                    return false;
                }

                if (--_remaining == 0)
                {
                    table._entries.Remove(this);
                }

                return true;
            }
        }
    }
}
