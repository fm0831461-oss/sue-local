import { useEffect, useRef } from 'react';

// Runs `callback` every `intervalMs` (5 seconds by default) so a page keeps itself up to date
// without the user pressing Refresh. It never overlaps two calls, pauses while the browser tab
// is hidden, and refreshes right away when the tab comes back.
export default function useAutoRefresh(callback, intervalMs = 5000, enabled = true) {
  const latest = useRef(callback);
  latest.current = callback;

  useEffect(() => {
    if (!enabled) return undefined;

    let running = false;
    const tick = async () => {
      if (running || document.hidden) return;
      running = true;
      try {
        await latest.current();
      } catch {
        /* a failed background refresh is ignored; the next tick tries again */
      } finally {
        running = false;
      }
    };

    const id = setInterval(tick, intervalMs);
    const onVisible = () => { if (!document.hidden) tick(); };
    document.addEventListener('visibilitychange', onVisible);

    return () => {
      clearInterval(id);
      document.removeEventListener('visibilitychange', onVisible);
    };
  }, [intervalMs, enabled]);
}
