import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangleIcon, CheckCircleIcon } from '../components/icons';

const ToastContext = createContext(null);

const MAX_TOASTS = 4;
const DEFAULT_DURATION_MS = 4500;
const ERROR_DURATION_MS = 6000;

export function ToastProvider({ children }) {
  const [toasts, setToasts] = useState([]);
  const nextIdRef = useRef(1);
  const timersRef = useRef(new Map());

  const dismiss = useCallback((id) => {
    const timer = timersRef.current.get(id);
    if (timer) {
      clearTimeout(timer);
      timersRef.current.delete(id);
    }
    setToasts((prev) => prev.filter((t) => t.id !== id));
  }, []);

  const showToast = useCallback((message, type = 'info', durationMs) => {
    const text = String(message || '').trim();
    if (!text) return null;

    const id = nextIdRef.current++;
    const ttl = durationMs ?? (type === 'error' ? ERROR_DURATION_MS : DEFAULT_DURATION_MS);

    setToasts((prev) => {
      const next = [...prev, { id, message: text, type }];
      if (next.length > MAX_TOASTS) {
        const dropped = next.shift();
        if (dropped) {
          const oldTimer = timersRef.current.get(dropped.id);
          if (oldTimer) {
            clearTimeout(oldTimer);
            timersRef.current.delete(dropped.id);
          }
        }
      }
      return next;
    });

    if (ttl > 0) {
      const timer = setTimeout(() => {
        timersRef.current.delete(id);
        setToasts((prev) => prev.filter((t) => t.id !== id));
      }, ttl);
      timersRef.current.set(id, timer);
    }

    return id;
  }, []);

  useEffect(() => {
    const timers = timersRef.current;
    return () => {
      timers.forEach((timer) => clearTimeout(timer));
      timers.clear();
    };
  }, []);

  const api = useMemo(
    () => ({
      showToast,
      dismiss,
      success: (msg, ms) => showToast(msg, 'success', ms),
      error: (msg, ms) => showToast(msg, 'error', ms),
      info: (msg, ms) => showToast(msg, 'info', ms),
    }),
    [showToast, dismiss],
  );

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="toast-viewport" aria-label="Notifications">
        {toasts.map((t) => (
          <div
            key={t.id}
            className={`toast toast-${t.type}`}
            role={t.type === 'error' ? 'alert' : 'status'}
            aria-live={t.type === 'error' ? 'assertive' : 'polite'}
          >
            <span className="toast-icon" aria-hidden="true">
              {t.type === 'error'
                ? <AlertTriangleIcon width={18} height={18} />
                : <CheckCircleIcon width={18} height={18} />}
            </span>
            <span className="toast-message">{t.message}</span>
            <button
              type="button"
              className="toast-close"
              aria-label="Dismiss notification"
              onClick={() => dismiss(t.id)}
            >
              &times;
            </button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

export function useToast() {
  return useContext(ToastContext);
}
