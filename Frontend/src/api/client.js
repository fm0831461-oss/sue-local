// import axios from 'axios';

// // Change this if your backend runs on a different port (check the
// // "Now listening on: ..." line when you run `dotnet run`).
// export const API_BASE_URL = 'http://localhost:5000/api';
// export const HUB_URL = 'http://localhost:5000/hubs/voting';
// // export const API_BASE_URL = 'http://localhost:5237/api';
// // export const HUB_URL = 'http://localhost:5237/hubs/voting';

// const client = axios.create({ baseURL: API_BASE_URL });

// client.interceptors.request.use((config) => {
//   const token = localStorage.getItem('token');
//   if (token) {
//     config.headers.Authorization = `Bearer ${token}`;
//   }
//   return config;
// });

// client.interceptors.response.use(
//   (response) => response,
//   (error) => {
//     if (error.response && error.response.status === 401) {
//       localStorage.removeItem('token');
//       window.location.href = '/login';
//     }
//     return Promise.reject(error);
//   }
// );

// export default client;




import axios from 'axios';

// Configured via Vite env vars (VITE_API_BASE_URL, VITE_HUB_URL) with localhost defaults.
export const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL || 'http://localhost:5000/api').replace(/\/+$/, '');
export const HUB_URL = (import.meta.env.VITE_HUB_URL || 'http://localhost:5000/hubs/voting').replace(/\/+$/, '');

const client = axios.create({ baseURL: API_BASE_URL });

client.interceptors.request.use((config) => {
  const token = localStorage.getItem('token');
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

const AUTH_STORAGE_KEYS = ['token', 'role', 'classId', 'fullName', 'adminClassId', 'adminClassName'];

export function clearAuthStorage() {
  AUTH_STORAGE_KEYS.forEach((key) => localStorage.removeItem(key));
}

client.interceptors.response.use(
  (response) => response,
  (error) => {
    if (error.response && error.response.status === 401) {
      // A wrong password on the login form is also a 401 - don't reload the page for that,
      // or the error message disappears.
      const isLoginCall = String(error.config?.url || '').includes('/Auth/login');
      if (!isLoginCall) {
        const inactive = error.response.headers?.['x-account-inactive'];
        clearAuthStorage();
        window.location.href = inactive ? '/login?inactive=1' : '/login';
      }
    }
    return Promise.reject(error);
  }
);

export default client;

export function getErrorMessage(err) {
  const data = err?.response?.data;
  if (!data) return err?.message || 'Something went wrong. Check your connection to the server.';
  if (typeof data === 'string') return data;
  if (data.message) return data.message;
  if (data.title) return data.title;
  return JSON.stringify(data);
}