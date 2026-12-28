window.Prism = (() => {
  const escapeHtml = (value) => value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;');

  const wrap = (value, token) => `<span class="token ${token}">${value}</span>`;

  // One pass over the code, so a comment keeps the quotes and numbers inside it, and a string
  // keeps its # or //.
  const rules = new RegExp([
    /(?<string>"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')/,
    /(?<comment>\/\/[^\n]*|\/\*[\s\S]*?\*\/|#[^\n]*)/,
    /(?<keyword>\b(?:false|true|null|undefined|class|const|let|var|function|return|if|else|for|while|using|namespace|public|private|sealed|record|new|await|async|try|catch|switch|case|break|continue)\b)/,
    /(?<number>\b\d+(?:\.\d+)?\b)/
  ].map((rule) => rule.source).join('|'), 'g');

  const highlight = (code) => escapeHtml(code).replace(rules, (...args) => {
    const groups = args[args.length - 1];
    const token = Object.keys(groups).find((name) => groups[name] !== undefined);
    return wrap(args[0], token);
  });

  const highlightAll = () => {
    document.querySelectorAll('pre code').forEach((element) => {
      element.innerHTML = highlight(element.textContent || '');
    });
  };

  return { highlightAll };
})();

