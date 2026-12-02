import { useEffect, useRef, useState } from 'react';
import { Navigate, NavLink, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import RouteErrorBoundary from './RouteErrorBoundary';
import {
  ChevronsLeftIcon,
  ChevronsRightIcon,
  ClassesIcon,
  CommitteesIcon,
  DashboardIcon,
  LogoutIcon,
  MenuIcon,
  SchoolIcon,
  TrophyIcon,
  UsersIcon,
} from './icons';

const COLLAPSE_KEY = 'sidebar_collapsed';

const NAV = [
  { to: '/admin', label: 'Dashboard', Icon: DashboardIcon, end: true },
  { to: '/admin/committees', label: 'Committees', Icon: CommitteesIcon },
  { to: '/admin/winners', label: 'Winners', Icon: TrophyIcon },
  { to: '/admin/school-round', label: 'School round', Icon: SchoolIcon },
];

const SUPER_ONLY_NAV = [
  { to: '/admin/classes', label: 'Classes', Icon: ClassesIcon, matchPrefix: '/admin/class' },
  { to: '/admin/users', label: 'Users', Icon: UsersIcon },
];

const MOBILE_DRAWER_QUERY = '(max-width: 900px)';
const DRAWER_FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

export default function AdminLayout() {
  const { auth, logout } = useAuth();
  const [open, setOpen] = useState(false);
  const wasOpenRef = useRef(false);
  const burgerRef = useRef(null);
  const sidebarRef = useRef(null);
  const [collapsed, setCollapsed] = useState(() => {
    try { return localStorage.getItem(COLLAPSE_KEY) === '1'; } catch { return false; }
  });
  const toggleCollapsed = () => {
    setCollapsed((prev) => {
      const next = !prev;
      try { localStorage.setItem(COLLAPSE_KEY, next ? '1' : '0'); } catch { /* ignore */ }
      return next;
    });
  };
  const { pathname } = useLocation();

  // Below this width (same as the styles.css breakpoint) the sidebar is an off-canvas drawer.
  const [isMobile, setIsMobile] = useState(() => window.matchMedia(MOBILE_DRAWER_QUERY).matches);
  useEffect(() => {
    const mql = window.matchMedia(MOBILE_DRAWER_QUERY);
    const onChange = () => setIsMobile(mql.matches);
    onChange();
    mql.addEventListener('change', onChange);
    return () => mql.removeEventListener('change', onChange);
  }, []);

  // The drawer only exists below the breakpoint: crossing to desktop closes it, so it is closed if the window
  // shrinks again, and nothing below (Tab trap, scroll lock, backdrop) stays active on the desktop sidebar.
  useEffect(() => {
    if (!isMobile) setOpen(false);
  }, [isMobile]);
  const drawerOpen = isMobile && open;

  // A closed mobile drawer is only moved off-screen, so take it out of the tab order and the accessibility tree.
  const drawerHidden = isMobile && !open;
  useEffect(() => {
    const aside = sidebarRef.current;
    if (!aside) return;
    if (drawerHidden) {
      aside.setAttribute('inert', '');
      aside.setAttribute('aria-hidden', 'true');
    } else {
      aside.removeAttribute('inert');
      aside.removeAttribute('aria-hidden');
    }
  }, [drawerHidden]);

  // Close mobile drawer automatically on route changes.
  useEffect(() => {
    setOpen(false);
  }, [pathname]);

  // Escape-to-close, body scroll lock, and focus movement into/out of mobile drawer.
  useEffect(() => {
    if (drawerOpen) {
      wasOpenRef.current = true;
      const prevOverflow = document.body.style.overflow;
      document.body.style.overflow = 'hidden';

      const focusTarget = sidebarRef.current?.querySelector('.drawer-close-btn, .admin-nav-link');
      const raf = requestAnimationFrame(() => focusTarget?.focus());

      const onKeyDown = (e) => {
        if (e.key === 'Escape') {
          setOpen(false);
          return;
        }
        // Keep Tab focus inside the open drawer.
        if (e.key === 'Tab') {
          const aside = sidebarRef.current;
          if (!aside) return;
          const focusables = Array.from(aside.querySelectorAll(DRAWER_FOCUSABLE))
            .filter((el) => el.offsetParent !== null);
          if (focusables.length === 0) return;
          const first = focusables[0];
          const last = focusables[focusables.length - 1];
          const active = document.activeElement;
          if (e.shiftKey && (active === first || !aside.contains(active))) {
            e.preventDefault();
            last.focus();
          } else if (!e.shiftKey && (active === last || !aside.contains(active))) {
            e.preventDefault();
            first.focus();
          }
        }
      };
      window.addEventListener('keydown', onKeyDown);

      return () => {
        cancelAnimationFrame(raf);
        document.body.style.overflow = prevOverflow;
        window.removeEventListener('keydown', onKeyDown);
      };
    }

    if (wasOpenRef.current) {
      wasOpenRef.current = false;
      burgerRef.current?.focus();
    }
    return undefined;
  }, [drawerOpen]);

  const isSuper = auth?.role === 'SuperAdmin';
  const nav = isSuper
    ? [NAV[0], SUPER_ONLY_NAV[0], ...NAV.slice(1), SUPER_ONLY_NAV[1]]
    : [
        { to: `/admin/class/${auth?.adminClassId}`, label: 'My Class', Icon: ClassesIcon, matchPrefix: '/admin/class' },
        ...NAV,
      ];

  const isActive = (item) => {
    if (item.end) return pathname === item.to;
    if (item.matchPrefix) return pathname.startsWith(item.matchPrefix);
    return pathname.startsWith(item.to);
  };

  if (!isSuper && !auth?.adminClassId) {
    return <Navigate to="/login" replace />;   // a teacher without a class can't use the panel
  }

  return (
    <div className="admin-shell">
      <div className="admin-mobilebar">
        <button
          ref={burgerRef}
          type="button"
          className="burger"
          onClick={() => setOpen((prev) => !prev)}
          aria-expanded={open}
          aria-controls="admin-sidebar"
          aria-label={open ? 'Close menu' : 'Open menu'}
        >
          <MenuIcon width={20} height={20} />
        </button>
        <span className="admin-mobilebar-title">
          <img src="/schoolLogo.jpg" alt="" width={30} height={30} />
          SUE
        </span>
      </div>

      {drawerOpen && <div className="admin-backdrop" onClick={() => setOpen(false)} aria-hidden="true" />}

      <aside
        id="admin-sidebar"
        ref={sidebarRef}
        className={`admin-sidebar ${drawerOpen ? 'open' : ''} ${collapsed ? 'collapsed' : ''}`}
      >
        <div className="admin-brand">
          <div className="admin-brand-main">
            <span className="admin-brand-logo"><img src="/schoolLogo.jpg" alt="School logo" width={32} height={32} /></span>
            <div className="admin-brand-text">
              <span className="admin-brand-title">SUE</span>
              <span className="admin-brand-sub">{isSuper ? 'Admin panel' : 'Teacher panel'}</span>
            </div>
          </div>
          <button
            type="button"
            className="drawer-close-btn"
            onClick={() => setOpen(false)}
            aria-label="Close navigation menu"
          >
            &times;
          </button>
          <button
            type="button"
            className="sidebar-collapse-btn"
            onClick={toggleCollapsed}
            aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
            title={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
          >
            {collapsed ? <ChevronsRightIcon width={18} height={18} /> : <ChevronsLeftIcon width={18} height={18} />}
          </button>
        </div>

        <nav className="admin-nav" aria-label="Admin navigation">
          <div className="nav-section-label">Menu</div>
          {nav.map(({ Icon, ...item }) => (
            <NavLink
              key={item.to}
              to={item.to}
              end={item.end}
              title={item.label}
              aria-label={collapsed ? item.label : undefined}
              onClick={() => setOpen(false)}
              className={isActive(item) ? 'admin-nav-link active' : 'admin-nav-link'}
            >
              <span className="admin-nav-icon" aria-hidden="true"><Icon /></span>
              <span className="admin-nav-text">{item.label}</span>
            </NavLink>
          ))}
        </nav>

        <div className="admin-scope">
          {isSuper ? (
            <div className="admin-scope-line"><SchoolIcon className="ico" /> School round &amp; election admin</div>
          ) : (
            <>
              <div className="admin-scope-label">You manage</div>
              <div className="admin-scope-class">{auth.adminClassName}</div>
            </>
          )}
        </div>

        <div className="admin-user">
          <div className="admin-user-avatar">{(auth?.fullName || 'A').trim().charAt(0).toUpperCase()}</div>
          <div className="admin-user-info">
            <div className="admin-user-name">{auth?.fullName}</div>
            <div className="admin-user-role">{isSuper ? 'Admin' : 'Teacher'}</div>
          </div>
          <button type="button" className="admin-logout" onClick={logout} title="Log out" aria-label="Log out">
            <LogoutIcon aria-hidden="true" />
          </button>
        </div>
      </aside>

      <main className="admin-main">
        {/* Keeps the sidebar usable when one admin page fails to load. */}
        <RouteErrorBoundary resetKey={pathname}>
          <Outlet />
        </RouteErrorBoundary>
      </main>
    </div>
  );
}
