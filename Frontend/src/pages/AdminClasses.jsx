// import { useMemo, useState } from 'react';
// import { Link } from 'react-router-dom';
// import { PHASES, minutesLeft, pct, phaseColor, phaseLabel, useAdminData } from '../components/adminShared';

// export default function AdminClasses() {
//   const { classes, analytics, loading, error } = useAdminData();
//   const [search, setSearch] = useState('');
//   const [phase, setPhase] = useState('all');

//   const rows = useMemo(() => {
//     const q = search.trim().toLowerCase();
//     return classes
//       .filter((c) => (phase === 'all' || c.phase === phase) && (!q || c.className.toLowerCase().includes(q)))
//       .map((c) => {
//         const a = analytics?.classes.find((x) => x.classId === c.classId);
//         return { ...c, committeesFilled: a?.committeesFilled ?? 0, tied: a?.tiedCommittees ?? 0 };
//       });
//   }, [classes, analytics, search, phase]);

//   if (loading) return <div className="admin-page"><p className="muted">Loading classes...</p></div>;
//   if (error && classes.length === 0) return <div className="admin-page"><p className="error">{error}</p></div>;

//   const totalCommittees = analytics?.totalCommittees ?? 0;

//   return (
//     <div className="admin-page">
//       <div className="admin-page-head">
//         <div>
//           <h1>Classes</h1>
//           <p className="muted">Open a class to manage its voting, timers and results</p>
//         </div>
//       </div>

//       <div className="filter-row">
//         <input
//           className="admin-input grow"
//           placeholder="Search class..."
//           value={search}
//           onChange={(e) => setSearch(e.target.value)}
//         />
//         <select className="admin-input" value={phase} onChange={(e) => setPhase(e.target.value)}>
//           <option value="all">All phases</option>
//           {PHASES.map((p) => <option key={p.key} value={p.key}>{p.label}</option>)}
//         </select>
//       </div>

//       {rows.length === 0 ? (
//         <p className="muted">No classes match.</p>
//       ) : (
//         <div className="class-grid">
//           {rows.map((c) => {
//             const t = pct(c.votedCount, c.totalStudents);
//             const left = c.phase === 'Voting' ? minutesLeft(c.votingDeadline) : null;
//             return (
//               <Link key={c.classId} to={`/admin/class/${c.classId}`} className="class-card">
//                 <div className="class-card-top">
//                   <h3>{c.className}</h3>
//                   <span className="phase-pill" style={{ background: phaseColor(c.phase) }}>{phaseLabel(c.phase)}</span>
//                 </div>

//                 <div className="class-card-stat">
//                   <span>Turnout</span><b>{c.votedCount}/{c.totalStudents} · {t}%</b>
//                 </div>
//                 <div className="mini-progress big"><div style={{ width: `${t}%` }} /></div>

//                 <div className="class-card-stat">
//                   <span>Committees covered</span><b>{c.committeesFilled}/{totalCommittees}</b>
//                 </div>
//                 {left !== null && (
//                   <div className="class-card-stat">
//                     <span>Time left</span><b className={left <= 10 ? 'text-bad' : ''}>{left > 0 ? `${left} min` : 'Ended'}</b>
//                   </div>
//                 )}
//                 {c.tied > 0 && <div className="insight bad" style={{ marginTop: 10 }}>{c.tied} tied committee(s)</div>}
//               </Link>
//             );
//           })}
//         </div>
//       )}
//     </div>
//   );
// }

import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { PHASES, minutesLeft, pct, phaseColor, phaseLabel, useAdminData } from '../components/adminShared';
import RefreshButton from '../components/RefreshButton';
import { useAuth } from '../context/AuthContext';

export default function AdminClasses() {
  const { classes, analytics, loading, error, reload } = useAdminData();
  const { auth } = useAuth();
  const [search, setSearch] = useState('');
  const [phase, setPhase] = useState('all');

  const rows = useMemo(() => {
    const q = search.trim().toLowerCase();
    return classes
      .filter((c) => (phase === 'all' || c.phase === phase) && (!q || c.className.toLowerCase().includes(q)))
      .map((c) => {
        const a = analytics?.classes.find((x) => x.classId === c.classId);
        return { ...c, committeesFilled: a?.committeesFilled ?? 0, tied: a?.tiedCommittees ?? 0 };
      });
  }, [classes, analytics, search, phase]);

  if (loading) return <div className="admin-page"><p className="muted">Loading classes...</p></div>;
  if (error && classes.length === 0) return <div className="admin-page"><p className="error">{error}</p></div>;

  const totalCommittees = analytics?.totalCommittees ?? 0;

  return (
    <div className="admin-page">
      <div className="admin-page-head">
        <div>
          <h1>Classes</h1>
          <p className="muted">
            {auth?.role === 'Admin'
              ? `You manage ${auth.adminClassName}. Other classes are read-only.`
              : 'Open a class to see its voting, timers and results'}
          </p>
        </div>
        <RefreshButton onRefresh={reload} />
      </div>

      <div className="filter-row">
        <input
          className="admin-input grow"
          placeholder="Search class..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <select className="admin-input" value={phase} onChange={(e) => setPhase(e.target.value)}>
          <option value="all">All phases</option>
          {PHASES.map((p) => <option key={p.key} value={p.key}>{p.label}</option>)}
        </select>
      </div>

      {rows.length === 0 ? (
        <p className="muted">No classes match.</p>
      ) : (
        <div className="class-grid">
          {rows.map((c) => {
            const t = pct(c.votedCount, c.totalStudents);
            const left = c.phase === 'Voting' ? minutesLeft(c.votingDeadline) : null;
            return (
              <Link key={c.classId} to={`/admin/class/${c.classId}`} className="class-card">
                <div className="class-card-top">
                  <h3>{c.className} {c.classId === auth?.adminClassId && <span className="mine-badge">Your class</span>}</h3>
                  <span className="phase-pill" style={{ background: phaseColor(c.phase) }}>{phaseLabel(c.phase)}</span>
                </div>

                {c.stageLabel && (
                  <div className="class-card-stat">
                    <span>Step</span><b>{c.stageNumber}/3 · {c.stageLabel}</b>
                  </div>
                )}
                <div className="class-card-stat">
                  <span>Turnout</span><b>{c.votedCount}/{c.totalStudents} · {t}%</b>
                </div>
                <div className="mini-progress big"><div style={{ width: `${t}%` }} /></div>

                <div className="class-card-stat">
                  <span>Committees covered</span><b>{c.committeesFilled}/{totalCommittees}</b>
                </div>
                {left !== null && (
                  <div className="class-card-stat">
                    <span>Time left</span><b className={left <= 10 ? 'text-bad' : ''}>{left > 0 ? `${left} min` : 'Ended'}</b>
                  </div>
                )}
                {c.tied > 0 && <div className="insight bad" style={{ marginTop: 10 }}>{c.tied} tied committee(s)</div>}
              </Link>
            );
          })}
        </div>
      )}
    </div>
  );
}
