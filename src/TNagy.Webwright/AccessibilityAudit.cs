using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>The kind of problem found by an accessibility audit.</summary>
public enum AccessibilityRule
{
    /// <summary>Text contrast is below the WCAG minimum.</summary>
    ColorContrast,

    /// <summary>A control, image or dialog has no accessible name.</summary>
    MissingName,

    /// <summary>A role that does not exist in WAI-ARIA.</summary>
    AriaInvalidRole,

    /// <summary>An <c>aria-*</c> attribute that does not exist in WAI-ARIA.</summary>
    AriaUnknownAttribute,

    /// <summary>An <c>aria-*</c> attribute with a value of the wrong type.</summary>
    AriaInvalidValue,

    /// <summary>An ID reference such as <c>aria-labelledby</c> that points to no element.</summary>
    AriaBrokenReference,

    /// <summary>A role without an attribute it requires.</summary>
    AriaMissingRequiredAttribute,

    /// <summary>A focusable element inside <c>aria-hidden="true"</c>.</summary>
    AriaHiddenFocusable,

    /// <summary>A positive <c>tabindex</c>, which moves the element out of source order in the Tab sequence.</summary>
    PositiveTabIndex,

    /// <summary>An element with an interactive ARIA role, such as <c>role="button"</c>, that keyboard users cannot focus.</summary>
    InteractiveNotFocusable,

    /// <summary>A focusable element that pressing Tab did not reach, so keyboard users cannot get to it.</summary>
    NotKeyboardReachable,

    /// <summary>Pressing Tab does not move focus away from an element, so keyboard users are stuck on it.</summary>
    KeyboardTrap,

    /// <summary>An element that takes keyboard focus shows no visible focus indicator.</summary>
    NoFocusIndicator,

    /// <summary>A target is smaller than 24 by 24 CSS pixels and another target sits inside its 24 pixel circle (WCAG 2.2 2.5.8).</summary>
    TargetSize,

    /// <summary>A focusable element is entirely covered by another element when it is scrolled into view (WCAG 2.2 2.4.11).</summary>
    FocusNotObscured,
}

/// <summary>One accessibility problem and the element it was found on.</summary>
public sealed record AccessibilityViolation(AccessibilityRule Rule, string Selector, string Message);

/// <summary>Which checks to run and against which WCAG level.</summary>
public sealed class AccessibilityAuditOptions
{
    public bool Contrast { get; init; } = true;

    public bool Names { get; init; } = true;

    public bool Aria { get; init; } = true;

    /// <summary>Use the stricter WCAG AAA contrast ratios (7:1, large text 4.5:1) instead of AA (4.5:1, large text 3:1).</summary>
    public bool Enhanced { get; init; }

    /// <summary>
    /// Checks keyboard operation: tab order, reachability, traps and focus indicators. This presses Tab through the
    /// page and moves focus, so it is off by default and is best run as the last check on a page.
    /// </summary>
    public bool Keyboard { get; init; }

    /// <summary>
    /// Checks the WCAG 2.2 criteria that can be tested from the DOM: target size (2.5.8) and focus not obscured by
    /// sticky or fixed content (2.4.11). It scrolls the page to check each element and then restores the scroll
    /// position. Off by default, so existing reports do not change.
    /// </summary>
    public bool Wcag22 { get; init; }
}

/// <summary>The result of <see cref="AccessibilityInspector.AuditAsync"/>.</summary>
public sealed record AccessibilityAuditReport(IReadOnlyList<AccessibilityViolation> Violations)
{
    public bool Passed => Violations.Count == 0;

    public IEnumerable<AccessibilityViolation> Of(AccessibilityRule rule) => Violations.Where(v => v.Rule == rule);

    public override string ToString() => Passed
        ? "No accessibility violations."
        : string.Join(Environment.NewLine, Violations.Select(v => $"{v.Rule}: {v.Selector}: {v.Message}"));
}

public sealed partial class AccessibilityInspector
{
    private static readonly HashSet<string> NamedRoles = new(StringComparer.Ordinal)
    {
        "button", "link", "textbox", "searchbox", "combobox", "listbox", "checkbox", "radio", "slider",
        "spinbutton", "switch", "tab", "menuitem", "image", "img", "dialog", "alertdialog",
    };

