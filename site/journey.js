(() => {
  const root = document.documentElement;
  const track = document.querySelector('.track');
  const stage = document.querySelector('.stage');
  const panels = [...track.children];
  const links = [...document.querySelectorAll('.chapter-rail a')];
  const eligible = matchMedia('(prefers-reduced-motion: no-preference) and (min-aspect-ratio: 1/1) and (min-height: 500px)');
  const nativeTimeline = CSS.supports('animation-timeline', 'scroll(root block)') && CSS.supports('animation-range', '4% 16%');
  const clamp = (value, max = 1) => Math.max(0, Math.min(value, max));
  let width = 0;
  let travel = 0;
  let active = -1;
  let pending = 0;
  let navigating = false;

  function update() {
    pending = 0;
    if (!width) return;
    const y = clamp(window.scrollY, travel);
    const index = Math.round(y / width);
    if (index !== active) {
      links[active]?.removeAttribute('aria-current');
      links[index].setAttribute('aria-current', 'location');
      active = index;
    }
    if (nativeTimeline) return;
    const progress = y / travel;
    stage.style.setProperty('--shift', `${-y}px`);
    stage.style.setProperty('--progress', progress);
    panels[0].style.setProperty('--drift', `${clamp(y / width) * width * .09}px`);
    // Write only for the two panels that can currently be on screen.
    for (let i = Math.floor(y / width); i <= Math.ceil(y / width); i++) {
      if (!i) continue;
      const start = parseFloat(panels[i].style.getPropertyValue('--entry')) / 100;
      const fade = clamp((progress - start) / (i / (panels.length - 1) - start));
      panels[i].style.setProperty('--entry-offset', `${(1 - fade) * 2.25}rem`);
      panels[i].style.setProperty('--entry-opacity', .78 + fade * .22);
    }
  }

  function schedule() {
    if (width && !pending) pending = requestAnimationFrame(update);
  }

  function destination(hash = location.hash) {
    // IDs on this static page are ASCII; an unrelated or malformed fragment is left to the browser.
    const target = document.getElementById(hash.slice(1));
    const panel = target?.closest('.panel');
    return panel ? { panel, index: panels.indexOf(panel) } : null;
  }

  function land(index) {
    window.scrollTo({ top: index * width, left: 0, behavior: 'instant' });
    schedule();
  }

  function refresh() {
    const oldWidth = width;
    const position = oldWidth ? clamp(window.scrollY / oldWidth, panels.length - 1) : null;
    const focused = document.activeElement.closest('.panel');
    if (!eligible.matches) {
      if (!oldWidth) return;
      root.removeAttribute('data-journey');
      width = travel = 0;
      links[active]?.removeAttribute('aria-current');
      active = -1;
      (focused || panels[Math.round(position)]).scrollIntoView({ block: 'start', behavior: 'instant' });
      return;
    }
    // The sticky viewport is the source of truth, including non-overlay scrollbars.
    width = stage.clientWidth;
    if (oldWidth === width) return;
    travel = width * (panels.length - 1);
    root.style.setProperty('--panel-width', `${width}px`);
    root.style.setProperty('--travel', `${travel}px`);
    root.dataset.journey = nativeTimeline ? 'css' : 'js';
    if (!oldWidth) history.scrollRestoration = 'manual';
    const visible = panels.findIndex(panel => panel.getBoundingClientRect().bottom > 0);
    land(position ?? destination()?.index ?? Math.max(0, visible));
  }

  document.addEventListener('click', event => {
    const link = event.target.closest('a[href^="#"]');
    if (!width || !link || event.defaultPrevented || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
    const hash = link.getAttribute('href');
    const dest = destination(hash);
    if (!dest) return;
    event.preventDefault();
    if (hash !== location.hash) {
      history.replaceState({ journeyY: window.scrollY / width }, '');
      history.pushState({ journeyY: dest.index }, '', hash);
    }
    land(dest.index);
    navigating = true;
    dest.panel.querySelector('h1, h2').focus({ preventScroll: true });
    navigating = false;
  });

  window.addEventListener('popstate', event => {
    if (width) land(event.state?.journeyY ?? destination()?.index ?? 0);
  });
  window.addEventListener('hashchange', () => {
    if (!width || history.state?.journeyY != null) return;
    // The browser scrolls to the fragment's layout position (the strip's top offset, not a panel) around this
    // event, so land now and again after it has settled.
    const index = destination()?.index ?? 0;
    land(index);
    requestAnimationFrame(() => requestAnimationFrame(() => land(index)));
  });
  window.addEventListener('scrollend', () => {
    // Any resting position between panels at the top of the strip (for example y=141) is an anchor-scroll leftover.
    if (width && window.scrollY % width && window.scrollY < width / 2 && location.hash) land(destination()?.index ?? 0);
  });
  window.addEventListener('focusin', event => {
    if (!width || navigating) return;
    const panel = event.target.closest('.panel');
    if (!panel) return;
    // overflow: clip prevents the browser from scrolling the transformed strip sideways.
    const target = event.target.getBoundingClientRect();
    if (target.left < 12 || target.right > width - 12) land(panels.indexOf(panel));
  });
  window.addEventListener('load', () => {
    // The browser's own fragment scroll runs after our first landing and uses the strip's layout offsets.
    const dest = width && destination();
    if (dest) requestAnimationFrame(() => land(dest.index));
  });
  window.addEventListener('resize', refresh);
  window.addEventListener('scroll', schedule, { passive: true });
  eligible.addEventListener('change', refresh);
  refresh();
})();
