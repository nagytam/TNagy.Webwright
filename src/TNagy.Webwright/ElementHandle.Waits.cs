using TNagy.Webwright.Internal;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright;

/// <summary>A state an element can be waited for with <see cref="ElementHandle.WaitForElementStateAsync"/>.</summary>
public enum ElementState
{
    /// <summary>Rendered: attached, with a box and no <c>visibility: hidden</c>.</summary>
    Visible,
    /// <summary>Not rendered, or not attached.</summary>
    Hidden,
    /// <summary>Same bounding box in two consecutive animation frames.</summary>
    Stable,
    /// <summary>Not disabled.</summary>
    Enabled,
    /// <summary>Disabled, as a form control or with <c>aria-disabled</c>.</summary>
    Disabled,
    /// <summary>Editable: enabled and not read-only.</summary>
    Editable,
}

/// <summary>Options for <see cref="ElementHandle.WaitForElementStateAsync"/>.</summary>
public sealed class WaitForElementStateOptions
{
    /// <summary>Milliseconds; null uses the page's default timeout.</summary>
    public double? Timeout { get; set; }
}

public sealed partial class ElementHandle
{
    private const string StableScript =
        "function(){ return new Promise(resolve => { const a = this.getBoundingClientRect(); requestAnimationFrame(() => { " +
        "const b = this.getBoundingClientRect(); resolve(a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height); }); }); }";

    /// <summary>
    /// Waits for a descendant matching the CSS selector to reach <see cref="WaitForOptions.State"/>, and returns it. Returns null
    /// for the <c>Hidden</c> and <c>Detached</c> states. Takes CSS only, as <see cref="QuerySelectorAsync"/> does.
    /// </summary>
    public Task<ElementHandle?> WaitForSelectorAsync(string selector, WaitForOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(selector);
        options ??= new WaitForOptions();
        var state = options.State.Value;
        return Waiter.PollAsync<ElementHandle?>(
            async token =>
            {
                var found = await QuerySelectorAsync(selector, token).ConfigureAwait(false);
                switch (state)
                {
                    case WaitForState.Attached:
                        return found is null
                            ? Attempt<ElementHandle?>.Pending("element not found")
                            : Attempt<ElementHandle?>.Done(found);

                    case WaitForState.Detached:
                        if (found is null)
                        {
                            return Attempt<ElementHandle?>.Done(null);
                        }

                        await found.DisposeAsync().ConfigureAwait(false);
                        return Attempt<ElementHandle?>.Pending("element is still attached");

                    case WaitForState.Visible:
                    {
                        if (found is null)
                        {
                            return Attempt<ElementHandle?>.Pending("element not found");
                        }

                        if (await found.IsVisibleAsync(token).ConfigureAwait(false))
                        {
                            return Attempt<ElementHandle?>.Done(found);
                        }

                        await found.DisposeAsync().ConfigureAwait(false);
                        return Attempt<ElementHandle?>.Pending("element is not visible");
                    }

                    default: // Hidden
                    {
                        if (found is null)
                        {
                            return Attempt<ElementHandle?>.Done(null);
                        }

                        var visible = await found.IsVisibleAsync(token).ConfigureAwait(false);
                        await found.DisposeAsync().ConfigureAwait(false);
                        return visible
                            ? Attempt<ElementHandle?>.Pending("element is visible")
                            : Attempt<ElementHandle?>.Done(null);
                    }
                }
            },
            options.Timeout ?? Scope.Page.DefaultTimeout,
            $"waiting for \"{selector}\" to be {state.ToString().ToLowerInvariant()}",
            cancellationToken);
    }

    /// <summary>Waits for the element to reach <paramref name="state"/>.</summary>
    public async Task WaitForElementStateAsync(ElementState state, WaitForElementStateOptions? options = null, CancellationToken cancellationToken = default)
    {
        await Waiter.PollAsync<bool>(
            async token =>
            {
                try
                {
                    var snapshot = await InspectAsync(token).ConfigureAwait(false);
                    var satisfied = state switch
                    {
                        ElementState.Visible => snapshot.Visible,
                        ElementState.Hidden => !snapshot.Visible,
                        ElementState.Enabled => snapshot.Enabled,
                        ElementState.Disabled => !snapshot.Enabled,
                        ElementState.Editable => snapshot.Editable,
                        _ => snapshot.Attached && (await CallValueAsync<bool>(StableScript, token).ConfigureAwait(false)),
                    };
                    return satisfied ? Attempt<bool>.Done(true) : Attempt<bool>.Pending($"element is not {state.ToString().ToLowerInvariant()}");
                }
                catch (CdpException) when (state == ElementState.Hidden)
                {
                    // A detached element is hidden.
                    return Attempt<bool>.Done(true);
                }
                catch (CdpException ex)
                {
                    return Attempt<bool>.Pending("not available: " + ex.Message);
                }
            },
            options?.Timeout ?? Scope.Page.DefaultTimeout,
            $"waiting for element to be {state.ToString().ToLowerInvariant()}",
            cancellationToken).ConfigureAwait(false);
    }
}
