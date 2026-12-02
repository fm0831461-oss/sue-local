import { createContext, useContext, useState } from 'react';
import client, { clearAuthStorage } from '../api/client';

const AuthContext = createContext(null);

export function AuthProvider({ children }) {
  const [auth, setAuth] = useState(() => {
    const token = localStorage.getItem('token');
    if (!token) return null;

    const classId = localStorage.getItem('classId');
    const adminClassId = localStorage.getItem('adminClassId');

    return {
      token,
      role: localStorage.getItem('role'),
      classId: classId ? Number(classId) : null,
      fullName: localStorage.getItem('fullName'),
      // Admin only: the one class they chose to manage (everything else is read-only).
      adminClassId: adminClassId ? Number(adminClassId) : null,
      adminClassName: localStorage.getItem('adminClassName'),
    };
  });

  const login = async (email, password) => {
    const response = await client.post('/Auth/login', {
      email,
      password
    });

    const { token, role, classId, className, fullName } = response.data;

    localStorage.setItem('token', token);
    localStorage.setItem('role', role);
    localStorage.setItem('fullName', fullName);
    localStorage.removeItem('adminClassId');
    localStorage.removeItem('adminClassName');

    // A teacher manages exactly one class, so it is fixed at login (no class picker).
    const teacherClassId = role === 'Admin' ? (classId ?? null) : null;
    const teacherClassName = role === 'Admin' ? (className ?? null) : null;
    if (teacherClassId !== null) {
      localStorage.setItem('adminClassId', teacherClassId);
      localStorage.setItem('adminClassName', teacherClassName ?? '');
    }

    if (classId !== null && classId !== undefined) {
      localStorage.setItem('classId', classId);
    } else {
      localStorage.removeItem('classId');
    }

    setAuth({
      token,
      role,
      classId: classId ?? null,
      fullName,
      adminClassId: teacherClassId,
      adminClassName: teacherClassName,
    });

    return role;
  };
  const logout = () => {
    clearAuthStorage();
    setAuth(null);
  };

  return (
    <AuthContext.Provider value={{ auth, login, logout }}>
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth() {
  return useContext(AuthContext);
}
