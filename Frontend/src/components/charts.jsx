export function DonutChart({ value, total, size = 170, stroke = 18, label = 'Turnout' }) {
  const pct = total > 0 ? Math.round((value / total) * 100) : 0;
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;
  const dash = (pct / 100) * c;
  return (
    <div className="donut" style={{ width: size, height: size }}>
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`}>
        <circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="#f3dede" strokeWidth={stroke} />
        {dash > 0 && (
          <circle
            cx={size / 2}
            cy={size / 2}
            r={r}
            fill="none"
            stroke="var(--primary)"
            strokeWidth={stroke}
            strokeLinecap="round"
            strokeDasharray={`${dash} ${c - dash}`}
            transform={`rotate(-90 ${size / 2} ${size / 2})`}
            style={{ transition: 'stroke-dasharray 0.6s ease' }}
          />
        )}
      </svg>
      <div className="donut-center">
        <div className="donut-pct">{pct}%</div>
        <div className="donut-label">{label}</div>
      </div>
    </div>
  );
}
export function StackedBar({ segments }) {
  const total = segments.reduce((s, x) => s + x.value, 0);
  return (
    <div>
      <div className="stacked-bar">
        {total === 0 && <div className="stacked-empty" />}
        {segments.filter((s) => s.value > 0).map((s) => (
          <div
            key={s.label}
            className="stacked-seg"
            style={{ width: `${(s.value / total) * 100}%`, background: s.color }}
            title={`${s.label}: ${s.value}`}
          >
            {s.value}
          </div>
        ))}
      </div>
      <div className="legend">
        {segments.map((s) => (
          <span key={s.label} className="legend-item">
            <i style={{ background: s.color }} /> {s.label} <b>{s.value}</b>
          </span>
        ))}
      </div>
    </div>
  );
}
export function HBars({ rows, empty = 'No data yet.' }) {
  if (rows.length === 0) return <p className="muted">{empty}</p>;
  return (
    <div className="hbars">
      {rows.map((r) => {
        const pct = r.max > 0 ? Math.min(100, (r.value / r.max) * 100) : 0;
        return (
          <div key={r.label} className="hbar-row">
            <div className="hbar-label">{r.label}</div>
            <div className="hbar-track">
              <div className="hbar-fill" style={{ width: `${pct}%`, background: r.color || 'var(--primary)' }} />
            </div>
            <div className="hbar-right">{r.right ?? r.value}</div>
          </div>
        );
      })}
    </div>
  );
}
