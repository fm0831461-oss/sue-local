import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { getErrorMessage } from '../api/client';
import { getCommittees, getMyNomination, getStage, nominate } from '../api/election';
import StageStepper from '../components/StageStepper';
import { LoadingState } from '../components/PageState';
import { ConfirmDialog } from '../components/Modal';
import { useToast } from '../context/ToastContext';
import useAutoRefresh from '../hooks/useAutoRefresh';

export default function NominationPage() {
  const toast = useToast();
  const [committees, setCommittees] = useState([]);
  const [myNomination, setMyNomination] = useState(null);
  const [stage, setStage] = useState(null);
  const [loadError, setLoadError] = useState('');
  const [loading, setLoading] = useState(true);
  const [confirmTarget, setConfirmTarget] = useState(null); // the committee pending confirmation

  // Only the latest load applies its results, so a slow background poll can't overwrite a newer reload.
  const loadSeqRef = useRef(0);
  useEffect(() => () => { loadSeqRef.current += 1; }, []);

  const load = async (silent = false) => {
    const seq = ++loadSeqRef.current;
    if (!silent) setLoading(true);
    try {
      const [committeesData, myNomData, stageData] = await Promise.all([
        getCommittees(),
        getMyNomination(),
        getStage(),
      ]);
      if (seq !== loadSeqRef.current) return;
      setCommittees(committeesData);
      setMyNomination(myNomData);
      setStage(stageData);
      setLoadError('');
    } catch (err) {
      if (seq !== loadSeqRef.current) return;
      if (!silent) setLoadError(getErrorMessage(err));
    } finally {
      if (seq === loadSeqRef.current) setLoading(false);
    }
  };

  useEffect(() => { load(); }, []);

  // Keep the page up to date by itself (new step opened, nomination closed, ...).
  useAutoRefresh(() => load(true), 5000);

  const confirmNominate = async () => {
    if (!confirmTarget) return;
    try {
      const res = await nominate(confirmTarget.committeeId);
      toast.success(res.message);
      await load();
    } catch (err) {
      toast.error(getErrorMessage(err));
    } finally {
      setConfirmTarget(null);
    }
  };

  if (loading) return <LoadingState message="Loading committees..." variant="cards" />;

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

      {loadError && <p className="error">{String(loadError)}</p>}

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

      <ConfirmDialog
        open={Boolean(confirmTarget)}
        title="Confirm your nomination"
        confirmLabel="Yes, nominate me"
        onCancel={() => setConfirmTarget(null)}
        onConfirm={confirmNominate}
      >
        <p>
          You're about to nominate yourself for <strong>{confirmTarget?.name}</strong>.
          This cannot be undone or changed later - you cannot withdraw once nominated.
        </p>
        <p>Are you sure?</p>
      </ConfirmDialog>
    </div>
  );
}
