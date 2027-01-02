using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

public sealed partial class AccessibilityInspector
{
    private sealed record KeyboardSetup(List<string> Order, List<KeyboardPositive> Positive, List<KeyboardNotFocusable> NotFocusable);

    private sealed record KeyboardPositive(string Selector, int TabIndex);

    private sealed record KeyboardNotFocusable(string Selector, string Role);

    private sealed record KeyboardStep(int Index, string? Selector, bool Indicator);

    // Collects the elements in Tab order and a style fingerprint of each while it is unfocused. The step function
    // then reports, after each real Tab press, which element has focus and whether its style changed.
    private const string KeyboardScript = """

const rendered = (el) => el.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true });
const focusable = (el) => el.matches('a[href], area[href], button, input:not([type="hidden"]), select, textarea, iframe, summary, [tabindex], [contenteditable=""], [contenteditable="true"]')
  && !el.matches(':disabled') && el.tabIndex >= 0 && !el.closest('[inert]') && rendered(el);
const interactiveRoles = ['button', 'link', 'checkbox', 'radio', 'switch', 'tab', 'menuitem', 'option', 'combobox', 'listbox', 'slider', 'textbox', 'searchbox', 'spinbutton'];

const all = [];
const walk = (root) => {
  for (const el of root.querySelectorAll('*')) {
    all.push(el);
    if (el.shadowRoot) walk(el.shadowRoot);
  }
};
walk(document);

const tabbable = [];
const positive = [];
const notFocusable = [];
for (const el of all) {
  if (focusable(el)) {
    tabbable.push(el);
    if (el.tabIndex > 0) positive.push({ selector: selectorOf(el), tabIndex: el.tabIndex });
  } else {
    const role = (el.getAttribute('role') || '').trim().split(/\s+/)[0];
    if (interactiveRoles.includes(role) && rendered(el) && !el.closest(':disabled, [aria-disabled="true"], [inert]')) {
      notFocusable.push({ selector: selectorOf(el), role });
    }
  }
}

// Positive tabindex values come first, in ascending order; then the rest in document order.
const order = tabbable.filter((el) => el.tabIndex > 0).sort((a, b) => a.tabIndex - b.tabIndex)
  .concat(tabbable.filter((el) => el.tabIndex === 0));

// Only what is drawn counts: Chrome changes outline-offset on focus even when the outline stays hidden.
const fingerprint = (el) => {
  const s = getComputedStyle(el);
  const outline = s.outlineStyle === 'none' ? 'none' : [s.outlineStyle, s.outlineWidth, s.outlineColor, s.outlineOffset].join(',');
  return [outline, s.boxShadow, s.borderTopColor, s.borderTopWidth, s.backgroundColor, s.color, s.textDecorationLine].join('|');
};

if (document.activeElement && document.activeElement !== document.body) document.activeElement.blur();
const before = order.map(fingerprint);

window.__webwrightKeyboard = {
  step: () => {
    const active = document.activeElement;
    if (!active || active === document.body || active === document.documentElement) {
      return { index: -1, selector: null, indicator: true };
    }
    const index = order.indexOf(active);
    return {
      index,
      selector: index < 0 ? null : selectorOf(active),
      indicator: index < 0 || fingerprint(active) !== before[index],
    };
  },
};

return { order: order.map(selectorOf), positive, notFocusable };
""";

    private async Task<List<AccessibilityViolation>> KeyboardViolationsAsync(CancellationToken cancellationToken)
    {
        var violations = new List<AccessibilityViolation>();
        var setup = await _page.EvaluateAsync<KeyboardSetup>(
            "(() => {\n" + ElementDescriber.SelectorOf + KeyboardScript + "\n})()", cancellationToken).ConfigureAwait(false)
            ?? throw new WebwrightException("The page did not report its focusable elements.");

        try
        {
            foreach (var item in setup.Positive)
            {
                violations.Add(new AccessibilityViolation(
                    AccessibilityRule.PositiveTabIndex,
                    item.Selector,
                    $"tabindex={item.TabIndex} moves this element ahead of elements earlier in the page in the Tab order."));
            }

            foreach (var item in setup.NotFocusable)
            {
                violations.Add(new AccessibilityViolation(
                    AccessibilityRule.InteractiveNotFocusable,
                    item.Selector,
                    $"role=\"{item.Role}\" but the element cannot be focused. Add tabindex=\"0\" and key handlers, or use a native {item.Role} element."));
            }

            var order = setup.Order;
            var reached = new HashSet<int>();
            var trapped = new HashSet<string>(StringComparer.Ordinal);
            var unmarked = new HashSet<int>();
            var previous = -1;

            // One Tab per focusable element, plus two: enough to reach every element and to leave the page.
            for (var press = 0; press < order.Count + 2 && order.Count > 0; press++)
            {
                await _page.Keyboard.PressAsync("Tab", cancellationToken).ConfigureAwait(false);
                var step = await _page.EvaluateAsync<KeyboardStep>("window.__webwrightKeyboard.step()", cancellationToken).ConfigureAwait(false)
                    ?? throw new WebwrightException("The page lost its focus tracking during the keyboard audit.");

                if (step.Index < 0)
                {
                    previous = -1;
                    continue;
                }

                reached.Add(step.Index);
                if (step.Index == previous && order.Count > 1 && step.Selector is { } trapSelector && trapped.Add(trapSelector))
                {
                    violations.Add(new AccessibilityViolation(
                        AccessibilityRule.KeyboardTrap,
                        trapSelector,
                        "Pressing Tab does not move focus away from this element."));
                }

                if (!step.Indicator && unmarked.Add(step.Index) && step.Selector is { } selector)
                {
                    violations.Add(new AccessibilityViolation(
                        AccessibilityRule.NoFocusIndicator,
                        selector,
                        "Keyboard focus is not visibly marked (no outline, shadow or color change)."));
                }

                previous = step.Index;
            }

            for (var index = 0; index < order.Count; index++)
            {
                if (!reached.Contains(index))
                {
                    violations.Add(new AccessibilityViolation(
                        AccessibilityRule.NotKeyboardReachable,
                        order[index],
                        "Pressing Tab never reached this element, so keyboard users cannot use it."));
                }
            }
        }
        finally
        {
            await _page.EvaluateAsync<bool>("delete window.__webwrightKeyboard", cancellationToken).ConfigureAwait(false);
        }

        return violations;
    }
}
