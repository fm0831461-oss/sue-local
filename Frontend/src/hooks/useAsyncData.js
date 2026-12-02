import { useCallback, useEffect, useRef, useState } from 'react';
import { getErrorMessage } from '../api/client';
import useAutoRefresh from './useAutoRefresh';

// Shared async data loader with loading/error state, unmount safety,
// optional visibility-aware auto-refresh via useAutoRefresh, and manual reload.
// Only the response of the most recent request is applied: a slow background poll that started before a manual
// reload (e.g. after an admin action) can never overwrite the fresher result. Disabling or unmounting the hook
// invalidates every pending request.
export default function useAsyncData(
  fetcher,
  { initialData = null, enabled = true, refreshMs = 0 } = {},
) {
  const [data, setData] = useState(initialData);
  const [loading, setLoading] = useState(enabled);
  const [error, setError] = useState('');
  const [updatedAt, setUpdatedAt] = useState(null);

  const fetcherRef = useRef(fetcher);
  fetcherRef.current = fetcher;
  const initialRef = useRef(initialData);
  const mountedRef = useRef(true);
  const requestSeqRef = useRef(0);

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
      requestSeqRef.current += 1;
    };
  }, []);

  const reload = useCallback(async () => {
    const seq = ++requestSeqRef.current;
    if (!enabled) {
      setLoading(false);
      setError('');
      setData(initialRef.current);
      return;
    }
    const isLatest = () => mountedRef.current && seq === requestSeqRef.current;
    try {
      const next = await fetcherRef.current();
      if (!isLatest()) return;
      setData(next);
      setUpdatedAt(new Date());
      setError('');
    } catch (err) {
      if (!isLatest()) return;
      setError(getErrorMessage(err));
    } finally {
      if (isLatest()) setLoading(false);
    }
  }, [enabled]);

  useEffect(() => {
    reload();
  }, [reload]);

  useAutoRefresh(reload, refreshMs || 5000, enabled && refreshMs > 0);

  return { data, loading, error, updatedAt, reload };
}
