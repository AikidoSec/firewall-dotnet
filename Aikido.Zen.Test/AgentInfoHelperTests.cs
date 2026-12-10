using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Aikido.Zen.Core.Helpers;

namespace Aikido.Zen.Test.Helpers
{
    public class AgentInfoHelperTests
    {
        private string? _originalBlockingValue;
        private string? _originalLambdaValue;
        private string? _originalAzureValue;

        [SetUp]
        public void Setup()
        {
            // Store original environment variables
            _originalBlockingValue = Environment.GetEnvironmentVariable("AIKIDO_BLOCK");
            _originalLambdaValue = Environment.GetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME");
            _originalAzureValue = Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID");
            AgentInfoHelper.SetTargetFramework(typeof(AgentInfoHelperTests).Assembly);
        }

        [TearDown]
        public void Cleanup()
        {
            // Restore original environment variables
            SetEnvironmentVariable("AIKIDO_BLOCK", _originalBlockingValue);
            SetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME", _originalLambdaValue);
            SetEnvironmentVariable("WEBSITE_INSTANCE_ID", _originalAzureValue);
        }

        [Test]
        public void GetInfo_ShouldReturnValidAgentInfo()
        {
            // Act
            var agentInfo = AgentInfoHelper.GetInfo();
            var packageVersion = typeof(AgentInfoHelper).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

            // Assert
            Assert.Multiple(() =>
            {
                // Basic properties
                Assert.That(agentInfo.Hostname, Is.EqualTo(Environment.MachineName));
                Assert.That(agentInfo.Library, Is.EqualTo("firewall-dotnet"));
                Assert.That(agentInfo.Version, Is.EqualTo(packageVersion));
                Assert.That(agentInfo.IpAddress, Is.Not.Null);

                // OS Info
                Assert.That(agentInfo.Os.Version, Is.EqualTo(Environment.OSVersion.VersionString));
                Assert.That(agentInfo.Os.Name, Is.EqualTo(Environment.OSVersion.Platform.ToString()));

                // Platform Info
                Assert.That(agentInfo.Platform.Version, Is.EqualTo(
                    $"{Environment.Version} ({GetTargetFrameworkName(typeof(AgentInfoHelperTests).Assembly)})"));
                Assert.That(agentInfo.Platform.Arch, Is.EqualTo(RuntimeInformation.ProcessArchitecture.ToString()));
            });
        }

        [Test]
        public void SetTargetFramework_ShouldAppendTargetFrameworkToPlatformVersion()
        {
            var assembly = typeof(AgentInfoHelperTests).Assembly;
            var expectedPlatformVersion = $"{Environment.Version} ({GetTargetFrameworkName(assembly)})";

            AgentInfoHelper.SetTargetFramework(assembly);
            AgentInfoHelper.SetTargetFramework(assembly);

            Assert.That(AgentInfoHelper.GetInfo().Platform.Version, Is.EqualTo(expectedPlatformVersion));
        }

        [Test]
        public void SetTargetFramework_NullAssembly_ShouldClearPlatformVersion()
        {
            AgentInfoHelper.SetTargetFramework(null!);

            Assert.That(AgentInfoHelper.GetInfo().Platform.Version, Is.Empty);
        }

        [Test]
        public void SetTargetFramework_AssemblyWithoutTargetFramework_ShouldKeepRuntimeVersion()
        {
            var assembly = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("AssemblyWithoutTargetFramework"),
                AssemblyBuilderAccess.Run);

            AgentInfoHelper.SetTargetFramework(assembly);

            Assert.That(AgentInfoHelper.GetInfo().Platform.Version, Is.EqualTo(Environment.Version.ToString()));
        }

        [Test]
        public void GetInfo_ServerlessDetection_AWS()
        {
            // Arrange
            SetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME", "test-function");

            // Act
            var agentInfo = AgentInfoHelper.GetInfo();

            // Assert
            Assert.That(agentInfo.Serverless, Is.True);
        }

        [Test]
        public void GetInfo_ServerlessDetection_Azure()
        {
            // Arrange
            SetEnvironmentVariable("WEBSITE_INSTANCE_ID", "test-instance");

            // Act
            var agentInfo = AgentInfoHelper.GetInfo();

            // Assert
            Assert.That(agentInfo.Serverless, Is.True);
        }

        [Test]
        public void GetInfo_NotServerless_WhenNoServerlessEnvironmentVariables()
        {
            // Arrange
            SetEnvironmentVariable("AWS_LAMBDA_FUNCTION_NAME", null);
            SetEnvironmentVariable("WEBSITE_INSTANCE_ID", null);

            // Act
            var agentInfo = AgentInfoHelper.GetInfo();

            // Assert
            Assert.That(agentInfo.Serverless, Is.False);
        }

        [Test]
        public void GetInfo_PlatformArchitecture_Core()
        {
            // This test is environment-dependent
            if (Environment.Version.Major >= 5)
            {
                // Act
                var agentInfo = AgentInfoHelper.GetInfo();

                // Assert
                Assert.That(agentInfo.Platform.Arch, Is.EqualTo(RuntimeInformation.ProcessArchitecture.ToString()));
            }
        }

        [Test]
        public void GetInfo_PlatformArchitecture_Framework()
        {
            // This test is environment-dependent
            if (Environment.Version.Major < 5)
            {
                // Act
                var agentInfo = AgentInfoHelper.GetInfo();

                // Assert
                Assert.That(agentInfo.Platform.Arch, Is.EqualTo(RuntimeInformation.ProcessArchitecture.ToString()));
            }
        }

        private void SetEnvironmentVariable(string variable, string value)
        {
            if (value == null)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }
            else
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
        }

        private static string GetTargetFrameworkName(Assembly assembly)
        {
            return assembly
                .GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
                .Cast<TargetFrameworkAttribute>()
                .Single()
                .FrameworkName;
        }
    }
}
