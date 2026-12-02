import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { getAnalyticsWinners } from '../api/analytics';
import useAsyncData from '../hooks/useAsyncData';
import PageHeader from '../components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../components/PageState';
import { SchoolIcon, UsersIcon, TrophyIcon } from '../components/icons';

export default function AdminWinners() {
  const { data, error, reload: load } = useAsyncData(getAnalyticsWinners);
  const [view, setView] = useState('class'); // 'class' | 'committee'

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

  if (error) return <ErrorState message={error} onRefresh={load} pageClass="admin-page" />;
  if (!data) return <LoadingState message="Loading winners..." pageClass="admin-page" variant="cards" />;

  return (
    <div className="admin-page">
      <PageHeader title="Winners" subtitle="Only announced results are shown here" onRefresh={load} />

      <section className="panel school-panel">
        <div className="section-head">
          <h3>School-wide winners</h3>
          <span className="level-badge school"><SchoolIcon className="ico" /> School level</span>
        </div>
        <p className="section-sub">The winners at the level of the whole school.</p>
        {data.schoolWinners.length === 0 ? (
          <EmptyState
            icon={<TrophyIcon />}
            title="School-level results have not been announced yet."
            hint="School-wide winners will appear here after the school round finishes and is announced."
          />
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
          <EmptyState
            icon={<UsersIcon />}
            title="No class has announced its winners yet."
            hint="Each class appears here as soon as its teacher announces the final committee winners."
          />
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
