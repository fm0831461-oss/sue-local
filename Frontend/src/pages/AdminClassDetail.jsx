import { useCallback, useEffect, useRef, useState } from 'react';
import { Navigate, useParams } from 'react-router-dom';
import { getErrorMessage } from '../api/client';
import {
  advanceToVoting as advanceToVotingApi,
  announceClass,
  closeVoting as closeVotingApi,
  extendTimer as extendTimerApi,
  getClasses,
  getClassNonVoters,
  getClassResults,
  getClassStudents,
  reopenVoting as reopenVotingApi,
  setStudentActive as setStudentActiveApi,
  startRevote as startRevoteApi,
} from '../api/admin';
import { useAuth } from '../context/AuthContext';
import { useToast } from '../context/ToastContext';
import RefreshButton from '../components/RefreshButton';
import StageStepper from '../components/StageStepper';
import { EmptyState } from '../components/PageState';
import { ConfirmDialog } from '../components/Modal';
import useAutoRefresh from '../hooks/useAutoRefresh';
import { minutesLeft, phaseColor, phaseLabel } from '../components/adminShared';
import { MAX_TIMER_MINUTES, MIN_TIMER_MINUTES, validateTimerMinutes } from '../utils/validation';
import { LockIcon, UsersIcon, TrophyIcon, CheckCircleIcon } from '../components/icons';

