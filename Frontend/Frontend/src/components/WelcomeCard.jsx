import { useAuth } from '../context/AuthContext';

function getInitials(name) {
  if (!name || typeof name !== 'string') return 'U';
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return 'U';
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

const ROLE_LABELS = { SuperAdmin: 'Admin', Admin: 'Teacher', Student: 'Student' };
export default function WelcomeCard() {
  const { auth } = useAuth();
  if (!auth) return null;

  const roleLabel = ROLE_LABELS[auth.role] || auth.role;
  const now = new Date();
  const weekday = now.toLocaleDateString('en-US', { weekday: 'long' });
  const fullDate = now.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' });

  return (
    <div className="welcome-card">
      <div className="welcome-card-identity">
        <div className="welcome-card-avatar" aria-hidden="true">{getInitials(auth.fullName)}</div>
        <div className="welcome-card-text">
          <div className="welcome-card-title">
            <h2>Welcome, {auth.fullName}!</h2>
            <span className="welcome-card-role">{roleLabel}</span>
            {auth.role === 'Admin' && auth.adminClassName && (
              <span className="welcome-card-role class">{auth.adminClassName}</span>
            )}
          </div>
          <p>Welcome back — here's a live overview of SUE (Student Union Election).</p>
        </div>
      </div>

      <div className="welcome-card-date">
        <span className="welcome-card-date-label">{weekday}</span>
        <span className="welcome-card-date-value">{fullDate}</span>
      </div>
    </div>
  );
}
