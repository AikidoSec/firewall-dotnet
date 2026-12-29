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
                            return new SidequestConfigResponse { SidequestIPs = Array.Empty<string>(), Enabled = true, UpdatedAt = 123 };
                        default:
                            fetching.SetResult();
                            await Task.Delay(Timeout.Infinite, cancellation);
                            return null!;
                    }
                });

            var state = new SidequestState();
            var sidequest = new SidequestService(api.Object, state, stop.Token, pollInterval: TimeSpan.FromMilliseconds(20));
            sidequest.Start("token");
            try
            {
                await fetching.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(state.IsEnabled, Is.True);
            }
            finally
            {
                stop.Cancel();
                await sidequest.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Assert.That(calls, Is.EqualTo(3));
        }

        [TestCase(1, false, true)]
        [TestCase(2, false, true)]
        [TestCase(3, null, true)]
        [TestCase(3, false, false)]
        public async Task OnlyNewerValidSnapshotsChangeTheEnabledFlag(long revision, bool? enabled, bool expected)
        {
            using var stop = new CancellationTokenSource();
            var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var api = new Mock<IRuntimeAPIClient>();
            api.SetupSequence(x => x.GetSidequestConfig("token", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new SidequestConfigResponse { SidequestIPs = Array.Empty<string>(), UpdatedAt = 2, Enabled = true })
                .ReturnsAsync(new SidequestConfigResponse { SidequestIPs = Array.Empty<string>(), UpdatedAt = revision, Enabled = enabled })
                .Returns(() => { processed.TrySetResult(); return Task.FromResult<SidequestConfigResponse>(null!); });

            var state = new SidequestState();
            var sidequest = new SidequestService(api.Object, state, stop.Token, pollInterval: TimeSpan.FromMilliseconds(20));
            Assert.That(state.IsEnabled, Is.False);
            sidequest.Start("token");
            try
            {
                await processed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(state.IsEnabled, Is.EqualTo(expected));
            }
            finally
            {
                stop.Cancel();
                await sidequest.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            }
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

            var sidequest = new SidequestService(api.Object, new SidequestState(), stop.Token, eventThrottle: TimeSpan.Zero);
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
            var sidequest = new SidequestService(api.Object, new SidequestState(), stop.Token);
            stop.Cancel();

            sidequest.Start("token");
            await sidequest.Completion.WaitAsync(TimeSpan.FromSeconds(5));

            api.VerifyNoOtherCalls();
        }
    }
}
