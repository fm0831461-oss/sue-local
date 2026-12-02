import client from './client';

export async function getVotingStatus() {
  const res = await client.get('/Voting/status');
  return res.data;
}

export async function getBallot(roundType, roundNumber) {
  const res = await client.get('/Voting/ballot', { params: { roundType, roundNumber } });
  return res.data;
}

export async function getHasSubmitted(roundType, roundNumber) {
  const res = await client.get('/Voting/has-submitted', { params: { roundType, roundNumber } });
  return res.data;
}

export async function saveDraft(committeeId, candidateId, roundType, roundNumber) {
  const res = await client.put('/Voting/draft', { committeeId, candidateId }, { params: { roundType, roundNumber } });
  return res.data;
}

// `picks` ([{ committeeId, candidateId }]) is what the student confirmed; the server refuses (409) when its saved
// drafts differ.
export async function submitVote(roundType, roundNumber, picks) {
  const body = picks ? { picks } : null;
  const res = await client.post('/Voting/submit', body, { params: { roundType, roundNumber } });
  return res.data;
}
