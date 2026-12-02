import client from './client';

export async function loginRequest(email, password) {
  const res = await client.post('/Auth/login', { email, password });
  return res.data;
}
