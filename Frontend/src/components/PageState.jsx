import PageHeader from './PageHeader';
import RefreshButton from './RefreshButton';

export function LoadingState({ message = 'Loading...', pageClass = 'page', variant = 'list' }) {
  return (
    <div className={pageClass} role="status" aria-busy="true" aria-label={message}>
      <span className="sr-only">{message}</span>
      <div className="skeleton-head">
        <div className="skeleton skeleton-title" />
        <div className="skeleton skeleton-sub" />
      </div>

      {variant === 'dashboard' && (
        <>
          <div className="kpi-grid">
            {[0, 1, 2, 3].map((i) => (
              <div key={i} className="kpi skeleton-kpi">
                <div className="skeleton skeleton-avatar" />
                <div className="skeleton-col">
                  <div className="skeleton skeleton-num" />
                  <div className="skeleton skeleton-line short" />
                </div>
              </div>
            ))}
          </div>
          <div className="admin-grid two">
            <div className="panel"><div className="skeleton skeleton-block" /></div>
            <div className="panel"><div className="skeleton skeleton-block" /></div>
          </div>
        </>
      )}

      {variant === 'cards' && (
        <div className="card-grid">
          {[0, 1, 2, 3, 4, 5].map((i) => (
            <div key={i} className="card">
              <div className="skeleton skeleton-line mid" />
              <div className="skeleton skeleton-line" />
              <div className="skeleton skeleton-line short" />
            </div>
          ))}
        </div>
      )}

      {variant === 'table' && (
        <>
          <div className="sa-stats">
            {[0, 1, 2, 3].map((i) => (
              <div key={i} className="sa-stat">
                <div className="skeleton skeleton-num" />
                <div className="skeleton skeleton-line short" />
              </div>
            ))}
          </div>
          <div className="card">
            {[0, 1, 2, 3, 4, 5].map((i) => (
              <div key={i} className="skeleton skeleton-row" />
            ))}
          </div>
        </>
      )}

      {variant === 'list' && (
        <div className="card">
          <div className="skeleton skeleton-line mid" />
          <div className="skeleton skeleton-line" />
          <div className="skeleton skeleton-line" />
          <div className="skeleton skeleton-line short" />
        </div>
      )}
    </div>
  );
}

export function EmptyState({ icon, title, hint, action }) {
  return (
    <div className="empty-state">
      {icon && <div className="empty-state-icon" aria-hidden="true">{icon}</div>}
      {title && <p className="empty-state-title">{title}</p>}
      {hint && <p className="empty-state-hint">{hint}</p>}
      {action && <div className="empty-state-action">{action}</div>}
    </div>
  );
}

export function ErrorState({ message, onRefresh, title, pageClass = 'page', refreshLabel }) {
  if (title) {
    return (
      <div className={pageClass}>
        <PageHeader title={title} onRefresh={onRefresh} />
        <div className="card">
          <p className="error">{message}</p>
        </div>
      </div>
    );
  }
  return (
    <div className={pageClass}>
      <p className="error">{message}</p>
      {onRefresh && <RefreshButton onRefresh={onRefresh} label={refreshLabel} />}
    </div>
  );
}
