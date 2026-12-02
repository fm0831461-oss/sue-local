import { Navigate, NavLink, Route, Routes } from 'react-router-dom';
import { useAuth } from './context/AuthContext';
import LoginPage from './pages/LoginPage';
import NominationPage from './pages/NominationPage';
import VotingPage from './pages/VotingPage';
import WinnersPage from './pages/WinnersPage';
import MyCompetitors from './pages/MyCompetitors';
import AdminDashboard from './pages/AdminDashboard';
import AdminClasses from './pages/AdminClasses';
import AdminCommittees from './pages/AdminCommittees';
import AdminWinners from './pages/AdminWinners';
import AdminLayout from './components/AdminLayout';
import AdminClassDetail from './pages/AdminClassDetail';
import SchoolRoundPage from './pages/SchoolRoundPage';
import AdminSchoolRound from './pages/AdminSchoolRound';
import SuperAdminDashboard from './pages/SuperAdminDashboard';

// `role` can be one role or a list of roles.
function ProtectedRoute({ role, children }) {
  const { auth } = useAuth();
  if (!auth) return <Navigate to="/login" replace />;
  const allowed = Array.isArray(role) ? role : role ? [role] : null;
  if (allowed && !allowed.includes(auth.role)) return <Navigate to="/login" replace />;
  return children;
}

function TopBar() {
  const { auth, logout } = useAuth();
  if (!auth) return null;
  if (auth.role === 'Admin' || auth.role === 'SuperAdmin') return null; // they use the sidebar layout
  const linkClass = ({ isActive }) => (isActive ? 'active' : undefined);
  return (
    <div className="topbar">
      <div className="topbar-brand">
        <span className="topbar-logo"><img src="/schoolLogo.jpg" alt="School logo" width={30} height={30} /></span>
        <span className="topbar-name">SUE</span>
      </div>
      <div className="topbar-links">
        <NavLink to="/nominate" className={linkClass}>Nominate</NavLink>
        <NavLink to="/vote" className={linkClass}>Vote</NavLink>
        <NavLink to="/my-competitors" className={linkClass}>My Committee</NavLink>
        <NavLink to="/results" className={linkClass}>Class Results</NavLink>
        <NavLink to="/school-round" className={linkClass}>School Round</NavLink>
      </div>
      <div className="topbar-user">
        <span><b>{auth.fullName}</b> ({auth.role})</span>
        <button onClick={logout}>Log out</button>
      </div>
    </div>
  );
}

export default function App() {
  return (
    <>
      <TopBar />
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/nominate" element={<ProtectedRoute role="Student"><NominationPage /></ProtectedRoute>} />
        <Route path="/vote" element={<ProtectedRoute role="Student"><VotingPage /></ProtectedRoute>} />
        <Route path="/results" element={<ProtectedRoute role="Student"><WinnersPage /></ProtectedRoute>} />
        <Route path="/school-round" element={<ProtectedRoute role="Student"><SchoolRoundPage /></ProtectedRoute>} />
        <Route path="/my-competitors" element={<ProtectedRoute role="Student"><MyCompetitors /></ProtectedRoute>} />

        {/* Same pages for Admin and Super Admin; the Super Admin sees everything read-only */}
        <Route path="/admin" element={<ProtectedRoute role={['Admin', 'SuperAdmin']}><AdminLayout /></ProtectedRoute>}>
          <Route index element={<AdminDashboard />} />
          <Route path="classes" element={<ProtectedRoute role="SuperAdmin"><AdminClasses /></ProtectedRoute>} />
          <Route path="committees" element={<AdminCommittees />} />
          <Route path="winners" element={<AdminWinners />} />
          <Route path="school-round" element={<AdminSchoolRound />} />
          <Route path="class/:id" element={<AdminClassDetail />} />
          <Route path="users" element={<ProtectedRoute role="SuperAdmin"><SuperAdminDashboard /></ProtectedRoute>} />
        </Route>

        <Route path="/super-admin" element={<Navigate to="/admin" replace />} />
        <Route path="*" element={<Navigate to="/login" replace />} />
      </Routes>
    </>
  );
}
