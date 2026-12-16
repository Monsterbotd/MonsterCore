using MonsterCore.Networking.Tcp;

namespace MonsterCore.Core.Hosting;

public readonly record struct DashboardSnapshot(
    int Servers, int Running, long Clients, long Capacity, int AtCapacity,
    int PendingRestarts, int FailedStarts, TrafficTotals Totals);

public sealed class TrafficMeter
{
    private TrafficTotals _previous;
    private double _lastTime;

    public (double Received, double Sent) Sample(TrafficTotals totals, double seconds)
    {
        double elapsed = seconds - _lastTime;
        if (elapsed <= 0) return default;
        var before = _previous;
        _previous = totals;
        _lastTime = seconds;
        return (Math.Max(0, totals.Received - before.Received) / elapsed,
            Math.Max(0, totals.Sent - before.Sent) / elapsed);
    }
}
