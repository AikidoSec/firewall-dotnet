using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;

namespace Aikido.Zen.Core.Sidequest
{
    internal sealed class SidequestService
    {
        private readonly IRuntimeAPIClient _runtimeApi;
        private readonly CancellationToken _shutdown;
        private readonly SemaphoreSlim _refreshRequested = new SemaphoreSlim(0, 1);
        private readonly TimeSpan _pollInterval;
        private readonly TimeSpan _eventThrottle;
        private readonly Stopwatch _sinceLastEventRefresh = new Stopwatch();
        private readonly SidequestState _state;
        private readonly object _lock = new object();
        private Task _pollingTask;

        internal SidequestService(IRuntimeAPIClient api, SidequestState state, CancellationToken shutdown,
            TimeSpan? pollInterval = null, TimeSpan? eventThrottle = null)
        {
            _runtimeApi = api;
            _state = state;
            _shutdown = shutdown;
            _pollInterval = pollInterval ?? TimeSpan.FromMinutes(1);
            _eventThrottle = eventThrottle ?? TimeSpan.FromSeconds(9);
        }

        internal void Start(string token)
        {
            lock (_lock)
            {
                if (_pollingTask != null || _shutdown.IsCancellationRequested)
                {
                    return;
                }

                _sinceLastEventRefresh.Start();
                _pollingTask = Task.Run(() => PollAsync(token));
            }
        }

        internal Task Completion
        {
            get
            {
                lock (_lock)
                {
                    return _pollingTask ?? Task.CompletedTask;
                }
            }
        }

        internal void OnConfigUpdated()
        {
            lock (_lock)
            {
                if (_sinceLastEventRefresh.Elapsed < _eventThrottle || _refreshRequested.CurrentCount > 0)
                {
                    return;
                }

                _sinceLastEventRefresh.Restart();
                _refreshRequested.Release();
            }
        }

        private async Task PollAsync(string token)
        {
            var sincePeriodicRefresh = Stopwatch.StartNew();
            try
            {
                while (!_shutdown.IsCancellationRequested)
                {
                    await RefreshAsync(token).ConfigureAwait(false);

                    // Realtime refreshes must not postpone the periodic snapshot.
                    var remaining = _pollInterval - sincePeriodicRefresh.Elapsed;
                    if (remaining <= TimeSpan.Zero ||
                        !await _refreshRequested.WaitAsync(remaining, _shutdown).ConfigureAwait(false))
                    {
                        sincePeriodicRefresh.Restart();
                    }
                }
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
            {
            }
        }

        private async Task RefreshAsync(string token)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    var config = await _runtimeApi.GetSidequestConfig(token, timeout.Token).ConfigureAwait(false);
                    _state.ApplyConfig(config);
                }
                catch (Exception ex)
                {
                    if (!_shutdown.IsCancellationRequested)
                    {
                        LogHelper.DebugLog(Agent.Logger, ex, "Failed to fetch Sidequest configuration");
                    }
                }
            }
        }
    }
}
