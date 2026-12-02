import client from './client';

export async function getSchoolRoundMe() {
  const res = await client.get('/SchoolElection/me');
  return res.data;
}

export async function nominateSchool() {
  const res = await client.post('/SchoolElection/nominate');
  return res.data;
}

export async function nominateSchoolCommittee(committeeId) {
  const res = await client.post('/SchoolElection/nominate-committee', { committeeId });
  return res.data;
}

export async function voteSchool(candidateId) {
  const res = await client.post('/SchoolElection/vote', { candidateId });
  return res.data;
}

export async function voteSchoolCommittees(picks) {
  const res = await client.post('/SchoolElection/vote-committees', { picks });
  return res.data;
}

export async function getSchoolRoundAdminStatus() {
  const res = await client.get('/SchoolElection/admin/status');
  return res.data;
}

export async function runSchoolRoundAdminAction(path, params) {
  const res = await client.post(`/SchoolElection/admin/${path}`, null, { params });
  return res.data;
}
