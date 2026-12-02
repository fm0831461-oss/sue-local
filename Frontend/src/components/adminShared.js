import { getClasses, getTurnout } from '../api/admin';
import { getAnalytics } from '../api/analytics';
import useAsyncData from '../hooks/useAsyncData';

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

const EMPTY_ADMIN_DATA = { classes: [], turnout: null, analytics: null };

// Loads everything the admin pages need and refreshes it every 5 seconds via useAutoRefresh.
export function useAdminData(intervalMs = 5000, enabled = true) {
  const { data, loading, error, updatedAt, reload } = useAsyncData(
    async () => {
      const [classes, turnout, analytics] = await Promise.all([
        getClasses(),
        getTurnout(),
        getAnalytics(),
      ]);
      return { classes, turnout, analytics };
    },
    { initialData: EMPTY_ADMIN_DATA, enabled, refreshMs: intervalMs },
  );

  return { ...data, loading, error, updatedAt, reload };
}
