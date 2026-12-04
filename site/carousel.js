(() => {
  const car = document.querySelector('.carousel');
  if (!car) return;
  const slides = car.querySelector('.slides');
  const items = [...slides.children];
  const prev = car.querySelector('.car-prev');
  const next = car.querySelector('.car-next');
  const index = () => Math.round(slides.scrollLeft / slides.clientWidth);
  let target = 0;
  const go = i => slides.scrollTo({ left: (target = Math.max(0, Math.min(i, items.length - 1))) * slides.clientWidth, behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth' });
  const sync = () => {
    const i = index();
    prev.disabled = i <= 0;
    next.disabled = i >= items.length - 1;
    items.forEach((s, n) => s.toggleAttribute('inert', n !== i));
  };
  prev.addEventListener('click', () => go(target - 1));
  next.addEventListener('click', () => go(target + 1));
  car.addEventListener('keydown', e => {
    if (e.target.closest('picture') && e.key !== 'ArrowLeft' && e.key !== 'ArrowRight') return;
    if (e.key === 'ArrowLeft') { e.preventDefault(); go(target - 1); }
    else if (e.key === 'ArrowRight') { e.preventDefault(); go(target + 1); }
  });
  slides.addEventListener('scroll', () => requestAnimationFrame(sync), { passive: true });
  // After the scroll settles (button or swipe), the target is wherever it ended up.
  slides.addEventListener('scrollend', () => { target = index(); sync(); });
  slides.addEventListener('pointerdown', () => { target = index(); });
  window.addEventListener('resize', () => { slides.scrollLeft = index() * slides.clientWidth; sync(); });
  sync();
})();
