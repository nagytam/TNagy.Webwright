using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>
/// Tools that a frame registers through the experimental <c>navigator.modelContext</c> browser API (WebMCP). The
/// browser has to provide that API; a browser without it makes <see cref="ToolsAsync"/> throw.
/// </summary>
public interface IWebMCP
{
    /// <summary>The tools the frame has registered.</summary>
    Task<IReadOnlyList<WebMCPTool>> ToolsAsync(WebMCPToolsOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Calls a registered tool with <paramref name="input"/> and returns its result as JSON.</summary>
    Task<JsonElement?> CallToolAsync(string name, object? input, WebMCPCallToolOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Calls a registered tool and deserializes its result.</summary>
    Task<T?> CallToolAsync<T>(string name, object? input, WebMCPCallToolOptions? options = null, CancellationToken cancellationToken = default);
}

/// <summary>Hints the page gives about a tool.</summary>
public sealed class WebMCPToolAnnotations
{
    public bool? ReadOnly { get; set; }

    public bool? UntrustedContent { get; set; }

    public bool? Consequential { get; set; }
}

/// <summary>A tool a frame has registered.</summary>
public sealed class WebMCPTool
{
    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>The JSON Schema of the tool's input.</summary>
    public object? InputSchema { get; set; }

    public WebMCPToolAnnotations? Annotations { get; set; }
}

/// <summary>Options for <see cref="IWebMCP.ToolsAsync"/>.</summary>
public sealed class WebMCPToolsOptions
{
    /// <summary>Maximum time in milliseconds.</summary>
    public double? Timeout { get; set; }
}

/// <summary>Options for <see cref="IWebMCP.CallToolAsync"/>.</summary>
public sealed class WebMCPCallToolOptions
{
    /// <summary>Maximum time in milliseconds.</summary>
    public double? Timeout { get; set; }
}

/// <summary>The WebMCP tools of one frame.</summary>
public sealed class WebMCP : IWebMCP
{
    private readonly Frame _frame;

    internal WebMCP(Frame frame) => _frame = frame;

    public async Task<IReadOnlyList<WebMCPTool>> ToolsAsync(WebMCPToolsOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var deadline = Deadline(options?.Timeout, cancellationToken);
        var json = await _frame.EvaluateAsync<string>("() => window.__webwright.webmcpTools()", null, deadline.Token).ConfigureAwait(false);
        if (json is null)
        {
            throw new NotSupportedException("This browser does not provide navigator.modelContext, so the page has no WebMCP tools.");
        }

        return JsonSerializer.Deserialize<List<WebMCPTool>>(json, Json.Options) ?? new List<WebMCPTool>();
    }

    public Task<JsonElement?> CallToolAsync(string name, object? input, WebMCPCallToolOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return CallCoreAsync(name, input, options?.Timeout, cancellationToken).ContinueWith(
            static t => t.Result is { Length: > 0 } json ? JsonSerializer.Deserialize<JsonElement?>(json, Json.Options) : null,
            TaskScheduler.Default);
    }

    public async Task<T?> CallToolAsync<T>(string name, object? input, WebMCPCallToolOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var json = await CallCoreAsync(name, input, options?.Timeout, cancellationToken).ConfigureAwait(false);
        return json is { Length: > 0 } text ? JsonSerializer.Deserialize<T>(text, Json.Options) : default;
    }

    // The tool's result, as JSON text; null when the tool returned nothing.
    private async Task<string?> CallCoreAsync(string name, object? input, double? timeout, CancellationToken cancellationToken)
    {
        using var deadline = Deadline(timeout, cancellationToken);
        return await _frame.EvaluateAsync<string>(
            "(args) => window.__webwright.webmcpCall(args.name, args.input)",
            new { name, input },
            deadline.Token).ConfigureAwait(false);
    }

    private static CancellationTokenSource Deadline(double? timeout, CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout is { } ms and > 0)
        {
            source.CancelAfter(TimeSpan.FromMilliseconds(ms));
        }

        return source;
    }
}
