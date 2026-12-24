using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>A locator generated for an element, with the C# that creates it.</summary>
/// <param name="Locator">The locator.</param>
/// <param name="Code">An expression such as <c>page.GetByRole("button", new() { Name = "Save", Exact = true })</c>.</param>
public sealed record PickedLocator(Locator Locator, string Code);

/// <summary>Picking locators.</summary>
public sealed partial class Page
{
    // Highlights the element under the pointer and resolves with the steps for the one that is clicked.
    private const string PickerScript = """
(() => new Promise((resolve) => {
  window.__webwright_stop_picking?.();
  const box = document.createElement('div');
  box.setAttribute('aria-hidden', 'true');
  box.style.cssText = 'position:fixed;pointer-events:none;z-index:2147483647;border:2px solid #e3008c;background:rgba(227,0,140,.12);display:none';
  const tip = document.createElement('div');
  tip.style.cssText = 'position:absolute;left:-2px;top:100%;background:#222;color:#fff;font:12px monospace;padding:2px 4px;white-space:nowrap';
  box.appendChild(tip);
  document.documentElement.appendChild(box);
  const types = ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click', 'dblclick', 'contextmenu'];
  const target = (event) => window.__webwright.actionTarget(event.composedPath()[0]);
  const describe = (step) => step.kind + ' ' + (step.role || '') + ' ' + (step.name || step.value || (step.index ?? ''));
  const move = (event) => {
    const el = target(event);
    const r = el.getBoundingClientRect();
    Object.assign(box.style, { display: 'block', left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
    tip.textContent = window.__webwright.generate(el).map(describe).join(' >> ');
  };
  const stop = (result) => {
    window.removeEventListener('mousemove', move, true);
    window.removeEventListener('keydown', key, true);
    // The rest of the click is still to come.
    setTimeout(() => {
      for (const type of types) window.removeEventListener(type, block, true);
      delete window.__webwright_picking;
    }, 0);
    box.remove();
    delete window.__webwright_stop_picking;
    resolve(result);
  };
  const block = (event) => {
    event.preventDefault();
    event.stopImmediatePropagation();
    if (event.type === 'click' && window.__webwright_stop_picking) stop(JSON.stringify(window.__webwright.generate(target(event))));
  };
  const key = (event) => {
    if (event.key !== 'Escape') return;
    event.preventDefault();
    event.stopImmediatePropagation();
    stop('cancelled');
  };
  window.__webwright_picking = true;
  window.__webwright_stop_picking = () => stop('');
  for (const type of types) window.addEventListener(type, block, true);
  window.addEventListener('mousemove', move, true);
  window.addEventListener('keydown', key, true);
}))()
""";

    /// <summary>
    /// Lets the user point at an element (use a headed browser): the element under the pointer is highlighted, and a
    /// click, which the page does not see, picks it. Returns null when Escape is pressed. Frames that exist when
    /// picking starts are covered; a navigation while picking ends it with an exception.
    /// </summary>
    /// <param name="timeout">How long to wait, in milliseconds. Zero, the default, waits forever.</param>
    /// <param name="cancellationToken">Ends the picking.</param>
    public async Task<PickedLocator?> PickLocatorAsync(double timeout = 0, CancellationToken cancellationToken = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout > 0)
        {
            stop.CancelAfter(TimeSpan.FromMilliseconds(timeout));
        }

        var frames = Frames;
        var picks = new Dictionary<Task<JsonElement>, Frame>();
        foreach (var frame in frames)
        {
            try
            {
                await frame.EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
                picks[frame.EvaluateRemoteAsync(PickerScript, returnByValue: true, stop.Token)] = frame;
            }
            catch (CdpException) when (!frame.IsMainFrame)
            {
                // The frame went away.
            }
        }

        try
        {
            var first = await Task.WhenAny(picks.Keys).ConfigureAwait(false);
            if (first.IsCanceled && !cancellationToken.IsCancellationRequested)
            {
                throw new WebwrightTimeoutException($"Timeout {timeout:0}ms exceeded while picking a locator.");
            }

            var result = Json.ValueOf<string>(await first.ConfigureAwait(false));
            if (result is null or "" or "cancelled")
            {
                return null;
            }

            return await ToPickedAsync(picks[first], LocatorGenerator.Parse(result), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var frame in frames)
            {
                try
                {
                    using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await frame.EvaluateRemoteAsync("window.__webwright_stop_picking?.()", returnByValue: true, cleanup.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is WebwrightException or OperationCanceledException)
                {
                    // Gone or busy.
                }
            }

            foreach (var pick in picks.Keys)
            {
                _ = pick.ContinueWith(static t => t.Exception, TaskScheduler.Default);
            }
        }
    }

    private async Task<PickedLocator> ToPickedAsync(Frame frame, IReadOnlyList<LocatorStep> steps, CancellationToken cancellationToken)
    {
        IReadOnlyList<LocatorStep> all = [.. await LocatorGenerator.FrameStepsAsync(frame, cancellationToken).ConfigureAwait(false), .. steps];
        return new PickedLocator(new Locator(this, all), CSharpCode.Locator("page", all));
    }

    internal async Task<PickedLocator> GenerateLocatorAsync(ElementHandle element, CancellationToken cancellationToken)
    {
        await element.Scope.EnsureEngineAsync(cancellationToken).ConfigureAwait(false);
        var generated = await element.Scope.CallFunctionAsync(
            element.ObjectId, "function(){ return JSON.stringify(window.__webwright.generate(this)); }", [], returnByValue: true, cancellationToken).ConfigureAwait(false);
        return await ToPickedAsync(element.Scope, LocatorGenerator.Parse(generated.GetProperty("value").GetString()!), cancellationToken).ConfigureAwait(false);
    }
}
