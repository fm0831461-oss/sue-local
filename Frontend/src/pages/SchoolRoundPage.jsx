import { useState } from 'react';
import { getErrorMessage } from '../api/client';
import {
  getSchoolRoundMe,
  nominateSchool,
  nominateSchoolCommittee,
  voteSchool,
  voteSchoolCommittees,
} from '../api/schoolRound';
import useAsyncData from '../hooks/useAsyncData';
import RefreshButton from '../components/RefreshButton';
import { ConfirmDialog } from '../components/Modal';
import { minutesLeft } from '../components/adminShared';
import { SchoolIcon, TrophyIcon, CheckCircleIcon, EyeIcon } from '../components/icons';

// School-level round: Secretary -> Assistant Secretary -> the 5 school committees.
// Every student can watch it; only the class winners (the "22") can nominate and vote.
export default function SchoolRoundPage() {
  const { data, error, reload: load } = useAsyncData(getSchoolRoundMe, { refreshMs: 5000 });
  const [message, setMessage] = useState('');
  const [picked, setPicked] = useState(null);          // single-position vote
  const [picks, setPicks] = useState({});              // committees vote: committeeId -> candidateId
  const [busy, setBusy] = useState(false);
  const [confirmState, setConfirmState] = useState(null); // { title, message, confirmLabel, onConfirm }

  const run = async (fn) => {
    setBusy(true);
    try {
      const res = await fn();
      setMessage(res.message);
      await load();
      return true;
    } catch (err) {
      setMessage(getErrorMessage(err));
      return false;
    } finally {
      setBusy(false);
    }
  };

  const nominate = () => {
    const what = data.position === 'Assistant Secretary' ? 'school Assistant Secretary' : 'school Secretary';
    setConfirmState({
      title: 'Confirm your nomination',
      message: `Nominate yourself for ${what}?\n\nYou cannot withdraw once you have nominated.`,
      confirmLabel: 'Yes, nominate me',
      onConfirm: () => run(() => nominateSchool()),
    });
  };

  const joinCommittee = (committee) => {
    setConfirmState({
      title: 'Confirm committee nomination',
      message: `Run for ${committee.committeeName}?\n\nYou can only pick one committee and you cannot change or withdraw afterwards.`,
      confirmLabel: 'Yes, run for this committee',
      onConfirm: () => run(() => nominateSchoolCommittee(committee.committeeId)),
    });
  };

  const submitVote = () => {
    const choice = data.ballot.find((c) => c.candidateId === picked);
    if (!choice) return;
    setConfirmState({
      title: 'Confirm your vote',
      message: `Vote for ${choice.fullName} (${choice.className}) as school ${data.position}?\n\nYou cannot change your vote.`,
      confirmLabel: 'Yes, submit my vote',
      onConfirm: async () => {
        if (await run(() => voteSchool(picked))) setPicked(null);
      },
    });
  };

  const submitCommitteeVotes = () => {
    const lines = data.committees.map((c) => {
      const cand = c.candidates.find((x) => x.candidateId === picks[c.committeeId]);
      return `${c.committeeName}: ${cand ? cand.fullName : '—'}`;
    });
    setConfirmState({
      title: 'Confirm your votes',
      message: `Submit your votes?\n\n${lines.join('\n')}\n\nYou cannot change them afterwards.`,
      confirmLabel: 'Yes, submit my votes',
      onConfirm: async () => {
        const committeePicks = data.committees.map((c) => ({ committeeId: c.committeeId, candidateId: picks[c.committeeId] }));
        if (await run(() => voteSchoolCommittees(committeePicks))) setPicks({});
      },
    });
  };

  if (error && !data) {
    return <div className="page"><p className="error">{error}</p><RefreshButton onRefresh={load} /></div>;
  }
  if (!data) return <div className="page"><p className="muted">Loading...</p></div>;

  const eligible = data.isEligible;
  const left = data.deadline ? minutesLeft(data.deadline) : null;
  const timer = left !== null && (
    <span className="muted"> · {left > 0 ? `${left} min left` : 'time is up'}</span>
  );

  const nomineeList = (title) => (
    <>
      <h4>{title} ({data.nominees.length})</h4>
      {data.nominees.length === 0 ? (
        <p className="muted">Nobody has nominated themselves yet.</p>
      ) : (
        <ul>{data.nominees.map((n) => <li key={n.candidateId}>{n.fullName} — {n.className}</li>)}</ul>
      )}
    </>
  );

  const stage = data.stage;
  let body;

  if (data.winners.length > 0 && stage === 'Done') {
    body = (
      <>
        <div className="section-head">
          <h3>School-wide winners</h3>
          <span className="level-badge school"><SchoolIcon className="ico" /> School level</span>
        </div>
        <p className="section-sub">These students won at the level of the whole school.</p>
        <div className="winners-grid school">
          {data.winners.map((w) => (
            <div key={w.position} className="winner-card">
              <div className="winner-trophy"><TrophyIcon /></div>
              <div className="winner-committee">School {w.position}</div>
              <div className="winner-name">{w.fullName}</div>
              <div className="winner-class">{w.className}</div>
            </div>
          ))}
        </div>
      </>
    );
  } else if (stage === 'NotStarted') {
    body = (
      <div className="card">
        <h3>Not started yet</h3>
        <p className="muted">
          {eligible
            ? 'You won in your class. The school-level round will open soon.'
            : 'The school Secretary round has not opened yet.'}
        </p>
      </div>
    );
  } else if (stage === 'SecretaryNomination' || stage === 'AssistantNomination') {
    const isAssistant = stage === 'AssistantNomination';
    body = (
      <div className="card">
        <h3>School {isAssistant ? 'Assistant Secretary' : 'Secretary'} — nomination{timer}</h3>
        {eligible ? (
          data.hasNominated ? (
            <p><CheckCircleIcon className="ico ok" /> You are a candidate for school {isAssistant ? 'Assistant Secretary' : 'Secretary'}.</p>
          ) : data.canNominate ? (
            <>
              <p className="muted">Do you want to run? You cannot withdraw afterwards.</p>
              <button className="primary" disabled={busy} onClick={nominate}>Nominate myself</button>
            </>
          ) : (
            <p className="muted">{data.nominateNote || 'Nomination is closed.'}</p>
          )
        ) : (
          <p className="muted">
            {isAssistant
              ? 'Only the class winners of the opposite gender to the Secretary are nominating now.'
              : 'The class Secretary and Assistant Secretary winners are nominating themselves now.'}
          </p>
        )}
        {nomineeList('Candidates so far')}
      </div>
    );
  } else if (stage === 'SecretaryVoting' || stage === 'AssistantVoting') {
    body = (
      <div className="card">
        <h3>
          Vote for school {data.position}
          {data.round === 2 ? ' (revote)' : ''}{timer}
        </h3>
        {!eligible ? (
          <>
            <p className="muted">Voting is open for the class winners. These are the candidates:</p>
            <ul>{data.ballot.map((c) => <li key={c.candidateId}>{c.fullName} — {c.className}</li>)}</ul>
          </>
        ) : data.hasVoted ? (
          <p><CheckCircleIcon className="ico ok" /> Your vote is in. Thank you!</p>
        ) : !data.canVote ? (
          <p className="muted">Voting is closed.</p>
        ) : data.ballot.length === 0 ? (
          <p className="muted">There are no candidates on the ballot yet. Please wait for the admin.</p>
        ) : (
          <>
            <p className="muted">Pick one person. You cannot change your vote after submitting.</p>
            <div className="pick-list">
              {data.ballot.map((c) => (
                <button
                  key={c.candidateId}
                  className={`pick-card ${picked === c.candidateId ? 'selected' : ''}`}
                  onClick={() => setPicked(c.candidateId)}
                >
                  <span className="strong">{c.fullName}</span>
                  <span className="muted small">{c.className}</span>
                </button>
              ))}
            </div>
            <button className="primary" disabled={busy || picked === null} onClick={submitVote}>
              Submit vote
            </button>
          </>
        )}
      </div>
    );
  } else if (stage === 'CommitteesNomination') {
    body = (
      <div className="card">
        <h3>School committees — choose your committee{timer}</h3>
        {eligible && data.hasNominated && <p><CheckCircleIcon className="ico ok" /> You are running for <b>{data.myCommittee}</b>.</p>}
        {eligible && !data.hasNominated && data.canNominate && (
          <p className="muted">Running is optional. If you want to, pick one committee (each one takes up to {data.committees[0]?.capacity ?? 4} candidates). You cannot change or withdraw afterwards.</p>
        )}
        {eligible && !data.hasNominated && !data.canNominate && (
          <p className="muted">{data.nominateNote || 'Nomination is closed.'}</p>
        )}
        {!eligible && <p className="muted">The class winners are choosing their committees now.</p>}

        <div className="committee-grid">
          {data.committees.map((c) => (
            <div key={c.committeeId} className="committee-card">
              <div className="committee-card-head">
                <span className="strong">{c.committeeName}</span>
                <span className={c.isFull ? 'tag full' : 'tag available'}>{c.count}/{c.capacity}</span>
              </div>
              <ul>
                {c.candidates.length === 0 && <li className="muted">No candidates yet</li>}
                {c.candidates.map((n) => <li key={n.candidateId}>{n.fullName} — {n.className}</li>)}
              </ul>
              {eligible && data.canNominate && (
                <button className="primary" disabled={busy || c.isFull} onClick={() => joinCommittee(c)}>
                  {c.isFull ? 'Full' : 'Run for this committee'}
                </button>
              )}
            </div>
          ))}
        </div>
      </div>
    );
  } else if (stage === 'CommitteesVoting') {
    const allPicked = data.committees.length > 0 && data.committees.every((c) => picks[c.committeeId]);
    body = (
      <div className="card">
        <h3>
          Vote for the school committees
          {data.round === 2 ? ' (revote)' : ''}{timer}
        </h3>
        {!eligible ? (
          <>
            <p className="muted">Voting is open for the class winners. Candidates:</p>
            {data.committees.map((c) => (
              <div key={c.committeeId}>
                <h4>{c.committeeName}</h4>
                <ul>{c.candidates.map((n) => <li key={n.candidateId}>{n.fullName} — {n.className}</li>)}</ul>
              </div>
            ))}
          </>
        ) : data.hasVoted ? (
          <p><CheckCircleIcon className="ico ok" /> Your votes are in. Thank you!</p>
        ) : !data.canVote ? (
          <p className="muted">Voting is closed.</p>
        ) : (
          <>
            <p className="muted">Pick one candidate in every committee, then submit. You cannot change your votes afterwards.</p>
            {data.committees.map((c) => (
              <div key={c.committeeId}>
                <h4>{c.committeeName}</h4>
                <div className="pick-list">
                  {c.candidates.map((n) => (
                    <button
                      key={n.candidateId}
                      className={`pick-card ${picks[c.committeeId] === n.candidateId ? 'selected' : ''}`}
                      onClick={() => setPicks((prev) => ({ ...prev, [c.committeeId]: n.candidateId }))}
                    >
                      <span className="strong">{n.fullName}</span>
                      <span className="muted small">{n.className}</span>
                    </button>
                  ))}
                </div>
              </div>
            ))}
            <button className="primary" disabled={busy || !allPicked} onClick={submitCommitteeVotes}>
              Submit votes
            </button>
          </>
        )}
      </div>
    );
  } else {
    body = (
      <div className="card">
        <h3>Waiting for the admin</h3>
        <p className="muted">This step is finished. The next one will open soon.</p>
      </div>
    );
  }

  return (
    <div className="page">
      <div className="admin-page-head">
        <div>
          <h1>School round</h1>
          <p className="muted">Secretary, Assistant Secretary and the school committees</p>
        </div>
        <RefreshButton onRefresh={load} />
      </div>

      {eligible ? (
        <div className="info">
          <CheckCircleIcon className="ico ok" /> You are one of the class winners ({data.myClassRole}, {data.myClassName}) — you can take part in this round.
        </div>
      ) : (
        <div className="readonly-banner">
          <EyeIcon className="ico" /> You are watching. Only the class Secretary and Assistant Secretary winners can nominate and vote.
        </div>
      )}

      {message && <p className="info">{message}</p>}
      {data.message && <p className="error">{data.message}</p>}
      {body}

      <ConfirmDialog
        open={Boolean(confirmState)}
        title={confirmState?.title}
        message={confirmState?.message}
        confirmLabel={confirmState?.confirmLabel}
        busy={busy}
        onCancel={() => setConfirmState(null)}
        onConfirm={async () => {
          const action = confirmState?.onConfirm;
          setConfirmState(null);
          if (action) await action();
        }}
      />
    </div>
  );
}
