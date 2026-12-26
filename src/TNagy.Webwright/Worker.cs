using System.Text.Json;
using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>A dedicated web worker (see <see cref="Page.Workers"/>) or a service worker (see <see cref="BrowserContext.ServiceWorkers"/>).</summary>
public sealed class Worker
{
    private readonly Func<double> _defaultTimeout;
    private readonly EventQueue _events = new();
    private int _closed;

    internal Worker(CdpSession session, string url, Func<double> defaultTimeout)
    {
        Session = session;
        Url = url;
        _defaultTimeout = defaultTimeout;
        session.EventReceived += OnEvent;
    }

    /// <summary>The URL of the worker script.</summary>
    public string Url { get; }

    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    /// <summary>Raised when the worker is terminated or stopped.</summary>
    public event EventHandler<Worker>? Close;

    /// <summary>Raised when the worker calls a console method.</summary>
    public event EventHandler<ConsoleMessage>? Console;

    /// <summary>Raised for exceptions the worker did not catch.</summary>
    public event Action<PageError>? Error;

    internal CdpSession Session { get; }

    /// <summary>
    /// Evaluates a JavaScript expression in the worker's global scope. When the expression is a function, it is
    /// called and its result returned.
    /// </summary>
    public async Task<T?> EvaluateAsync<T>(string expression, CancellationToken cancellationToken = default)
    {
        var remote = await EvaluateRemoteAsync(expression, returnByValue: true, cancellationToken).ConfigureAwait(false);
        return Script.IsFunction(remote)
            ? await EvaluateAsync<T>(expression, null, cancellationToken).ConfigureAwait(false)
            : Json.ValueOf<T>(remote);
    }

    /// <inheritdoc cref="Page.EvaluateAsync{T}(string, object?, CancellationToken)"/>
    public async Task<T?> EvaluateAsync<T>(string expression, object? arg, CancellationToken cancellationToken = default)
    {
        var evaluated = await EvaluateRemoteAsync(expression, returnByValue: false, cancellationToken).ConfigureAwait(false);
        return Json.ValueOf<T>(await Script.CompleteAsync(Session, evaluated, arg, returnByValue: true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Like <see cref="EvaluateAsync{T}(string, object?, CancellationToken)"/>, returning a reference to the result.</summary>
    public async Task<JSHandle> EvaluateHandleAsync(string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        var evaluated = await EvaluateRemoteAsync(expression, returnByValue: false, cancellationToken).ConfigureAwait(false);
        var remote = await Script.CompleteAsync(Session, evaluated, arg, returnByValue: false, cancellationToken).ConfigureAwait(false);
        return JSHandle.Wrap(Session, null, remote);
    }

    private async Task<JsonElement> EvaluateRemoteAsync(string expression, bool returnByValue, CancellationToken cancellationToken)
    {
        var response = await Session.SendAsync(
            "Runtime.evaluate", new { expression = Script.AsExpression(expression), returnByValue, awaitPromise = true }, cancellationToken).ConfigureAwait(false);
        if (response.TryGetProperty("exceptionDetails", out var details))
        {
            throw new EvaluationException(Page.DescribeException(details));
        }

        return response.GetProperty("result").Clone();
    }

    /// <inheritdoc cref="Page.WaitForFunctionAsync"/>
    public Task WaitForFunctionAsync(string expression, double? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        var wrapped = Script.AsPredicate(expression);
        return Waiter.PollAsync(
            async ct => Json.ValueOf<bool>(await EvaluateRemoteAsync(wrapped, returnByValue: true, ct).ConfigureAwait(false))
                ? Attempt<bool>.Done(true)
                : Attempt<bool>.Pending("expression is falsy"),
            timeout ?? _defaultTimeout(),
            $"waiting for function \"{expression}\" in the worker",
            cancellationToken);
    }

    internal void MarkClosed()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        Session.Abort(method => new TargetClosedException($"Cannot complete \"{method}\": the worker is closed."));
        Session.Dispose();
        _events.Post(() => EventWaiter.RaiseEvent(Close, this, this));
    }

    private void OnEvent(string method, JsonElement parameters)
    {
        if (method == "Runtime.consoleAPICalled" && Console is { } console)
        {
            var message = Page.ParseConsoleMessage(parameters, null, Session, null, this);
            _events.Post(() => EventWaiter.RaiseEvent(console, this, message));
        }
        else if (method == "Runtime.exceptionThrown" && Error is { } error)
        {
            var failure = PageError.Parse(parameters);
            _events.Post(() => EventWaiter.Raise(error, failure));
        }
    }
}
