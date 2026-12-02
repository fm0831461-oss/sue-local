using Microsoft.AspNetCore.SignalR;
using SchoolElections.Hubs;

namespace SchoolElections.Services;

// Every few seconds: warn classes whose voting is about to end, and close voting once the deadline (+ grace) has passed.
public class PhaseTimerBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<VotingHub> _hub;
    private readonly IConfiguration _config;
    private readonly ILogger<PhaseTimerBackgroundService> _logger;

    private readonly Dictionary<long, DateTime> _warned = new();
    private readonly Dictionary<long, DateTime> _closingNow = new();

    public PhaseTimerBackgroundService(
        IServiceScopeFactory scopeFactory,
        IHubContext<VotingHub> hub,
        IConfiguration config,
        ILogger<PhaseTimerBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _hub = hub;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var warningMinutes = _config.GetValue<int?>("TimerSettings:VotingWarningMinutesBeforeClose") ?? 5;
        var graceSeconds = _config.GetValue<int?>("TimerSettings:ClosingGraceSeconds") ?? 60;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var activeElection = scope.ServiceProvider.GetRequiredService<IActiveElectionService>();
                var electionId = await activeElection.GetActiveElectionIdOrNullAsync();
                if (electionId == null)
                {
                    _warned.Clear();
                    _closingNow.Clear();
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                    continue;
                }

                try
                {
                    await scope.ServiceProvider.GetRequiredService<ISchoolElectionService>().AutoCloseExpiredAsync(electionId.Value);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "School round auto-close failed for election {ElectionId}", electionId.Value);
                }

                var classes = scope.ServiceProvider.GetRequiredService<IClassElectionService>();
                var now = DateTime.UtcNow;

                foreach (var (classId, deadline) in await classes.GetVotingDeadlinesAsync(electionId.Value))
                {
                    var minutesLeft = (deadline - now).TotalMinutes;

                    if (_warned.TryGetValue(classId, out var w) && w != deadline) _warned.Remove(classId);
                    if (_closingNow.TryGetValue(classId, out var c) && c != deadline) _closingNow.Remove(classId);

                    if (minutesLeft <= warningMinutes && minutesLeft > 0 && !_warned.ContainsKey(classId))
                    {
                        _warned[classId] = deadline;
                        var payload = new { classId, minutesLeft = warningMinutes };
                        await _hub.Clients.Group($"class-{classId}").SendAsync("VotingClosingSoon", payload, stoppingToken);
                        await _hub.Clients.Group("admins").SendAsync("VotingClosingSoonAdmin", payload, stoppingToken);
                    }

                    if (minutesLeft <= 0 && !_closingNow.ContainsKey(classId))
                    {
                        _closingNow[classId] = deadline;
                        await _hub.Clients.Group($"class-{classId}").SendAsync("VotingClosingNow", new { classId, graceSeconds }, stoppingToken);
                    }

                    if ((now - deadline).TotalSeconds >= graceSeconds)
                    {
                        try
                        {
                            await classes.CloseVotingIfStillOpenAsync(classId, electionId.Value, deadline);
                        }
                        catch (ElectionBusyException ex)
                        {
                            // The class is busy with another change: try again on the next tick, keep the other classes going.
                            _logger.LogWarning(ex, "Auto-close of class {ClassId} postponed: the class is busy", classId);
                            continue;
                        }
                        _warned.Remove(classId);
                        _closingNow.Remove(classId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Phase timer tick failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
