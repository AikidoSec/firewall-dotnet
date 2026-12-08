using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;

namespace Aikido.Zen.Core.Sidequest
{
    internal sealed class SidequestConfigPoller
    {
        private readonly SemaphoreSlim _refreshRequested = new SemaphoreSlim(0, 1);
        private readonly TimeSpan _pollInterval;
        private readonly TimeSpan _eventThrottle;
        private readonly Stopwatch _sinceLastEventRefresh = new Stopwatch();
        private readonly IRuntimeAPIClient _api;
        private readonly SidequestState _state;

        internal SidequestConfigPoller(IRuntimeAPIClient api, SidequestState state,
            TimeSpan pollInterval, TimeSpan eventThrottle)
        {
            _api = api;
            _state = state;
            _pollInterval = pollInterval;
            _eventThrottle = eventThrottle;
        }

        internal void OnConfigUpdated()
        {
            lock (_sinceLastEventRefresh)
            {
                if (_sinceLastEventRefresh.Elapsed < _eventThrottle || _refreshRequested.CurrentCount > 0)
                {
                    return;
                }

                _sinceLastEventRefresh.Restart();
                _refreshRequested.Release();
            }
        }

        internal async Task RunAsync(string token, CancellationToken cancellationToken)
        {
            lock (_sinceLastEventRefresh)
            {
                _sinceLastEventRefresh.Restart();
            }

            var sincePeriodicRefresh = Stopwatch.StartNew();
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    await RefreshAsync(token, cancellationToken).ConfigureAwait(false);

                    // Realtime refreshes must not postpone the periodic snapshot.
                    var remaining = _pollInterval - sincePeriodicRefresh.Elapsed;
                    if (remaining <= TimeSpan.Zero ||
                        !await _refreshRequested.WaitAsync(remaining, cancellationToken).ConfigureAwait(false))
                    {
                        sincePeriodicRefresh.Restart();
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }

        private async Task RefreshAsync(string token, CancellationToken cancellationToken)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                try
                {
                    var config = await _api.GetSidequestConfig(token, timeout.Token).ConfigureAwait(false);
                    _state.ApplyConfig(config);
                }
                catch (Exception ex)
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        LogHelper.DebugLog(Agent.Logger, ex, "Failed to fetch Sidequest configuration");
                    }
                }
            }
        }
    }
}
