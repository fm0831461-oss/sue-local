import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { getErrorMessage } from '../api/client';
import { validateLoginCredentials } from '../utils/validation';
import { ArrowRightIcon, LockIcon, MailIcon } from '../components/icons';

const DEMO_PASSWORD = 'Pass@123';

const TEACHER_ACCOUNTS = [
  { email: 'teacher@sue.local', label: 'S1' },
  { email: 'teacher2@sue.local', label: 'S2' },
  { email: 'teacher3@sue.local', label: 'S3' },
];

const CLASS_SIZES = { 1: 34, 2: 34, 3: 33 };

const studentAccountsForClass = (classNo) =>
  Array.from({ length: CLASS_SIZES[classNo] }, (_, i) => ({
    email: `student${i + 1}s${classNo}@sue.local`,
    label: String(i + 1).padStart(2, '0'),
  }));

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

  const fillAccount = (value) => {
    setEmail(value);
    setPassword(DEMO_PASSWORD);
    setError('');
  };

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

        <div className="login-guide">
          <div className="login-guide-header">
            <span className="login-guide-title">Demo accounts</span>
            <button type="button" className="login-guide-password" onClick={() => setPassword(DEMO_PASSWORD)}>
              Password / الباسورد: <code>{DEMO_PASSWORD}</code>
            </button>
          </div>
          <p className="login-guide-subtitle">
            Click any email below to fill it in (password is filled automatically).
            <br />
            اضغط على أي إيميل في الأسفل لتعبئته هو والباسورد تلقائيًا.
          </p>

          <div className="login-guide-section">
            <div className="login-guide-label">Students — <code>student&lt;No&gt;s&lt;Class&gt;@sue.local</code></div>
            <div className="login-guide-chips">
              {[1, 2, 3].map((classNo) => (
                <button
                  key={classNo}
                  type="button"
                  className="login-guide-chip"
                  onClick={() => fillAccount(`student1s${classNo}@sue.local`)}
                >
                  S{classNo}: student1s{classNo}@sue.local
                </button>
              ))}
            </div>
          </div>

          <div className="login-guide-section">
            <div className="login-guide-label">Class teachers</div>
            <div className="login-guide-chips">
              {TEACHER_ACCOUNTS.map((account) => (
                <button
                  key={account.email}
                  type="button"
                  className="login-guide-chip"
                  onClick={() => fillAccount(account.email)}
                >
                  {account.label}: {account.email}
                </button>
              ))}
            </div>
          </div>

          <div className="login-guide-section">
            <div className="login-guide-label">School admin</div>
            <div className="login-guide-chips">
              <button type="button" className="login-guide-chip" onClick={() => fillAccount('admin@sue.local')}>
                admin@sue.local
              </button>
            </div>
          </div>

          <details className="login-guide-more">
            <summary>Show all 101 student accounts</summary>
            <div className="login-guide-classes">
              {[1, 2, 3].map((classNo) => (
                <div key={classNo} className="login-guide-class">
                  <div className="login-guide-class-title">Class S{classNo} ({CLASS_SIZES[classNo]} students)</div>
                  <div className="login-guide-grid">
                    {studentAccountsForClass(classNo).map((account) => (
                      <button
                        key={account.email}
                        type="button"
                        className="login-guide-mini-chip"
                        title={account.email}
                        onClick={() => fillAccount(account.email)}
                      >
                        {account.label}
                      </button>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          </details>

          <p className="login-guide-note">
            Use the number of your row in your class (1–34 for S1/S2, 1–33 for S3) with the password above.
            <br />
            ايميل الطالب = student + رقمه في الفصل + s + رقم الفصل (مثال: student15s2@sue.local)
            <br />
            لو ظهرت رسالة إن الحساب غير مفعل، تواصل مع مدرس الفصل عشان يفعّله.
          </p>
        </div>
      </div>
    </div>
  );
}
