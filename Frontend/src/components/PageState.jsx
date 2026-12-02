import PageHeader from './PageHeader';
import RefreshButton from './RefreshButton';

export function LoadingState({ message = 'Loading...', pageClass = 'page' }) {
  return (
    <div className={pageClass}>
      <p className="muted">{message}</p>
    </div>
  );
}

export function ErrorState({ message, onRefresh, title, pageClass = 'page' }) {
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
      {onRefresh && <RefreshButton onRefresh={onRefresh} />}
    </div>
  );
}