export default function AdminClassDetail() {
  const { id } = useParams();
  const classId = Number(id);
  const { auth } = useAuth();
  const toast = useToast();

  // Only an Admin looking at their assigned class can view/manage it.
  const canManage = auth?.role === 'Admin' && auth?.adminClassId === classId;
  const isSuper = auth?.role === 'SuperAdmin';
  const isWrongClass = auth?.role === 'Admin' && Boolean(auth?.adminClassId) && auth.adminClassId !== classId;

  const [results, setResults] = useState([]);
  const [info, setInfo] = useState(null);
  const [students, setStudents] = useState([]);
  const [nonVoters, setNonVoters] = useState([]);
  const [showNonVoters, setShowNonVoters] = useState(false);
  const [message, setMessage] = useState('');
  const [minutes, setMinutes] = useState(60);
  const [revoteMinutes, setRevoteMinutes] = useState(15);
  const [reopenMinutes, setReopenMinutes] = useState('');
  const [showWinnersBadge, setShowWinnersBadge] = useState(false);
  const [busy, setBusy] = useState(false);
  const [togglingStudentId, setTogglingStudentId] = useState(null);
  const [confirmPauseCount, setConfirmPauseCount] = useState(null);

  // Only the latest load applies its results, so a slow background poll can't overwrite a newer reload.
  const loadSeqRef = useRef(0);
  useEffect(() => () => { loadSeqRef.current += 1; }, []);

  const load = useCallback(async () => {
    if (isWrongClass) return;
    const seq = ++loadSeqRef.current;
    const [resultsRes, classesRes, studentsRes] = await Promise.allSettled([
      getClassResults(classId),
      getClasses(),
      getClassStudents(classId),
    ]);
    if (seq !== loadSeqRef.current) return;

    if (studentsRes.status === 'fulfilled') setStudents(studentsRes.value);
    if (resultsRes.status === 'fulfilled') setResults(resultsRes.value);
    if (classesRes.status === 'fulfilled') {
      setInfo(classesRes.value.find((c) => c.classId === classId) || null);
    }

    const firstRejected = [resultsRes, classesRes, studentsRes].find((r) => r.status === 'rejected');
    if (firstRejected) {
      setMessage(getErrorMessage(firstRejected.reason));
    }
  }, [classId, isWrongClass]);

  useEffect(() => { load(); }, [load]);

  const loadNonVoters = async () => {
    const data = await getClassNonVoters(classId);
    setNonVoters(data);
    setShowNonVoters(true);
  };

  const refreshAll = async () => {
    await load();
    if (showNonVoters) await loadNonVoters();
  };

  // Live updates: turnout, results and students refresh by themselves every 5 seconds.
  useAutoRefresh(refreshAll, 5000, !isWrongClass);

  if (isWrongClass) {
    return <Navigate to={`/admin/class/${auth.adminClassId}`} replace />;
  }

  const hasUnresolvedTie = results.some((c) => c.isTie);
  const phase = info?.phase;
  const canOpenVoting = phase === 'Nomination';
  const canCloseVoting = phase === 'Voting';
  const canExtendTimer = phase === 'Nomination' || phase === 'Voting';
  const canAnnounce = phase === 'Closed';
  const canStartRevote = phase === 'Closed';
  const canReopenVoting = phase === 'Closed';

  const runAction = async (fn) => {
    if (busy) return;
    setBusy(true);
    try {
      await fn();
    } finally {
      setBusy(false);
    }
  };

  const advanceToVoting = () => runAction(async () => {
    const minutesError = validateTimerMinutes(minutes);
    if (minutesError) {
      setMessage(minutesError);
      toast.error(minutesError);
      return;
    }
    setMessage('');
    try {
      const res = await advanceToVotingApi(classId, minutes);
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  });

  const executeCloseVoting = () => runAction(async () => {
    try {
      const res = await closeVotingApi(classId);
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  });

  // Pauses the timer only - no results are calculated here.
  const closeVoting = () => runAction(async () => {
    try {
      const nonVotersData = await getClassNonVoters(classId);
      if (nonVotersData.length > 0) {
        setConfirmPauseCount(nonVotersData.length);
        return;
      }
      const res = await closeVotingApi(classId);
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  });

  // Undo a pause (only before the winners are announced). Leave the minutes empty to continue with the
  // time that was left; if the timer had run out, the server asks for minutes.
  const reopenVoting = () => runAction(async () => {
    const hasMinutes = String(reopenMinutes).trim() !== '';
    if (hasMinutes) {
      const minutesError = validateTimerMinutes(Number(reopenMinutes));
      if (minutesError) {
        setMessage(minutesError);
        toast.error(minutesError);
        return;
      }
    }
    setMessage('');
    try {
      const res = await reopenVotingApi(classId, hasMinutes ? Number(reopenMinutes) : undefined);
      setReopenMinutes('');
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
      await load();
    }
  });

  const extendTimer = () => runAction(async () => {
    try {
      await extendTimerApi(classId, 10);
      toast.success('Timer extended by 10 minutes.');
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  });

  // Only shown once a tie has actually been found (i.e. after an Announce attempt).
  const startRevote = () => runAction(async () => {
    const minutesError = validateTimerMinutes(revoteMinutes);
    if (minutesError) {
      setMessage(minutesError);
      toast.error(minutesError);
      return;
    }
    setMessage('');
    try {
      const res = await startRevoteApi(classId, revoteMinutes);
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  });

  const announce = () => runAction(async () => {
    try {
      const res = await announceClass(classId);
      toast.success(res.message);
      await load();
      setShowWinnersBadge(true);
    } catch (err) {
      toast.error(getErrorMessage(err));
      await load();
    }
  });

  const toggleStudentActive = async (student) => {
    if (togglingStudentId !== null) return;
    setTogglingStudentId(student.studentId);
    try {
      const next = !student.isActive;
      await setStudentActiveApi(classId, student.studentId, next);
      toast.success(`${student.fullName} is now ${next ? 'Active' : 'Inactive'}.`);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
      await load();
    } finally {
      setTogglingStudentId(null);
    }
  };

  const winnersList = results
    .map((c) => ({ committeeName: c.committeeName, winner: c.candidates.find((cand) => cand.isWinner) }))
    .filter((c) => c.winner);

  // Show the winners only once they are really announced (or right after pressing Announce),
  // so nobody sees a "leader" as a winner while voting is still going on.
  // Between stages the class goes back to "Nomination", and the winners of the finished
  // stages are already decided, so keep showing them.
  const winnersVisible =
    (info?.phase === 'Announced' || showWinnersBadge || (info?.stageNumber > 1 && info?.phase === 'Nomination'))
    && winnersList.length > 0;

  const left = info?.phase === 'Voting' ? minutesLeft(info.votingDeadline) : null;

  const statusOf = (s) => {
    if (s.isBlocked) return { text: 'Absent', cls: 'tag full' };
    if (!s.isActive) return { text: 'Inactive', cls: 'tag muted' };
    return { text: 'Active', cls: 'tag available' };
  };

  return (
    <div className="page">
      <div className="admin-page-head">
        <div>
          <h1>
            {info?.className || 'Class'}{' '}
            {info && <span className="phase-pill" style={{ background: phaseColor(info.phase) }}>{phaseLabel(info.phase)}</span>}
          </h1>
          {info && (
            <p className="muted">
              Step {info.stageNumber} of 3: {info.stageLabel} · Voted {info.votedCount}/{info.totalStudents}
              {left !== null && ` · ${left > 0 ? `${left} min left` : 'time ran out'}`}
            </p>
          )}
        </div>
        <RefreshButton onRefresh={refreshAll} />
      </div>

      {!canManage && (
        <div className="readonly-banner">
          <LockIcon className="ico" /> Read-only.{' '}
          {isSuper
            ? 'The Admin can view everything but only the class teacher can change it.'
            : `You manage ${auth?.adminClassName}; this class is managed by its own admin.`}
        </div>
      )}

      {info?.stage && <StageStepper stage={info.stage} />}

      {message && <p className="info">{message}</p>}

      <div className="button-row">
        {canManage && (
          <>
            <label>
              Voting minutes:
              <input
                type="number"
                min={MIN_TIMER_MINUTES}
                max={MAX_TIMER_MINUTES}
                value={minutes}
                disabled={busy || !canOpenVoting}
                onChange={(e) => setMinutes(Number(e.target.value))}
                style={{ width: 60 }}
              />
            </label>
            <button disabled={busy || !canOpenVoting} onClick={advanceToVoting}>Open Voting{info?.stageLabel ? ` - ${info.stageLabel}` : ''}</button>
            <button disabled={busy || !canCloseVoting} onClick={closeVoting}>Close Voting (pause)</button>
            <label>
              Reopen minutes (only if time ran out):
              <input
                type="number"
                min={MIN_TIMER_MINUTES}
                max={MAX_TIMER_MINUTES}
                value={reopenMinutes}
                placeholder="auto"
                disabled={busy || !canReopenVoting}
                onChange={(e) => setReopenMinutes(e.target.value)}
                style={{ width: 70 }}
              />
            </label>
            <button disabled={busy || !canReopenVoting} onClick={reopenVoting}>Reopen Voting</button>
            <button disabled={busy || !canExtendTimer} onClick={extendTimer}>+10 min</button>
          </>
        )}
        <button disabled={busy} onClick={loadNonVoters}>Show non-voters</button>
        {canManage && (
          <button className="primary" disabled={busy || !canAnnounce} onClick={announce}>
            {info?.stage && info.stage !== 'Committees' ? `Announce ${info.stageLabel} & go to next step` : 'Announce Winners'}
          </button>
        )}
      </div>

      {winnersVisible && (
        <section className="card class-winners">
          <div className="section-head">
            <h3>Class winners ({winnersList.length})</h3>
            <span className="level-badge class"><UsersIcon className="ico" /> Class level</span>
          </div>
          <p className="section-sub">The students who won in {info?.className || 'this class'}, one per committee.</p>
          <div className="class-winners-list">
            {winnersList.map((w) => (
              <div key={w.committeeName} className="class-winner-item">
                <div className="cw-medal"><TrophyIcon width={20} height={20} /></div>
                <div>
                  <div className="cw-pos">{w.committeeName}</div>
                  <div className="cw-person">{w.winner.studentName}</div>
                </div>
              </div>
            ))}
          </div>
        </section>
      )}

      {hasUnresolvedTie && canManage && (
        <div className="card" style={{ borderLeft: '4px solid var(--primary-hover)' }}>
          <h3>Tie detected</h3>
          <p>Start a revote between the tied candidates only, then pause and announce again once it's done.</p>
          <div className="button-row">
            <label>
              Revote minutes:
              <input
                type="number"
                min={MIN_TIMER_MINUTES}
                max={MAX_TIMER_MINUTES}
                value={revoteMinutes}
                disabled={busy || !canStartRevote}
                onChange={(e) => setRevoteMinutes(Number(e.target.value))}
                style={{ width: 60 }}
              />
            </label>
            <button disabled={busy || !canStartRevote} onClick={startRevote}>Start Revote</button>
          </div>
        </div>
      )}

      {hasUnresolvedTie && !canManage && (
        <div className="card" style={{ borderLeft: '4px solid var(--primary-hover)' }}>
          <h3>Tie detected</h3>
          <p>This class has a tie. Its admin has to start the revote.</p>
        </div>
      )}

      {showNonVoters && (
        <div className="card">
          <h3>Have not voted ({nonVoters.length})</h3>
          {nonVoters.length === 0 ? (
            <p className="muted">Everyone has voted.</p>
          ) : (
            <ul>{nonVoters.map((s) => <li key={s.studentId}>{s.fullName}</li>)}</ul>
          )}
        </div>
      )}

      {results.length === 0 && (
        <div className="card">
          <EmptyState
            icon={<UsersIcon />}
            title="No candidates yet"
            hint="Students in this class can nominate themselves while the Nomination phase is open."
          />
        </div>
      )}

      {results.map((committee) => (
        <div key={committee.committeeId} className="card">
          <h3>{committee.committeeName} {committee.isTie && <span className="tag full">TIE</span>}</h3>
          <ul>
            {committee.candidates.map((c) => (
              <li key={c.candidateId}>
                {c.studentName} - {c.voteCount} votes {c.isWinner && <TrophyIcon className="ico win" />}
              </li>
            ))}
          </ul>
        </div>
      ))}

      <div className="card">
        <h3>Students ({students.length})</h3>
        <p className="muted small">
          You can activate or deactivate students in your class. Attendance is read-only from the school attendance system, so a student marked absent today still cannot sign in, nominate, or vote.
        </p>
        <div className="table-scroll">
          <table className="admin-table">
            <thead>
              <tr>
                <th>Name</th>
                <th>Status</th>
                <th>Voted</th>
                <th>Running for</th>
                {canManage && <th>Action</th>}
              </tr>
            </thead>
            <tbody>
              {students.length === 0 && (
                <tr><td colSpan={canManage ? 5 : 4} className="muted">No students found for this class.</td></tr>
              )}
              {students.map((s) => {
                const st = statusOf(s);
                return (
                  <tr key={s.studentId}>
                    <td className="strong">{s.fullName}</td>
                    <td><span className={st.cls}>{st.text}</span></td>
                    <td>{s.hasVoted ? <CheckCircleIcon className="ico ok" /> : '—'}</td>
                    <td>{s.nominatedFor || '—'}</td>
                    {canManage && (
                      <td>
                        <button
                          type="button"
                          disabled={togglingStudentId !== null || s.isBlocked}
                          title={s.isBlocked ? 'Marked absent by the attendance system' : undefined}
                          onClick={() => toggleStudentActive(s)}
                        >
                          {togglingStudentId === s.studentId
                            ? 'Saving...'
                            : s.isActive ? 'Deactivate' : 'Activate'}
                        </button>
                      </td>
                    )}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>

      <ConfirmDialog
        open={confirmPauseCount !== null}
        title="Pause voting?"
        message={`${confirmPauseCount} student(s) haven't voted yet. Pause voting anyway?`}
        confirmLabel="Pause voting"
        busy={busy}
        onCancel={() => setConfirmPauseCount(null)}
        onConfirm={() => {
          setConfirmPauseCount(null);
          executeCloseVoting();
        }}
      />
    </div>
  );
}
