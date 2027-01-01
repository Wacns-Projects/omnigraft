// The page that shows the terminals of OmniGraft. It only draws and passes on what is typed. Everything else is decided by the app: what may be pasted, copied or opened.
(() => {
  'use strict';
  const host = window.chrome.webview;
  const panes = document.getElementById('panes');
  const all = new Map();
  let look = null, shown = [], active = 0, queued = false;
  const send = (type, more) => host.postMessage({ type, ...more });

  window.addEventListener('error', e => send('fault', { text: String(e.message).slice(0, 300) }));
  document.addEventListener('securitypolicyviolation', e => send('fault', { text: `${e.violatedDirective} ${e.blockedURI}`.slice(0, 300) }));

  const options = () => ({
    fontFamily: look.font, fontSize: look.size, theme: look.colours, minimumContrastRatio: look.contrast, screenReaderMode: look.reader,
    cursorBlink: look.blinks,
  });

  function open(id) {
    if (all.has(id)) return;
    const pane = document.createElement('section'), name = document.createElement('div'), body = document.createElement('div');
    pane.className = 'pane'; name.className = 'name'; body.className = 'body';
    pane.hidden = true;
    pane.append(name, body);
    panes.append(pane);
    const link = (_, text) => send('link', { text: String(text).slice(0, 3000) });
    const term = new Terminal({
      ...options(), scrollback: 5000, windowsPty: { backend: 'conpty', buildNumber: look.build },
      // An address that a program puts behind other words. The app shows it whole and asks.
      linkHandler: { activate: link, allowNonHttpProtocols: false },
    });
    const fit = new FitAddon.FitAddon(), its = { id, pane, name, body, term, fit, said: false, over: false };
    term.loadAddon(fit);
    term.loadAddon(new WebLinksAddon.WebLinksAddon(link));
    term.attachCustomKeyEventHandler(e => key(its, e));
    term.onData(text => { if (!its.over) send('input', { id, text }); });
    term.onBinary(text => { if (!its.over) send('binary', { id, text }); });
    term.onResize(size => { if (its.said) send('resize', { id, columns: size.cols, rows: size.rows }); });
    term.onTitleChange(text => send('title', { id, text: text.slice(0, 500) }));
    pane.addEventListener('focusin', () => { if (active !== id) send('active', { id }); });
    all.set(id, its);
    term.open(body);
    new ResizeObserver(later).observe(body);
  }

  // Once for several changes, as each makes the program draw everything anew.
  function later() {
    if (queued) return;
    queued = true;
    requestAnimationFrame(() => {
      queued = false;
      for (const id of shown) {
        const its = all.get(id);
        if (!its || !its.fit.proposeDimensions()) continue;
        its.fit.fit();
        if (!its.said) { its.said = true; send('opened', { id, columns: its.term.cols, rows: its.term.rows }); }
      }
    });
  }

  function copy(its) {
    const text = its.term.getSelection();
    if (text) { send('copy', { text }); its.term.clearSelection(); }
  }
  const paste = its => { if (!its.over) send('paste', { id: its.id, bracketed: its.term.modes.bracketedPasteMode }); };

  // By the place of the key, as another alphabet has other letters there. AltGr is Ctrl and Alt together, and types a sign.
  function key(its, e) {
    const plain = !e.altKey && !e.metaKey, c = 67, v = 86, tab = 9, insert = 45, f6 = 117;
    const act =
      plain && e.ctrlKey && e.keyCode === c && (e.shiftKey || its.term.hasSelection()) || plain && e.ctrlKey && !e.shiftKey && e.keyCode === insert ? () => copy(its)
      : plain && e.ctrlKey && e.keyCode === v || plain && !e.ctrlKey && e.shiftKey && e.keyCode === insert ? () => paste(its)
      : plain && e.ctrlKey && e.keyCode === tab ? () => send('key', { text: e.shiftKey ? 'previous' : 'next' })
      : plain && e.ctrlKey && !e.shiftKey && e.keyCode === f6 ? () => send('key', { text: 'leave' })
      : null;
    if (!act) return true;
    e.preventDefault();
    if (e.type === 'keydown') act();
    return false;
  }

  // The browser's own ways to put something in go past the app.
  for (const type of ['paste', 'drop', 'dragover', 'dragenter']) window.addEventListener(type, e => { e.preventDefault(); e.stopImmediatePropagation(); }, true);
  window.addEventListener('contextmenu', e => {
    e.preventDefault();
    const its = all.get(active);
    if (its) send('menu', { id: its.id, selected: its.term.hasSelection() });
  }, true);

  function dress() {
    const style = document.documentElement.style, c = look.colours;
    for (const [name, value] of Object.entries({ back: c.background, front: c.foreground, quiet: look.quiet, line: look.line, accent: look.accent, text: look.textFont, small: `${look.small}px` })) style.setProperty(`--${name}`, value);
    for (const its of all.values()) Object.assign(its.term.options, options());
    later();
  }

  function show(message) {
    shown = message.panes.map(p => p.id);
    active = message.active;
    panes.classList.toggle('two', shown.length > 1);
    for (const its of all.values()) {
      const at = shown.indexOf(its.id);
      its.pane.hidden = at < 0;
      its.pane.style.order = at;
      its.pane.classList.toggle('active', its.id === active);
      if (at < 0) continue;
      its.name.textContent = message.panes[at].name;
      its.pane.setAttribute('aria-label', message.panes[at].name);
    }
    later();
  }

  host.addEventListener('message', e => {
    const message = e.data, its = all.get(message.id);
    switch (message.type) {
      case 'look': look = message.look; dress(); break;
      case 'open': open(message.id); break;
      case 'show': show(message); break;
      case 'focus': all.get(active)?.term.focus(); break;
      case 'output': if (its) its.term.write(message.text, () => send('ack', { id: its.id, count: message.text.length })); break;
      case 'paste':
        if (!its || its.over) break;
        // The program went back to taking every line as a command meanwhile, and nobody was asked.
        if (message.bracketed && !its.term.modes.bracketedPasteMode) paste(its); else its.term.paste(message.text);
        break;
      case 'wish': if (its) paste(its); break;
      case 'copy': if (its) copy(its); break;
      case 'all': if (its) its.term.selectAll(); break;
      case 'ended': if (its) { its.over = true; its.term.options.disableStdin = true; its.term.options.cursorBlink = false; } break;
      case 'close': if (its) { all.delete(its.id); its.term.dispose(); its.pane.remove(); } break;
    }
  });
  window.terminals = all;
  send('ready', {});
})();
