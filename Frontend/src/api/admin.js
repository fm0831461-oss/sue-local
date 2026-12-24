import client from './client';

export async function getClasses() {
  const res = await client.get('/Admin/classes');
  return res.data;
}

export async function getTurnout() {
  const res = await client.get('/Admin/turnout');
  return res.data;
}

export async function getClassResults(classId) {
  const res = await client.get(`/Admin/classes/${classId}/results`);
  return res.data;
}

export async function getClassStudents(classId) {
  const res = await client.get(`/Admin/classes/${classId}/students`);
  return res.data;
}

export async function getClassNonVoters(classId) {
  const res = await client.get(`/Admin/classes/${classId}/non-voters`);
  return res.data;
}

export async function advanceToVoting(classId, minutes) {
  const res = await client.post(`/Admin/classes/${classId}/advance-to-voting`, null, { params: { minutes } });
  return res.data;
}

export async function closeVoting(classId) {
  const res = await client.post(`/Admin/classes/${classId}/close-voting`);
  return res.data;
}

// minutes is optional: without it the timer continues with the time that was left.
export async function reopenVoting(classId, minutes) {
  const res = await client.post(`/Admin/classes/${classId}/reopen-voting`, null, { params: minutes ? { minutes } : {} });
  return res.data;
}

export async function extendTimer(classId, additionalMinutes) {
  const res = await client.post(`/Admin/classes/${classId}/extend-timer`, { additionalMinutes });
  return res.data;
}

export async function startRevote(classId, minutes) {
  const res = await client.post(`/Admin/classes/${classId}/start-revote`, null, { params: { minutes } });
  return res.data;
}

export async function announceClass(classId) {
  const res = await client.post(`/Admin/classes/${classId}/announce`);
  return res.data;
}

export async function setStudentActive(classId, studentId, isActive) {
  const res = await client.post(`/Admin/classes/${classId}/students/${studentId}/active`, { isActive });
  return res.data;
}
