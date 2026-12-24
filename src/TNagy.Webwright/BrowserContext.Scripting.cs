using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Init scripts and exposed functions of every page of the context.</summary>
public sealed partial class BrowserContext
{
    // Both guarded by _pages.
    private readonly List<InitScript> _initScripts = new();
    private readonly Dictionary<string, Binding> _bindings = new();

    /// <summary>
    /// Runs <paramref name="script"/> in every document and frame of every page of the context, popups included,
    /// loaded from now on, before the page's own scripts.
    /// </summary>
    public Task AddInitScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        var added = new InitScript(script);
        lock (_pages)
        {
            _initScripts.Add(added);
        }

        return Task.WhenAll(AttachedPages().Select(page => Ignore(page.InstallAsync(added, binding: false, cancellationToken))));
    }

    /// <summary>Like <see cref="AddInitScriptAsync"/>, with the script read from a file.</summary>
    public async Task AddInitScriptPathAsync(string path, CancellationToken cancellationToken = default) =>
        await AddInitScriptAsync(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc cref="TNagy.Webwright.Page.ExposeFunctionAsync"/>
    public Task ExposeFunctionAsync(string name, Delegate callback, CancellationToken cancellationToken = default) =>
        ExposeAsync(TNagy.Webwright.Page.CreateBinding(name, callback, hasSource: false), cancellationToken);

    /// <inheritdoc cref="TNagy.Webwright.Page.ExposeBindingAsync"/>
    public Task ExposeBindingAsync(string name, Delegate callback, CancellationToken cancellationToken = default) =>
        ExposeAsync(TNagy.Webwright.Page.CreateBinding(name, callback, hasSource: true), cancellationToken);

    private Task ExposeAsync(Binding binding, CancellationToken cancellationToken)
    {
        var pages = AttachedPages();
        lock (_pages)
        {
            if (pages.Any(p => p.HasBinding(binding.Name)) || !_bindings.TryAdd(binding.Name, binding))
            {
                throw new WebwrightException($"\"{binding.Name}\" is already exposed.");
            }
        }

        return Task.WhenAll(AttachedPages().Select(page => Ignore(page.InstallAsync(binding.Script, binding: true, cancellationToken))));
    }

    internal InitScript[] InitScripts()
    {
        lock (_pages)
        {
            return _initScripts.ToArray();
        }
    }

    internal Binding[] Bindings()
    {
        lock (_pages)
        {
            return _bindings.Values.ToArray();
        }
    }

    internal Binding? FindBinding(string name)
    {
        lock (_pages)
        {
            return _bindings.GetValueOrDefault(name);
        }
    }

    internal bool HasBinding(string name) => FindBinding(name) is not null;
}
