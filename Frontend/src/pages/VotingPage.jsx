import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import * as signalR from '@microsoft/signalr';
import { HUB_URL, getErrorMessage } from '../api/client';
import { getBallot, getHasSubmitted, getVotingStatus, saveDraft, submitVote } from '../api/voting';
import { useAuth } from '../context/AuthContext';
import { useToast } from '../context/ToastContext';
import StageStepper from '../components/StageStepper';
import { ConfirmDialog } from '../components/Modal';
import useAutoRefresh from '../hooks/useAutoRefresh';

export default function VotingPage() {
  const { auth } = useAuth();
  const toast = useToast();
  const toastRef = useRef(toast);
  toastRef.current = toast;

  const [ballot, setBallot] = useState([]);
  const [openCommittee, setOpenCommittee] = useState(null);
  const [choices, setChoices] = useState({});
  // The choice the server has confirmed for each committee. Done / confirm stay disabled until every
  // displayed choice is acknowledged, so the recorded vote always matches what the student sees.
  const [ackedChoices, setAckedChoices] = useState({});
  // Committees with a draft save in flight. Confirm / submit wait until this is 0: an older save still on its
  // way could otherwise overwrite the displayed choice on the server after it was acknowledged.
  const [draftsInFlight, setDraftsInFlight] = useState(0);
  const draftsInFlightRef = useRef(0);
  const [submitted, setSubmitted] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [showConfirm, setShowConfirm] = useState(false);

  const [warning, setWarning] = useState(null);
  const [message, setMessage] = useState('');

  const [phase, setPhase] = useState(null);
  const [votingDeadline, setVotingDeadline] = useState(null);
  const [timeLeft, setTimeLeft] = useState(null);

  // Which round we should actually be voting in right now. The backend decides
  // this (Normal/1 the first time, Revote/2 once this student already submitted
  // Normal/1 and voting is open again - which can only mean a tie revote).
  const [stage, setStage] = useState(null);
  const [stageLabel, setStageLabel] = useState('');
  const [stageNumber, setStageNumber] = useState(1);

  const [roundType, setRoundType] = useState('Normal');
  const [roundNumber, setRoundNumber] = useState(1);

  const connectionRef = useRef(null);
  const ballotRef = useRef([]);
  const choicesRef = useRef({});
  const ackedRef = useRef({});
  // Per committee: the latest wanted candidate and whether a draft write is in flight. Writes for one
  // committee are sent one at a time, and only the latest pick is sent next.
  const draftQueueRef = useRef({});
  // Bumped whenever the ballot is (re)loaded, so draft responses for an older ballot are ignored.
  const draftGenRef = useRef(0);
  const loadedKeyRef = useRef('');
  const loadStatusRef = useRef(null);
  ballotRef.current = ballot;
  choicesRef.current = choices;

  const load = async (rt, rn) => {
    try {
      const [ballotData, submittedData] = await Promise.all([
        getBallot(rt, rn),
        getHasSubmitted(rt, rn),
      ]);

      setBallot(ballotData);
      loadedKeyRef.current = `${rt}|${rn}`;

      setSubmitted(submittedData.submitted);

      const initialChoices = {};
      ballotData.forEach((c) => {
        if (c.myDraftCandidateId) initialChoices[c.committeeId] = c.myDraftCandidateId;
      });
      draftGenRef.current += 1;
      draftQueueRef.current = {};
      ackedRef.current = initialChoices;
      setAckedChoices(initialChoices);
      setChoices(initialChoices);
    } catch (err) {
      setMessage(getErrorMessage(err) || 'Could not load voting information.');
    }
  };

  // Ask the backend which phase/round applies to this student right now, then load that ballot.
  const loadStatus = async (silent = false) => {
    try {
      const data = await getVotingStatus();
      setPhase(data.phase);
      setStage(data.stage);
      setStageLabel(data.stageLabel);
      setStageNumber(data.stageNumber);
      setVotingDeadline(data.votingDeadline);
      setRoundType(data.roundType);
      setRoundNumber(data.roundNumber);
      setSubmitted(data.hasSubmittedThisRound);

      const key = `${data.roundType}|${data.roundNumber}`;
      if (data.phase === 'Voting' && !data.hasSubmittedThisRound) {
        // Only (re)load the ballot when it is missing or the step/round changed,
        // so the background refresh never wipes what the student is choosing.
        if (ballotRef.current.length === 0 || loadedKeyRef.current !== key) {
          await load(data.roundType, data.roundNumber);
        }
      } else if (data.phase !== 'Voting' && ballotRef.current.length > 0) {
        setBallot([]);
        loadedKeyRef.current = '';
      }
    } catch (err) {
      if (!silent) setMessage(getErrorMessage(err) || 'Could not load voting status.');
    }
  };
  loadStatusRef.current = loadStatus;

  useEffect(() => {
    loadStatus();
  }, []);

  // Check the status by itself every 5 seconds (voting opened/closed, next step started, ...).
  useAutoRefresh(() => loadStatus(true), 5000);

  // Countdown based on the absolute backend deadline.
  useEffect(() => {
  if (!votingDeadline || phase !== 'Voting') {
    setTimeLeft(null);
    return;
  }

  let checkingStatus = false;

  const updateCountdown = async () => {
    const remaining =
      new Date(votingDeadline).getTime() - Date.now();

    if (remaining <= 0) {
      setTimeLeft(0);

      if (!checkingStatus) {
        checkingStatus = true;

        try {
          await loadStatus();
        } finally {
          checkingStatus = false;
        }
      }

      return;
    }

    setTimeLeft(remaining);
  };

  updateCountdown();

  const timer = setInterval(updateCountdown, 1000);

  return () => clearInterval(timer);
}, [votingDeadline, phase]);

  const formatTime = (milliseconds) => {
    const totalSeconds = Math.ceil(milliseconds / 1000);
    const minutes = Math.floor(totalSeconds / 60);
    const seconds = totalSeconds % 60;
    return `${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
  };

  // SignalR
  useEffect(() => {
    const classId = auth?.classId;
    const token = auth?.token;
    if (!classId || !token) return undefined;

    let disposed = false;
    let startPromise = null;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl(HUB_URL, { accessTokenFactory: () => token })
      .withAutomaticReconnect()
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    // Admin opened voting (first round or a revote) - re-ask the backend which round applies.
    connection.on('VotingOpened', async (data) => {
      if (disposed || data.classId !== classId) return;
      setWarning(null);
      toastRef.current?.info('Voting is now open.');
      await loadStatusRef.current?.();
    });

    connection.on('StageChanged', async (data) => {
      if (disposed || data.classId !== classId) return;
      setWarning(null);
      setMessage('');
      setBallot([]);
      await loadStatusRef.current?.();
    });

    connection.on('VotingClosingSoon', (data) => {
      if (!disposed && data.classId === classId) setWarning(`Voting closes in about ${data.minutesLeft} minutes.`);
    });

    connection.on('VotingClosingNow', (data) => {
      if (!disposed && data.classId === classId) setWarning(`Voting is closing in ${data.graceSeconds} seconds - finish now!`);
    });

    connection.on('VotingClosed', (data) => {
      if (disposed || data.classId !== classId) return;
      setPhase('Closed');
      setVotingDeadline(null);
      setTimeLeft(null);
      setBallot([]);
      setShowConfirm(false);
      setWarning('Voting has closed.');
    });

    connection.onreconnected(() => {
      if (!disposed) connection.invoke('JoinClassGroup', classId).catch(() => {});
    });

    // Defer start by one tick so React StrictMode's immediate unmount cancels cleanly before negotiation.
    const startTimer = setTimeout(() => {
      if (disposed) return;
      startPromise = connection
        .start()
        .then(() => {
          if (!disposed) return connection.invoke('JoinClassGroup', classId);
          return undefined;
        })
        .catch(() => {});
    }, 0);

    connectionRef.current = connection;

    return () => {
      disposed = true;
      clearTimeout(startTimer);
      connectionRef.current = null;
      if (startPromise) {
        startPromise.finally(() => {
          if (connection.state !== signalR.HubConnectionState.Disconnected) {
            connection.stop().catch(() => {});
          }
        });
      }
    };
  }, [auth?.classId, auth?.token]);

  const setAcked = (committeeId, candidateId) => {
    ackedRef.current = { ...ackedRef.current, [committeeId]: candidateId };
    setAckedChoices(ackedRef.current);
  };

  // Sends the latest pick of one committee, one request at a time, until the server holds what is shown.
  const flushDraft = async (committeeId, rt, rn) => {
    const gen = draftGenRef.current;
    const queue = draftQueueRef.current[committeeId];
    if (!queue || queue.inFlight) return;
    queue.inFlight = true;
    draftsInFlightRef.current += 1;
    setDraftsInFlight(draftsInFlightRef.current);
    try {
      while (draftGenRef.current === gen && queue.wanted !== ackedRef.current[committeeId]) {
        const sending = queue.wanted;
        try {
          await saveDraft(committeeId, sending, rt, rn);
          if (draftGenRef.current !== gen) return;
          setAcked(committeeId, sending);
          setMessage('');
        } catch (err) {
          if (draftGenRef.current !== gen) return;
          if (queue.wanted === sending) {
            // The latest pick failed: show what the server still holds again.
            const acked = ackedRef.current[committeeId];
            queue.wanted = acked;
            setChoices((prev) => {
              const next = { ...prev };
              if (acked === undefined) delete next[committeeId];
              else next[committeeId] = acked;
              return next;
            });
            toastRef.current?.error(getErrorMessage(err) || 'Could not save your choice, please try again.');
          }
          // Otherwise a newer pick is waiting: the loop sends it next.
        }
      }
    } finally {
      queue.inFlight = false;
      draftsInFlightRef.current = Math.max(0, draftsInFlightRef.current - 1);
      setDraftsInFlight(draftsInFlightRef.current);
    }
  };

  const pick = (committeeId, candidateId) => {
    if (phase !== 'Voting' || submitting) return;

    setChoices((prev) => ({ ...prev, [committeeId]: candidateId }));
    const queue = draftQueueRef.current[committeeId] || { wanted: undefined, inFlight: false };
    queue.wanted = candidateId;
    draftQueueRef.current[committeeId] = queue;
    flushDraft(committeeId, roundType, roundNumber);
  };

  const allPicked = ballot.length > 0 && ballot.every((c) => choices[c.committeeId]);
  // Every displayed choice is the one the server acknowledged last, and no save is still on its way.
  const allSaved = draftsInFlight === 0
    && ballot.every((c) => choices[c.committeeId] === ackedChoices[c.committeeId]);

  const confirmSubmit = async () => {
    const savedNow = draftsInFlightRef.current === 0
      && ballotRef.current.every((c) => choicesRef.current[c.committeeId] === ackedRef.current[c.committeeId]);
    if (submitting || !savedNow) return;
    setSubmitting(true);
    try {
      const picks = ballotRef.current.map((c) => ({ committeeId: c.committeeId, candidateId: choicesRef.current[c.committeeId] }));
      const res = await submitVote(roundType, roundNumber, picks);
      toast.success(res.message);
      setSubmitted(true);
      setShowConfirm(false);
    } catch (err) {
      toast.error(getErrorMessage(err) || 'Something went wrong.');
      setShowConfirm(false);
      if (err?.response?.status === 409) {
        // The server holds a different selection: show what it really has so the student can review it.
        await load(roundType, roundNumber);
      } else {
        await loadStatus(true);
      }
    } finally {
      setSubmitting(false);
    }
  };

  if (submitted) {
    return (
      <div className="page">
        <h1>Thank you for voting!</h1>
        {stage && <StageStepper stage={stage} />}
        <p>Your vote for <strong>{stageLabel || 'this step'}</strong> has been recorded.{roundType === 'Revote' ? ' (tie-break revote)' : ''}</p>
        <p>
          {stage === 'Committees'
            ? <>See the <Link to="/results">final results</Link> once they're announced.</>
            : 'When the administrator announces this step, the next one will open here automatically.'}
        </p>
      </div>
    );
  }

  return (
    <div className="page">
      <h1>Vote{stageLabel ? ` - ${stageLabel}` : ''}{roundType === 'Revote' ? ' (Tie-break Revote)' : ''}</h1>
      {stage && <StageStepper stage={stage} />}

      {warning && <p className="warning-banner">{warning}</p>}
      {message && <p className="info">{message}</p>}

      {phase === 'Voting' && timeLeft !== null && (
        <div className="card">
          <h3>Time remaining</h3>
          <div style={{ fontSize: '32px', fontWeight: 'bold' }}>{formatTime(timeLeft)}</div>
        </div>
      )}

      {phase !== 'Voting' && (
        <div className="card">
          <h3>Voting is not open</h3>
          {phase === 'Nomination'
            ? <p>Step {stageNumber} ({stageLabel}) is in the nomination phase. <Link to="/nominate">Go to nomination</Link></p>
            : <p>Please wait until the administrator opens voting.</p>}
        </div>
      )}

      {phase === 'Voting' && ballot.map((committee) => (
        <div key={committee.committeeId} className="collapsible">
          <button
            className="collapsible-header"
            onClick={() => setOpenCommittee(openCommittee === committee.committeeId ? null : committee.committeeId)}
          >
            {committee.committeeName}
            {choices[committee.committeeId] ? ' \u2713' : ''}
          </button>

          {openCommittee === committee.committeeId && (
            <div className="collapsible-body">
              {committee.candidates.map((cand) => (
                <label key={cand.candidateId} className="radio-row">
                  <input
                    type="radio"
                    name={`committee-${committee.committeeId}`}
                    checked={choices[committee.committeeId] === cand.candidateId}
                    onChange={() => pick(committee.committeeId, cand.candidateId)}
                  />
                  {cand.studentName}
                  {cand.sourceClassName ? ` (${cand.sourceClassName})` : ''}
                </label>
              ))}
            </div>
          )}
        </div>
      ))}

      {phase === 'Voting' && (
        <button className="primary" disabled={!allPicked || !allSaved || submitting} onClick={() => setShowConfirm(true)}>
          Done
        </button>
      )}

      <ConfirmDialog
        open={showConfirm}
        title="Confirm your vote"
        confirmLabel={submitting ? 'Submitting...' : 'Yes, submit my vote'}
        busy={submitting}
        onCancel={() => setShowConfirm(false)}
        onConfirm={confirmSubmit}
      >
        <ul>
          {ballot.map((committee) => {
            const candidate = committee.candidates.find((c) => c.candidateId === choices[committee.committeeId]);
            return <li key={committee.committeeId}>{committee.committeeName}: <strong>{candidate?.studentName}</strong></li>;
          })}
        </ul>
        <p>Are you sure? You will not be able to change your vote after this.</p>
      </ConfirmDialog>
    </div>
  );
}

