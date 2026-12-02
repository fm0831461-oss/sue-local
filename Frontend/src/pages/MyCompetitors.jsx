import { useEffect, useState } from 'react';
import { getErrorMessage } from '../api/client';
import { getMyCompetitors } from '../api/election';
import useAutoRefresh from '../hooks/useAutoRefresh';
import { EmptyState, LoadingState } from '../components/PageState';
import { TrophyIcon } from '../components/icons';

export default function MyCompetitors() {
  const [data, setData] = useState(null);
  const [notFound, setNotFound] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    getMyCompetitors()
      .then((res) => { setData(res); setNotFound(false); setError(''); })
      .catch((err) => {
        if (err?.response?.status === 404) setNotFound(true);
        else setError(getErrorMessage(err));
      });
  }, []);

  // Poll only while nominated and waiting for the committee result to be announced.
  useAutoRefresh(
    () => getMyCompetitors()
      .then((res) => { setData(res); setNotFound(false); setError(''); })
      .catch((err) => {
        if (err?.response?.status === 404) setNotFound(true);
      }),
    5000,
    Boolean(data) && !data.isDecided && !notFound && !error
  );

  if (error) {
    return (
      <div className="page">
        <h1>My Committee</h1>
        <div className="card"><p className="error">{error}</p></div>
      </div>
    );
  }

  if (notFound) {
    return (
      <div className="page">
        <h1>My Committee</h1>
        <div className="card">
          <EmptyState
            icon={<TrophyIcon />}
            title="You haven't nominated yourself for a committee yet."
            hint="Open the Nominate tab while nominations are open to run for a committee."
          />
        </div>
      </div>
    );
  }

  if (!data) return <LoadingState message="Loading committee..." variant="list" />;

  return (
    <div className="page">
      <h1>{data.committeeName}</h1>
      {data.isDecided ? (
        <p className="info">The result for this committee is final.</p>
      ) : (
        <p className="info">Results are hidden until your class admin announces the winners.</p>
      )}
      <div className="card">
        <ul>
          {data.competitors.map((c) => (
            <li key={c.studentName} style={{ padding: '6px 0' }}>
              {c.studentName}
              {data.isDecided && c.voteCount !== null && c.voteCount !== undefined && (
                <span className="muted"> ({c.voteCount} votes)</span>
              )}
              {data.isDecided && c.isWinner && <> <TrophyIcon className="ico win" /></>}
            </li>
          ))}
        </ul>
      </div>
    </div>
  );
}
