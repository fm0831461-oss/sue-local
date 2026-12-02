import RefreshButton from './RefreshButton';

export default function PageHeader({ title, subtitle, onRefresh, action }) {
  return (
    <div className="admin-page-head">
      <div>
        <h1>{title}</h1>
        {subtitle && <p className="muted">{subtitle}</p>}
      </div>
      {action || (onRefresh ? <RefreshButton onRefresh={onRefresh} /> : null)}
    </div>
  );
}
