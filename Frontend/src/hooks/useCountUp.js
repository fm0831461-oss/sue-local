import { useEffect, useRef, useState } from 'react';

function prefersReducedMotion() {
  if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') {
    return false;
  }
  return window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

export function useCountUp(target, durationMs = 360) {
  const isNumeric = typeof target === 'number' && Number.isFinite(target);
  const [display, setDisplay] = useState(() => (isNumeric && !prefersReducedMotion() ? 0 : target));
  const currentRef = useRef(isNumeric && !prefersReducedMotion() ? 0 : target);

  useEffect(() => {
    if (!isNumeric) {
      currentRef.current = target;
      setDisplay(target);
      return undefined;
    }

    if (prefersReducedMotion() || durationMs <= 0) {
      currentRef.current = target;
      setDisplay(target);
      return undefined;
    }

    const from = typeof currentRef.current === 'number' ? currentRef.current : 0;
    if (from === target) {
      setDisplay(target);
      return undefined;
    }

    let rafId = 0;
    const startTime = performance.now();

    const tick = (now) => {
      const elapsed = now - startTime;
      const progress = Math.min(1, elapsed / durationMs);
      const eased = 1 - Math.pow(1 - progress, 3);
      const next = Math.round(from + (target - from) * eased);
      currentRef.current = next;
      setDisplay(next);
      if (progress < 1) {
        rafId = requestAnimationFrame(tick);
      } else {
        currentRef.current = target;
        setDisplay(target);
      }
    };

    rafId = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(rafId);
  }, [isNumeric, target, durationMs]);

  return isNumeric ? display : target;
}