    /// <summary>
    /// Checks the main document (including open shadow roots) for low text contrast, missing accessible names and
    /// ARIA misuse. Text over background images or gradients is skipped because its contrast cannot be computed.
    /// These automated checks find only some problems; a clean report does not prove a page is accessible.
    /// </summary>
    public async Task<AccessibilityAuditReport> AuditAsync(AccessibilityAuditOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new AccessibilityAuditOptions();
        var violations = new List<AccessibilityViolation>();

        if (options.Contrast || options.Aria)
        {
            var flags = System.Text.Json.JsonSerializer.Serialize(new { options.Contrast, options.Aria, options.Enhanced }, Json.Options);
            var found = await _page.EvaluateAsync<List<RawViolation>>($"({AuditScript})({flags})", cancellationToken).ConfigureAwait(false);
            violations.AddRange((found ?? []).Select(v => new AccessibilityViolation(Enum.Parse<AccessibilityRule>(v.Rule), v.Selector, v.Message)));
        }

        if (options.Names)
        {
            await AddMissingNamesAsync(violations, cancellationToken).ConfigureAwait(false);
        }

        if (options.Keyboard)
        {
            violations.AddRange(await KeyboardViolationsAsync(cancellationToken).ConfigureAwait(false));
        }

        if (options.Wcag22)
        {
            violations.AddRange(await Wcag22ViolationsAsync(cancellationToken).ConfigureAwait(false));
        }

        return new AccessibilityAuditReport(violations);
    }

    // Names come from the browser's own accessibility tree, so labels, alt text and ARIA are resolved exactly as for assistive technology.
    private async Task AddMissingNamesAsync(List<AccessibilityViolation> violations, CancellationToken cancellationToken)
    {
        var response = await _page.Session.SendAsync("Accessibility.getFullAXTree", null, cancellationToken).ConfigureAwait(false);
        foreach (var node in response.GetProperty("nodes").EnumerateArray())
        {
            var role = Value(node, "role");
            if (role is null || !NamedRoles.Contains(role)
                || (node.TryGetProperty("ignored", out var ignored) && ignored.GetBoolean())
                || !string.IsNullOrWhiteSpace(Value(node, "name"))
                || !node.TryGetProperty("backendDOMNodeId", out var backendNodeId))
            {
                continue;
            }

            string? selector;
            try
            {
                var resolved = await _page.Session.SendAsync(
                    "DOM.resolveNode", new { backendNodeId = backendNodeId.GetInt32() }, cancellationToken).ConfigureAwait(false);
                var objectId = resolved.GetProperty("object").GetProperty("objectId").GetString()!;
                try
                {
                    var result = await _page.CallFunctionAsync(
                        objectId,
                        "function(){ " + ElementDescriber.SelectorOf + " return this.getRootNode({composed:true}) === document ? selectorOf(this) : null; }",
                        [],
                        returnByValue: true,
                        cancellationToken).ConfigureAwait(false);
                    selector = Json.ValueOf<string>(result);
                }
                finally
                {
                    // Held references would keep removed elements in memory.
                    await Script.ReleaseAsync(_page.Session, objectId).ConfigureAwait(false);
                }
            }
            catch (CdpException)
            {
                continue; // The node was removed while auditing.
            }

            if (selector is not null)
            {
                violations.Add(new AccessibilityViolation(AccessibilityRule.MissingName, selector, $"The {role} has no accessible name."));
            }
        }
    }

    private sealed record RawViolation(string Rule, string Selector, string Message);

