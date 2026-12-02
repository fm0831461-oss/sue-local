import { useCallback, useEffect, useState } from 'react';
import { Navigate, useParams } from 'react-router-dom';
import client, { getErrorMessage } from '../api/client';
import { useAuth } from '../context/AuthContext';
import RefreshButton from '../components/RefreshButton';
import StageStepper from '../components/StageStepper';
import useAutoRefresh from '../hooks/useAutoRefresh';
import { minutesLeft, phaseColor, phaseLabel } from '../components/adminShared';
import { LockIcon, UsersIcon, TrophyIcon, CheckCircleIcon } from '../components/icons';

export default function AdminClassDetail() {
  const { id } = useParams();
  const classId = Number(id);
  const { auth } = useAuth();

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
  const [showWinnersBadge, setShowWinnersBadge] = useState(false);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    if (isWrongClass) return;
    const [resultsRes, classesRes, studentsRes] = await Promise.allSettled([
      client.get(`/Admin/classes/${classId}/results`),
      client.get('/Admin/classes'),
      client.get(`/Admin/classes/${classId}/students`),
    ]);

    if (studentsRes.status === 'fulfilled') setStudents(studentsRes.value.data);
    if (resultsRes.status === 'fulfilled') setResults(resultsRes.value.data);
    if (classesRes.status === 'fulfilled') {
      setInfo(classesRes.value.data.find((c) => c.classId === classId) || null);
    }

    const firstRejected = [resultsRes, classesRes, studentsRes].find((r) => r.status === 'rejected');
    if (firstRejected) {
      setMessage(getErrorMessage(firstRejected.reason));
    }
  }, [classId, isWrongClass]);

  useEffect(() => { load(); }, [load]);

  const loadNonVoters = async () => {
    const res = await client.get(`/Admin/classes/${classId}/non-voters`);
    setNonVoters(res.data);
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
    try {
      const res = await client.post(`/Admin/classes/${classId}/advance-to-voting`, null, { params: { minutes } });
      setMessage(res.data.message);
      await load();
    } catch (err) {
      setMessage(getErrorMessage(err));
    }
  });

  // Pauses the timer only - no results are calculated here.
  const closeVoting = () => runAction(async () => {
    try {
      const nonVotersRes = await client.get(`/Admin/classes/${classId}/non-voters`);
      if (nonVotersRes.data.length > 0) {
        const proceed = window.confirm(
          `${nonVotersRes.data.length} student(s) haven't voted yet. Pause voting anyway?`
        );
        if (!proceed) return;
      }
      const res = await client.post(`/Admin/classes/${classId}/close-voting`);
      setMessage(res.data.message);
      await load();
    } catch (err) {
      setMessage(getErrorMessage(err));
    }
  });

  const extendTimer = () => runAction(async () => {
    try {
      await client.post(`/Admin/classes/${classId}/extend-timer`, { additionalMinutes: 10 });
      setMessage('Timer extended by 10 minutes.');
      await load();
    } catch (err) {
      setMessage(getErrorMessage(err));
    }
  });

  // Only shown once a tie has actually been found (i.e. after an Announce attempt).
  const startRevote = () => runAction(async () => {
    try {
      const res = await client.post(`/Admin/classes/${classId}/start-revote`, null, { params: { minutes: revoteMinutes } });
      setMessage(res.data.message);
      await load();
    } catch (err) {
      setMessage(getErrorMessage(err));
    }
  });

  const announce = () => runAction(async () => {
    try {
      const res = await client.post(`/Admin/classes/${classId}/announce`);
      setMessage(res.data.message);
      await load();
      setShowWinnersBadge(true);
    } catch (err) {
      setMessage(getErrorMessage(err));
      await load();
    }
  });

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
                min={1}
                max={1440}
                value={minutes}
                disabled={busy || !canOpenVoting}
                onChange={(e) => setMinutes(Number(e.target.value))}
                style={{ width: 60 }}
              />
            </label>
            <button disabled={busy || !canOpenVoting} onClick={advanceToVoting}>Open Voting{info?.stageLabel ? ` - ${info.stageLabel}` : ''}</button>
            <button disabled={busy || !canCloseVoting} onClick={closeVoting}>Close Voting (pause)</button>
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
                min={1}
                max={1440}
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
          Attendance is read-only from the school attendance system. A student marked absent today cannot sign in, nominate, or vote.
        </p>
        <div className="table-scroll">
          <table className="admin-table">
            <thead>
              <tr>
                <th>Name</th>
                <th>Status</th>
                <th>Voted</th>
                <th>Running for</th>
              </tr>
            </thead>
            <tbody>
              {students.length === 0 && (
                <tr><td colSpan={4} className="muted">No students found for this class.</td></tr>
              )}
              {students.map((s) => {
                const st = statusOf(s);
                return (
                  <tr key={s.studentId}>
                    <td className="strong">{s.fullName}</td>
                    <td><span className={st.cls}>{st.text}</span></td>
                    <td>{s.hasVoted ? <CheckCircleIcon className="ico ok" /> : '—'}</td>
                    <td>{s.nominatedFor || '—'}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}
