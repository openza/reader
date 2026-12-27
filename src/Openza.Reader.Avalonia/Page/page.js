// The app's own script for the reading page: search with every match marked,
// and the app's shortcuts while the page has the keyboard.
(() => {
  const send = key => { if (typeof window.invokeCSharpAction === 'function') window.invokeCSharpAction(key); };
  document.addEventListener('keydown', e => {
    const command = e.ctrlKey || e.metaKey;
    let key = null;
    if (e.key === 'F11') key = 'focus';
    else if (e.key === 'Escape') key = 'escape';
    else if (command && e.key.toLowerCase() === 'f') key = 'find';
    else if (command && e.key.toLowerCase() === 'o') key = 'open';
    else if (command && (e.key === '+' || e.key === '=')) key = 'zoom-in';
    else if (command && e.key === '-') key = 'zoom-out';
    if (key) { e.preventDefault(); send(key); }
  });

  const root = () => document.querySelector('.markdown-body');
  let query = '', hits = [], at = -1;

  const clear = () => {
    root().querySelectorAll('span.openza-search-match').forEach(s => s.replaceWith(...s.childNodes));
    root().normalize();
    hits = []; at = -1;
  };

  // A match may run across bold or link text, so matches are found in the whole text
  // and then wrapped piece by piece.
  const mark = () => {
    const walker = document.createTreeWalker(root(), NodeFilter.SHOW_TEXT);
    const nodes = []; let text = '';
    for (let n = walker.nextNode(); n; n = walker.nextNode()) { nodes.push({ n, start: text.length }); text += n.data; }
    const haystack = text.toLowerCase(), needle = query.toLowerCase();
    const found = [];
    for (let i = haystack.indexOf(needle); i >= 0; i = haystack.indexOf(needle, i + needle.length)) found.push(i);
    hits = found.map(() => []);
    for (let k = found.length - 1; k >= 0; k--) {
      const from = found[k], to = from + needle.length;
      for (let j = nodes.length - 1; j >= 0; j--) {
        const { n, start } = nodes[j];
        const a = Math.max(from - start, 0), b = Math.min(to - start, n.length);
        if (a >= b) continue;
        const piece = a > 0 ? n.splitText(a) : n;
        if (b - a < piece.length) piece.splitText(b - a);
        const span = document.createElement('span');
        span.className = 'openza-search-match';
        piece.replaceWith(span); span.appendChild(piece);
        hits[k].unshift(span);
      }
    }
  };

  window.openzaFind = (value, step) => {
    if (value !== query) { clear(); query = value; if (query) mark(); }
    else if (query && !hits.length) mark();
    if (!hits.length) return query ? '0/0' : '';
    if (at >= 0) hits[at].forEach(s => { s.style.outline = ''; });
    at = at < 0 ? (step < 0 ? hits.length - 1 : 0) : (at + step + hits.length) % hits.length;
    hits[at].forEach(s => { s.style.outline = '2px solid #2563eb'; });
    hits[at][0].scrollIntoView({ block: 'center' });
    return `${at + 1}/${hits.length}`;
  };
  window.openzaFindClear = () => { clear(); query = ''; };
})();
