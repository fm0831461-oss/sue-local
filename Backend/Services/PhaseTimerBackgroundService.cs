using Microsoft.AspNetCore.SignalR;
using SchoolElections.Hubs;

namespace SchoolElections.Services;

// Every few seconds: warn classes whose voting is about to end, and close voting once the deadline (+ grace) has passed.
public class PhaseTimerBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<VotingHub> _hub;
    private readonly IConfiguration _config;

    private readonly Dictionary<long, DateTime> _warned = new();
    private readonly Dictionary<long, DateTime> _closingNow = new();

    public PhaseTimerBackgroundService(IServiceScopeFactory scopeFactory, IHubContext<VotingHub> hub, IConfiguration config)
    {
        _scopeFactory = scopeFactory;
        _hub = hub;
        _config = config;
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
                var electionId = await activeElection.GetActiveElectionIdAsync();

                try
                {
                    await scope.ServiceProvider.GetRequiredService<ISchoolElectionService>().AutoCloseExpiredAsync(electionId);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.Error.WriteLine($"School round auto-close failed: {ex.Message}");
                }

                var classes = scope.ServiceProvider.GetRequiredService<IClassElectionService>();
                var now = DateTime.UtcNow;

                foreach (var (classId, deadline) in await classes.GetVotingDeadlinesAsync(electionId))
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
                        await classes.CloseVotingIfStillOpenAsync(classId, electionId, deadline);
                        _warned.Remove(classId);
                        _closingNow.Remove(classId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"Phase timer error: {ex.Message}");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
