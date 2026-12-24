using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TNagy.Webwright.Internal;

/// <summary>
/// Turns a recorded trace into a self-contained HTML page. Everything recorded from the page is data: it travels
/// as JSON with &lt; &gt; and &amp; escaped, is shown through textContent, and snapshots are drawn in a sandboxed
/// frame. The content security policy lets only the viewer's own script run and loads nothing from the network.
/// </summary>
internal static class TraceViewer
{
    /// <summary>A copy of the document without scripts, handlers, links, frames and password values.</summary>
    public const string SnapshotScript = """
(() => {
  const copy = document.implementation.createHTMLDocument('');
  if (!document.documentElement) return '';
  const root = copy.importNode(document.documentElement, true);
  // Decided on the live fields, before anything is removed: a field whose password is being shown is still secret.
  const live = [document.documentElement, ...document.documentElement.querySelectorAll('*')];
  [root, ...root.querySelectorAll('*')].forEach((element, i) => {
    if (element.tagName === 'INPUT' && (!window.__webwright || window.__webwright.isSecret(live[i]))) element.removeAttribute('value');
  });
  root.querySelectorAll('script,noscript,iframe,frame,object,embed,base,meta,link').forEach((e) => e.remove());
  for (const element of [root, ...root.querySelectorAll('*')]) {
    for (const attribute of Array.from(element.attributes)) {
      if (/^(on|href$|xlink:href$|action$|formaction$|srcdoc$|ping$)/i.test(attribute.name)) element.removeAttribute(attribute.name);
    }
  }
  let css = '';
  for (const sheet of document.styleSheets) {
    try { for (const rule of sheet.cssRules) css += rule.cssText + '\n'; } catch (e) { /* cross-origin */ }
  }
  root.querySelectorAll('style').forEach((e) => e.remove());
  if (css) {
    const style = copy.createElement('style');
    style.textContent = css;
    (root.querySelector('head') || root).appendChild(style);
  }
  return '<!DOCTYPE html>' + root.outerHTML;
})()
""";

    private const string Style = """
body{font:13px system-ui,sans-serif;margin:0;display:grid;grid-template-columns:420px 1fr;height:100vh}
#left{overflow:auto;border-right:1px solid #ccc}#right{overflow:auto;padding:8px 12px}
h1{font-size:15px;margin:8px 12px}
.action{padding:4px 12px;cursor:pointer;border-bottom:1px solid #eee}.action.selected{background:#dbe9ff}.action.failed{color:#b00020}
.muted{color:#777}pre{white-space:pre-wrap;word-break:break-all;margin:4px 0}
img{max-width:100%;border:1px solid #ccc}iframe{width:100%;height:480px;border:1px solid #ccc}
table{border-collapse:collapse;width:100%}td{border-top:1px solid #eee;padding:2px 6px;vertical-align:top;word-break:break-all}
""";

