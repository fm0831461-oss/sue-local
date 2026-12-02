import { useCountUp } from '../hooks/useCountUp';

export default function StatCard({ icon, label, value, hint, tone }) {
  const animatedValue = useCountUp(value);

  return (
    <div className={`kpi ${tone || ''}`}>
      <div className="kpi-icon">{icon}</div>
      <div>
        <div className="kpi-value">{animatedValue}</div>
        <div className="kpi-label">{label}</div>
        {hint && <div className="kpi-hint">{hint}</div>}
      </div>
    </div>
  );
}
