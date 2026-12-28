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
    else if (command && e.key.toLowerCase() === 'b') key = 'sidebar';
    else if (command && e.key.toLowerCase() === 'e') key = 'editor';
    else if (command && e.key.toLowerCase() === 'c' && String(window.getSelection())) key = 'copy';
    else if (command && (e.key === '+' || e.key === '=')) key = 'zoom-in';
    else if (command && e.key === '-') key = 'zoom-out';
    if (key) { e.preventDefault(); send(key); }
  });

  // Right-click on chosen text offers Copy.
  let menu = null;
  const closeMenu = () => { if (menu) menu.remove(); menu = null; };
  document.addEventListener('contextmenu', e => {
    e.preventDefault();
    closeMenu();
    if (!String(window.getSelection())) return;
    menu = document.createElement('button');
    menu.type = 'button';
    menu.className = 'openza-menu';
    menu.textContent = 'Copy    Ctrl+C';
    menu.style.left = Math.min(e.clientX, window.innerWidth - 170) + 'px';
    menu.style.top = Math.min(e.clientY, window.innerHeight - 50) + 'px';
    menu.addEventListener('mousedown', down => down.preventDefault());
    menu.addEventListener('click', () => { send('copy'); closeMenu(); });
    document.body.appendChild(menu);
  });
  document.addEventListener('mousedown', e => { if (menu && !menu.contains(e.target)) closeMenu(); });
  window.addEventListener('scroll', closeMenu);
  document.addEventListener('keydown', e => { if (e.key === 'Escape') closeMenu(); });

  const root = () => document.querySelector('.markdown-body');

  // Tells the app which heading is being read, for the mark in the contents list.
  let section = null, waiting = false;
  const report = () => {
    waiting = false;
    const headings = [...root().querySelectorAll('h1[id], h2[id], h3[id], h4[id], h5[id], h6[id]')];
    const current = headings.filter(h => h.getBoundingClientRect().top < 120).pop() || headings[0];
    const id = current ? current.id : '';
    if (id !== section) { section = id; send('section:' + id); }
  };
  window.addEventListener('scroll', () => { if (!waiting) { waiting = true; requestAnimationFrame(report); } });
  setTimeout(report, 200);
  let query = '', hits = [], at = -1;

  const clear = () => {
    root().querySelectorAll('span.openza-search-match').forEach(s => s.replaceWith(...s.childNodes));
    root().normalize();
    hits = []; at = -1;
  };

  // A match may run across bold or link text, so matches are found in the whole text
  // and then wrapped piece by piece.
  const mark = () => {
    const walker = document.createTreeWalker(root(), NodeFilter.SHOW_TEXT,
      { acceptNode: n => n.parentElement.closest('.openza-note') ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT });
    const nodes = []; let text = '';
    for (let n = walker.nextNode(); n; n = walker.nextNode()) if (n.data) { nodes.push({ n, start: text.length }); text += n.data; }
    // Lower case letter by letter, keeping any that would change length, so positions still fit.
    const lower = s => Array.from(s, c => { const l = c.toLowerCase(); return l.length === c.length ? l : c; }).join('');
    const haystack = lower(text), needle = lower(query);
    const found = [];
    for (let i = haystack.indexOf(needle); i >= 0; i = haystack.indexOf(needle, i + needle.length)) found.push(i);
    hits = found.map(() => []);
    let last = nodes.length - 1;
    for (let k = found.length - 1; k >= 0; k--) {
      const from = found[k], to = from + needle.length;
      while (last >= 0 && nodes[last].start >= to) last--;
      for (let j = last; j >= 0; j--) {
        const { n, start } = nodes[j];
        if (start + n.length <= from) break;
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
