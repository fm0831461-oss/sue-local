import { useState } from 'react';
import { getErrorMessage } from '../api/client';
import { getSchoolRoundAdminStatus, runSchoolRoundAdminAction } from '../api/schoolRound';
import { useAuth } from '../context/AuthContext';
import { useToast } from '../context/ToastContext';
import useAsyncData from '../hooks/useAsyncData';
import PageHeader from '../components/PageHeader';
import { ErrorState, LoadingState } from '../components/PageState';
import { ConfirmDialog } from '../components/Modal';
import { minutesLeft } from '../components/adminShared';
import { MAX_TIMER_MINUTES, MIN_TIMER_MINUTES, validateTimerMinutes } from '../utils/validation';
import { LockIcon, CheckIcon, SchoolIcon, TrophyIcon } from '../components/icons';

const STEPS = [
  'Secretary nomination',
  'Secretary vote',
  'Assistant nomination',
  'Assistant vote',
  'Committees nomination',
  'Committees vote',
  'Done',
];

// Which step is current for each stage.
const STEP_OF = {
  NotStarted: 0,
  SecretaryNomination: 0,
  SecretaryVoting: 1,
  SecretaryTie: 1,
  SecretaryDone: 2,
  AssistantNomination: 2,
  AssistantVoting: 3,
  AssistantTie: 3,
  AssistantDone: 4,
  CommitteesNomination: 4,
  CommitteesVoting: 5,
  CommitteesTie: 5,
  Done: 6,
};

const STAGE_TEXT = {
  NotStarted: 'The school round has not started.',
  SecretaryNomination: 'Class winners are nominating themselves for school Secretary.',
  SecretaryVoting: 'Voting for school Secretary is open.',
  SecretaryTie: 'The Secretary vote ended in a tie.',
  SecretaryDone: 'The school Secretary is decided. Next: the Assistant Secretary, from the opposite gender.',
  AssistantNomination: 'Class winners of the opposite gender are nominating themselves for Assistant Secretary.',
  AssistantVoting: 'Voting for school Assistant Secretary is open.',
  AssistantTie: 'The Assistant Secretary vote ended in a tie.',
  AssistantDone: 'Secretary and Assistant Secretary are decided. Next: the 5 school committees.',
  CommitteesNomination: 'The remaining class winners can pick one school committee each (up to 4 per committee). Not everyone has to run, but every committee needs at least one candidate.',
  CommitteesVoting: 'Voting for the school committees is open.',
  CommitteesTie: 'At least one committee vote ended in a tie.',
  Done: 'All school positions are decided.',
};

const genderLabel = (g) => g || 'not recorded';

function MinutesInput({ label, value, onChange }) {
  return (
    <label>{label}
      <input
        type="number"
        min={MIN_TIMER_MINUTES}
        max={MAX_TIMER_MINUTES}
        value={value}
        onChange={(e) => onChange(Number(e.target.value))}
        style={{ width: 60 }}
      />
    </label>
  );
}

