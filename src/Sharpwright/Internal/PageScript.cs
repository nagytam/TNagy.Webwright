namespace Sharpwright.Internal;

/// <summary>
/// JavaScript injected into every document as <c>window.__sharpwright</c>.
/// It resolves locator chains, checks element state, and performs DOM-level actions that need no mouse input.
/// </summary>
internal static class PageScript
{
    public const string Source = """
(function () {
  if (window.__sharpwright) return;

  const normalize = (s) => (s || '').replace(/\s+/g, ' ').trim();
  const textOf = (el) => normalize(el.textContent);
  const matchText = (actual, expected, exact) => {
    if (expected === null || expected === undefined) return true;
    const e = normalize(expected);
    return exact ? actual === e : actual.toLowerCase().includes(e.toLowerCase());
  };

  const inputRole = (el) => {
    switch ((el.type || 'text').toLowerCase()) {
      case 'button': case 'submit': case 'reset': case 'image': return 'button';
      case 'checkbox': return 'checkbox';
      case 'radio': return 'radio';
      case 'range': return 'slider';
      case 'number': return 'spinbutton';
      case 'search': return 'searchbox';
      case 'hidden': return null;
      default: return 'textbox';
    }
  };

  const IMPLICIT = {
    A: (el) => (el.hasAttribute('href') ? 'link' : null),
    AREA: (el) => (el.hasAttribute('href') ? 'link' : null),
    ARTICLE: () => 'article',
    ASIDE: () => 'complementary',
    BUTTON: () => 'button',
    DIALOG: () => 'dialog',
    FOOTER: () => 'contentinfo',
    FORM: () => 'form',
    HEADER: () => 'banner',
    HR: () => 'separator',
    IMG: (el) => (el.getAttribute('alt') === '' ? 'presentation' : 'img'),
    INPUT: inputRole,
    LI: () => 'listitem',
    MAIN: () => 'main',
    NAV: () => 'navigation',
    OL: () => 'list',
    UL: () => 'list',
    OPTION: () => 'option',
    PROGRESS: () => 'progressbar',
    SELECT: (el) => (el.multiple || el.size > 1 ? 'listbox' : 'combobox'),
    TABLE: () => 'table',
    TR: () => 'row',
    TD: () => 'cell',
    TH: () => 'columnheader',
    TEXTAREA: () => 'textbox',
  };
  for (let i = 1; i <= 6; i++) IMPLICIT['H' + i] = () => 'heading';

  const roleOf = (el) => {
    const explicit = (el.getAttribute('role') || '').trim().split(/\s+/)[0];
    if (explicit) return explicit;
    const implicit = IMPLICIT[el.tagName];
    return implicit ? implicit(el) : null;
  };

  const TEXT_ROLES = ['button', 'link', 'heading', 'cell', 'columnheader', 'option', 'listitem', 'checkbox', 'radio', 'tab', 'menuitem', 'article'];

  const accName = (el) => {
    const labelledBy = el.getAttribute('aria-labelledby');
    if (labelledBy) {
      const labelled = labelledBy.split(/\s+/).map((id) => document.getElementById(id)).filter(Boolean).map(textOf).join(' ');
      if (normalize(labelled)) return normalize(labelled);
    }
    const ariaLabel = el.getAttribute('aria-label');
    if (ariaLabel) return normalize(ariaLabel);
    if (el.labels && el.labels.length) return normalize(Array.from(el.labels).map(textOf).join(' '));
    if (el.tagName === 'IMG') return normalize(el.getAttribute('alt') || '');
    if (el.tagName === 'INPUT' && ['button', 'submit', 'reset'].includes((el.type || '').toLowerCase())) return normalize(el.value);
    if (TEXT_ROLES.includes(roleOf(el))) return textOf(el);
    return normalize(el.getAttribute('title') || '');
  };

  const descendants = (root) => Array.from(root.querySelectorAll('*'));

  const sortDocumentOrder = (list) => list.sort((a, b) =>
    a === b ? 0 : (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING) ? -1 : 1);

  // Keeps only the innermost elements that match: a parent whose text is matched by a child is dropped.
  const innermost = (els, predicate) => {
    const hits = els.filter(predicate);
    const containers = new Set();
    for (const hit of hits) {
      let p = hit.parentElement;
      while (p && !containers.has(p)) {
        containers.add(p);
        p = p.parentElement;
      }
    }
    return hits.filter((el) => !containers.has(el));
  };

  const labelControls = (root, text, exact) => {
    const out = [];
    for (const el of descendants(root)) {
      if (el.tagName === 'LABEL' && matchText(textOf(el), text, exact) && el.control) out.push(el.control);
      const ariaLabel = el.getAttribute('aria-label');
      if (ariaLabel && matchText(normalize(ariaLabel), text, exact)) out.push(el);
    }
    return out;
  };

  const collect = (current, fn) => {
    const out = [];
    for (const root of current) {
      for (const el of fn(root)) out.push(el);
    }
    const unique = Array.from(new Set(out));
    return current.length > 1 ? sortDocumentOrder(unique) : unique;
  };

  const applyStep = (current, step) => {
    switch (step.kind) {
      case 'css':
        return collect(current, (root) => Array.from(root.querySelectorAll(step.value)));
      case 'xpath':
        return collect(current, (root) => {
          const snapshot = document.evaluate(step.value, root, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null);
          const nodes = [];
          for (let i = 0; i < snapshot.snapshotLength; i++) {
            const node = snapshot.snapshotItem(i);
            if (node.nodeType === Node.ELEMENT_NODE) nodes.push(node);
          }
          return nodes;
        });
      case 'text':
        return collect(current, (root) => innermost(descendants(root), (el) => matchText(textOf(el), step.value, step.exact)));
      case 'role':
        return collect(current, (root) => descendants(root).filter((el) =>
          roleOf(el) === step.role && (step.name == null || matchText(accName(el), step.name, step.exact))));
      case 'label':
        return collect(current, (root) => labelControls(root, step.value, step.exact));
      case 'placeholder':
        return collect(current, (root) => descendants(root).filter((el) =>
          el.hasAttribute('placeholder') && matchText(normalize(el.getAttribute('placeholder')), step.value, step.exact)));
      case 'title':
        return collect(current, (root) => descendants(root).filter((el) =>
          el.hasAttribute('title') && matchText(normalize(el.getAttribute('title')), step.value, step.exact)));
      case 'testid':
        return collect(current, (root) => Array.from(root.querySelectorAll('[data-testid]'))
          .filter((el) => el.getAttribute('data-testid') === step.value));
      case 'filter':
        return current.filter((el) => step.hasText == null || matchText(textOf(el), step.hasText, false));
      case 'nth': {
        const index = step.index < 0 ? current.length + step.index : step.index;
        return index >= 0 && index < current.length ? [current[index]] : [];
      }
      default:
        throw new Error('Unknown locator step: ' + step.kind);
    }
  };

  const isVisible = (el) => {
    if (!el.isConnected) return false;
    const style = getComputedStyle(el);
    if (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse') return false;
    const rect = el.getBoundingClientRect();
    return rect.width > 0 && rect.height > 0;
  };

  const isEnabled = (el) => !el.matches(':disabled');

  const isEditable = (el) => {
    if (!isEnabled(el)) return false;
    if (el.isContentEditable) return true;
    return (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') && !el.readOnly;
  };

  const isChecked = (el) => {
    if (el.tagName === 'INPUT' && (el.type === 'checkbox' || el.type === 'radio')) return el.checked;
    return el.getAttribute('aria-checked') === 'true';
  };

  const api = {
    last: [],

    query(spec) {
      let current = [document];
      for (const step of spec) current = applyStep(current, step);
      api.last = current;
      return current.length;
    },

    values(spec, property) {
      api.query(spec);
      return api.last.map((el) => el[property]);
    },

    inspect(el) {
      return {
        attached: el.isConnected,
        visible: isVisible(el),
        enabled: isEnabled(el),
        editable: isEditable(el),
        checked: isChecked(el),
        value: 'value' in el ? String(el.value) : null,
      };
    },

    point(el) {
      el.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' });
      const rect = el.getBoundingClientRect();
      const x = rect.left + rect.width / 2;
      const y = rect.top + rect.height / 2;
      const hit = document.elementFromPoint(x, y);
      return { x, y, hit: !!hit && (hit === el || el.contains(hit)) };
    },

    fill(el, value) {
      if (el.isContentEditable) {
        el.focus();
        el.textContent = value;
      } else if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') {
        const type = (el.type || 'text').toLowerCase();
        if (['checkbox', 'radio', 'file', 'button', 'submit', 'reset', 'image', 'color', 'range'].includes(type)) {
          throw new Error('Input of type "' + type + '" cannot be filled');
        }
        el.focus();
        const proto = el.tagName === 'INPUT' ? HTMLInputElement.prototype : HTMLTextAreaElement.prototype;
        Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, value);
      } else {
        throw new Error('Element is not an input, textarea or contenteditable element');
      }
      el.dispatchEvent(new Event('input', { bubbles: true, composed: true }));
      el.dispatchEvent(new Event('change', { bubbles: true }));
    },

    selectOptions(el, values) {
      if (el.tagName !== 'SELECT') throw new Error('Element is not a <select> element');
      const options = Array.from(el.options);
      const wanted = values.map((v) => {
        const option = options.find((o) => o.value === v) || options.find((o) => o.label === v);
        if (!option) throw new Error('Option not found: ' + v);
        return option;
      });
      if (!el.multiple && wanted.length > 1) throw new Error('Select does not allow multiple values');
      for (const option of options) option.selected = wanted.includes(option);
      el.dispatchEvent(new Event('input', { bubbles: true }));
      el.dispatchEvent(new Event('change', { bubbles: true }));
      return Array.from(el.selectedOptions).map((o) => o.value);
    },
  };

  window.__sharpwright = api;
  return api;
})()
//# sourceURL=sharpwright-internal.js
""";

    /// <summary>The sourceURL marker that identifies the engine in coverage reports.</summary>
    public const string SourceUrl = "sharpwright-internal.js";
}
