(() => {
  // Click a screenshot to open it full screen at its full resolution; click again (without dragging) to close.
  // In the viewer: wheel or pinch to zoom around the pointer, drag to pan, Esc or the close button to leave.
  const MAX_SCALE = 2.5; // times the image's own pixels
  let box = null, img = null, opener = null;
  let fit = 1, scale = 1, x = 0, y = 0, drag = null;
  const pointers = new Map();
  let pinch = 0;

  const clamp = (v, lo, hi) => Math.max(lo, Math.min(v, hi));
  const sources = new Map();

  function place() {
    const w = img.naturalWidth * scale, h = img.naturalHeight * scale;
    const vw = box.clientWidth, vh = box.clientHeight;
    // Keep the picture covering the view when larger than it, and centred when smaller.
    x = w <= vw ? (vw - w) / 2 : clamp(x, vw - w, 0);
    y = h <= vh ? (vh - h) / 2 : clamp(y, vh - h, 0);
    img.style.transform = `translate(${x}px, ${y}px) scale(${scale})`;
  }

  function zoomAt(cx, cy, next) {
    next = clamp(next, fit, Math.max(fit, MAX_SCALE));
    x = cx - (cx - x) * next / scale;
    y = cy - (cy - y) * next / scale;
    scale = next;
    place();
  }

  function open(name, from) {
    if (box) return;
    opener = from;
    box = document.createElement('div');
    box.className = 'lightbox';
    box.setAttribute('role', 'dialog');
    box.setAttribute('aria-modal', 'true');
    box.setAttribute('aria-label', 'Screenshot, full screen');
    img = new Image();
    img.alt = from.querySelector?.('img')?.alt || from.getAttribute('aria-label') || '';
    img.draggable = false;
    const close = document.createElement('button');
    close.type = 'button'; close.className = 'lb-close'; close.textContent = '×'; close.setAttribute('aria-label', 'Close');
    const hint = document.createElement('p');
    hint.className = 'lb-hint'; hint.textContent = 'Scroll to zoom · drag to pan · click to close';
    box.append(img, hint, close);
    document.body.append(box);
    document.documentElement.style.overflow = 'hidden';
    const start = () => {
      fit = Math.min(box.clientWidth / img.naturalWidth, box.clientHeight / img.naturalHeight);
      scale = fit; x = y = 0; place();
    };
    // Show the already-loaded smaller copy at once, then swap in the full-resolution file.
    const small = from.querySelector?.('img');
    if (small?.currentSrc) { img.src = small.currentSrc; }
    img.addEventListener('load', function first() {
      start();
      if (!img.dataset.full) {
        const full = new Image();
        full.onload = () => { const keep = scale / fit; img.dataset.full = '1'; img.src = full.src; img.addEventListener('load', () => { fit = Math.min(box.clientWidth / img.naturalWidth, box.clientHeight / img.naturalHeight); scale = fit * keep; place(); }, { once: true }); };
        full.src = `img/${name}.webp`;
      }
    }, { once: true });
    if (!img.src) { img.dataset.full = '1'; img.src = `img/${name}.webp`; }
    close.focus({ preventScroll: true });

    box.addEventListener('wheel', e => { e.preventDefault(); zoomAt(e.clientX, e.clientY, scale * Math.exp(-e.deltaY * (e.deltaMode ? .05 : .0016))); }, { passive: false });
    box.addEventListener('pointerdown', e => {
      if (e.target === close) return;
      box.setPointerCapture(e.pointerId);
      pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      drag = { sx: e.clientX, sy: e.clientY, ox: x, oy: y, moved: false };
      if (pointers.size === 2) { const [a, b] = [...pointers.values()]; pinch = Math.hypot(a.x - b.x, a.y - b.y); drag.moved = true; }
    });
    box.addEventListener('pointermove', e => {
      if (!pointers.has(e.pointerId)) return;
      pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (pointers.size === 2) {
        const [a, b] = [...pointers.values()], d = Math.hypot(a.x - b.x, a.y - b.y);
        if (pinch) zoomAt((a.x + b.x) / 2, (a.y + b.y) / 2, scale * d / pinch);
        pinch = d; return;
      }
      if (!drag) return;
      const dx = e.clientX - drag.sx, dy = e.clientY - drag.sy;
      if (!drag.moved && Math.hypot(dx, dy) > 5) { drag.moved = true; box.classList.add('dragging'); }
      if (drag.moved) { x = drag.ox + dx; y = drag.oy + dy; place(); }
    });
    const up = e => {
      pointers.delete(e.pointerId);
      if (pointers.size < 2) pinch = 0;
      if (!drag) return;
      const wasClick = !drag.moved && e.type === 'pointerup' && e.target !== close;
      if (!pointers.size) { drag = null; box.classList.remove('dragging'); }
      if (wasClick) closeBox();
    };
    box.addEventListener('pointerup', up);
    box.addEventListener('pointercancel', up);
    close.addEventListener('click', closeBox);
    box.addEventListener('dblclick', e => { e.preventDefault(); zoomAt(e.clientX, e.clientY, scale > fit * 1.01 ? fit : Math.min(1, MAX_SCALE) * Math.max(1, fit)); });
  }

  function closeBox() {
    if (!box) return;
    box.remove(); box = img = null; drag = null; pointers.clear();
    document.documentElement.style.overflow = '';
    opener?.focus?.({ preventScroll: true });
    opener = null;
  }

  window.addEventListener('keydown', e => {
    if (!box) return;
    if (e.key === 'Escape') { e.preventDefault(); closeBox(); }
    else if (e.key === 'Tab') { e.preventDefault(); box.querySelector('.lb-close').focus(); }
    else if (e.key === '+' || e.key === '=') zoomAt(box.clientWidth / 2, box.clientHeight / 2, scale * 1.25);
    else if (e.key === '-') zoomAt(box.clientWidth / 2, box.clientHeight / 2, scale / 1.25);
  });
  window.addEventListener('resize', () => {
    if (!box || !img.naturalWidth) return;
    const keep = scale / fit;
    fit = Math.min(box.clientWidth / img.naturalWidth, box.clientHeight / img.naturalHeight);
    scale = fit * keep; place();
  });

  for (const pic of document.querySelectorAll('picture[data-zoom]')) {
    pic.tabIndex = 0;
    pic.setAttribute('role', 'button');
    pic.setAttribute('aria-label', `Expand screenshot: ${pic.querySelector('img')?.alt || ''}`);
    sources.set(pic, pic.dataset.zoom);
    pic.addEventListener('click', () => open(pic.dataset.zoom, pic));
    pic.addEventListener('keydown', e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open(pic.dataset.zoom, pic); } });
  }
  for (const btn of document.querySelectorAll('[data-zoom-open]')) {
    btn.addEventListener('click', () => open(btn.dataset.zoomOpen, btn));
  }
})();
