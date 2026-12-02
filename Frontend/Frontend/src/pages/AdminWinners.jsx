// import { useEffect, useMemo, useState } from 'react';
// import client, { getErrorMessage } from '../api/client';

// export default function AdminWinners() {
//   const [data, setData] = useState(null);
//   const [error, setError] = useState('');

//   useEffect(() => {
//     client.get('/Admin/analytics/winners')
//       .then((res) => setData(res.data))
//       .catch((err) => setError(getErrorMessage(err)));
//   }, []);

//   const grouped = useMemo(() => {
//     if (!data) return [];
//     const map = new Map();
//     data.classWinners.forEach((w) => {
//       if (!map.has(w.committeeId)) map.set(w.committeeId, { name: w.committeeName, rows: [] });
//       map.get(w.committeeId).rows.push(w);
//     });
//     return [...map.values()];
//   }, [data]);

//   if (error) return <div className="admin-page"><p className="error">{error}</p></div>;
//   if (!data) return <div className="admin-page"><p className="muted">Loading winners...</p></div>;

//   return (
//     <div className="admin-page">
//       <div className="admin-page-head">
//         <div>
//           <h1>Winners</h1>
//           <p className="muted">Only announced results are shown here</p>
//         </div>
//       </div>

//       <section className="panel">
//         <h3>School-level winners</h3>
//         {data.schoolWinners.length === 0 ? (
//           <p className="muted">School-level results have not been announced yet.</p>
//         ) : (
//           <div className="winners-grid">
//             {data.schoolWinners.map((w) => (
//               <div key={w.committeeId} className="winner-card">
//                 <div className="winner-trophy"><TrophyIcon /></div>
//                 <div className="winner-committee">{w.committeeName}</div>
//                 <div className="winner-name">{w.studentName}</div>
//                 <div className="winner-class">{w.className}</div>
//               </div>
//             ))}
//           </div>
//         )}
//       </section>

//       <section className="panel">
//         <h3>Class winners by committee</h3>
//         {grouped.length === 0 ? (
//           <p className="muted">No class has announced its winners yet.</p>
//         ) : (
//           <div className="committee-winners">
//             {grouped.map((g) => (
//               <div key={g.name} className="committee-winners-card">
//                 <h4>{g.name} <span className="count-badge">{g.rows.length}</span></h4>
//                 <ul>
//                   {g.rows.map((w) => (
//                     <li key={`${w.classId}-${w.committeeId}`}>
//                       <span className="cw-class">{w.className}</span>
//                       <span className="cw-name">{w.studentName}</span>
//                     </li>
//                   ))}
//                 </ul>
//               </div>
//             ))}
//           </div>
//         )}
//       </section>
//     </div>
//   );
// }
import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import client, { getErrorMessage } from '../api/client';
import RefreshButton from '../components/RefreshButton';
import { SchoolIcon, UsersIcon, TrophyIcon } from '../components/icons';

export default function AdminWinners() {
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [view, setView] = useState('class'); // 'class' | 'committee'

  const load = async () => {
    try {
      const res = await client.get('/Admin/analytics/winners');
      setData(res.data);
      setError('');
    } catch (err) {
      setError(getErrorMessage(err));
    }
  };

  useEffect(() => { load(); }, []);

  const byCommittee = useMemo(() => {
    if (!data) return [];
    const map = new Map();
    data.classWinners.forEach((w) => {
      if (!map.has(w.committeeId)) map.set(w.committeeId, { name: w.committeeName, rows: [] });
      map.get(w.committeeId).rows.push(w);
    });
    return [...map.values()];
  }, [data]);

  const byClass = useMemo(() => {
    if (!data) return [];
    const map = new Map();
    data.classWinners.forEach((w) => {
      if (!map.has(w.classId)) map.set(w.classId, { classId: w.classId, name: w.className, rows: [] });
      map.get(w.classId).rows.push(w);
    });
    return [...map.values()].sort((a, b) => String(a.name).localeCompare(String(b.name), undefined, { numeric: true }));
  }, [data]);

  if (error) return <div className="admin-page"><p className="error">{error}</p><RefreshButton onRefresh={load} /></div>;
  if (!data) return <div className="admin-page"><p className="muted">Loading winners...</p></div>;

  return (
    <div className="admin-page">
      <div className="admin-page-head">
        <div>
          <h1>Winners</h1>
          <p className="muted">Only announced results are shown here</p>
        </div>
        <RefreshButton onRefresh={load} />
      </div>

      <section className="panel school-panel">
        <div className="section-head">
          <h3>School-wide winners</h3>
          <span className="level-badge school"><SchoolIcon className="ico" /> School level</span>
        </div>
        <p className="section-sub">The winners at the level of the whole school.</p>
        {data.schoolWinners.length === 0 ? (
          <p className="muted">School-level results have not been announced yet.</p>
        ) : (
          <div className="winners-grid school">
            {data.schoolWinners.map((w) => (
              <div key={w.committeeId} className="winner-card">
                <div className="winner-trophy"><TrophyIcon /></div>
                <div className="winner-committee">{w.committeeName}</div>
                <div className="winner-name">{w.studentName}</div>
                <div className="winner-class">{w.className}</div>
              </div>
            ))}
          </div>
        )}
      </section>

      <section className="panel class-panel">
        <div className="section-head">
          <h3>Class winners</h3>
          <span className="level-badge class"><UsersIcon className="ico" /> Class level</span>
        </div>
        <p className="section-sub">The winners inside each class. Open a class to see all of its winners.</p>

        {data.classWinners.length === 0 ? (
          <p className="muted">No class has announced its winners yet.</p>
        ) : (
          <>
            <div className="view-toggle">
              <button className={view === 'class' ? 'active' : ''} onClick={() => setView('class')}>By class</button>
              <button className={view === 'committee' ? 'active' : ''} onClick={() => setView('committee')}>By committee</button>
            </div>

            {view === 'class' ? (
              <div className="committee-winners">
                {byClass.map((g) => (
                  <div key={g.classId} className="committee-winners-card">
                    <h4>
                      <Link to={`/admin/class/${g.classId}`}>{g.name}</Link>
                      <span className="count-badge">{g.rows.length}</span>
                    </h4>
                    <ul>
                      {g.rows.map((w) => (
                        <li key={`${w.classId}-${w.committeeId}`}>
                          <span className="cw-class">{w.committeeName}</span>
                          <span className="cw-name">{w.studentName}</span>
                        </li>
                      ))}
                    </ul>
                  </div>
                ))}
              </div>
            ) : (
              <div className="committee-winners">
                {byCommittee.map((g) => (
                  <div key={g.name} className="committee-winners-card">
                    <h4>{g.name} <span className="count-badge">{g.rows.length}</span></h4>
                    <ul>
                      {g.rows.map((w) => (
                        <li key={`${w.classId}-${w.committeeId}`}>
                          <span className="cw-class">{w.className}</span>
                          <span className="cw-name">{w.studentName}</span>
                        </li>
                      ))}
                    </ul>
                  </div>
                ))}
              </div>
            )}
          </>
        )}
      </section>
    </div>
  );
}
