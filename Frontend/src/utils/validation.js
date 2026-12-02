export const MIN_TIMER_MINUTES = 1;
export const MAX_TIMER_MINUTES = 1440;

// Kept identical to backend controller validation messages.
export const CREDENTIALS_REQUIRED_MESSAGE = 'Email and password are required.';
export const INVALID_MINUTES_MESSAGE = 'Minutes must be between 1 and 1440.';

export function validateLoginCredentials(email, password) {
  if (!String(email || '').trim() || !password) {
    return CREDENTIALS_REQUIRED_MESSAGE;
  }
  return null;
}

export function validateTimerMinutes(value) {
  const n = Number(value);
  if (!Number.isInteger(n) || n < MIN_TIMER_MINUTES || n > MAX_TIMER_MINUTES) {
    return INVALID_MINUTES_MESSAGE;
  }
  return null;
}