export default function AdminSchoolRound() {
  const { auth } = useAuth();
  const toast = useToast();
  const canManage = auth?.role === 'SuperAdmin';   // only the union Admin runs the school round

  const { data, error, reload: load } = useAsyncData(getSchoolRoundAdminStatus, { refreshMs: 5000 });
  const [formError, setFormError] = useState('');
  const [minutes, setMinutes] = useState(30);
  const [revoteMinutes, setRevoteMinutes] = useState(15);
  const [confirmClose, setConfirmClose] = useState(false);

  const act = async (path, params) => {
    if (params && params.minutes !== undefined) {
      const minutesError = validateTimerMinutes(params.minutes);
      if (minutesError) {
        setFormError(minutesError);
        toast.error(minutesError);
        return;
      }
    }
    setFormError('');
    try {
      const res = await runSchoolRoundAdminAction(path, params);
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
      await load();
    }
  };

  const closeVoting = async () => {
    if (data.notVoted.length > 0) {
      setConfirmClose(true);
      return;
    }
    await act('close-voting');
  };

  if (error && !data) return <ErrorState message={error} onRefresh={load} />;
  if (!data) return <LoadingState />;

  const stage = data.stage;
  const step = STEP_OF[stage] ?? 0;
  const left = data.deadline ? minutesLeft(data.deadline) : null;
  const isVoting = stage === 'SecretaryVoting' || stage === 'AssistantVoting' || stage === 'CommitteesVoting';
  const isTie = stage === 'SecretaryTie' || stage === 'AssistantTie' || stage === 'CommitteesTie';
  const isNomination = stage === 'SecretaryNomination' || stage === 'AssistantNomination' || stage === 'CommitteesNomination';
  const hasTimer = isNomination || isVoting;
  const showCommittees = data.committees.length > 0;

  return (
    <div className="page">
      <PageHeader
        title="School round"
        subtitle="Secretary → Assistant Secretary (opposite gender) → the 5 school committees"
        onRefresh={load}
      />

      {!canManage && (
        <div className="readonly-banner"><LockIcon className="ico" /> Read-only. Only the Admin can run the school round.</div>
      )}
      {data.message && <p className="error">{data.message}</p>}
      {formError && <p className="error">{formError}</p>}

      <div className="stage-steps">
        {STEPS.map((label, i) => (
          <div key={label} className={`stage-step ${i < step ? 'done' : ''} ${i === step ? 'active' : ''}`}>
            <span className="stage-step-num">{i < step ? <CheckIcon width={13} height={13} /> : i + 1}</span>
            {label}
          </div>
        ))}
      </div>

      <div className="card">
        <h3>
          {STAGE_TEXT[stage]}
          {data.round === 2 && (isVoting || isTie) && ' (revote)'}
        </h3>
        {hasTimer && left !== null && (
          <p className="muted">{left > 0 ? `${left} min left` : 'Time is up'}</p>
        )}
        {isVoting && <p>Voted {data.voted}/{data.eligibleVoters}</p>}
        {stage !== 'CommitteesVoting' && isVoting && data.ballot.length === 0 && (
          <p className="error">There are no candidates on this ballot. Press "Back to nomination", let the class winners nominate themselves, then open the voting again.</p>
        )}
        {isVoting && left !== null && left <= 0 && data.voted === 0 && (
          <p className="error">The time ran out and nobody voted, so the vote can't be closed. Press "+10 min" so the class winners can vote.</p>
        )}
        {data.missingGender > 0 && (
          <p className="error">{data.missingGender} class winner(s) have no gender recorded.</p>
        )}

        {canManage && (
          <div className="button-row">
            {stage === 'NotStarted' && (
              <>
                <MinutesInput label="Minutes:" value={minutes} onChange={setMinutes} />
                <button className="primary" onClick={() => act('start-nomination', { minutes })}>Start Secretary nomination</button>
              </>
            )}

            {stage === 'SecretaryNomination' && (
              <>
                <MinutesInput label="Voting minutes:" value={minutes} onChange={setMinutes} />
                <button className="primary" onClick={() => act('open-secretary-voting', { minutes })}>Open Secretary voting</button>
              </>
            )}

            {stage === 'SecretaryDone' && (
              <>
                <MinutesInput label="Nomination minutes:" value={minutes} onChange={setMinutes} />
                <button className="primary" onClick={() => act('open-assistant-nomination', { minutes })}>Open Assistant nomination</button>
              </>
            )}

            {stage === 'AssistantNomination' && (
              <>
                <MinutesInput label="Voting minutes:" value={minutes} onChange={setMinutes} />
                <button className="primary" onClick={() => act('open-assistant-voting', { minutes })}>Open Assistant voting</button>
              </>
            )}

            {stage === 'AssistantDone' && (
              <>
                <MinutesInput label="Nomination minutes:" value={minutes} onChange={setMinutes} />
                <button className="primary" onClick={() => act('open-committees-nomination', { minutes })}>Open committees nomination</button>
              </>
            )}

            {stage === 'CommitteesNomination' && (
              <>
                <MinutesInput label="Voting minutes:" value={minutes} onChange={setMinutes} />
                <button onClick={() => act('assign-remaining')}>Fill empty committees automatically</button>
                <button className="primary" onClick={() => act('open-committees-voting', { minutes })}>Open committees voting</button>
              </>
            )}

            {isVoting && (
              <button className="primary" onClick={closeVoting}>Close voting</button>
            )}

            {isVoting && data.round === 1 && data.voted === 0 && (
              <button onClick={() => act('back-to-nomination', { minutes })}>Back to nomination</button>
            )}

            {isTie && data.round === 1 && (
              <>
                <MinutesInput label="Revote minutes:" value={revoteMinutes} onChange={setRevoteMinutes} />
                <button className="primary" onClick={() => act('start-revote', { minutes: revoteMinutes })}>Start revote</button>
              </>
            )}

            {isTie && data.round === 2 && (
              <p className="error">Still tied after the revote. A decision is needed (not decided yet).</p>
            )}

            {(isNomination || isVoting) && (
              <button onClick={() => act('extend', { minutes: 10 })}>+10 min</button>
            )}

            {stage === 'Done' && !data.announced && (
              <button className="primary" onClick={() => act('announce')}>Announce winners</button>
            )}
          </div>
        )}
      </div>

      {data.winners.length > 0 && (
        <>
          <div className="section-head">
            <h3>School-wide winners</h3>
            <span className="level-badge school"><SchoolIcon className="ico" /> School level</span>
          </div>
          <p className="section-sub">Winners at the level of the whole school, chosen from the class winners.</p>
          <div className="winners-grid school">
            {data.winners.map((w) => (
              <div key={w.position} className="winner-card">
                <div className="winner-trophy"><TrophyIcon /></div>
                <div className="winner-committee">School {w.position}</div>
                <div className="winner-name">{w.fullName}</div>
                <div className="winner-class">{w.className} · {genderLabel(w.gender)}</div>
              </div>
            ))}
          </div>
          {data.announced && <p className="muted small">Announced to the students.</p>}
        </>
      )}

      {data.assistantEligible.length > 0 && (
        <div className="card">
          <h3>Can run for Assistant Secretary ({data.assistantEligible.length})</h3>
          <p className="muted small">Class winners of the opposite gender to the Secretary.</p>
          <ul>
            {data.assistantEligible.map((p) => (
              <li key={p.candidateId}>{p.fullName} — {p.className} · {genderLabel(p.gender)}</li>
            ))}
          </ul>
        </div>
      )}

      {data.ballot.length > 0 && (
        <div className="card">
          <h3>{data.position} — candidates{isNomination ? '' : ' and votes'}</h3>
          <div className="table-scroll">
            <table className="admin-table">
              <thead>
                <tr><th>Name</th><th>Class</th><th>Gender</th>{!isNomination && <th>Votes</th>}</tr>
              </thead>
              <tbody>
                {data.ballot.map((c) => (
                  <tr key={c.candidateId}>
                    <td className="strong">{c.fullName}</td>
                    <td>{c.className}</td>
                    <td>{genderLabel(c.gender)}</td>
                    {!isNomination && <td>{c.votes ?? 0}</td>}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {showCommittees && (
        <div className="committee-grid">
          {data.committees.map((c) => (
            <div key={c.committeeId} className="committee-card">
              <div className="committee-card-head">
                <span className="strong">{c.committeeName}</span>
                <span className={c.isFull ? 'tag full' : 'tag available'}>{c.count}/{c.capacity}</span>
              </div>
              {c.winner && <div className="info"><TrophyIcon className="ico win" /> {c.winner.fullName} ({c.winner.className})</div>}
              <ul>
                {c.candidates.length === 0 && <li className="muted">No candidates</li>}
                {c.candidates.map((n) => (
                  <li key={n.candidateId}>
                    {n.fullName} — {n.className}
                    {n.votes !== null && n.votes !== undefined && <b> · {n.votes} votes</b>}
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </div>
      )}

      {stage === 'CommitteesNomination' && data.notNominated.length > 0 && (
        <div className="card">
          <h3>Not running for a committee ({data.notNominated.length})</h3>
          <p className="muted small">Optional: they don't have to run.</p>
          <ul>{data.notNominated.map((n) => <li key={n}>{n}</li>)}</ul>
        </div>
      )}

      {isVoting && data.notVoted.length > 0 && (
        <div className="card">
          <h3>Have not voted ({data.notVoted.length})</h3>
          <ul>{data.notVoted.map((n) => <li key={n}>{n}</li>)}</ul>
        </div>
      )}

      <div className="card">
        <h3>Class winners taking part ({data.pool.length})</h3>
        <div className="table-scroll">
          <table className="admin-table">
            <thead>
              <tr><th>Name</th><th>Class</th><th>Won as</th><th>Gender</th><th>Running for</th></tr>
            </thead>
            <tbody>
              {data.pool.length === 0 && (
                <tr><td colSpan={5} className="muted">No class has announced its Secretary / Assistant winner yet.</td></tr>
              )}
              {data.pool.map((p) => (
                <tr key={p.candidateId}>
                  <td className="strong">{p.fullName}</td>
                  <td>{p.className}</td>
                  <td>{p.classRole}</td>
                  <td>{genderLabel(p.gender)}</td>
                  <td>{p.runningFor || '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <ConfirmDialog
        open={confirmClose}
        title="Close voting?"
        message={`${data.notVoted.length} student(s) haven't voted yet. Close voting anyway?`}
        confirmLabel="Close voting"
        onCancel={() => setConfirmClose(false)}
        onConfirm={async () => {
          setConfirmClose(false);
          await act('close-voting');
        }}
      />
    </div>
  );
}
