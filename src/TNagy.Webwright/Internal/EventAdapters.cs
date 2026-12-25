namespace TNagy.Webwright.Internal;

/// <summary>Remembers the handler subscribed to a class event for each handler subscribed through an interface, whose
/// arguments are typed as interfaces, so that unsubscribing removes the same one.</summary>
internal sealed class EventAdapters
{
    private readonly List<(string Event, Delegate Handler, Delegate Adapter)> _adapters = new();

    public T? Add<T>(string eventName, Delegate? handler, Func<T> create) where T : Delegate
    {
        if (handler is null)
        {
            return null;
        }

        var adapter = create();
        lock (_adapters)
        {
            _adapters.Add((eventName, handler, adapter));
        }

        return adapter;
    }

    /// <summary>The adapter of the latest subscription of <paramref name="handler"/>, or null when there is none.</summary>
    public T? Remove<T>(string eventName, Delegate? handler) where T : Delegate
    {
        lock (_adapters)
        {
            var index = _adapters.FindLastIndex(a => a.Event == eventName && a.Handler.Equals(handler));
            if (index < 0)
            {
                return null;
            }

            var adapter = (T)_adapters[index].Adapter;
            _adapters.RemoveAt(index);
            return adapter;
        }
    }
}
