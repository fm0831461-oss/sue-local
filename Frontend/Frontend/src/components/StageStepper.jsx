const STEPS = [
  { key: 'Secretary', label: 'Secretary' },
  { key: 'Assistant', label: 'Assistant Secretary' },
  { key: 'Committees', label: 'Committees' },
];

// Shows the 3 steps of the class election: Secretary -> Assistant Secretary -> Committees.
export default function StageStepper({ stage }) {
  const current = Math.max(0, STEPS.findIndex((s) => s.key === stage));
  return (
    <ol className="stage-stepper" aria-label="Election steps">
      {STEPS.map((s, i) => (
        <li
          key={s.key}
          className={i < current ? 'done' : i === current ? 'current' : ''}
          aria-current={i === current ? 'step' : undefined}
        >
          <span className="stage-dot">{i < current ? '\u2713' : i + 1}</span>
          <span className="stage-name">{s.label}</span>
        </li>
      ))}
    </ol>
  );
}
