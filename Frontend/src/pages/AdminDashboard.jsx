import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import client, { getErrorMessage } from '../api/client';
import { useAuth } from '../context/AuthContext';
import { DonutChart, HBars, StackedBar } from '../components/charts';
import { PHASES, minutesLeft, pct, phaseColor, phaseLabel, useAdminData } from '../components/adminShared';
import RefreshButton from '../components/RefreshButton';
import WelcomeCard from '../components/WelcomeCard';
import { GraduationIcon, CheckCircleIcon, UserPlusIcon, SchoolIcon, ScaleIcon, ArrowRightIcon } from '../components/icons';

function Kpi({ icon, label, value, hint, tone }) {
  return (
    <div className={`kpi ${tone || ''}`}>
      <div className="kpi-icon">{icon}</div>
      <div>
        <div className="kpi-value">{value}</div>
        <div className="kpi-label">{label}</div>
        {hint && <div className="kpi-hint">{hint}</div>}
      </div>
    </div>
  );
}

export default function AdminDashboard() {
  const { auth } = useAuth();
  const isSuperAdmin = auth?.role === 'SuperAdmin';

  const [electionStatus, setElectionStatus] = useState(null);
  const [statusLoading, setStatusLoading] = useState(isSuperAdmin);
  const [busyAction, setBusyAction] = useState(null); // 'start' | 'reset' | null
  const [confirmAction, setConfirmAction] = useState(null); // 'start' | 'reset' | null
  const [actionFeedback, setActionFeedback] = useState(null); // { type: 'success' | 'error', text: string }

  const hasActiveElection = Boolean(electionStatus?.hasActiveElection);
  const adminDataEnabled = !isSuperAdmin || hasActiveElection;
  const { classes, turnout, analytics, loading, error, updatedAt, reload } = useAdminData(5000, adminDataEnabled);

  const loadElectionStatus = useCallback(async () => {
    if (!isSuperAdmin) return;
    setStatusLoading(true);
    try {
      const res = await client.get('/SuperAdmin/election-status');
      setElectionStatus(res.data);
    } catch (err) {
      setActionFeedback({ type: 'error', text: getErrorMessage(err) });
    } finally {
      setStatusLoading(false);
    }
  }, [isSuperAdmin]);

  useEffect(() => {
    loadElectionStatus();
  }, [loadElectionStatus]);

  const handleConfirmAction = async () => {
    const action = confirmAction;
    if (!action || !isSuperAdmin) return;
    setConfirmAction(null);
    setBusyAction(action);
    setActionFeedback(null);

    try {
      const endpoint = action === 'start' ? '/SuperAdmin/election/start' : '/SuperAdmin/election/reset';
      const res = await client.post(endpoint);
      setActionFeedback({ type: 'success', text: res.data?.message || 'Operation completed successfully.' });
      // Updating election status toggles adminDataEnabled, which cleanly triggers or clears useAdminData.
      await loadElectionStatus();
    } catch (err) {
      setActionFeedback({ type: 'error', text: getErrorMessage(err) });
    } finally {
      setBusyAction(null);
    }
  };

  const merged = useMemo(() => {
    if (!analytics) return [];
    return classes.map((c) => {
      const a = analytics.classes.find((x) => x.classId === c.classId);
      return {
        ...c,
        candidateCount: a?.candidateCount ?? 0,
        committeesFilled: a?.committeesFilled ?? 0,
        tiedCommittees: a?.tiedCommittees ?? 0,
        turnoutPct: pct(c.votedCount, c.totalStudents),
      };
    });
  }, [classes, analytics]);

  const insights = useMemo(() => {
    if (!analytics) return [];
    const out = [];
    const totalCommittees = analytics.totalCommittees;

    merged.forEach((c) => {
      if (c.tiedCommittees > 0)
        out.push({ tone: 'bad', text: `${c.className}: ${c.tiedCommittees} tied committee(s) - start a revote.` });
    });

    merged.filter((c) => c.phase === 'Voting').forEach((c) => {
      const left = minutesLeft(c.votingDeadline);
      if (left !== null && left <= 10)
        out.push({ tone: 'warn', text: left > 0 ? `${c.className}: voting ends in ${left} min.` : `${c.className}: voting timer has run out.` });
    });

    merged.filter((c) => c.phase === 'Nomination').forEach((c) => {
      // Only count committees open up to the class's current stage (Secretary=1, Assistant=2, Committees=all).
      const expected = c.stage === 'Secretary' ? 1 : c.stage === 'Assistant' ? 2 : totalCommittees;
      const missing = Math.max(0, expected - c.committeesFilled);
      if (missing > 0) {
        out.push({
          tone: 'warn',
          text: `${c.className}: ${missing} committee(s) still have no candidates.`,
        });
      }
    });

    const voting = merged.filter((c) => (c.phase === 'Voting' || c.phase === 'Closed') && c.totalStudents > 0);
    if (voting.length > 1) {
      const lowest = [...voting].sort((a, b) => a.turnoutPct - b.turnoutPct)[0];
      out.push({ tone: 'info', text: `Lowest turnout so far: ${lowest.className} (${lowest.turnoutPct}%).` });
    }

    if (merged.length > 0 && merged.every((c) => c.phase === 'Announced'))
      out.push({ tone: 'good', text: 'All classes have announced their winners.' });

    return out;
  }, [merged, analytics]);

  const lifecyclePanel = isSuperAdmin ? (
    <>
      {actionFeedback && (
        <div className={`alert-banner ${actionFeedback.type}`}>{actionFeedback.text}</div>
      )}
      <section className="panel election-lifecycle-panel">
        <div className="election-lifecycle-meta">
          <h3>Election Management</h3>
          <p className="muted small">
            {statusLoading && !electionStatus
              ? 'Checking election status...'
              : hasActiveElection
                ? `Active election: ${electionStatus.electionName} (ID #${electionStatus.electionId})`
                : 'No active election. Start a new election to initialize all class phases.'}
          </p>
        </div>
        <div className="election-lifecycle-actions">
          <button
            type="button"
            className="primary"
            disabled={hasActiveElection || busyAction !== null || statusLoading}
            onClick={() => setConfirmAction('start')}
          >
            {busyAction === 'start' ? 'Starting...' : 'Start New Election'}
          </button>
          <button
            type="button"
            className="danger"
            disabled={!hasActiveElection || busyAction !== null || statusLoading}
            onClick={() => setConfirmAction('reset')}
          >
            {busyAction === 'reset' ? 'Resetting...' : 'Reset Election'}
          </button>
        </div>
      </section>

      {confirmAction && (
        <div className="modal-backdrop" role="dialog" aria-modal="true">
          <div className="modal-card">
            <h3>{confirmAction === 'start' ? 'Start New Election?' : 'Reset Current Election?'}</h3>
            <p>
              {confirmAction === 'start'
                ? 'This will create a new active election and initialize all class committee phases in the Nomination stage.'
                : 'This will permanently delete the current election and ALL associated votes, candidates, and phases. This action cannot be undone.'}
            </p>
            <div className="modal-actions">
              <button type="button" onClick={() => setConfirmAction(null)} disabled={busyAction !== null}>
                Cancel
              </button>
              <button
                type="button"
                className={confirmAction === 'start' ? 'primary' : 'danger'}
                onClick={handleConfirmAction}
                disabled={busyAction !== null}
              >
                {confirmAction === 'start' ? 'Confirm Start' : 'Yes, Reset Election'}
              </button>
            </div>
          </div>
        </div>
      )}
    </>
  ) : null;

  if (isSuperAdmin && !hasActiveElection && !statusLoading) {
    return (
      <div className="admin-page">
        <WelcomeCard />
        {lifecyclePanel}
      </div>
    );
  }
  if (loading) return <div className="admin-page"><WelcomeCard />{lifecyclePanel}<p className="muted">Loading dashboard...</p></div>;
  if (error && !analytics) return <div className="admin-page"><WelcomeCard />{lifecyclePanel}<p className="error">{error}</p></div>;

  const phaseSegments = PHASES.map((p) => ({
    label: p.label,
    color: p.color,
    value: merged.filter((c) => c.phase === p.key).length,
  }));

  const announced = merged.filter((c) => c.phase === 'Announced').length;
  const tiedTotal = merged.reduce((s, c) => s + c.tiedCommittees, 0);
  const votingNow = merged.filter((c) => c.phase === 'Voting');

  const turnoutRows = [...merged]
    .sort((a, b) => b.turnoutPct - a.turnoutPct)
    .map((c) => ({
      label: c.className,
      value: c.votedCount,
      max: c.totalStudents,
      right: `${c.votedCount}/${c.totalStudents} · ${c.turnoutPct}%`,
      color: c.turnoutPct >= 75 ? '#27833b' : c.turnoutPct >= 40 ? '#e0a458' : 'var(--primary)',
    }));

  return (
    <div className="admin-page">
      <WelcomeCard />
      {lifecyclePanel}

      <div className="admin-page-head">
        <div>
          <h1>Dashboard</h1>
          <p className="muted">Live overview of the election{updatedAt ? ` · updated ${updatedAt.toLocaleTimeString()}` : ''}</p>
        </div>
        <RefreshButton onRefresh={reload} />
      </div>

      <div className="kpi-grid">
        <Kpi icon={<GraduationIcon />} label="Students" value={turnout?.totalStudents ?? 0} />
        <Kpi icon={<CheckCircleIcon />} label="Voted" value={turnout?.totalVoted ?? 0} hint={`${turnout?.totalNotVoted ?? 0} remaining`} tone="good" />
        <Kpi icon={<UserPlusIcon />} label="Candidates" value={analytics?.totalCandidates ?? 0} />
        <Kpi icon={<SchoolIcon />} label={isSuperAdmin ? 'Classes announced' : 'Class announced'} value={`${announced} / ${merged.length}`} />
        <Kpi icon={<ScaleIcon />} label="Tied committees" value={tiedTotal} tone={tiedTotal > 0 ? 'bad' : ''} />
      </div>

      <div className="admin-grid two">
        <section className="panel">
          <h3>{isSuperAdmin ? 'School-wide turnout' : 'Class turnout'}</h3>
          <div className="turnout-box">
            <DonutChart value={turnout?.totalVoted ?? 0} total={turnout?.totalStudents ?? 0} />
            <div className="turnout-side">
              <div className="turnout-num">{turnout?.totalVoted ?? 0}<span> / {turnout?.totalStudents ?? 0}</span></div>
              <p className="muted">students have submitted their vote</p>
              <div className="turnout-sub">{turnout?.totalNotVoted ?? 0} still to vote</div>
            </div>
          </div>
        </section>

        <section className="panel">
          <h3>Election progress</h3>
          <p className="muted small">Classes by current phase</p>
          <StackedBar segments={phaseSegments} />
          <h3 style={{ marginTop: 22 }}>Needs attention</h3>
          {insights.length === 0 ? (
            <p className="muted">Nothing needs attention right now.</p>
          ) : (
            <ul className="insights">
              {insights.map((i, idx) => (
                <li key={idx} className={`insight ${i.tone}`}>{i.text}</li>
              ))}
            </ul>
          )}
        </section>
      </div>

      <div className="admin-grid two">
        <section className="panel">
          <h3>{isSuperAdmin ? 'Turnout by class' : 'My class turnout'}</h3>
          <HBars rows={turnoutRows} empty="No classes yet." />
        </section>

        <section className="panel">
          <h3>Voting right now</h3>
          {votingNow.length === 0 ? (
            <p className="muted">No class is currently voting.</p>
          ) : (
            <table className="admin-table">
              <thead><tr><th>Class</th><th>Voted</th><th>Time left</th></tr></thead>
              <tbody>
                {votingNow.map((c) => {
                  const left = minutesLeft(c.votingDeadline);
                  return (
                    <tr key={c.classId}>
                      <td><Link to={`/admin/class/${c.classId}`}>{c.className}</Link></td>
                      <td>{c.votedCount}/{c.totalStudents}</td>
                      <td className={left !== null && left <= 10 ? 'text-bad' : ''}>
                        {left === null ? '—' : left > 0 ? `${left} min` : 'Ended'}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </section>
      </div>

      <section className="panel">
        <h3>{isSuperAdmin ? 'All classes' : 'My class'}</h3>
        <div className="table-scroll">
          <table className="admin-table">
            <thead>
              <tr><th>Class</th><th>Phase</th><th>Turnout</th><th>Committees covered</th><th>Candidates</th><th /></tr>
            </thead>
            <tbody>
              {merged.map((c) => (
                <tr key={c.classId}>
                  <td className="strong">{c.className}</td>
                  <td>
                    <span className="phase-pill" style={{ background: phaseColor(c.phase) }}>{phaseLabel(c.phase)}</span>
                  </td>
                  <td>
                    <div className="mini-progress"><div style={{ width: `${c.turnoutPct}%` }} /></div>
                    <span className="small muted">{c.votedCount}/{c.totalStudents}</span>
                  </td>
                  <td>{c.committeesFilled} / {analytics?.totalCommittees ?? 0}</td>
                  <td>{c.candidateCount}</td>
                  <td><Link to={`/admin/class/${c.classId}`} className="row-link">Open <ArrowRightIcon className="ico right" /></Link></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
