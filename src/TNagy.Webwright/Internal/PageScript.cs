namespace TNagy.Webwright.Internal;

/// <summary>
/// JavaScript injected into every document as <c>window.__webwright</c>.
/// It resolves locator chains, checks element state, and performs DOM-level actions that need no mouse input.
/// </summary>
internal static class PageScript
{
    public const string Source = """
(function () {
  if (window.__webwright) return;

  // Kept from before a fake clock can replace them, so that the engine's own waits still end.
  const setTimeout = window.setTimeout.bind(window);
  const clearTimeout = window.clearTimeout.bind(window);
  const requestAnimationFrame = window.requestAnimationFrame.bind(window);

  const normalize = (s) => (s || '').replace(/\s+/g, ' ').trim();
  const SKIPPED = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'TEMPLATE']);

  // ----- Tree helpers that cross open shadow roots -----

  // Parent in the shadow-including tree: the parent element, or the host of the containing shadow root.
  const parentOf = (el) => el.parentElement || (el.parentNode instanceof ShadowRoot ? el.parentNode.host : null);
  // Parent in the flat (rendered) tree, where slotted content sits under its slot.
  const flatParentOf = (el) => el.assignedSlot || parentOf(el);

  const composedContains = (ancestor, el) => {
    for (let n = el; n; n = flatParentOf(n)) if (n === ancestor) return true;
    for (let n = el; n; n = parentOf(n)) if (n === ancestor) return true;
    return false;
  };

  // Every element below root in document order; a host's shadow tree comes before its light children.
  const descendants = (root) => {
    const out = [];
    const walk = (node) => {
      for (let child = node.firstElementChild; child; child = child.nextElementSibling) {
        out.push(child);
        if (child.shadowRoot) walk(child.shadowRoot);
        walk(child);
      }
    };
    if (root.shadowRoot) walk(root.shadowRoot);
    walk(root);
    return out;
  };

  // What one locator resolution has already computed. The DOM cannot change while it runs; null between runs.
  let cache = null;
  const memo = (map, key, compute) => {
    let value = map.get(key);
    if (value === undefined) map.set(key, value = compute(key));
    return value;
  };

  // The visible-to-the-user text of an element: includes shadow trees, ignores script and style.
  const rawText = (node) => (cache && node.nodeType === Node.ELEMENT_NODE ? memo(cache.text, node, readText) : readText(node));
  const readText = (node) => {
    if (node.nodeType === Node.TEXT_NODE) return node.data;
    if (node.nodeType === Node.ELEMENT_NODE) {
      if (SKIPPED.has(node.tagName)) return '';
      if (node.tagName === 'INPUT' && ['button', 'submit', 'reset'].includes(node.type)) return node.value;
    }
    let text = '';
    for (let child = node.firstChild; child; child = child.nextSibling) text += rawText(child);
    if (node.shadowRoot) text += rawText(node.shadowRoot);
    return text;
  };
  const textOf = (el) => normalize(rawText(el));

  // A matcher is either a string (substring or exact) or a regular expression.
  const matcher = (value, pattern, exact) => {
    if (pattern) {
      const regex = new RegExp(pattern.source, pattern.flags);
      return (actual) => regex.test(actual);
    }
    if (value === null || value === undefined) return null;
    const expected = normalize(value);
    const lower = expected.toLowerCase();
    return exact ? (actual) => actual === expected : (actual) => actual.toLowerCase().includes(lower);
  };

  // ----- ARIA roles -----

  const VALID_ROLES = new Set(('alert alertdialog application article banner blockquote button caption cell checkbox code columnheader ' +
    'combobox complementary contentinfo definition deletion dialog directory document emphasis feed figure form generic grid ' +
    'gridcell group heading img insertion link list listbox listitem log main mark marquee math menu menubar menuitem ' +
    'menuitemcheckbox menuitemradio meter navigation none note option paragraph presentation progressbar radio radiogroup ' +
    'region row rowgroup rowheader scrollbar search searchbox separator slider spinbutton status strong subscript superscript ' +
    'switch tab table tablist tabpanel term textbox time timer toolbar tooltip tree treegrid treeitem').split(' '));

  const NAME_FROM_CONTENT = new Set(('button cell checkbox columnheader gridcell heading link menuitem menuitemcheckbox ' +
    'menuitemradio option radio row rowheader switch tab tooltip treeitem').split(' '));

  const hasExplicitName = (el) => ['aria-label', 'aria-labelledby', 'title'].some((a) => normalize(el.getAttribute(a)));

  const inputRole = (el) => {
    const type = (el.getAttribute('type') || 'text').toLowerCase();
    const suggests = el.list ? 'combobox' : null;
    switch (type) {
      case 'button': case 'submit': case 'reset': case 'image': case 'file': return 'button';
      case 'checkbox': return 'checkbox';
      case 'radio': return 'radio';
      case 'range': return 'slider';
      case 'number': return 'spinbutton';
      case 'search': return suggests || 'searchbox';
      case 'email': case 'tel': case 'text': case 'url': return suggests || 'textbox';
      case 'hidden': return null;
      default: return suggests && !['password', 'date', 'time', 'month', 'week', 'datetime-local', 'color'].includes(type) ? suggests : 'textbox';
    }
  };

  const tableRole = (el) => {
    const table = el.closest('table');
    return table ? (table.getAttribute('role') || '').trim().split(/\s+/)[0] : '';
  };
  const inTable = (el, role) => ['presentation', 'none'].includes(tableRole(el)) ? null : role;
  const landmarkUnlessSectioned = (role) => (el) => {
    for (let p = parentOf(el); p; p = parentOf(p)) {
      if (['ARTICLE', 'ASIDE', 'MAIN', 'NAV', 'SECTION'].includes(p.tagName)) return null;
    }
    return role;
  };
  const fixed = (role) => () => role;
  const linkRole = (el) => (el.hasAttribute('href') ? 'link' : null);

  const IMPLICIT = {
    A: linkRole, AREA: linkRole,
    ADDRESS: fixed('group'), ARTICLE: fixed('article'), ASIDE: fixed('complementary'), BLOCKQUOTE: fixed('blockquote'),
    BUTTON: fixed('button'), CAPTION: fixed('caption'), CODE: fixed('code'), DATALIST: fixed('listbox'), DD: fixed('definition'),
    DEL: fixed('deletion'), DETAILS: fixed('group'), DFN: fixed('term'), DIALOG: fixed('dialog'), DT: fixed('term'),
    EM: fixed('emphasis'), FIELDSET: fixed('group'), FIGURE: fixed('figure'),
    FOOTER: landmarkUnlessSectioned('contentinfo'), HEADER: landmarkUnlessSectioned('banner'),
    FORM: (el) => (hasExplicitName(el) ? 'form' : null),
    HR: fixed('separator'), HTML: fixed('document'),
    IMG: (el) => (el.getAttribute('alt') === '' && !el.getAttribute('title') && !isFocusable(el) && !hasGlobalAria(el) ? 'presentation' : 'img'),
    INPUT: inputRole, INS: fixed('insertion'),
    LI: (el) => {
      const list = el.parentElement;
      return list && ['presentation', 'none'].includes(list.getAttribute('role')) ? null : 'listitem';
    },
    MAIN: fixed('main'), MARK: fixed('mark'), MATH: fixed('math'), MENU: fixed('list'), METER: fixed('meter'),
    NAV: fixed('navigation'), OL: fixed('list'), UL: fixed('list'), OPTGROUP: fixed('group'), OPTION: fixed('option'),
    OUTPUT: fixed('status'), P: fixed('paragraph'), PROGRESS: fixed('progressbar'), SEARCH: fixed('search'),
    SECTION: (el) => (hasExplicitName(el) ? 'region' : null),
    SELECT: (el) => (el.multiple || el.size > 1 ? 'listbox' : 'combobox'),
    STRONG: fixed('strong'), SUB: fixed('subscript'), SUP: fixed('superscript'), SVG: fixed('img'),
    TABLE: fixed('table'),
    TBODY: (el) => inTable(el, 'rowgroup'), THEAD: (el) => inTable(el, 'rowgroup'), TFOOT: (el) => inTable(el, 'rowgroup'),
    TR: (el) => inTable(el, 'row'),
    TD: (el) => inTable(el, ['grid', 'treegrid'].includes(tableRole(el)) ? 'gridcell' : 'cell'),
    TH: (el) => inTable(el, ['row', 'rowgroup'].includes(el.getAttribute('scope')) ? 'rowheader' : 'columnheader'),
    TEXTAREA: fixed('textbox'), TIME: fixed('time'),
  };
  for (let i = 1; i <= 6; i++) IMPLICIT['H' + i] = fixed('heading');

  const isFocusable = (el) => el.hasAttribute('tabindex') ||
    (!el.matches(':disabled') && el.matches('a[href], area[href], button, input, select, textarea, summary, [contenteditable]'));
  const hasGlobalAria = (el) => ['aria-label', 'aria-labelledby', 'aria-describedby', 'aria-live', 'aria-controls', 'aria-owns',
    'aria-haspopup', 'aria-details', 'aria-keyshortcuts', 'aria-current'].some((a) => el.hasAttribute(a));

  const implicitRole = (el) => {
    const implicit = IMPLICIT[el.tagName.toUpperCase()];
    return implicit ? implicit(el) : null;
  };

  const roleOf = (el) => {
    const explicit = (el.getAttribute('role') || '').trim().toLowerCase().split(/\s+/).find((r) => VALID_ROLES.has(r));
    if (!explicit) return implicitRole(el);
    // A presentational role is ignored on elements that are focusable or carry global ARIA attributes.
    if ((explicit === 'none' || explicit === 'presentation') && (isFocusable(el) || hasGlobalAria(el))) return implicitRole(el);
    return explicit;
  };

  // ----- Hidden from assistive technology -----

  // Whether the node takes itself and everything in it out of the accessibility tree.
  const removesSubtree = (n, style) => {
    if ((n.getAttribute('aria-hidden') || '').toLowerCase() === 'true' || style.display === 'none') return true;
    const parent = n.parentElement;
    if (!parent) return false;
    if (parent.shadowRoot && !n.assignedSlot) return true;
    return parent.tagName === 'DETAILS' && !parent.open && n !== parent.querySelector(':scope > summary');
  };

  const hidesContent = (n) => {
    const style = getComputedStyle(n);
    if (style.contentVisibility === 'hidden' || removesSubtree(n, style)) return true;
    const parent = flatParentOf(n);
    return !!parent && isHiddenAncestor(parent);
  };
  const isHiddenAncestor = (n) => (cache ? memo(cache.hidden, n, hidesContent) : hidesContent(n));

  const isHiddenForAria = (el) => {
    if (SKIPPED.has(el.tagName)) return true;
    const style = getComputedStyle(el);
    if (style.visibility === 'hidden' || style.visibility === 'collapse' || removesSubtree(el, style)) return true;
    const parent = flatParentOf(el);
    return !!parent && isHiddenAncestor(parent);
  };

  // ----- Accessible names (accname 1.2) -----

  const referenced = (el, attribute) => {
    const ids = (el.getAttribute(attribute) || '').split(/\s+/).filter(Boolean);
    const scope = el.getRootNode();
    return ids.map((id) => (scope.getElementById ? scope.getElementById(id) : null)).filter(Boolean);
  };

  const pseudoText = (el, pseudo) => {
    const style = getComputedStyle(el, pseudo);
    let content = style.content;
    if (!content || content === 'none' || content === 'normal' || style.display === 'none' || style.visibility === 'hidden') return '';
    const slash = content.lastIndexOf('" / "');
    if (slash >= 0) content = content.slice(slash + 4);
    const strings = content.match(/"(?:[^"\\]|\\.)*"/g);
    if (!strings) return '';
    const text = strings.map((q) => q.slice(1, -1).replace(/\\(.)/g, '$1')).join('');
    return style.display === 'inline' ? text : ' ' + text + ' ';
  };

  const embeddedValue = (el, role) => {
    switch (role) {
      case 'textbox': case 'searchbox':
        return 'value' in el ? String(el.value) : rawText(el);
      case 'combobox': case 'listbox':
        if (el.tagName === 'SELECT') return Array.from(el.selectedOptions).map((o) => o.label).join(' ');
        if ('value' in el) return String(el.value);
        return Array.from(el.querySelectorAll('[role=option][aria-selected=true]')).map(rawText).join(' ');
      case 'slider': case 'spinbutton': case 'progressbar': case 'meter': case 'scrollbar':
        return el.getAttribute('aria-valuetext') || el.getAttribute('aria-valuenow') || String(el.value ?? '');
      default:
        return null;
    }
  };

  const contentName = (el, context) => {
    let children;
    if (el.shadowRoot) children = el.shadowRoot.childNodes;
    else if (el.tagName === 'SLOT' && el.assignedNodes().length) children = el.assignedNodes();
    else children = el.childNodes;

    let text = pseudoText(el, '::before');
    for (const node of children) {
      if (node.nodeType === Node.TEXT_NODE) {
        text += node.data;
      } else if (node.nodeType === Node.ELEMENT_NODE && node !== context.skip && !SKIPPED.has(node.tagName)) {
        if (!context.includeHidden && isHiddenForAria(node)) continue;
        const part = nameOf(node, { ...context, root: false });
        const display = getComputedStyle(node).display;
        text += display === 'inline' && node.tagName !== 'BR' ? part : ' ' + part + ' ';
      }
    }
    return text + pseudoText(el, '::after');
  };

  const firstChildNamed = (el, tag) => Array.from(el.children).find((c) => c.tagName.toUpperCase() === tag);

  // context: root (computing this element's own name), labelledBy (already following aria-labelledby),
  // includeHidden (inside a hidden reference), skip (the control whose label is being read), visited.
  const nameOf = (el, context) => {
    if (context.visited.has(el)) return '';
    context.visited.add(el);
    const tag = el.tagName.toUpperCase();
    const role = roleOf(el);

    if (!context.labelledBy) {
      const targets = referenced(el, 'aria-labelledby');
      const text = targets.map((t) => nameOf(t, {
        root: false, labelledBy: true, includeHidden: isHiddenForAria(t), skip: null, visited: new Set(),
      })).join(' ');
      if (normalize(text)) return text;
    }

    if (!context.root) {
      const value = embeddedValue(el, role);
      if (value !== null) return value;
    }

    const ariaLabel = el.getAttribute('aria-label');
    if (normalize(ariaLabel)) return ariaLabel;

    const type = tag === 'INPUT' ? el.type : '';
    if (type === 'button' || type === 'submit' || type === 'reset') {
      if (el.labels && el.labels.length === 0 && el.hasAttribute('value')) return el.value;
    }
    if (el.labels && el.labels.length && role !== 'none' && role !== 'presentation') {
      const text = Array.from(el.labels).map((label) => nameOf(label, {
        root: false, labelledBy: context.labelledBy, includeHidden: isHiddenForAria(label), skip: el, visited: new Set([el]),
      })).join(' ');
      if (normalize(text)) return text;
    }
    if (type === 'button') { if (el.value) return el.value; }
    if (type === 'submit') return el.value || 'Submit';
    if (type === 'reset') return el.value || 'Reset';
    if (type === 'image') return el.getAttribute('alt') || el.getAttribute('title') || 'Submit';
    if ((tag === 'IMG' || tag === 'AREA') && normalize(el.getAttribute('alt'))) return el.getAttribute('alt');
    if (tag === 'OPTION' || tag === 'OPTGROUP') { if (el.getAttribute('label')) return el.getAttribute('label'); }

    const captionTag = { FIELDSET: 'LEGEND', FIGURE: 'FIGCAPTION', TABLE: 'CAPTION', SVG: 'TITLE' }[tag];
    if (captionTag) {
      const caption = firstChildNamed(el, captionTag);
      if (caption) {
        const text = captionTag === 'TITLE' ? caption.textContent : contentName(caption, { ...context, root: false });
        if (normalize(text)) return text;
      }
    }

    if (!context.root || NAME_FROM_CONTENT.has(role) || tag === 'SUMMARY' || tag === 'LABEL') {
      const text = contentName(el, context);
      if (normalize(text)) return text;
      if (!context.root && text) return text;
    }

    const title = el.getAttribute('title');
    if (normalize(title)) return title;
    if (tag === 'INPUT' || tag === 'TEXTAREA') return el.getAttribute('placeholder') || el.getAttribute('aria-placeholder') || '';
    return el.getAttribute('aria-placeholder') || '';
  };

  const accName = (el) => normalize(nameOf(el, {
    root: true, labelledBy: false, includeHidden: isHiddenForAria(el), skip: null, visited: new Set(),
  }));

  // ----- ARIA states, as strings ("true", "false", "2", ...) or null when the element has no such state -----

  const stateValue = (el, key) => {
    const attr = (name) => (el.getAttribute(name) || '').trim().toLowerCase() || null;
    switch (key) {
      case 'checked':
        if (el.tagName === 'INPUT' && (el.type === 'checkbox' || el.type === 'radio')) return String(el.checked);
        return attr('aria-checked');
      case 'disabled':
        return String(!isEnabled(el));
      case 'expanded':
        if (el.tagName === 'DETAILS') return String(el.open);
        return attr('aria-expanded');
      case 'pressed':
        return attr('aria-pressed');
      case 'selected':
        if (el.tagName === 'OPTION') return String(el.selected);
        return attr('aria-selected');
      case 'level': {
        const heading = /^H([1-6])$/.exec(el.tagName);
        return attr('aria-level') || (heading ? heading[1] : null);
      }
      default:
        return null;
    }
  };

  // ----- Accessibility tree, for aria snapshots -----

  const ARIA_GENERIC = new Set(['generic', 'none', 'presentation']);
  const ARIA_STATES = ['checked', 'disabled', 'expanded', 'pressed', 'selected', 'level'];
  // The nodes an element contributes: its own role with its children, or just its children when it has no role.
  // Element references of the AI snapshot mode: "e1", "e2", ... per document, for the ref locator step.
  const refOfElement = new WeakMap();
  const elementOfRef = new Map();
  let refCount = 0;
  const refFor = (el) => {
    let ref = refOfElement.get(el);
    if (!ref) {
      ref = 'e' + (++refCount);
      refOfElement.set(el, ref);
      elementOfRef.set(ref, new WeakRef(el));
    }
    return ref;
  };
  const connectedElementForRef = (ref) => {
    const target = elementOfRef.get(ref)?.deref();
    return target && target.isConnected ? target : null;
  };

  const ariaNodes = (el, withRefs) => {
    if (isHiddenForAria(el)) return [];
    const children = [];
    for (const child of el.children) children.push(...ariaNodes(child, withRefs));
    const role = roleOf(el);
    if (!role || ARIA_GENERIC.has(role)) return children;
    const attrs = {};
    for (const key of ARIA_STATES) {
      const value = stateValue(el, key);
      if (value !== null && value !== 'false') attrs[key] = value;
    }
    const node = { role, name: accName(el), attrs, children };
    if (withRefs) node.ref = refFor(el);
    return [node];
  };

  // The text of the element that aria-errormessage points to, while the element is marked invalid.
  const errorMessage = (el) => {
    const id = el.getAttribute('aria-errormessage');
    const scope = el.getRootNode();
    const target = id && scope.getElementById ? scope.getElementById(id) : null;
    return target && el.getAttribute('aria-invalid') === 'true' ? normalize(rawText(target)) : '';
  };

  // ----- CSS that pierces shadow roots -----

  // Splits a selector list into complex selectors: arrays of { combinator, compound }.
  const parseCss = (selector) => {
    const list = [];
    let parts = [];
    let compound = '';
    let combinator = null;
    let depth = 0;
    let quote = null;
    const flush = () => {
      if (!compound) return;
      parts.push({ combinator, compound });
      compound = '';
      combinator = null;
    };
    for (let i = 0; i < selector.length; i++) {
      const c = selector[i];
      if (c === '\\') { compound += c + (selector[++i] || ''); continue; }
      if (quote) { compound += c; if (c === quote) quote = null; continue; }
      if (c === '"' || c === "'") { quote = c; compound += c; continue; }
      if (c === '(' || c === '[') depth++;
      if (c === ')' || c === ']') depth--;
      if (depth === 0 && c === ',') { flush(); list.push(parts); parts = []; combinator = null; continue; }
      if (depth === 0 && (/\s/.test(c) || c === '>' || c === '+' || c === '~')) {
        flush();
        if (!/\s/.test(c)) combinator = c;
        else if (!combinator) combinator = ' ';
        continue;
      }
      compound += c;
    }
    flush();
    list.push(parts);
    return list;
  };

  const matchesCompound = (el, compound, scope) => {
    if (!compound.includes(':scope')) return el.matches(compound);
    const rest = compound.replace(/:scope/g, '');
    const isScope = el === (scope.nodeType === Node.DOCUMENT_NODE ? scope.documentElement : scope);
    return isScope && (!rest || el.matches(rest));
  };

  const matchesComplex = (el, parts, index, scope) => {
    const { compound, combinator } = parts[index];
    if (!matchesCompound(el, compound, scope)) return false;
    if (index === 0) return true;
    const sibling = combinator === '+' || combinator === '~';
    const next = sibling ? (n) => n.previousElementSibling : parentOf;
    for (let n = next(el); n; n = next(n)) {
      if (matchesComplex(n, parts, index - 1, scope)) return true;
      if (combinator === '>' || combinator === '+') break;
    }
    return false;
  };

  const hasShadowTree = (root) => {
    if (root.shadowRoot) return true;
    for (const el of root.querySelectorAll('*')) if (el.shadowRoot) return true;
    return false;
  };

  const queryCss = (root, selector) => {
    const light = root.querySelectorAll(selector); // Throws on an invalid selector.
    if (!hasShadowTree(root)) return Array.from(light);
    const all = descendants(root);
    const list = parseCss(selector);
    return all.filter((el) => list.some((parts) => matchesComplex(el, parts, parts.length - 1, root)));
  };

  // ----- Locator resolution -----

  const sortDocumentOrder = (list) => {
    const order = new Map(descendants(document).map((el, i) => [el, i]));
    return list.sort((a, b) => order.get(a) - order.get(b));
  };

  // Keeps only the innermost elements that match: a parent whose text is matched by a child is dropped.
  const innermost = (els, predicate) => {
    const hits = els.filter(predicate);
    const containers = new Set();
    for (const hit of hits) {
      let p = parentOf(hit);
      while (p && !containers.has(p)) {
        containers.add(p);
        p = parentOf(p);
      }
    }
    return hits.filter((el) => !containers.has(el));
  };

  const labelTexts = (el) => {
    const labelledBy = referenced(el, 'aria-labelledby');
    if (labelledBy.length) return [normalize(labelledBy.map(rawText).join(' '))];
    const ariaLabel = normalize(el.getAttribute('aria-label'));
    if (ariaLabel) return [ariaLabel];
    const without = (node) => {
      if (node === el) return '';
      if (!node.contains(el)) return rawText(node);
      return Array.from(node.childNodes).map(without).join('');
    };
    return el.labels ? Array.from(el.labels).map((label) => normalize(without(label))) : [];
  };

  const collect = (current, fn) => {
    const out = [];
    for (const root of current) {
      for (const el of fn(root)) out.push(el);
    }
    const unique = Array.from(new Set(out));
    return current.length > 1 ? sortDocumentOrder(unique) : unique;
  };

  const attributeStep = (current, step, attribute) => {
    const match = matcher(step.value, step.pattern, step.exact);
    return collect(current, (root) => descendants(root).filter((el) =>
      el.hasAttribute(attribute) && match(normalize(el.getAttribute(attribute)))));
  };

  // Custom selector engines registered with Selectors.RegisterAsync. The script travels with each step; it is
  // compiled once per name and replaced when the script text changes.
  const customEngines = new Map();
  const customEngine = (name, source) => {
    const cached = customEngines.get(name);
    if (cached && cached.source === source) return cached.engine;
    let made = new Function('return (' + source + ');')();
    if (typeof made === 'function') made = made();
    let queryAll;
    if (typeof made.queryAll === 'function') {
      queryAll = (root, selector) => Array.from(made.queryAll(root, selector));
    } else if (typeof made.query === 'function') {
      queryAll = (root, selector) => {
        const found = made.query(root, selector);
        return found ? [found] : [];
      };
    } else {
      throw new Error('Selector engine "' + name + '" has no queryAll or query function');
    }
    const engine = { queryAll };
    customEngines.set(name, { source, engine });
    return engine;
  };

  const applyStep = (current, step) => {
    switch (step.kind) {
      case 'engine': {
        const engine = customEngine(step.engine, step.source);
        return collect(current, (root) => engine.queryAll(root, step.value));
      }
      case 'ref':
        return collect(current, (root) => {
          const target = connectedElementForRef(step.value);
          return target && (root === document || root.contains(target)) ? [target] : [];
        });
      case 'css':
        return collect(current, (root) => queryCss(root, step.value));
      case 'xpath':
        // XPath does not pierce shadow roots.
        return collect(current, (root) => {
          const snapshot = document.evaluate(step.value, root, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null);
          const nodes = [];
          for (let i = 0; i < snapshot.snapshotLength; i++) {
            const node = snapshot.snapshotItem(i);
            if (node.nodeType === Node.ELEMENT_NODE) nodes.push(node);
          }
          return nodes;
        });
      case 'text': {
        const match = matcher(step.value, step.pattern, step.exact);
        return collect(current, (root) => innermost(descendants(root), (el) =>
          !SKIPPED.has(el.tagName) && el.tagName !== 'HEAD' && el.tagName !== 'HTML' && !el.closest('head') && match(textOf(el))));
      }
      case 'role': {
        const match = matcher(step.name, step.pattern, step.exact);
        const states = step.states ? Object.entries(step.states) : null;
        return collect(current, (root) => descendants(root).filter((el) =>
          roleOf(el) === step.role && (step.includeHidden || !isHiddenForAria(el)) && (!match || match(accName(el))) &&
          (!states || states.every(([key, value]) => stateValue(el, key) === value))));
      }
      case 'label': {
        const match = matcher(step.value, step.pattern, step.exact);
        return collect(current, (root) => descendants(root).filter((el) => labelTexts(el).some((t) => match(t))));
      }
      case 'placeholder':
        return attributeStep(current, step, 'placeholder');
      case 'title':
        return attributeStep(current, step, 'title');
      case 'alt':
        return attributeStep(current, step, 'alt');
      case 'testid': {
        const attribute = step.attribute || 'data-testid';
        const match = step.pattern ? matcher(null, step.pattern) : (actual) => actual === step.value;
        return collect(current, (root) => descendants(root).filter((el) =>
          el.hasAttribute(attribute) && match(el.getAttribute(attribute))));
      }
      case 'visible': {
        const wanted = step.value !== 'false';
        return current.filter((el) => isVisible(el) === wanted);
      }
      case 'filter': {
        const has = matcher(step.hasText, step.hasTextPattern, false);
        const hasNot = matcher(step.hasNotText, step.hasNotTextPattern, false);
        return current.filter((el) =>
          (!has || has(textOf(el))) &&
          (!hasNot || !hasNot(textOf(el))) &&
          (!step.has || resolve(step.has, [el]).length > 0) &&
          (!step.hasNot || resolve(step.hasNot, [el]).length === 0));
      }
      case 'and': {
        const other = new Set(resolve(step.inner));
        return current.filter((el) => other.has(el));
      }
      case 'or':
        return sortDocumentOrder(Array.from(new Set([...current, ...resolve(step.inner)])));
      case 'nth': {
        const index = step.index < 0 ? current.length + step.index : step.index;
        return index >= 0 && index < current.length ? [current[index]] : [];
      }
      default:
        throw new Error('Unknown locator step: ' + step.kind);
    }
  };

  const resolve = (spec, roots = [document]) => {
    const outer = cache;
    cache = outer || { text: new Map(), hidden: new Map() };
    try {
      return spec.reduce(applyStep, roots);
    } finally {
      cache = outer;
    }
  };

  // ----- Element state -----

  const isVisible = (el) => {
    if (!el.isConnected) return false;
    const style = getComputedStyle(el);
    if (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse') return false;
    const rect = el.getBoundingClientRect();
    return rect.width > 0 && rect.height > 0;
  };

  const isEnabled = (el) => {
    if (el.matches(':disabled')) return false;
    const button = el.closest('button');
    if (button && button.matches(':disabled')) return false;
    for (let n = el; n; n = parentOf(n)) {
      const disabled = (n.getAttribute('aria-disabled') || '').toLowerCase();
      if (disabled === 'true') return false;
      if (disabled === 'false') break;
    }
    return true;
  };

  const isEditable = (el) => {
    if (!isEnabled(el) || el.getAttribute('aria-readonly') === 'true') return false;
    if (el.isContentEditable) return true;
    return (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') && !el.readOnly;
  };

  const isChecked = (el) => {
    if (el.tagName === 'INPUT' && (el.type === 'checkbox' || el.type === 'radio')) return el.checked;
    return el.getAttribute('aria-checked') === 'true';
  };

  // With JavaScript disabled for the page, timers, animation frames and observers of this world never call back.
  const noScripting = () => window.matchMedia('(scripting: none)').matches;

  // Resolves on the next animation frame; the timer covers documents that are not being rendered.
  const nextFrame = () => new Promise((done) => {
    if (noScripting() && document.documentElement.animate) {
      // Promises still settle, so a very short animation stands in for the frame.
      document.documentElement.animate([], 16).finished.then(done, done);
      return;
    }
    const timer = setTimeout(done, 100);
    requestAnimationFrame(() => { clearTimeout(timer); done(); });
  });

  // A finite animation that is still running means the element is moving, even when its box did not change between
  // two frames (a slow frame can show the same position twice at the start of a slide). Endless animations are ignored.
  const animating = (el) => typeof el.getAnimations === "function" && el.getAnimations({ subtree: true }).some((a) =>
    (a.playState === "running" || a.playState === "pending") && a.effect.getComputedTiming().endTime !== Infinity);

  const isStable = async (el) => {
    const read = () => { const r = el.getBoundingClientRect(); return [r.x, r.y, r.width, r.height].join(); };
    await nextFrame();
    const before = read();
    await nextFrame();
    return el.isConnected && before === read() && !animating(el);
  };

  // The deepest element at a viewport point, looking into shadow roots.
  const hitTest = (x, y) => {
    let hit = document.elementFromPoint(x, y);
    while (hit && hit.shadowRoot) {
      // elementFromPoint reports the host for slotted text; the full list starts with the element that holds the slot.
      const inner = hit.shadowRoot.elementsFromPoint(x, y)[0];
      if (!inner || inner === hit || inner.getRootNode() !== hit.shadowRoot) break;
      hit = inner;
    }
    return hit;
  };

  // A position is relative to the top left corner of the element's padding box.
  const targetPoint = (el, position) => {
    const rect = el.getBoundingClientRect();
    if (!position) return { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 };
    const style = getComputedStyle(el);
    return { x: rect.left + parseFloat(style.borderLeftWidth) + position.x, y: rect.top + parseFloat(style.borderTopWidth) + position.y };
  };

  // Scrolls further when a requested position of a large element is still out of sight.
  const revealPosition = (el, getPoint) => {
    for (let n = flatParentOf(el); n && n !== document.documentElement && n !== document.body; n = flatParentOf(n)) {
      if (n.scrollHeight <= n.clientHeight && n.scrollWidth <= n.clientWidth) continue;
      const box = n.getBoundingClientRect();
      const p = getPoint();
      const dx = p.x < box.left || p.x >= box.right ? p.x - (box.left + box.width / 2) : 0;
      const dy = p.y < box.top || p.y >= box.bottom ? p.y - (box.top + box.height / 2) : 0;
      if (dx || dy) n.scrollBy({ left: dx, top: dy, behavior: 'instant' });
    }
    const p = getPoint();
    const dx = p.x < 0 || p.x >= innerWidth ? p.x - innerWidth / 2 : 0;
    const dy = p.y < 0 || p.y >= innerHeight ? p.y - innerHeight / 2 : 0;
    if (dx || dy) window.scrollBy({ left: dx, top: dy, behavior: 'instant' });
  };

  // Where the document of an iframe element is drawn: origin of its content box and its scale.
  const frameMetrics = (frame) => {
    const rect = frame.getBoundingClientRect();
    const style = getComputedStyle(frame);
    const sx = frame.offsetWidth ? rect.width / frame.offsetWidth : 1;
    const sy = frame.offsetHeight ? rect.height / frame.offsetHeight : 1;
    return {
      x: rect.left + (parseFloat(style.borderLeftWidth) + parseFloat(style.paddingLeft)) * sx,
      y: rect.top + (parseFloat(style.borderTopWidth) + parseFloat(style.paddingTop)) * sy,
      sx,
      sy,
    };
  };

  const EVENT_TYPES = [
    [/^(click|dblclick|auxclick|contextmenu|mouse.+)$/, 'MouseEvent'],
    [/^key/, 'KeyboardEvent'],
    [/^(pointer.+|gotpointercapture|lostpointercapture)$/, 'PointerEvent'],
    [/^touch/, 'TouchEvent'],
    [/^(drag.*|drop)$/, 'DragEvent'],
    [/^(focus|focusin|focusout|blur)$/, 'FocusEvent'],
    [/^(input|beforeinput)$/, 'InputEvent'],
    [/^wheel$/, 'WheelEvent'],
  ];

  // Inputs whose value must not leave the page in traces and recorded code.
  const wasPassword = new WeakSet();
  const isSecret = (el) => {
    if (el.tagName !== 'INPUT' && el.tagName !== 'TEXTAREA') return false;
    if (el.type === 'password') wasPassword.add(el);
    return wasPassword.has(el) || /password|one-time-code|cc-(number|csc|exp)/i.test(el.getAttribute('autocomplete') || '');
  };
  // A "show password" toggle changes the type: remember the fields while they are still masked.
  document.addEventListener('focusin', (e) => { const t = e.composedPath()[0]; if (t && t.tagName) isSecret(t); }, true);

  // ----- Locator generation, for the code recorder and the picker -----

  const only = (spec, el) => {
    const found = resolve(spec);
    return found.length === 1 && found[0] === el;
  };

  const editable = (el) => el.isContentEditable || el.tagName === 'TEXTAREA' || el.tagName === 'SELECT' ||
    (el.tagName === 'INPUT' && !['button', 'submit', 'reset', 'image'].includes(el.type));

  // Single steps that describe an element, the most robust first.
  const candidates = (el) => {
    const steps = [];
    const short = (s) => !!s && s.length <= 80;
    const testId = el.getAttribute('data-testid');
    if (testId) steps.push({ kind: 'testid', value: testId, exact: true });
    const role = roleOf(el);
    const name = role ? accName(el) : '';
    const generic = ['generic', 'presentation', 'none', 'document', 'paragraph'].includes(role);
    if (role && !generic && short(name)) steps.push({ kind: 'role', role, name, exact: true });
    if (editable(el)) {
      for (const label of labelTexts(el)) if (short(label)) steps.push({ kind: 'label', value: label, exact: true });
    }
    for (const [kind, attribute] of [['placeholder', 'placeholder'], ['alt', 'alt'], ['title', 'title']]) {
      const value = normalize(el.getAttribute(attribute));
      if (short(value)) steps.push({ kind, value, exact: true });
    }
    // The text of a field is what the user types into it: no way to find it again.
    if (!editable(el)) {
      const text = textOf(el);
      if (short(text)) steps.push({ kind: 'text', value: text, exact: true });
    }
    const id = el.getAttribute('id');
    if (id && !/\d{3,}|[:.]/.test(id)) steps.push({ kind: 'css', value: '#' + CSS.escape(id) });
    const nameAttribute = el.getAttribute('name');
    if (nameAttribute) steps.push({ kind: 'css', value: el.tagName.toLowerCase() + '[name=' + JSON.stringify(nameAttribute) + ']' });
    if (role && !generic) steps.push({ kind: 'role', role });
    return steps;
  };

  const cssPath = (el) => {
    const parts = [];
    for (let n = el; n; n = parentOf(n)) {
      const id = n.getAttribute('id');
      let part = n.localName.replace(/:/g, '\\:');
      const siblings = n.parentNode ? Array.from(n.parentNode.children).filter((c) => c.localName === n.localName) : [];
      if (siblings.length > 1) part += ':nth-of-type(' + (siblings.indexOf(n) + 1) + ')';
      if (id && n !== el) {
        parts.unshift('#' + CSS.escape(id));
        if (only([{ kind: 'css', value: parts.join(' > ') }], el)) return parts.join(' > ');
        parts.shift();
      }
      parts.unshift(part);
      if (only([{ kind: 'css', value: parts.join(' > ') }], el)) break;
    }
    return parts.join(' > ');
  };

  // The locator steps that match this element and nothing else.
  const generate = (el) => {
    const own = candidates(el);
    for (const step of own) if (only([step], el)) return [step];
    // Inside an ancestor that can be told apart.
    for (let n = parentOf(el), depth = 0; n && depth < 8 && n !== document.body; n = parentOf(n), depth++) {
      const outer = candidates(n).filter((s) => s.kind !== 'text').find((s) => only([s], n));
      if (!outer) continue;
      for (const step of own) if (only([outer, step], el)) return [outer, step];
    }
    for (const step of own.slice(0, 3)) {
      const index = resolve([step]).indexOf(el);
      if (index >= 0) return [step, { kind: 'nth', index }];
    }
    return [{ kind: 'css', value: cssPath(el) }];
  };

  // The control a pointer event on this element is meant for.
  const actionTarget = (el) => {
    for (let n = el; n; n = parentOf(n)) {
      if (n.matches('a[href], button, input, select, textarea, label, summary, [contenteditable=""], [contenteditable=true], ' +
        '[role=button], [role=link], [role=checkbox], [role=radio], [role=switch], [role=tab], [role=menuitem], [role=option]')) return n;
    }
    return el;
  };

  const api = {
    isSecret,
    generate,
    actionTarget,
    // The single matching element, or the number of matches.
    query(spec) {
      const found = resolve(spec);
      return found.length === 1 ? found[0] : found.length;
    },

    values(spec, property) {
      return resolve(spec).map((el) => el[property]);
    },

    texts(spec) {
      return resolve(spec).map(textOf);
    },

    text: textOf,

    ariaSnapshot: (el, withRefs) => ariaNodes(el, !!withRefs),

    errorMessage,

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

    async point(el, position, checkStable, scroll = true) {
      if (scroll) el.scrollIntoView({ block: 'center', inline: 'center', behavior: 'instant' });
      if (position && scroll) revealPosition(el, () => targetPoint(el, position));
      const stable = !checkStable || await isStable(el);
      const { x, y } = targetPoint(el, position);
      const hit = hitTest(x, y);
      return { x, y, stable, hit: !!hit && composedContains(el, hit) };
    },

    // Maps a point of an iframe's document into this document, scrolling it into view and hit testing the iframe.
    async framePoint(frame, x, y, checkStable, scroll = true) {
      const stable = !checkStable || await isStable(frame);
      const at = () => {
        const m = frameMetrics(frame);
        return { x: m.x + x * m.sx, y: m.y + y * m.sy };
      };
      if (scroll) revealPosition(frame, at);
      await nextFrame();
      const p = at();
      const hit = hitTest(p.x, p.y);
      return { x: p.x, y: p.y, stable, hit: !!hit && composedContains(frame, hit) };
    },

    frameBox(frame, x, y, width, height) {
      const m = frameMetrics(frame);
      return { x: m.x + x * m.sx, y: m.y + y * m.sy, width: width * m.sx, height: height * m.sy };
    },

    isFocused(el) {
      return el.getRootNode().activeElement === el;
    },

    isEmpty(el) {
      if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') return !el.value;
      return !textOf(el);
    },

    // The fraction of the element that intersects the viewport, or -1 when none of it does.
    viewportRatio(el) {
      if (noScripting()) {
        const r = el.getBoundingClientRect();
        const width = Math.min(r.right, window.innerWidth) - Math.max(r.left, 0);
        const height = Math.min(r.bottom, window.innerHeight) - Math.max(r.top, 0);
        return width > 0 && height > 0 ? (width * height) / (r.width * r.height) : -1;
      }
      return new Promise((done) => {
        const observer = new IntersectionObserver((entries) => {
          clearTimeout(timer);
          observer.disconnect();
          const entry = entries[entries.length - 1];
          done(entry.isIntersecting && entry.intersectionRatio > 0 ? entry.intersectionRatio : -1);
        });
        const timer = setTimeout(() => { observer.disconnect(); done(-1); }, 1000);
        observer.observe(el);
      });
    },

    dispatchEvent(el, type, init) {
      const found = EVENT_TYPES.find(([pattern]) => pattern.test(type));
      const constructor = (found && window[found[1]]) || Event;
      const options = { bubbles: true, cancelable: true, composed: true, ...init };
      if (constructor === window.DragEvent && !options.dataTransfer) options.dataTransfer = new DataTransfer();
      if (constructor === window.Event && init && 'detail' in init) return el.dispatchEvent(new CustomEvent(type, options));
      return el.dispatchEvent(new constructor(type, options));
    },

    selectText(el) {
      if (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA') {
        el.focus();
        el.select();
        return;
      }
      if (el.isContentEditable) el.focus();
      const range = document.createRange();
      range.selectNodeContents(el);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
    },

    // Whether pressing on the element and moving can start a native drag.
    mayStartDrag(el) {
      for (let n = el; n; n = flatParentOf(n)) {
        if (n.draggable) return true;
      }
      return false;
    },

    // Watches the next mouse move to learn whether it starts a native drag.
    armDrag() {
      let started = Promise.resolve(false);
      let dragEvent = null;
      const onDrag = (event) => { dragEvent = event; };
      const onMove = () => {
        window.addEventListener('dragstart', onDrag, { once: true, capture: true });
        started = new Promise((done) => setTimeout(() => done(!!dragEvent && !dragEvent.defaultPrevented), 0));
      };
      window.addEventListener('mousemove', onMove, { once: true, capture: true });
      api.dragStarted = async () => {
        const result = await started;
        window.removeEventListener('mousemove', onMove, { capture: true });
        window.removeEventListener('dragstart', onDrag, { capture: true });
        return result;
      };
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
        let option;
        if (typeof v === 'string') {
          option = options.find((o) => o.value === v) || options.find((o) => o.label === v);
        } else {
          const matches = options.filter((o, i) =>
            (v.value == null || o.value === v.value) &&
            (v.label == null || o.label === v.label) &&
            (v.index == null || i === v.index));
          option = matches[0];
        }
        if (!option) throw new Error('Option not found: ' + (typeof v === 'string' ? v : JSON.stringify(v)));
        return option;
      });
      if (!el.multiple && wanted.length > 1) throw new Error('Select does not allow multiple values');
      for (const option of options) option.selected = wanted.includes(option);
      el.dispatchEvent(new Event('input', { bubbles: true }));
      el.dispatchEvent(new Event('change', { bubbles: true }));
      return Array.from(el.selectedOptions).map((o) => o.value);
    },
  };

  // ----- WebMCP: tools the page registers through navigator.modelContext (an experimental browser API). The
  // methods are wrapped so the tools can be listed; a page that registered tools before this ran is not seen.
  const mcpTools = new Map();
  const hookModelContext = () => {
    const mc = navigator.modelContext;
    if (!mc) return false;
    if (mc.__webwright) return true;
    const wrap = (name, record) => {
      const original = mc[name];
      if (typeof original !== 'function') return;
      mc[name] = function (...args) {
        record(...args);
        return original.apply(this, args);
      };
    };
    wrap('registerTool', (tool) => { if (tool && tool.name) mcpTools.set(tool.name, tool); });
    wrap('unregisterTool', (name) => { mcpTools.delete(typeof name === 'string' ? name : name?.name); });
    wrap('provideContext', (context) => {
      mcpTools.clear();
      for (const tool of context?.tools || []) if (tool && tool.name) mcpTools.set(tool.name, tool);
    });
    wrap('clearContext', () => mcpTools.clear());
    Object.defineProperty(mc, '__webwright', { value: true });
    return true;
  };
  hookModelContext();
  Object.assign(api, {
    webmcpTools() {
      if (!hookModelContext()) return null;
      return JSON.stringify(Array.from(mcpTools.values()).map((tool) => ({
        name: tool.name,
        description: tool.description || '',
        inputSchema: tool.inputSchema || {},
        annotations: tool.annotations || {},
      })));
    },
    async webmcpCall(name, input) {
      const tool = mcpTools.get(name);
      if (!tool) throw new Error('No WebMCP tool named "' + name + '" is registered in this frame.');
      const result = await tool.execute(input, {});
      return result === undefined ? null : JSON.stringify(result);
    },
  });

  window.__webwright = api;
  return api;
})()
//# sourceURL=webwright-internal.js
""";

    /// <summary>The sourceURL marker that identifies the engine in coverage reports.</summary>
    public const string SourceUrl = "webwright-internal.js";
}
