// The tree on the first screen, and the race under it. The page is complete without this file.
(() => {
  const still = matchMedia('(prefers-reduced-motion: reduce)');
  const stage = document.querySelector('.stage'), canvas = stage.querySelector('canvas'), ctx = canvas.getContext('2d');
  const knot = stage.querySelector('.knot');
  const wins = ['.w', '.h'].map(name => stage.querySelector('.win' + name)).map((el, i) => ({ el, i, x: 0, y: 0, vx: 0, vy: 0, held: false }));
  const clamp = (v, a = 0, b = 1) => Math.min(b, Math.max(a, v));
  const out = t => 1 - Math.pow(1 - clamp(t), 3);
  const SPLIT = 1.15;               // seconds until the one window becomes two
  let W, H, low, time = 0, last = 0, running = false, visible = true, wind = 0;

  // The same leaves on every visit
  let seed = 7;
  const random = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  const leaves = Array.from({ length: 46 }, (_, i) => ({ side: i % 2, at: .16 + random() * .8, reach: 16 + random() * 44, turn: (random() - .5) * 2.4, up: random() < .5 ? -1 : 1, size: 8 + random() * 12, late: random() * .7 }));

  function measure() {
    const box = stage.getBoundingClientRect(), scale = Math.min(devicePixelRatio || 1, 2);
    W = box.width; H = box.height; low = knot.offsetTop / H;
    canvas.width = W * scale; canvas.height = H * scale;
    ctx.setTransform(scale, 0, 0, scale, 0, 0);
    for (const w of wins) { w.left = w.el.offsetLeft; w.top = w.el.offsetTop; w.w = w.el.offsetWidth; w.h = w.el.offsetHeight; }
  }
  const point = (p, t) => { const u = 1 - t; return [0, 1].map(k => u*u*u*p[0][k] + 3*u*u*t*p[1][k] + 3*u*t*t*p[2][k] + t*t*t*p[3][k]); };

  // From the ground up the middle, then behind a window to its far edge
  function branch(w) {
    const cx = W / 2, fork = H * low, end = w.left + w.x + (w.i ? w.w - 6 : 6), y = w.top + w.y + w.h * .62;
    return [[cx, fork], [cx, fork - H * .22], [end - (w.i ? 1 : -1) * W * .13, y + H * .16], [end, y]];
  }
  function draw() {
    ctx.clearRect(0, 0, W, H);
    const color = ['#1f6b58', '#f0b45f'], trunk = out(time / .7), grown = out((time - .55) / 1.1), cx = W / 2, fork = H * low, thick = clamp(W / 95, 8, 15);
    for (const w of wins) {
      const s = w.i ? 1 : -1, p = branch(w);
      ctx.fillStyle = color[w.i];
      ctx.beginPath(); ctx.moveTo(cx, H); ctx.lineTo(cx + s * thick * 1.5, H); ctx.quadraticCurveTo(cx + s * thick * .7, H - (H - fork) * .5, cx + s * thick * .72, H - (H - fork) * trunk); ctx.lineTo(cx, H - (H - fork) * trunk); ctx.fill();
      ctx.strokeStyle = color[w.i]; ctx.lineCap = 'round';
      for (let k = 0, a = point(p, 0), n = 44; k < n * grown; k++) { const b = point(p, (k + 1) / n); ctx.lineWidth = thick * (1.35 - k / n); ctx.beginPath(); ctx.moveTo(...a); ctx.lineTo(...b); ctx.stroke(); a = b; }
    }
    for (const l of leaves) {
      const open = out((time - 1.25 - l.late) / .55); if (!open) continue;
      const w = wins[l.side], p = branch(w), a = point(p, l.at), b = point(p, l.at + .02), dir = Math.atan2(b[1] - a[1], b[0] - a[0]) + l.up * 1.15 + wind * .35 * Math.sin(time * 7 + l.turn * 4) + w.vx * .0006;
      const x = a[0] + Math.cos(dir) * l.reach * open, y = a[1] + Math.sin(dir) * l.reach * open, size = l.size * open;
      ctx.strokeStyle = ctx.fillStyle = color[l.side]; ctx.lineWidth = 2;
      ctx.beginPath(); ctx.moveTo(...a); ctx.lineTo(x, y); ctx.stroke();
      ctx.save(); ctx.translate(x, y); ctx.rotate(dir + l.turn * .3); ctx.beginPath(); ctx.moveTo(-1, 0); ctx.quadraticCurveTo(size * .8, -size * .75, size * 2, 0); ctx.quadraticCurveTo(size * .8, size * .75, -1, 0); ctx.fill(); ctx.restore();
    }
    knot.style.transform = `translate(-50%,-50%) scale(${out((time - .5) / .4)})`;
    for (const w of wins) {
      w.el.style.transform = `translate(${w.x}px,${w.y}px) rotate(${clamp(w.vx * .004, -9, 9)}deg)`;
      w.el.style.opacity = w.i ? clamp((time - SPLIT) / .12) : 1;
    }
  }
  function step(dt) {
    let busy = time < 3 || wind > .01;
    for (const w of wins) {
      if (w.held) { busy = true; continue; }
      const together = time < SPLIT, tx = together ? W / 2 - w.left - w.w / 2 : 0, ty = together ? H * .36 - w.top - w.h / 2 : 0;
      // A spring, a little loose because the window is thrown
      const k = 105, c = 13;
      w.vx += (-k * (w.x - tx) - c * w.vx) * dt; w.vy += (-k * (w.y - ty) - c * w.vy) * dt;
      w.x += w.vx * dt; w.y += w.vy * dt;
      if (Math.abs(w.vx) + Math.abs(w.vy) > .5 || Math.abs(w.x - tx) + Math.abs(w.y - ty) > .3) busy = true;
    }
    wind *= Math.exp(-1.6 * dt);
    return busy;
  }
  function frame(now) {
    const gap = Math.min((now - last) / 1000, .05); last = now; time += gap;
    let busy; for (let i = 0; i < 4; i++) busy = step(gap / 4);
    draw();
    if (busy && visible) requestAnimationFrame(frame); else running = false;
  }
  function wake() { if (!running && visible && !still.matches) { running = true; last = performance.now(); requestAnimationFrame(frame); } }
  function settle() { time = 9; for (const w of wins) w.x = w.y = w.vx = w.vy = 0; draw(); }
  function begin() {
    measure();
    if (still.matches) return settle();
    for (const w of wins) { w.x = W / 2 - w.left - w.w / 2; w.y = H * .36 - w.top - w.h / 2; w.vx = w.vy = 0; }
    time = 0; draw(); wake();
  }

  for (const w of wins) {
    let at, from;
    w.el.addEventListener('pointerdown', e => {
      if (still.matches || time < 2 || e.button) return;
      w.held = true; at = [e.clientX, e.clientY, e.timeStamp]; from = [e.clientX - w.x, e.clientY - w.y];
      w.vx = w.vy = 0; w.el.setPointerCapture(e.pointerId); w.el.classList.add('held'); wake();
    });
    w.el.addEventListener('pointermove', e => {
      if (!w.held) return;
      const dt = Math.max(e.timeStamp - at[2], 1) / 1000, mix = .35;
      w.vx += ((e.clientX - at[0]) / dt - w.vx) * mix; w.vy += ((e.clientY - at[1]) / dt - w.vy) * mix;
      at = [e.clientX, e.clientY, e.timeStamp]; w.x = e.clientX - from[0]; w.y = e.clientY - from[1]; wind = 1;
    });
    const drop = e => { if (!w.held) return; w.held = false; if (e.timeStamp - at[2] > 80) w.vx = w.vy = 0; w.vx = clamp(w.vx, -2600, 2600); w.vy = clamp(w.vy, -2600, 2600); w.el.classList.remove('held'); wake(); };
    w.el.addEventListener('pointerup', drop); w.el.addEventListener('pointercancel', drop);
  }
  stage.addEventListener('pointermove', e => { if (Math.abs(e.movementX) > 6) { wind = Math.min(1, wind + .12); wake(); } });
  new IntersectionObserver(([e]) => { visible = e.isIntersecting; if (visible) wake(); }).observe(stage);
  let width = innerWidth;
  addEventListener('resize', () => { measure(); if (innerWidth !== width) { width = innerWidth; settle(); } else draw(); });
  still.addEventListener('change', settle);
  document.documentElement.classList.add('js');
  begin();

  // The race: plays when it comes into view, and again on the button
  const race = document.querySelector('.race'), again = race.querySelector('button');
  const run = () => { race.classList.remove('run'); void race.offsetWidth; race.classList.add('run'); };
  again.hidden = still.matches; again.addEventListener('click', run);
  still.addEventListener('change', () => { again.hidden = still.matches; race.classList.remove('ready', 'run'); });
  if (!still.matches) {
    race.classList.add('ready');
    new IntersectionObserver(([e], o) => { if (e.isIntersecting) { o.disconnect(); run(); } }, { threshold: .55 }).observe(race);
  }
})();
