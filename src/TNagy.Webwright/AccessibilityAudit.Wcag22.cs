using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

public sealed partial class AccessibilityInspector
{
    private async Task<List<AccessibilityViolation>> Wcag22ViolationsAsync(CancellationToken cancellationToken)
    {
        var found = await _page.EvaluateAsync<List<RawViolation>>(
            "(() => {\n" + ElementDescriber.SelectorOf + Wcag22Script + "\n})()", cancellationToken).ConfigureAwait(false);
        return (found ?? [])
            .Select(v => new AccessibilityViolation(Enum.Parse<AccessibilityRule>(v.Rule), v.Selector, v.Message))
            .ToList();
    }

    // Approximations of the two criteria from the DOM. Target size follows the 2.5.8 spacing exception (no other target
    // inside the 24 px circle); inline links are exempt as WCAG allows. Focus not obscured flags an element when every
    // point of its box (four corners and the centre) is covered by other content after it is scrolled into view, which
    // matches the AA criterion 2.4.11 rather than the stricter AAA 2.4.12.
    private const string Wcag22Script = """
const focusable = 'a[href], area[href], button, input:not([type=hidden]), select, textarea, iframe, summary, '
  + '[contenteditable=""], [contenteditable="true"], [tabindex], [role=button], [role=link], [role=checkbox], '
  + '[role=radio], [role=switch], [role=tab], [role=menuitem], [role=option], [role=textbox], [role=slider], [role=combobox]';
const shown = el => {
  const cs = getComputedStyle(el);
  if (cs.display === 'none' || cs.visibility === 'hidden' || Number(cs.opacity) === 0) return false;
  const r = el.getBoundingClientRect();
  return r.width > 0 && r.height > 0;
};
const targets = [...document.querySelectorAll(focusable)]
  .filter(el => !el.disabled && !el.closest('[inert]') && shown(el))
  .slice(0, 2000);
const out = [];

const rects = targets.map(el => el.getBoundingClientRect());
targets.forEach((el, i) => {
  const r = rects[i];
  if (r.width >= 24 && r.height >= 24) return;
  if (getComputedStyle(el).display === 'inline' && el.tagName === 'A') return;
  const cx = r.left + r.width / 2;
  const cy = r.top + r.height / 2;
  const crowded = rects.some((o, j) => {
    if (j === i) return false;
    const dx = Math.max(o.left - cx, 0, cx - o.right);
    const dy = Math.max(o.top - cy, 0, cy - o.bottom);
    return Math.hypot(dx, dy) < 12;
  });
  if (crowded) {
    out.push({
      rule: 'TargetSize',
      selector: selectorOf(el),
      message: `The target is ${Math.round(r.width)} x ${Math.round(r.height)} CSS px. WCAG 2.2 2.5.8 expects at least 24 x 24, `
        + 'or spacing that keeps other targets out of a 24 px circle around it.',
    });
  }
});

const scrollX = window.scrollX;
const scrollY = window.scrollY;
for (const el of targets.slice(0, 500)) {
  el.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' });
  const r = el.getBoundingClientRect();
  const points = [
    [r.left + 1, r.top + 1], [r.right - 1, r.top + 1],
    [r.left + 1, r.bottom - 1], [r.right - 1, r.bottom - 1],
    [r.left + r.width / 2, r.top + r.height / 2],
  ].filter(([x, y]) => x >= 0 && y >= 0 && x <= window.innerWidth && y <= window.innerHeight);
  if (points.length === 0) continue;
  const covered = points.every(([x, y]) => {
    const hit = document.elementFromPoint(x, y);
    return hit && hit !== el && !el.contains(hit) && !hit.contains(el);
  });
  if (covered) {
    out.push({
      rule: 'FocusNotObscured',
      selector: selectorOf(el),
      message: 'Every point of this element is covered by other content when it is scrolled into view. '
        + 'WCAG 2.2 2.4.11 expects focused elements to stay at least partly visible. Check sticky headers, banners and overlays.',
    });
  }
}
window.scrollTo(scrollX, scrollY);

return out;
""";
}
