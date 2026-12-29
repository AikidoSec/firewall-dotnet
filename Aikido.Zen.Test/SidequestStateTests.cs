using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Sidequest;

namespace Aikido.Zen.Test
{
    public class SidequestStateTests
    {
        private const long SnapshotTime = 1700000000000;
        private const string IPv4 = "192.0.2.1";
        private const string IPv6 = "2001:db8::1";
        private SidequestState _state = null!;

        [SetUp]
        public void SetUp()
        {
            _state = new SidequestState();
        }

        private static SidequestConfigResponse Config(long timestamp, params string[] ips) => new()
        {
            UpdatedAt = timestamp, Enabled = true, SidequestIPs = ips
        };

        [Test]
        public void OnlyNewerUpdatesCanChangeAnInitializedSnapshot()
        {
            var changes = new SidequestIpChanges
            {
                UpdatedAt = SnapshotTime + 2, Added = new[] { IPv6 }, Removed = new[] { IPv4 }
            };
            _state.ApplyIpChanges(changes);
            _state.ApplyConfig(Config(SnapshotTime, IPv4));
            Assert.That(_state.ShouldBlock("::ffff:192.0.2.1"), Is.True);

            _state.ApplyIpChanges(changes);
            _state.ApplyConfig(Config(SnapshotTime + 1, IPv4));
            _state.ApplyConfig(Config(changes.UpdatedAt, IPv4));
            _state.ApplyIpChanges(new SidequestIpChanges
            {
                UpdatedAt = changes.UpdatedAt, Added = new[] { IPv4 }, Removed = new[] { IPv6 }
            });
            Assert.That(_state.ShouldBlock(IPv4), Is.False);
            Assert.That(_state.ShouldBlock("2001:0DB8:0:0:0:0:0:1"), Is.True);

            _state.ApplyConfig(Config(SnapshotTime + 3, IPv4));
            Assert.That(_state.ShouldBlock(IPv4), Is.True);
            Assert.That(_state.ShouldBlock(IPv6), Is.False);
        }

        [Test]
        public void DisablingSidequestStopsBlockingListedIPs()
        {
            var config = Config(SnapshotTime, IPv4);
            _state.ApplyConfig(config);
            Assert.That(_state.ShouldBlock(IPv4), Is.True);

            config.UpdatedAt++;
            config.Enabled = false;
            _state.ApplyConfig(config);
            Assert.That(_state.ShouldBlock(IPv4), Is.False);
        }

        [TestCase("192.0.2.0/24")]
        [TestCase("fe80::1%3")]
        [TestCase("127.1")]
        [TestCase("[2001:db8::1]")]
        [TestCase(null)]
        public void InvalidAddressRejectsTheEntireSnapshotOrBatch(string? invalid)
        {
            _state.ApplyConfig(Config(SnapshotTime, IPv4));
            _state.ApplyConfig(Config(SnapshotTime + 2, IPv6, invalid!));
            _state.ApplyIpChanges(new SidequestIpChanges
            {
                UpdatedAt = SnapshotTime + 2, Added = new[] { IPv6, invalid! }, Removed = new[] { IPv4 }
            });
            Assert.That(_state.ShouldBlock(IPv4), Is.True);
            Assert.That(_state.ShouldBlock(IPv6), Is.False);

            _state.ApplyConfig(Config(SnapshotTime + 1, IPv6));
            Assert.That(_state.ShouldBlock(IPv6), Is.True);
        }

        [Test]
        public void InvalidSettingsAndConflictingChangesPreserveLastValidSnapshot()
        {
            _state.ApplyConfig(Config(SnapshotTime, IPv4));
            var invalid = Config(SnapshotTime + 1, IPv6);
            invalid.Enabled = null;
            _state.ApplyConfig(invalid);
            invalid.Enabled = true;
            invalid.SidequestIPs = null!;
            _state.ApplyConfig(invalid);
            _state.ApplyIpChanges(new SidequestIpChanges
            {
                UpdatedAt = invalid.UpdatedAt, Added = new[] { IPv4 }, Removed = new[] { "::ffff:" + IPv4 }
            });
            Assert.That(_state.ShouldBlock(IPv4), Is.True);
            Assert.That(_state.ShouldBlock(IPv6), Is.False);
            _state.ApplyConfig(Config(invalid.UpdatedAt, IPv6));
            Assert.That(_state.ShouldBlock(IPv6), Is.True);
        }
    }
}
