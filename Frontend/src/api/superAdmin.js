import client from './client';

export async function getSuperAdminOverview() {
  const res = await client.get('/SuperAdmin/overview');
  return res.data;
}

export async function getSuperAdminAdmins() {
  const res = await client.get('/SuperAdmin/admins');
  return res.data;
}

export async function getSuperAdminStudents() {
  const res = await client.get('/SuperAdmin/students');
  return res.data;
}

export async function getElectionStatus() {
  const res = await client.get('/SuperAdmin/election-status');
  return res.data;
}

export async function startElection() {
  const res = await client.post('/SuperAdmin/election/start');
  return res.data;
}

export async function resetElection() {
  const res = await client.post('/SuperAdmin/election/reset');
  return res.data;
}
