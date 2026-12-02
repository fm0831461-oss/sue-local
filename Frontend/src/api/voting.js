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

export async function submitVote(roundType, roundNumber) {
  const res = await client.post('/Voting/submit', null, { params: { roundType, roundNumber } });
  return res.data;
}
