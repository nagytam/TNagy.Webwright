namespace TNagy.Webwright;

/// <summary>Web platform features.</summary>
public sealed partial class Page
{
    private FedCm? _fedCm;
    private WebAudio? _webAudio;
    private Animations? _animations;

    /// <summary>"Sign in with" dialogs of Federated Credential Management.</summary>
    public FedCm FedCm => _fedCm ?? Interlocked.CompareExchange(ref _fedCm, new FedCm(this), null) ?? _fedCm;

    /// <summary>The page's Web Audio graphs.</summary>
    public WebAudio WebAudio => _webAudio ?? Interlocked.CompareExchange(ref _webAudio, new WebAudio(this), null) ?? _webAudio;

    /// <summary>The page's animations.</summary>
    public Animations Animations => _animations ?? Interlocked.CompareExchange(ref _animations, new Animations(this), null) ?? _animations;

    /// <summary>The origin's Cache Storage.</summary>
    public CacheStorage CacheStorage => new(this);

    /// <summary>Storage usage and quota of an origin, and clearing all of its site data.</summary>
    public SiteStorage SiteStorage => new(this);

    /// <summary>The origin of the page, the key its storage is scoped by.</summary>
    internal string Origin()
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new WebwrightException($"Storage needs an http(s) page; the page is at \"{Url}\".");
        }

        return $"{uri.Scheme}://{uri.Authority}";
    }
}