    private const string AuditScript = "(options) => {\n" + ElementDescriber.SelectorOf + """

const out = [];
const add = (rule, el, message) => out.push({ rule, selector: selectorOf(el), message });
const all = [];
const walk = (root) => {
  for (const el of root.querySelectorAll('*')) {
    all.push(el);
    if (el.shadowRoot) walk(el.shadowRoot);
  }
};
walk(document);
const up = (el) => el.assignedSlot || el.parentElement || (el.getRootNode() && el.getRootNode().host) || null;
const rendered = (el) => el.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true });

if (options.contrast) {
  // Painting a pixel converts every CSS color syntax (rgb, hsl, oklch, color()) to sRGB.
  const ctx = new OffscreenCanvas(1, 1).getContext('2d', { willReadFrequently: true });
  const rgba = (color) => {
    ctx.clearRect(0, 0, 1, 1);
    ctx.fillStyle = color;
    ctx.fillRect(0, 0, 1, 1);
    const d = ctx.getImageData(0, 0, 1, 1).data;
    return [d[0], d[1], d[2], d[3] / 255];
  };
  const over = (top, bottom) => [0, 1, 2].map((i) => top[i] * top[3] + bottom[i] * (1 - top[3])).concat(1);
  const luminance = (c) => {
    const l = [0, 1, 2].map((i) => { const s = c[i] / 255; return s <= 0.04045 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4); });
    return 0.2126 * l[0] + 0.7152 * l[1] + 0.0722 * l[2];
  };
  const backgroundOf = (el) => {
    const layers = [];
    for (let node = el; node; node = up(node)) {
      const style = getComputedStyle(node);
      if (style.backgroundImage !== 'none') return null;
      const color = rgba(style.backgroundColor);
      if (color[3] > 0) layers.push(color);
      if (color[3] >= 1) break;
    }
    return layers.reverse().reduce((below, layer) => over(layer, below), [255, 255, 255, 1]);
  };
  for (const el of all) {
    if (!document.body || !document.body.contains(el.getRootNode().host || el)) continue;
    if (['SCRIPT', 'STYLE', 'NOSCRIPT', 'OPTION'].includes(el.tagName)) continue;
    if (!Array.from(el.childNodes).some((n) => n.nodeType === 3 && n.textContent.trim())) continue;
    if (!rendered(el) || el.closest(':disabled, [aria-disabled="true"], [aria-hidden="true"]')) continue;
    const box = el.getBoundingClientRect();
    if (box.width <= 1 || box.height <= 1) continue;
    const style = getComputedStyle(el);
    const background = backgroundOf(el);
    if (!background) continue;
    const foreground = rgba(style.color);
    if (foreground[3] === 0) continue;
    const a = luminance(over(foreground, background));
    const b = luminance(background);
    const ratio = (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
    const size = parseFloat(style.fontSize);
    const large = size >= 24 || (size >= 18.66 && parseInt(style.fontWeight, 10) >= 700);
    const required = options.enhanced ? (large ? 4.5 : 7) : (large ? 3 : 4.5);
    if (ratio < required) add('ColorContrast', el, 'Contrast is ' + ratio.toFixed(2) + ':1, at least ' + required + ':1 is required.');
  }
}

if (options.aria) {
  const words = (s) => new Set(s.split(' '));
  const roles = words('alert alertdialog application article associationlist associationlistitemkey associationlistitemvalue banner blockquote button caption cell checkbox code columnheader combobox comment complementary contentinfo definition deletion dialog directory document emphasis feed figure form generic grid gridcell group heading image img insertion link list listbox listitem log main mark marquee math menu menubar menuitem menuitemcheckbox menuitemradio meter navigation none note option paragraph presentation progressbar radio radiogroup region row rowgroup rowheader scrollbar search searchbox sectionfooter sectionheader separator slider spinbutton status strong subscript suggestion superscript switch tab table tablist tabpanel term textbox time timer toolbar tooltip tree treegrid treeitem');
  const bool = ['true', 'false'];
  const tristate = ['true', 'false', 'mixed'];
  const optional = ['true', 'false', 'undefined'];
  // null means free text or an ID reference; an array lists the allowed tokens.
  const attributes = {
    'aria-activedescendant': null, 'aria-atomic': bool, 'aria-autocomplete': ['inline', 'list', 'both', 'none'],
    'aria-braillelabel': null, 'aria-brailleroledescription': null, 'aria-busy': bool, 'aria-checked': tristate.concat('undefined'),
    'aria-colcount': 'int', 'aria-colindex': 'int', 'aria-colindextext': null, 'aria-colspan': 'int', 'aria-controls': null,
    'aria-current': ['page', 'step', 'location', 'date', 'time', 'true', 'false'], 'aria-describedby': null, 'aria-description': null,
    'aria-details': null, 'aria-disabled': bool, 'aria-dropeffect': null, 'aria-errormessage': null, 'aria-expanded': optional,
    'aria-flowto': null, 'aria-grabbed': optional, 'aria-haspopup': ['true', 'false', 'menu', 'listbox', 'tree', 'grid', 'dialog'],
    'aria-hidden': optional, 'aria-invalid': ['true', 'false', 'grammar', 'spelling'], 'aria-keyshortcuts': null, 'aria-label': null,
    'aria-labelledby': null, 'aria-level': 'int', 'aria-live': ['off', 'polite', 'assertive'], 'aria-modal': bool, 'aria-multiline': bool,
    'aria-multiselectable': bool, 'aria-orientation': ['horizontal', 'vertical', 'undefined'], 'aria-owns': null, 'aria-placeholder': null,
    'aria-posinset': 'int', 'aria-pressed': tristate.concat('undefined'), 'aria-readonly': bool, 'aria-relevant': null,
    'aria-required': bool, 'aria-roledescription': null, 'aria-rowcount': 'int', 'aria-rowindex': 'int', 'aria-rowindextext': null,
    'aria-rowspan': 'int', 'aria-selected': optional, 'aria-setsize': 'int', 'aria-sort': ['ascending', 'descending', 'none', 'other'],
    'aria-valuemax': 'number', 'aria-valuemin': 'number', 'aria-valuenow': 'number', 'aria-valuetext': null,
  };
  const requiredAttributes = {
    checkbox: ['aria-checked'], radio: ['aria-checked'], switch: ['aria-checked'], menuitemcheckbox: ['aria-checked'],
    menuitemradio: ['aria-checked'], combobox: ['aria-expanded'], slider: ['aria-valuenow'], meter: ['aria-valuenow'],
    scrollbar: ['aria-controls', 'aria-valuenow'],
  };
  const native = (el, role) =>
    (el.localName === 'input' && ['checkbox', 'radio', 'range'].includes(el.type)) || el.localName === 'select' ||
    el.localName === 'meter' || (role === 'combobox' && el.localName === 'input' && el.list);
  const focusable = (el) => el.matches('a[href], area[href], button, input:not([type="hidden"]), select, textarea, iframe, summary, [tabindex], [contenteditable=""], [contenteditable="true"]')
    && !el.matches(':disabled') && el.tabIndex >= 0 && !el.closest('[inert]') && rendered(el);

  for (const el of all) {
    const declared = (el.getAttribute('role') || '').trim().split(/\s+/).filter(Boolean);
    const role = declared.find((r) => roles.has(r) || r.startsWith('doc-') || r.startsWith('graphics-'));
    if (declared.length && !role) add('AriaInvalidRole', el, 'Unknown role "' + declared.join(' ') + '".');
    for (const { name, value } of Array.from(el.attributes)) {
      if (!name.startsWith('aria-')) continue;
      if (!(name in attributes)) { add('AriaUnknownAttribute', el, 'Unknown attribute ' + name + '.'); continue; }
      const type = attributes[name];
      const token = value.trim().toLowerCase();
      const invalid = Array.isArray(type) ? !type.includes(token)
        : type === 'int' ? !/^-?\d+$/.test(token)
        : type === 'number' ? token === '' || !Number.isFinite(Number(token))
        : false;
      if (invalid) add('AriaInvalidValue', el, name + ' has the invalid value "' + value + '".');
    }
    for (const name of ['aria-labelledby', 'aria-describedby', 'aria-controls', 'aria-owns', 'aria-activedescendant', 'aria-errormessage']) {
      const value = (el.getAttribute(name) || '').trim();
      if (!value) continue;
      // A collapsed popup may not exist yet.
      if (name === 'aria-controls' && el.getAttribute('aria-expanded') === 'false') continue;
      const missing = value.split(/\s+/).filter((id) => !el.getRootNode().getElementById(id));
      if (missing.length) add('AriaBrokenReference', el, name + ' refers to missing id(s): ' + missing.join(', ') + '.');
    }
    if (role && requiredAttributes[role] && !native(el, role)) {
      for (const name of requiredAttributes[role]) {
        if (!el.hasAttribute(name)) add('AriaMissingRequiredAttribute', el, 'Role "' + role + '" requires ' + name + '.');
      }
    }
    if (focusable(el)) {
      for (let node = el; node; node = up(node)) {
        if (node.getAttribute('aria-hidden') === 'true') { add('AriaHiddenFocusable', el, 'Focusable element is hidden from assistive technology by aria-hidden.'); break; }
      }
    }
  }
}
return out;
}
""";
}
