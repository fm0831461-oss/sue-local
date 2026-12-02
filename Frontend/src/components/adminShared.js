import { useCallback, useEffect, useState } from 'react';
import { getErrorMessage } from '../api/client';
import { getClasses, getTurnout } from '../api/admin';
import { getAnalytics } from '../api/analytics';

export const PHASES = [
  { key: 'Nomination', label: 'Nomination', color: '#e0a458' },
  { key: 'Voting', label: 'Voting', color: '#b91c1c' },
  { key: 'Closed', label: 'Voting closed', color: '#7f1414' },
  { key: 'Announced', label: 'Announced', color: '#27833b' },
];

export const phaseLabel = (key) => PHASES.find((p) => p.key === key)?.label || key;
export const phaseColor = (key) => PHASES.find((p) => p.key === key)?.color || '#999';

export const pct = (a, b) => (b > 0 ? Math.round((a / b) * 100) : 0);

// The API sends UTC datetimes; make sure the browser reads them as UTC.
function parseUtc(value) {
  if (!value) return null;
  const s = String(value);
  return new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(s) ? s : `${s}Z`);
}

export function minutesLeft(deadline) {
  const d = parseUtc(deadline);
  if (!d) return null;
  return Math.round((d.getTime() - Date.now()) / 60000);
}

// Loads everything the admin pages need and refreshes it every 5 seconds.
export function useAdminData(intervalMs = 5000, enabled = true) {
  const [data, setData] = useState({ classes: [], turnout: null, analytics: null });
  const [loading, setLoading] = useState(enabled);
  const [error, setError] = useState('');
  const [updatedAt, setUpdatedAt] = useState(null);

  const load = useCallback(async () => {
    if (!enabled) {
      setLoading(false);
      setError('');
      setData({ classes: [], turnout: null, analytics: null });
      return;
    }
    try {
      const [classesData, turnoutData, analyticsData] = await Promise.all([
        getClasses(),
        getTurnout(),
        getAnalytics(),
      ]);
      setData({ classes: classesData, turnout: turnoutData, analytics: analyticsData });
      setUpdatedAt(new Date());
      setError('');
    } catch (err) {
      setError(getErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }, [enabled]);

  useEffect(() => {
    load();
    if (!enabled) return undefined;
    const id = setInterval(load, intervalMs);
    return () => clearInterval(id);
  }, [load, intervalMs, enabled]);

  return { ...data, loading, error, updatedAt, reload: load };
}
