import { useMemo, useState } from 'react';
import { getSuperAdminAdmins, getSuperAdminOverview, getSuperAdminStudents } from '../api/superAdmin';
import useAsyncData from '../hooks/useAsyncData';
import { useCountUp } from '../hooks/useCountUp';
import RefreshButton from '../components/RefreshButton';
import { EmptyState, ErrorState, LoadingState } from '../components/PageState';
import { LockIcon } from '../components/icons';

const PAGE_SIZE = 15;
const EMPTY_USERS = { overview: null, admins: [], students: [] };

function StatCard({ label, value, tone }) {
  const animatedValue = useCountUp(value);
  return (
    <div className={`sa-stat ${tone || ''}`}>
      <div className="sa-stat-value">{animatedValue ?? '—'}</div>
      <div className="sa-stat-label">{label}</div>
    </div>
  );
}

export default function SuperAdminDashboard() {
  const { data, loading, error, reload: load } = useAsyncData(
    async () => {
      const [overview, admins, students] = await Promise.all([
        getSuperAdminOverview(),
        getSuperAdminAdmins(),
        getSuperAdminStudents(),
      ]);
      return { overview, admins, students };
    },
    { initialData: EMPTY_USERS },
  );
  const { overview, admins, students } = data;

  const [tab, setTab] = useState('students'); // 'students' | 'admins'
  const [search, setSearch] = useState('');
  const [classFilter, setClassFilter] = useState('all');
  const [statusFilter, setStatusFilter] = useState('all');
  const [page, setPage] = useState(1);

  const rows = useMemo(() => {
    const source = tab === 'students' ? students : admins;
    const q = search.trim().toLowerCase();
    return source.filter((u) => {
      if (q && !(u.fullName.toLowerCase().includes(q) || u.username.toLowerCase().includes(q))) return false;
      if (tab === 'students' && classFilter !== 'all' && String(u.classId) !== classFilter) return false;
      if (statusFilter === 'active' && !u.isActive) return false;
      if (statusFilter === 'inactive' && u.isActive) return false;
      return true;
    });
  }, [tab, students, admins, search, classFilter, statusFilter]);

  const totalPages = Math.max(1, Math.ceil(rows.length / PAGE_SIZE));
  const currentPage = Math.min(page, totalPages);
  const pageRows = rows.slice((currentPage - 1) * PAGE_SIZE, currentPage * PAGE_SIZE);

  if (loading) return <LoadingState message="Loading users..." variant="table" />;
  if (error && !overview) return <ErrorState message={error} onRefresh={load} />;

  return (
    <div className="page sa-page">
      <div className="sa-header">
        <div>
          <h1>Users</h1>
          <p className="sa-sub">All teachers and students. Students marked absent today show as Inactive.</p>
        </div>
        <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
          <span className="sa-readonly"><LockIcon className="ico" /> Read-only</span>
          <RefreshButton onRefresh={load} />
        </div>
      </div>

      <div className="sa-stats">
        <StatCard label="Teachers" value={overview?.totalAdmins} />
        <StatCard label="Students" value={overview?.totalStudents} />
        <StatCard label="Active students" value={overview?.activeStudents} tone="good" />
        <StatCard label="Inactive students" value={overview?.inactiveStudents} tone="muted" />
      </div>

      {overview?.studentsByClass?.length > 0 && (
        <div className="card sa-classes">
          <h3>Students per class</h3>
          <div className="sa-class-chips">
            {overview.studentsByClass.map((c) => (
              <span key={c.classId} className="sa-chip">
                {c.className} <b>{c.studentCount}</b>
              </span>
            ))}
          </div>
        </div>
      )}

      <div className="sa-tabs">
        <button className={tab === 'students' ? 'sa-tab active' : 'sa-tab'} onClick={() => { setTab('students'); setPage(1); }}>
          Students ({students.length})
        </button>
        <button className={tab === 'admins' ? 'sa-tab active' : 'sa-tab'} onClick={() => { setTab('admins'); setPage(1); }}>
          Teachers ({admins.length})
        </button>
      </div>

      <div className="sa-filters">
        <input
          className="sa-input"
          placeholder="Search by name or username..."
          value={search}
          onChange={(e) => { setSearch(e.target.value); setPage(1); }}
        />
        {tab === 'students' && (
          <select className="sa-input" value={classFilter} onChange={(e) => { setClassFilter(e.target.value); setPage(1); }}>
            <option value="all">All classes</option>
            {overview?.studentsByClass?.map((c) => (
              <option key={c.classId} value={String(c.classId)}>{c.className}</option>
            ))}
          </select>
        )}
        <select className="sa-input" value={statusFilter} onChange={(e) => { setStatusFilter(e.target.value); setPage(1); }}>
          <option value="all">All statuses</option>
          <option value="active">Active</option>
          <option value="inactive">Inactive</option>
        </select>
      </div>

      <div className="card sa-table-card">
        <div className="sa-table-wrap">
          <table className="sa-table">
            <thead>
              <tr>
                <th>#</th>
                <th>Full name</th>
                <th>Username</th>
                {tab === 'students' && <th>Class</th>}
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {pageRows.length === 0 && (
                <tr>
                  <td colSpan={tab === 'students' ? 5 : 4} className="sa-empty">
                    <EmptyState
                      title="No results found."
                      hint="Try clearing your search text or adjusting the class and status filters."
                    />
                  </td>
                </tr>
              )}
              {pageRows.map((u, i) => (
                <tr key={u.userId}>
                  <td className="sa-num">{(currentPage - 1) * PAGE_SIZE + i + 1}</td>
                  <td className="sa-name">{u.fullName}</td>
                  <td>{u.username}</td>
                  {tab === 'students' && <td>{u.className || '—'}</td>}
                  <td>
                    <span className={`tag ${u.isActive ? 'available' : 'full'}`}>
                      {u.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="sa-pager">
          <span>{rows.length} result{rows.length === 1 ? '' : 's'}</span>
          <div>
            <button disabled={currentPage <= 1} onClick={() => setPage(currentPage - 1)}>‹ Prev</button>
            <span className="sa-page-num">{currentPage} / {totalPages}</span>
            <button disabled={currentPage >= totalPages} onClick={() => setPage(currentPage + 1)}>Next ›</button>
          </div>
        </div>
      </div>
    </div>
  );
}
