import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { getErrorMessage } from '../api/client';
import { validateLoginCredentials } from '../utils/validation';
import { ArrowRightIcon, LockIcon, MailIcon } from '../components/icons';

export default function LoginPage() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [searchParams] = useSearchParams();
  const [error, setError] = useState(
    searchParams.get('inactive') ? 'Your account is inactive. Please contact your class teacher.' : ''
  );
  const [loading, setLoading] = useState(false);

  const { login } = useAuth();
  const navigate = useNavigate();

  const handleSubmit = async (e) => {
    e.preventDefault();
    const validationError = validateLoginCredentials(email, password);
    if (validationError) {
      setError(validationError);
      return;
    }
    setError('');
    setLoading(true);

    try {
      const role = await login(email, password);

      if (role === 'SuperAdmin') {
        navigate('/admin');
      } else if (role === 'Admin') {
        const classId = localStorage.getItem('adminClassId');
        navigate(classId ? `/admin/class/${classId}` : '/admin');
      } else {
        navigate('/nominate');
      }
    } catch (err) {
      if (err.response?.status === 401 || err.response?.status === 403 || err.response?.status === 429) {
        setError(getErrorMessage(err) || 'Invalid email or password.');
      } else if (!err.response) {
        setError('Could not reach the server. Please try again.');
      } else {
        setError(getErrorMessage(err) || 'Something went wrong. Please try again.');
      }
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="login-container">
      <div className="login-card">
        <div className="brand-section">
          <div className="brand-logo">
            <img src="/schoolLogo.jpg" alt="School logo" width={66} height={66} />
          </div>
          <h1>SUE</h1>
          <p>Student Union Election — Sign in to continue</p>
        </div>

        {error && <div className="error-toast">{error}</div>}

        <form onSubmit={handleSubmit}>
          <div className="input-group">
            <label className="input-label" htmlFor="email">Email</label>
            <div className="input-wrapper">
              <input
                id="email"
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                placeholder="you@example.com"
                required
              />
              <span className="input-icon"><MailIcon width={18} height={18} /></span>
            </div>
          </div>

          <div className="input-group">
            <label className="input-label" htmlFor="password">Password</label>
            <div className="input-wrapper">
              <input
                id="password"
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                placeholder="Enter your password"
                required
              />
              <span className="input-icon"><LockIcon width={18} height={18} /></span>
            </div>
          </div>

          <button type="submit" className="sign-in-btn" disabled={loading}>
            {loading ? 'Signing in...' : <>Sign in <ArrowRightIcon width={18} height={18} /></>}
          </button>
        </form>
      </div>
    </div>
  );
}
