import { useState } from 'react';
import { RefreshIcon } from './icons';

// onRefresh should return a promise so the button can show that it is working.
export default function RefreshButton({ onRefresh, label = 'Refresh' }) {
  const [busy, setBusy] = useState(false);

  const click = async () => {
    if (busy) return;
    setBusy(true);
    try {
      await onRefresh();
    } finally {
      setBusy(false);
    }
  };

  return (
    <button type="button" className="refresh-btn" onClick={click} disabled={busy} aria-busy={busy}>
      <span className={busy ? 'spin' : ''} aria-hidden="true"><RefreshIcon width={16} height={16} /></span> {busy ? 'Refreshing...' : label}
    </button>
  );
}
