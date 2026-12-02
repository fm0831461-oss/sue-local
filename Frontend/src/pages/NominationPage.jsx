import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import client, { getErrorMessage } from '../api/client';
import StageStepper from '../components/StageStepper';
import useAutoRefresh from '../hooks/useAutoRefresh';

export default function NominationPage() {
  const [committees, setCommittees] = useState([]);
  const [myNomination, setMyNomination] = useState(null);
  const [stage, setStage] = useState(null);
  const [message, setMessage] = useState('');
  const [loading, setLoading] = useState(true);
  const [confirmTarget, setConfirmTarget] = useState(null); // the committee pending confirmation

  const load = async (silent = false) => {
    if (!silent) setLoading(true);
    try {
      const [committeesRes, myNomRes, stageRes] = await Promise.all([
        client.get('/Election/committees'),
        client.get('/Election/my-nomination'),
        client.get('/Election/stage'),
      ]);
      setCommittees(committeesRes.data);
      setMyNomination(myNomRes.data);
      setStage(stageRes.data);
    } catch (err) {
      if (!silent) setMessage(getErrorMessage(err));
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => { load(); }, []);

  // Keep the page up to date by itself (new step opened, nomination closed, ...).
  useAutoRefresh(() => load(true), 5000);

  const confirmNominate = async () => {
    if (!confirmTarget) return;
    setMessage('');
    try {
      const res = await client.post('/Election/nominate', { committeeId: confirmTarget.committeeId });
      setMessage(res.data.message);
      await load();
    } catch (err) {
      setMessage(getErrorMessage(err));
    } finally {
      setConfirmTarget(null);
    }
  };

  if (loading) return <p>Loading...</p>;

  const nominationOpen = stage?.phase === 'Nomination';
  const canNominate = nominationOpen && stage?.canNominate;

  return (
    <div className="page">
      <h1>Nominate Yourself</h1>

      {stage && <StageStepper stage={stage.stage} />}

      {stage && (
        <p className="info">
          <strong>Step {stage.stageNumber} of {stage.stageCount}: {stage.stageLabel}</strong>
          {stage.note ? <><br />{stage.note}</> : null}
        </p>
      )}

      {myNomination?.hasNominated && (
        <div className="info" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <span>You are running for: <strong>{myNomination.committeeName}</strong></span>
          <Link to="/my-competitors">See my competitors</Link>
        </div>
      )}

      {message && <p className="info">{String(message)}</p>}

      {!nominationOpen && (
        <div className="card">
          <h3>Nomination is not open right now</h3>
          {stage?.phase === 'Voting' && (
            <p>Voting for {stage.stageLabel} is open. <Link to="/vote">Go to voting</Link></p>
          )}
          {stage?.phase === 'Closed' && <p>Voting for {stage.stageLabel} is paused. Please wait for the administrator.</p>}
          {stage?.phase === 'Announced' && <p>The class election is finished. <Link to="/results">See the results</Link></p>}
        </div>
      )}

      {nominationOpen && stage && !stage.canNominate && !myNomination?.hasNominated && (
        <p className="info">You can't nominate yourself in this step.</p>
      )}

      <div className="card-grid">
        {committees.map((c) => (
          <div key={c.committeeId} className="card">
            <h3>{c.name}</h3>
            <p>{c.candidateCount} / 5 nominated</p>
            <p className={c.isFull ? 'tag full' : 'tag available'}>{c.isFull ? 'Full' : 'Available'}</p>
            {c.iHaveNominatedHere ? (
              <button disabled>Your committee</button>
            ) : (
              <button
                disabled={c.isFull || myNomination?.hasNominated || !canNominate}
                onClick={() => setConfirmTarget(c)}
              >
                Nominate myself
              </button>
            )}
          </div>
        ))}
      </div>

      {confirmTarget && (
        <div className="modal-overlay">
          <div className="modal">
            <h3>Confirm your nomination</h3>
            <p>
              You're about to nominate yourself for <strong>{confirmTarget.name}</strong>.
              This cannot be undone or changed later - you cannot withdraw once nominated.
            </p>
            <p>Are you sure?</p>
            <div className="modal-actions">
              <button onClick={() => setConfirmTarget(null)}>Cancel</button>
              <button className="primary" onClick={confirmNominate}>Yes, nominate me</button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
