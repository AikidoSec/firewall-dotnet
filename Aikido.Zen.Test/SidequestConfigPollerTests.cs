using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Sidequest;
using Moq;

namespace Aikido.Zen.Test
{
    public class SidequestConfigPollerTests
    {
        [Test]
        public async Task PeriodicPollRecoversAfterFailureAndCancelsAnOngoingFetch()
        {
            using var stop = new CancellationTokenSource();
            var fetching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var state = new SidequestState();
            var api = new Mock<IRuntimeAPIClient>(MockBehavior.Strict);
            int calls = 0;
            api.Setup(x => x.GetSidequestConfig("token", It.IsAny<CancellationToken>()))
                .Returns<string, CancellationToken>(async (_, cancellation) =>
                {
                    switch (++calls)
                    {
                        case 1:
                            throw new HttpRequestException();
                        case 2:
                            return new SidequestConfig
                            {
                                Enabled = true, UpdatedAt = 123, SidequestIPs = new[] { "192.0.2.1" },
                                ResponseTimeoutMs = 10, MaxBodySizeBytes = 100, MaxInflightRequests = 1
                            };
                        default:
                            fetching.SetResult();
                            await Task.Delay(Timeout.Infinite, cancellation);
                            return null!;
                    }
                });

            var poller = new SidequestConfigPoller(api.Object, state, TimeSpan.FromMilliseconds(20), TimeSpan.Zero);
            var running = poller.RunAsync("token", stop.Token);
            try
            {
                await fetching.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(state.GetSettingsForIp("192.0.2.1"), Is.Not.Null);
            }
            finally
            {
                stop.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Assert.That(calls, Is.EqualTo(3));
        }

        [Test]
        public async Task ConfigEventsWakeThePollerAndCoalesceWhileAFetchIsInProgress()
        {
            using var stop = new CancellationTokenSource();
            var first = new TaskCompletionSource<SidequestConfig>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var api = new Mock<IRuntimeAPIClient>();
            api.SetupSequence(x => x.GetSidequestConfig("token", It.IsAny<CancellationToken>()))
                .Returns(first.Task)
                .Returns(() => { second.SetResult(); return Task.FromResult<SidequestConfig>(null!); });

            var poller = new SidequestConfigPoller(api.Object, new SidequestState(), TimeSpan.FromMinutes(1), TimeSpan.Zero);
            var running = poller.RunAsync("token", stop.Token);
            try
            {
                poller.OnConfigUpdated();
                poller.OnConfigUpdated();
                first.SetResult(null!);
                await second.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                stop.Cancel();
                await running.WaitAsync(TimeSpan.FromSeconds(5));
            }
            api.Verify(x => x.GetSidequestConfig("token", It.IsAny<CancellationToken>()), Times.Exactly(2));
        }
    }
}
