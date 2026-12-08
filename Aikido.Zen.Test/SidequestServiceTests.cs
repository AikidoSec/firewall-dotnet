using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Sidequest;
using Moq;

namespace Aikido.Zen.Test
{
    public class SidequestServiceTests
    {
        [Test]
        public async Task PeriodicPollRecoversAfterFailureAndCancelsAnOngoingFetch()
        {
            using var stop = new CancellationTokenSource();
            var fetching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
                            return new SidequestConfigResponse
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

            var sidequest = new SidequestService(api.Object, stop.Token, pollInterval: TimeSpan.FromMilliseconds(20));
            sidequest.Start("token");
            try
            {
                await fetching.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(sidequest.GetSettingsForIp("192.0.2.1"), Is.Not.Null);
                sidequest.ApplyIpChanges(new SidequestIpChanges
                {
                    UpdatedAt = 124, Added = new[] { "192.0.2.2" }, Removed = new[] { "192.0.2.1" }
                });
                Assert.That(sidequest.GetSettingsForIp("192.0.2.1"), Is.Null);
                Assert.That(sidequest.GetSettingsForIp("192.0.2.2").ResponseTimeoutMs, Is.EqualTo(10));
            }
            finally
            {
                stop.Cancel();
                await sidequest.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Assert.That(calls, Is.EqualTo(3));
        }

        [Test]
        public async Task ConfigEventsWakeThePollerAndCoalesceWhileAFetchIsInProgress()
        {
            using var stop = new CancellationTokenSource();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = new TaskCompletionSource<SidequestConfigResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var api = new Mock<IRuntimeAPIClient>();
            api.SetupSequence(x => x.GetSidequestConfig("token", It.IsAny<CancellationToken>()))
                .Returns(() => { started.SetResult(); return first.Task; })
                .Returns(() => { second.SetResult(); return Task.FromResult<SidequestConfigResponse>(null!); });

            var sidequest = new SidequestService(api.Object, stop.Token, eventThrottle: TimeSpan.Zero);
            sidequest.Start("token");
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                sidequest.OnConfigUpdated();
                sidequest.OnConfigUpdated();
                first.SetResult(null!);
                await second.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                stop.Cancel();
                first.TrySetCanceled();
                await sidequest.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }
            api.Verify(x => x.GetSidequestConfig("token", It.IsAny<CancellationToken>()), Times.Exactly(2));
        }

        [Test]
        public async Task StartAfterShutdownDoesNotPoll()
        {
            using var stop = new CancellationTokenSource();
            var api = new Mock<IRuntimeAPIClient>(MockBehavior.Strict);
            var sidequest = new SidequestService(api.Object, stop.Token);
            stop.Cancel();

            sidequest.Start("token");
            await sidequest.Completion.WaitAsync(TimeSpan.FromSeconds(5));

            api.VerifyNoOtherCalls();
        }
    }
}
