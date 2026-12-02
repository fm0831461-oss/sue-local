import client from './client';

export async function getCommittees() {
  const res = await client.get('/Election/committees');
  return res.data;
}

export async function getMyNomination() {
  const res = await client.get('/Election/my-nomination');
  return res.data;
}

export async function getStage() {
  const res = await client.get('/Election/stage');
  return res.data;
}

export async function nominate(committeeId) {
  const res = await client.post('/Election/nominate', { committeeId });
  return res.data;
}

export async function getClassResults() {
  const res = await client.get('/Election/results');
  return res.data;
}

export async function getMyCompetitors() {
  const res = await client.get('/Election/my-competitors');
  return res.data;
}
