import { getClassResults } from '../api/election';
import useAsyncData from '../hooks/useAsyncData';
import useAutoRefresh from '../hooks/useAutoRefresh';
import { EmptyState, ErrorState, LoadingState } from '../components/PageState';
import { SparklesIcon, UsersIcon, TrophyIcon } from '../components/icons';

export default function WinnersPage() {
  const { data, loading, error, reload: loadResults } = useAsyncData(getClassResults);
  const announced = Boolean(data?.announced);
  const winners = data?.winners || [];

  // Waiting for the announcement: check again every 5 seconds (while the tab is visible) until the winners appear.
  // Keep polling while an error is shown, so a temporary failure recovers by itself.
  useAutoRefresh(loadResults, 5000, !loading && !announced);

  if (loading) return <LoadingState message="Loading results..." variant="cards" />;
  if (error) return <ErrorState title="Results" message={error} onRefresh={loadResults} />;

  if (!announced) {
    return (
      <div className="page">
        <h1>Results</h1>
        <div className="card">
          <EmptyState
            icon={<TrophyIcon />}
            title="Results not announced yet"
            hint="The results for your class haven't been announced yet. Check back after the admin closes voting."
          />
        </div>
      </div>
    );
  }

  return (
    <div className="page">
      <div className="section-head">
        <h1 style={{ margin: 0 }}><SparklesIcon className="ico win" /> Results are in!</h1>
        <span className="level-badge class"><UsersIcon className="ico" /> Class level</span>
      </div>
      <p className="section-sub">These are the winners of your class. School-wide winners appear in the School Round tab.</p>
      <div className="winners-grid">
        {winners.map((w) => (
          <div key={w.committeeName} className="winner-card">
            <div className="winner-trophy"><TrophyIcon /></div>
            <div className="winner-committee">{w.committeeName}</div>
            <div className="winner-name">{w.winnerName}</div>
          </div>
        ))}
      </div>
    </div>
  );
}
