import { useCallback, useEffect, useRef, useState } from 'react';
import { getErrorMessage } from '../api/client';
import useAutoRefresh from './useAutoRefresh';

// Shared async data loader with loading/error state, unmount safety,
// optional visibility-aware auto-refresh via useAutoRefresh, and manual reload.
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

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
    };
  }, []);

  const reload = useCallback(async () => {
    if (!enabled) {
      setLoading(false);
      setError('');
      setData(initialRef.current);
      return;
    }
    try {
      const next = await fetcherRef.current();
      if (!mountedRef.current) return;
      setData(next);
      setUpdatedAt(new Date());
      setError('');
    } catch (err) {
      if (!mountedRef.current) return;
      setError(getErrorMessage(err));
    } finally {
      if (mountedRef.current) setLoading(false);
    }
  }, [enabled]);

  useEffect(() => {
    reload();
  }, [reload]);

  useAutoRefresh(reload, refreshMs || 5000, enabled && refreshMs > 0);

  return { data, loading, error, updatedAt, reload };
}
