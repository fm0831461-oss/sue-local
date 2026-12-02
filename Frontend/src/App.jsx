import { Suspense, lazy, useEffect, useState } from 'react';
import { Navigate, NavLink, Route, Routes, useLocation } from 'react-router-dom';
import { useAuth } from './context/AuthContext';
import { LoadingState } from './components/PageState';
import RouteErrorBoundary from './components/RouteErrorBoundary';
import { MenuIcon } from './components/icons';
import LoginPage from './pages/LoginPage';

// Lazy-loaded by route so student pages, SignalR (VotingPage only), and the admin shell split cleanly.
const NominationPage = lazy(() => import('./pages/NominationPage'));
const VotingPage = lazy(() => import('./pages/VotingPage'));
const WinnersPage = lazy(() => import('./pages/WinnersPage'));
const MyCompetitors = lazy(() => import('./pages/MyCompetitors'));
const SchoolRoundPage = lazy(() => import('./pages/SchoolRoundPage'));

const AdminLayout = lazy(() => import('./components/AdminLayout'));
const AdminDashboard = lazy(() => import('./pages/AdminDashboard'));
const AdminClasses = lazy(() => import('./pages/AdminClasses'));
const AdminCommittees = lazy(() => import('./pages/AdminCommittees'));
const AdminWinners = lazy(() => import('./pages/AdminWinners'));
const AdminSchoolRound = lazy(() => import('./pages/AdminSchoolRound'));
const AdminClassDetail = lazy(() => import('./pages/AdminClassDetail'));
const SuperAdminDashboard = lazy(() => import('./pages/SuperAdminDashboard'));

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
  const { pathname } = useLocation();
  const [menuOpen, setMenuOpen] = useState(false);

  useEffect(() => {
    setMenuOpen(false);
  }, [pathname]);

  useEffect(() => {
    if (!menuOpen) return undefined;
    const onKeyDown = (e) => {
      if (e.key === 'Escape') setMenuOpen(false);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [menuOpen]);

  if (!auth) return null;
  if (auth.role === 'Admin' || auth.role === 'SuperAdmin') return null; // they use the sidebar layout
  const linkClass = ({ isActive }) => (isActive ? 'active' : undefined);
  return (
    <header className="topbar">
      <div className="topbar-row">
        <div className="topbar-brand">
          <span className="topbar-logo"><img src="/schoolLogo.jpg" alt="School logo" width={30} height={30} /></span>
          <span className="topbar-name">SUE</span>
        </div>
        <button
          type="button"
          className="topbar-menu-btn"
          onClick={() => setMenuOpen((prev) => !prev)}
          aria-expanded={menuOpen}
          aria-controls="student-nav"
          aria-label={menuOpen ? 'Close navigation menu' : 'Open navigation menu'}
        >
          <MenuIcon width={20} height={20} />
        </button>
      </div>
      <div id="student-nav" className={`topbar-menu ${menuOpen ? 'open' : ''}`}>
        <nav className="topbar-links" aria-label="Student navigation">
          <NavLink to="/nominate" className={linkClass} onClick={() => setMenuOpen(false)}>Nominate</NavLink>
          <NavLink to="/vote" className={linkClass} onClick={() => setMenuOpen(false)}>Vote</NavLink>
          <NavLink to="/my-competitors" className={linkClass} onClick={() => setMenuOpen(false)}>My Committee</NavLink>
          <NavLink to="/results" className={linkClass} onClick={() => setMenuOpen(false)}>Class Results</NavLink>
          <NavLink to="/school-round" className={linkClass} onClick={() => setMenuOpen(false)}>School Round</NavLink>
        </nav>
        <div className="topbar-user">
          <span><b>{auth.fullName}</b> ({auth.role})</span>
          <button type="button" onClick={logout}>Log out</button>
        </div>
      </div>
    </header>
  );
}

export default function App() {
  const { pathname } = useLocation();
  return (
    <>
      <TopBar />
      <RouteErrorBoundary resetKey={pathname}>
        <Suspense fallback={<LoadingState />}>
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
        </Suspense>
      </RouteErrorBoundary>
    </>
  );
}
