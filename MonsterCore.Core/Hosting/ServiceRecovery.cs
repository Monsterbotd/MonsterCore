using Microsoft.Extensions.Logging;

namespace MonsterCore.Core.Hosting;

// Owned by TcpProfiles on its lifecycle thread. No independent retry task can
// outlive a service, race Stop All, or wake up after the application closes.
public sealed class ServiceRecovery
{
    private long _since;
    private bool _monitoring;
    private ServerSettings? _retry;
    internal ServerSettings? PendingSettings => _retry;
    public bool Waiting => _retry != null;
    public int AttemptsUsed { get; private set; }
    public bool Exhausted { get; private set; }
    public int SecondsRemaining { get; private set; }

    internal void Reset()
    {
        _retry = null;
        AttemptsUsed = SecondsRemaining = 0;
        _monitoring = Exhausted = false;
    }

    internal void Started(TimeProvider clock)
    {
        _retry = null;
        _monitoring = true;
        _since = clock.GetTimestamp();
        SecondsRemaining = 0;
    }

    internal void Schedule(TcpProfile profile, ServerSettings settings, Exception error, TimeProvider clock)
    {
        _monitoring = false;
        _retry = null;
        profile.StartError = error.Message;
        profile.Logger.LogError(error, "Service {Name} failed: {Reason}", profile.Store.Current.Name, error.Message);
        if (profile.Store.Current.Recovery is not { } policy || error is InvalidDataException) return;
        if (AttemptsUsed >= policy.Attempts)
        {
            Exhausted = true;
            profile.Logger.LogError("Recovery stopped after {Attempts} attempts. Start the service manually to try again.", AttemptsUsed);
            return;
        }
        _retry = settings;
        _since = clock.GetTimestamp();
        SecondsRemaining = policy.DelaySeconds;
        profile.Logger.LogWarning("Recovery attempt {Attempt} of {Limit} scheduled in {Seconds}s",
            AttemptsUsed + 1, policy.Attempts, SecondsRemaining);
    }

    internal bool Due(TimeProvider clock, TcpProfile profile)
    {
        if (_monitoring && AttemptsUsed > 0 && clock.GetElapsedTime(_since) >= TimeSpan.FromMinutes(5))
        {
            AttemptsUsed = 0;
            profile.Logger.LogInformation("Recovery limit reset after five minutes of stable operation");
        }
        if (!Waiting || profile.Store.Current.Recovery is not { } policy) return false;
        SecondsRemaining = Math.Max(0, (int)Math.Ceiling(policy.DelaySeconds - clock.GetElapsedTime(_since).TotalSeconds));
        return SecondsRemaining == 0;
    }

    internal ServerSettings TakeRetry()
    {
        var settings = _retry ?? throw new InvalidOperationException("No recovery pending.");
        _retry = null;
        AttemptsUsed++;
        return settings;
    }
}
