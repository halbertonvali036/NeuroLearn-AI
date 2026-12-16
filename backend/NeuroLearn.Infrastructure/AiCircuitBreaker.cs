using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>Process-wide provider health. Only one probe can run after a cooldown.</summary>
public sealed class AiCircuitBreaker(TimeProvider clock)
{
    private readonly Dictionary<string, State> states = new(StringComparer.OrdinalIgnoreCase);

    public sealed record Health(string State, int ConsecutiveFailures, DateTimeOffset? RetryAt);

    public Health GetStatus(string provider)
    {
        lock (states)
        {
            if (!states.TryGetValue(provider, out var state)) return new("closed", 0, null);
            var open = state.Until > clock.GetUtcNow();
            return new(open ? "open" : state.Until.HasValue ? "half-open" : "closed",
                state.Failures, open ? state.Until : null);
        }
    }

    private sealed class State
    {
        internal int Failures;
        internal DateTimeOffset? Until;
        internal bool Probing;
        internal long Generation;
    }

    internal Lease? TryEnter(string provider, AiProviderOptions options)
    {
        lock (states)
        {
            if (!states.TryGetValue(provider, out var state)) states[provider] = state = new();
            if (state.Probing || state.Until > clock.GetUtcNow()) return null;
            state.Probing = state.Until.HasValue;
            var generation = state.Generation;
            var done = false;
            void Release(AiErrorKind? failure, bool abandoned)
            {
                lock (states)
                {
                    if (done || generation != state.Generation) return;
                    done = true;
                    state.Probing = false;
                    if (abandoned) return;
                    if (failure is null or AiErrorKind.InvalidRequest)
                    {
                        state.Failures = 0;
                        state.Until = null;
                        return;
                    }
                    if (++state.Failures >= Math.Clamp(options.CircuitBreakerFailureThreshold, 1, 100))
                    {
                        state.Until = clock.GetUtcNow().AddSeconds(Math.Clamp(options.CircuitBreakerCooldownSeconds, 1, 3600));
                        state.Generation++;
                    }
                }
            }
            return new Lease(Release);
        }
    }

    internal sealed class Lease(Action<AiErrorKind?, bool> release) : IDisposable
    {
        internal void Complete(AiErrorKind? failure) => release(failure, false);
        public void Dispose() => release(null, true);
    }
}
