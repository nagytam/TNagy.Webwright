using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

public sealed partial class Locator
{
    /// <summary>The text set by <see cref="Describe"/>.</summary>
    internal string? DescribedAs { get; init; }

    /// <summary>The description set with <see cref="Describe"/>, or null.</summary>
    public string? Description => DescribedAs;

    /// <summary>
    /// Returns this locator with a description. The description is shown in the messages of failed actions and
    /// assertions, and in traces.
    /// </summary>
    public Locator Describe(string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        return new(Page, _steps, _frame) { DescribedAs = description };
    }

    /// <summary>Matches the elements of this locator that are inside the elements of <paramref name="container"/>.</summary>
    public Locator Within(Locator container)
    {
        ArgumentNullException.ThrowIfNull(container);
        if (container.Page != Page)
        {
            throw new ArgumentException("Both locators must belong to the same page.", nameof(container));
        }

        return new(Page, container._steps.Concat(_steps).ToArray(), container._frame ?? _frame) { DescribedAs = DescribedAs };
    }

    /// <summary>This locator, narrowed to the elements that are visible.</summary>
    public Locator Visible => Filter(new FilterOptions { Visible = true });

    /// <summary>The elements matching right now, as element handles. Does not wait.</summary>
    public async Task<IReadOnlyList<ElementHandle>> ElementHandlesAsync(CancellationToken cancellationToken = default)
    {
        var handles = new List<ElementHandle>();
        foreach (var element in await AllAsync(cancellationToken).ConfigureAwait(false))
        {
            handles.Add(await element.ElementHandleAsync(null, cancellationToken).ConfigureAwait(false));
        }

        return handles;
    }

    /// <summary>Runs <paramref name="expression"/> with the array of matching elements as its first argument, and <paramref name="arg"/> as the second.</summary>
    public async Task<T?> EvaluateAllAsync<T>(string expression, object? arg = null, CancellationToken cancellationToken = default)
    {
        await using var elements = await ElementArrayAsync(cancellationToken).ConfigureAwait(false);
        return await elements.EvaluateAsync<T>(expression, arg, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until <paramref name="expression"/>, run with the element as its first argument and <paramref name="arg"/>
    /// as the second, returns a truthy value.
    /// </summary>
    public Task WaitForFunctionAsync(string expression, object? arg = null, double? timeout = null, CancellationToken cancellationToken = default) =>
        PerformAsync<bool>("wait for function", timeout, null, async (element, token) =>
        {
            var result = await element.EvaluateAsync<bool>(expression, arg, token).ConfigureAwait(false);
            return result == true
                ? Attempt<bool>.Done(true)
                : Attempt<bool>.Pending("the function returned a falsy value");
        }, cancellationToken);

    /// <summary>Returns this locator. Locators here are not rewritten to CSS, so there is nothing to normalize.</summary>
    public Task<Locator> NormalizeAsync(CancellationToken cancellationToken = default) => Task.FromResult(this);

    /// <summary>Outlines the first element of the locator until the returned object is disposed.</summary>
    public async Task<IAsyncDisposable> HighlightAsync(CancellationToken cancellationToken = default)
    {
        await using (var element = await ElementHandleAsync(null, cancellationToken).ConfigureAwait(false))
        {
            await Page.Session.SendAsync("DOM.enable", null, cancellationToken).ConfigureAwait(false);
            await Page.Session.SendAsync("Overlay.enable", null, cancellationToken).ConfigureAwait(false);
            await Page.Session.SendAsync(
                "Overlay.highlightNode",
                new
                {
                    highlightConfig = new
                    {
                        contentColor = new { r = 111, g = 168, b = 220, a = 0.66 },
                        borderColor = new { r = 255, g = 0, b = 0, a = 0.5 },
                    },
                    objectId = element.ObjectId,
                },
                cancellationToken).ConfigureAwait(false);
        }

        return new HighlightScope(Page);
    }

    private sealed class HighlightScope(Page page) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(page.HideHighlightAsync());
    }

    /// <summary>Removes the highlights of the page.</summary>
    public Task HideHighlightAsync(CancellationToken cancellationToken = default) => Page.HideHighlightAsync(cancellationToken);

    // Helpers for the query and evaluation methods of Page and Frame.

    /// <summary>The first matching element, or null when none matches. Does not wait.</summary>
    internal async Task<ElementHandle?> FirstElementOrNullAsync(CancellationToken cancellationToken)
    {
        if (await CountAsync(cancellationToken).ConfigureAwait(false) == 0)
        {
            return null;
        }

        return await Nth(0).ElementHandleAsync(null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The matching elements as one JavaScript array.</summary>
    internal async Task<JSHandle> ElementArrayAsync(CancellationToken cancellationToken)
    {
        var handles = await ElementHandlesAsync(cancellationToken).ConfigureAwait(false);
        var scope = handles.Count > 0 ? handles[0].Scope : _frame ?? Page.MainFrame;
        return await scope.EvaluateHandleAsync("(elements) => elements", handles, cancellationToken).ConfigureAwait(false);
    }
}
