import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { PHASES, minutesLeft, pct, phaseColor, phaseLabel, useAdminData } from '../components/adminShared';
import PageHeader from '../components/PageHeader';
import { EmptyState, ErrorState, LoadingState } from '../components/PageState';
import { useAuth } from '../context/AuthContext';

export default function AdminClasses() {
  const { classes, analytics, loading, error, reload } = useAdminData();
  const { auth } = useAuth();
  const [search, setSearch] = useState('');
  const [phase, setPhase] = useState('all');

  const rows = useMemo(() => {
    const q = search.trim().toLowerCase();
    const byClass = new Map((analytics?.classes || []).map((x) => [x.classId, x]));
    return classes
      .filter((c) => (phase === 'all' || c.phase === phase) && (!q || c.className.toLowerCase().includes(q)))
      .map((c) => {
        const a = byClass.get(c.classId);
        return { ...c, committeesFilled: a?.committeesFilled ?? 0, tied: a?.tiedCommittees ?? 0 };
      });
  }, [classes, analytics, search, phase]);

  if (loading) return <LoadingState message="Loading classes..." pageClass="admin-page" variant="cards" />;
  if (error && classes.length === 0) return <ErrorState message={error} onRefresh={reload} pageClass="admin-page" />;

  const totalCommittees = analytics?.totalCommittees ?? 0;

  return (
    <div className="admin-page">
      <PageHeader
        title="Classes"
        subtitle={
          auth?.role === 'Admin'
            ? `You manage ${auth.adminClassName}. Other classes are read-only.`
            : 'Open a class to see its voting, timers and results'
        }
        onRefresh={reload}
      />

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
        <EmptyState
          title="No classes match."
          hint="Try clearing your search or switching the phase filter back to All phases."
        />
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
