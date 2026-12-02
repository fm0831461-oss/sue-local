// import { HBars } from '../components/charts';
// import { useAdminData } from '../components/adminShared';

// function cellClass(count) {
//   if (count === 0) return 'heat zero';
//   if (count >= 5) return 'heat full';
//   return 'heat some';
// }

// export default function AdminCommittees() {
//   const { analytics, loading, error } = useAdminData();

//   if (loading) return <div className="admin-page"><p className="muted">Loading committees...</p></div>;
//   if (error && !analytics) return <div className="admin-page"><p className="error">{error}</p></div>;
//   if (!analytics) return null;

//   const { committees, classes, matrix } = analytics;
//   const cellCount = (classId, committeeId) =>
//     matrix.find((m) => m.classId === classId && m.committeeId === committeeId)?.count ?? 0;

//   const maxTotal = Math.max(1, ...committees.map((c) => c.totalCandidates));
//   const bars = committees.map((c) => ({
//     label: c.name,
//     value: c.totalCandidates,
//     max: maxTotal,
//     right: `${c.totalCandidates} candidates · ${c.classesWithCandidates}/${classes.length} classes`,
//   }));

//   const emptySlots = classes.length * committees.length - matrix.length;

//   return (
//     <div className="admin-page">
//       <div className="admin-page-head">
//         <div>
//           <h1>Committees</h1>
//           <p className="muted">Nomination coverage across all classes</p>
//         </div>
//       </div>

//       <div className="kpi-grid">
//         <div className="kpi"><div className="kpi-icon"><VoteIcon /></div><div><div className="kpi-value">{committees.length}</div><div className="kpi-label">Committees</div></div></div>
//         <div className="kpi"><div className="kpi-icon"><UserPlusIcon /></div><div><div className="kpi-value">{analytics.totalCandidates}</div><div className="kpi-label">Total candidates</div></div></div>
//         <div className={`kpi ${emptySlots > 0 ? 'bad' : 'good'}`}>
//           <div className="kpi-icon">{emptySlots > 0 ? <AlertTriangleIcon /> : <CheckCircleIcon />}</div>
//           <div><div className="kpi-value">{emptySlots}</div><div className="kpi-label">Class/committee slots with no candidate</div></div>
//         </div>
//       </div>

//       <section className="panel">
//         <h3>Candidates per committee</h3>
//         <HBars rows={bars} />
//       </section>

//       <section className="panel">
//         <h3>Nomination heatmap</h3>
//         <p className="muted small">Number of candidates per class and committee. Every committee needs at least one candidate before voting can open.</p>
//         <div className="table-scroll">
//           <table className="heat-table">
//             <thead>
//               <tr>
//                 <th>Class</th>
//                 {committees.map((c) => <th key={c.committeeId}>{c.name}</th>)}
//               </tr>
//             </thead>
//             <tbody>
//               {classes.map((cls) => (
//                 <tr key={cls.classId}>
//                   <th className="heat-row-head">{cls.className}</th>
//                   {committees.map((cm) => {
//                     const n = cellCount(cls.classId, cm.committeeId);
//                     return <td key={cm.committeeId} className={cellClass(n)}>{n}</td>;
//                   })}
//                 </tr>
//               ))}
//             </tbody>
//           </table>
//         </div>
//         <div className="legend" style={{ marginTop: 12 }}>
//           <span className="legend-item"><i className="sw zero" /> No candidate</span>
//           <span className="legend-item"><i className="sw some" /> 1-4 candidates</span>
//           <span className="legend-item"><i className="sw full" /> Full (5)</span>
//         </div>
//       </section>
//     </div>
//   );
// }




import { HBars } from '../components/charts';
import { useAdminData } from '../components/adminShared';
import RefreshButton from '../components/RefreshButton';
import { VoteIcon, UserPlusIcon, AlertTriangleIcon, CheckCircleIcon } from '../components/icons';

function cellClass(count) {
  if (count === 0) return 'heat zero';
  if (count >= 5) return 'heat full';
  return 'heat some';
}

export default function AdminCommittees() {
  const { analytics, loading, error, reload } = useAdminData();

  if (loading) return <div className="admin-page"><p className="muted">Loading committees...</p></div>;
  if (error && !analytics) return <div className="admin-page"><p className="error">{error}</p></div>;
  if (!analytics) return null;

  const { committees, classes, matrix } = analytics;
  const cellCount = (classId, committeeId) =>
    matrix.find((m) => m.classId === classId && m.committeeId === committeeId)?.count ?? 0;

  const maxTotal = Math.max(1, ...committees.map((c) => c.totalCandidates));
  const bars = committees.map((c) => ({
    label: c.name,
    value: c.totalCandidates,
    max: maxTotal,
    right: `${c.totalCandidates} candidates · ${c.classesWithCandidates}/${classes.length} classes`,
  }));

  const emptySlots = classes.length * committees.length - matrix.length;

  return (
    <div className="admin-page">
      <div className="admin-page-head">
        <div>
          <h1>Committees</h1>
          <p className="muted">Nomination coverage across all classes</p>
        </div>
        <RefreshButton onRefresh={reload} />
      </div>

      <div className="kpi-grid">
        <div className="kpi"><div className="kpi-icon"><VoteIcon /></div><div><div className="kpi-value">{committees.length}</div><div className="kpi-label">Committees</div></div></div>
        <div className="kpi"><div className="kpi-icon"><UserPlusIcon /></div><div><div className="kpi-value">{analytics.totalCandidates}</div><div className="kpi-label">Total candidates</div></div></div>
        <div className={`kpi ${emptySlots > 0 ? 'bad' : 'good'}`}>
          <div className="kpi-icon">{emptySlots > 0 ? <AlertTriangleIcon /> : <CheckCircleIcon />}</div>
          <div><div className="kpi-value">{emptySlots}</div><div className="kpi-label">Class/committee slots with no candidate</div></div>
        </div>
      </div>

      <section className="panel">
        <h3>Candidates per committee</h3>
        <HBars rows={bars} />
      </section>

      <section className="panel">
        <h3>Nomination heatmap</h3>
        <p className="muted small">Number of candidates per class and committee. Every committee needs at least one candidate before voting can open.</p>
        <div className="table-scroll">
          <table className="heat-table">
            <thead>
              <tr>
                <th>Class</th>
                {committees.map((c) => <th key={c.committeeId}>{c.name}</th>)}
              </tr>
            </thead>
            <tbody>
              {classes.map((cls) => (
                <tr key={cls.classId}>
                  <th className="heat-row-head">{cls.className}</th>
                  {committees.map((cm) => {
                    const n = cellCount(cls.classId, cm.committeeId);
                    return <td key={cm.committeeId} className={cellClass(n)}>{n}</td>;
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="legend" style={{ marginTop: 12 }}>
          <span className="legend-item"><i className="sw zero" /> No candidate</span>
          <span className="legend-item"><i className="sw some" /> 1-4 candidates</span>
          <span className="legend-item"><i className="sw full" /> Full (5)</span>
        </div>
      </section>
    </div>
  );
}
