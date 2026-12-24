namespace TNagy.Webwright.Internal;

/// <summary>JavaScript that describes an element as a short CSS selector, shared by audits.</summary>
internal static class ElementDescriber
{
    /// <summary>Declares <c>selectorOf(element)</c>. Shadow roots are separated by " >>> ".</summary>
    public const string SelectorOf = """
const selectorOf = (start) => {
  const parts = [];
  let el = start.nodeType === 1 ? start : start.parentElement;
  while (el) {
    if (el.id && el.getRootNode().querySelectorAll('#' + CSS.escape(el.id)).length === 1) {
      parts.unshift('#' + CSS.escape(el.id));
      const root = el.getRootNode();
      if (root.host) { parts.unshift('>>>'); el = root.host; continue; }
      break;
    }
    let part = el.localName;
    const parent = el.parentElement;
    if (parent) {
      const same = Array.from(parent.children).filter((c) => c.localName === el.localName);
      if (same.length > 1) part += ':nth-of-type(' + (same.indexOf(el) + 1) + ')';
    }
    parts.unshift(part);
    if (!parent && el.getRootNode().host) { parts.unshift('>>>'); el = el.getRootNode().host; continue; }
    el = parent;
  }
  return parts.join(' > ').replaceAll(' > >>> > ', ' >>> ');
};
""";
}