    private const string Script = """
(() => {
  const data = JSON.parse(document.getElementById('trace').textContent);
  const el = (tag, text, className) => {
    const node = document.createElement(tag);
    if (text !== undefined && text !== null) node.textContent = text;
    if (className) node.className = className;
    return node;
  };
  const ms = (n) => (n === null || n === undefined ? '' : Math.round(n) + ' ms');
  const list = document.getElementById('actions');
  const detail = document.getElementById('detail');
  const frameBefore = (page, time) => {
    let found = null;
    for (const f of data.frames) if (f.page === page && f.time <= time) found = f;
    return found;
  };
  const image = (frame) => {
    const img = el('img');
    img.src = 'data:image/jpeg;base64,' + frame.data;
    return img;
  };
  const table = (rows) => {
    const t = el('table');
    for (const cells of rows) {
      const tr = el('tr');
      for (const cell of cells) tr.appendChild(el('td', cell));
      t.appendChild(tr);
    }
    return t;
  };
  const headers = (map) => Object.entries(map || {}).map(([k, v]) => k + ': ' + v).join('\n');
  const show = (index) => {
    detail.replaceChildren();
    const action = data.actions[index];
    const next = data.actions.slice(index + 1).find((a) => a.page === action.page);
    const until = next ? next.start : data.duration;
    detail.appendChild(el('h1', action.name + ' ' + action.target));
    if (action.value !== null && action.value !== undefined) detail.appendChild(el('pre', 'value: ' + action.value));
    detail.appendChild(el('div', action.page + ', at ' + ms(action.start) + ', took ' + ms(action.end - action.start), 'muted'));
    if (action.error) detail.appendChild(el('pre', action.error, 'failed'));
    for (const [title, time] of [['Before', action.start], ['After', Math.max(action.end, until)]]) {
      const frame = frameBefore(action.page, time);
      if (!frame) continue;
      detail.appendChild(el('h1', title));
      detail.appendChild(image(frame));
    }
    if (action.snapshot !== null && action.snapshot !== undefined) {
      detail.appendChild(el('h1', 'DOM snapshot after the action'));
      const frame = el('iframe');
      frame.setAttribute('sandbox', '');
      frame.srcdoc = data.snapshots[action.snapshot];
      detail.appendChild(frame);
    }
    for (const row of list.children) row.classList.toggle('selected', row.dataset.index === String(index));
  };
  document.getElementById('title').textContent = data.title;
  data.actions.forEach((action, index) => {
    const row = el('div', null, 'action' + (action.error ? ' failed' : ''));
    row.dataset.index = index;
    row.appendChild(el('div', action.name + (action.value !== null && action.value !== undefined ? ' "' + action.value + '"' : '')));
    row.appendChild(el('div', action.target + ' · ' + ms(action.end - action.start), 'muted'));
    row.addEventListener('click', () => show(index));
    list.appendChild(row);
  });
  const tabs = {
    Network: () => {
      const t = table(data.network.map((r) => [ms(r.time), r.method, r.failure || r.status, r.type, r.url, ms(r.duration)]));
      Array.from(t.children).forEach((row, i) => row.addEventListener('click', () => {
        const r = data.network[i];
        if (row.dataset.open) return;
        row.dataset.open = '1';
        row.children[4].appendChild(el('pre', 'Request headers\n' + headers(r.requestHeaders) + '\n\nResponse headers\n' + headers(r.responseHeaders)));
      }));
      return t;
    },
    Console: () => table(data.console.map((c) => [ms(c.time), c.page, c.type, c.text])),
    Screenshots: () => {
      const box = el('div');
      for (const frame of data.frames) {
        box.appendChild(el('div', frame.page + ' at ' + ms(frame.time), 'muted'));
        box.appendChild(image(frame));
      }
      return box;
    },
  };
  const bar = document.getElementById('tabs');
  for (const [name, render] of Object.entries(tabs)) {
    const button = el('button', name);
    button.addEventListener('click', () => {
      detail.replaceChildren(el('h1', name), render());
      for (const row of list.children) row.classList.remove('selected');
    });
    bar.appendChild(button);
  }
  if (data.actions.length) show(Math.max(0, data.actions.findIndex((a) => a.error)));
})();
""";

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Render(object trace)
    {
        // The default encoder writes < > & as \u escapes, so nothing recorded can end the script element.
        var json = JsonSerializer.Serialize(trace, Options);
        var script = Script.ReplaceLineEndings("\n");
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
        using var document = JsonDocument.Parse(json);
        var title = WebUtility.HtmlEncode(document.RootElement.GetProperty("title").GetString());
        return "<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\">\n"
            + $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'sha256-{hash}'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'\">\n"
            + $"<title>{title}</title>\n<style>{Style}</style></head>\n<body>\n"
            + "<div id=\"left\"><h1 id=\"title\"></h1><div id=\"tabs\"></div><div id=\"actions\"></div></div>\n<div id=\"right\"><div id=\"detail\"></div></div>\n"
            + $"<script type=\"application/json\" id=\"trace\">{json}</script>\n<script>{script}</script>\n</body></html>\n";
    }
}
