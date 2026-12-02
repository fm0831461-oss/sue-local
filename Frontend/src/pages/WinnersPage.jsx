

// import { useEffect, useState } from 'react';
// import client from '../api/client';

// export default function WinnersPage() {
//   const [announced, setAnnounced] = useState(false);
//   const [winners, setWinners] = useState([]);
//   const [loading, setLoading] = useState(true);

//   useEffect(() => {
//     client.get('/Election/results').then((res) => {
//       setAnnounced(res.data.announced);
//       setWinners(res.data.winners || []);
//       setLoading(false);
//     });
//   }, []);

//   if (loading) return <p>Loading...</p>;

//   if (!announced) {
//     return (
//       <div className="page">
//         <h1>Results</h1>

//         <div className="card">
//           <p>
//             The results for your class haven't been announced yet.
//             Check back after the admin closes voting.
//           </p>
//         </div>
//       </div>
//     );
//   }

//   return (
//     <div className="page">
//       <h1>Election Results</h1>

//       <div className="winners-grid">
//         {winners.map((w) => (
//           <div key={w.committeeName} className="winner-card">
//             <div className="winner-committee">
//               {w.committeeName}
//             </div>

//             <div className="winner-name">
//               {w.winnerName}
//             </div>
//           </div>
//         ))}
//       </div>
//     </div>
//   );
// }


import { useCallback, useEffect, useState } from 'react';
import client, { getErrorMessage } from '../api/client';
import useAutoRefresh from '../hooks/useAutoRefresh';
import RefreshButton from '../components/RefreshButton';
import { SparklesIcon, UsersIcon, TrophyIcon } from '../components/icons';

export default function WinnersPage() {
  const [announced, setAnnounced] = useState(false);
  const [winners, setWinners] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  const loadResults = useCallback(async () => {
    try {
      const res = await client.get('/Election/results');
      setAnnounced(Boolean(res.data.announced));
      setWinners(res.data.winners || []);
      setError('');
    } catch (err) {
      setError(getErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { loadResults(); }, [loadResults]);

  // Waiting for the announcement: check again every 5 seconds until the winners appear.
  useAutoRefresh(loadResults, 5000, !announced && !error);

  if (loading) return <div className="page"><p className="muted">Loading...</p></div>;

  if (error) {
    return (
      <div className="page">
        <div className="admin-page-head">
          <h1>Results</h1>
          <RefreshButton onRefresh={loadResults} />
        </div>
        <div className="card">
          <p className="error">{error}</p>
        </div>
      </div>
    );
  }

  if (!announced) {
    return (
      <div className="page">
        <h1>Results</h1>
        <div className="card">
          <p>The results for your class haven't been announced yet. Check back after the admin closes voting.</p>
        </div>
      </div>
    );
  }

  return (
    <div className="page">
      <div className="section-head">
        <h1 style={{ margin: 0 }}><SparklesIcon className="ico win" /> Results are in!</h1>
        <span className="level-badge class"><UsersIcon className="ico" /> Class level</span>
      </div>
      <p className="section-sub">These are the winners of your class. School-wide winners appear in the School Round tab.</p>
      <div className="winners-grid">
        {winners.map((w) => (
          <div key={w.committeeName} className="winner-card">
            <div className="winner-trophy"><TrophyIcon /></div>
            <div className="winner-committee">{w.committeeName}</div>
            <div className="winner-name">{w.winnerName}</div>
          </div>
        ))}
      </div>
    </div>
  );
}
