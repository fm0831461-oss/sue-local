import client from './client';

export async function getAnalytics() {
  const res = await client.get('/Admin/analytics');
  return res.data;
}

export async function getAnalyticsWinners() {
  const res = await client.get('/Admin/analytics/winners');
  return res.data;
}
