import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { getErrorMessage } from '../api/client';
import { getElectionStatus, resetElection, startElection } from '../api/superAdmin';
import { useAuth } from '../context/AuthContext';
import { useToast } from '../context/ToastContext';
import { DonutChart, HBars, StackedBar } from '../components/charts';
import { PHASES, minutesLeft, pct, phaseColor, phaseLabel, useAdminData } from '../components/adminShared';
import PageHeader from '../components/PageHeader';
import { EmptyState, LoadingState } from '../components/PageState';
import StatCard from '../components/StatCard';
import WelcomeCard from '../components/WelcomeCard';
import { ConfirmDialog } from '../components/Modal';
import { GraduationIcon, CheckCircleIcon, UserPlusIcon, SchoolIcon, ScaleIcon, ArrowRightIcon } from '../components/icons';

export default function AdminDashboard() {
  const { auth } = useAuth();
  const toast = useToast();
  const isSuperAdmin = auth?.role === 'SuperAdmin';

  const [electionStatus, setElectionStatus] = useState(null);
  const [statusLoading, setStatusLoading] = useState(isSuperAdmin);
  const [busyAction, setBusyAction] = useState(null); // 'start' | 'reset' | null
  const [confirmAction, setConfirmAction] = useState(null); // 'start' | 'reset' | null

  const hasActiveElection = Boolean(electionStatus?.hasActiveElection);
  const adminDataEnabled = !isSuperAdmin || hasActiveElection;
  const { classes, turnout, analytics, loading, error, updatedAt, reload } = useAdminData(5000, adminDataEnabled);

  const loadElectionStatus = useCallback(async () => {
    if (!isSuperAdmin) return;
    setStatusLoading(true);
    try {
      const data = await getElectionStatus();
      setElectionStatus(data);
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setStatusLoading(false);
    }
  }, [isSuperAdmin, toast]);

  useEffect(() => {
    loadElectionStatus();
  }, [loadElectionStatus]);

  const handleConfirmAction = async () => {
    const action = confirmAction;
    if (!action || !isSuperAdmin) return;
    setConfirmAction(null);
    setBusyAction(action);

    try {
      const res = action === 'start' ? await startElection() : await resetElection();
      toast.success(res?.message || 'Operation completed successfully.');
      // Updating election status toggles adminDataEnabled, which cleanly triggers or clears useAdminData.
      await loadElectionStatus();
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setBusyAction(null);
    }
  };

  const merged = useMemo(() => {
    if (!analytics) return [];
    const byClass = new Map(analytics.classes.map((x) => [x.classId, x]));
    return classes.map((c) => {
      const a = byClass.get(c.classId);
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

      <ConfirmDialog
        open={Boolean(confirmAction)}
        title={confirmAction === 'start' ? 'Start New Election?' : 'Reset Current Election?'}
        message={
          confirmAction === 'start'
            ? 'This will create a new active election and initialize all class committee phases in the Nomination stage.'
            : 'This will permanently delete the current election and ALL associated votes, candidates, and phases. This action cannot be undone.'
        }
        confirmLabel={confirmAction === 'start' ? 'Confirm Start' : 'Yes, Reset Election'}
        confirmVariant={confirmAction === 'start' ? 'primary' : 'danger'}
        busy={busyAction !== null}
        onCancel={() => setConfirmAction(null)}
        onConfirm={handleConfirmAction}
      />
    </>
  ) : null;

  if (isSuperAdmin && !hasActiveElection && !statusLoading) {
    return (
      <div className="admin-page">
        <WelcomeCard />
        {lifecyclePanel}
        <section className="panel">
          <EmptyState
            icon={<SchoolIcon />}
            title="No active election yet"
            hint="Use Start New Election above to create a new election and open the Nomination phase across all classes."
          />
        </section>
      </div>
    );
  }
  if (loading) {
    return (
      <div className="admin-page">
        <WelcomeCard />
        {lifecyclePanel}
        <LoadingState message="Loading dashboard..." pageClass="" variant="dashboard" />
      </div>
    );
  }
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

      <PageHeader
        title="Dashboard"
        subtitle={`Live overview of the election${updatedAt ? ` · updated ${updatedAt.toLocaleTimeString()}` : ''}`}
        onRefresh={reload}
      />

      <div className="kpi-grid">
        <StatCard icon={<GraduationIcon />} label="Students" value={turnout?.totalStudents ?? 0} />
        <StatCard icon={<CheckCircleIcon />} label="Voted" value={turnout?.totalVoted ?? 0} hint={`${turnout?.totalNotVoted ?? 0} remaining`} tone="good" />
        <StatCard icon={<UserPlusIcon />} label="Candidates" value={analytics?.totalCandidates ?? 0} />
        <StatCard icon={<SchoolIcon />} label={isSuperAdmin ? 'Classes announced' : 'Class announced'} value={`${announced} / ${merged.length}`} />
        <StatCard icon={<ScaleIcon />} label="Tied committees" value={tiedTotal} tone={tiedTotal > 0 ? 'bad' : ''} />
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
            <EmptyState
              title="No class is currently voting."
              hint="Classes appear here live as soon as their teachers open voting."
            />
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
