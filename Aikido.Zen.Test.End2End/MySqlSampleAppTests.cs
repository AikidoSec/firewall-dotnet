using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Mvc.Testing;
using Aikido.Zen.DotNetCore;
using NUnit.Framework;
using MySqlSampleApp;
using Aikido.Zen.Core.Exceptions;

namespace Aikido.Zen.Test.End2End;

[TestFixture]
public class MySqlSampleAppTests : WebApplicationTestBase
{
    private const string ProjectDirectory = "e2e/sample-apps/MySqlSampleApp";
    private IContainer? _mysqlContainer;

    private WebApplicationFactory<MySqlStartup> CreateSampleAppFactory()
    {
        var factory = new WebApplicationFactory<MySqlStartup>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddZenFirewall(options => options.UseHttpClient(MockServerClient));
                });
                builder.ConfigureAppConfiguration((context, config) =>
                {
                    foreach (var envVar in SampleAppEnvironmentVariables)
                    {
                        Environment.SetEnvironmentVariable(envVar.Key, envVar.Value);
                    }
                });
            });
        return DisposeAfterTest(factory);
    }

    protected override async Task SetupDatabaseContainers()
    {
        _mysqlContainer = await CreateMySqlContainer();
    }

    [OneTimeSetUp]
    public override async Task OneTimeSetUp()
    {
        await base.OneTimeSetUp();
    }

    [OneTimeTearDown]
    public override async Task OneTimeTearDown()
    {
        await base.OneTimeTearDown();
    }

    [TestCase(false)]
    [TestCase(true)]
    [NonParallelizable]
    public async Task AsyncScalarAndNonQuery_WithCancellation_InspectEachCommand(bool useMySqlConnector)
    {
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        using DbConnection connection = useMySqlConnector
            ? new MySqlConnector.MySqlConnection(DatabaseService.ConnectionString)
            : new MySql.Data.MySqlClient.MySqlConnection(DatabaseService.ConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 42";
        using var cancellation = new CancellationTokenSource();

        var before = SqlInspectionCount();
        Assert.That(await command.ExecuteScalarAsync(cancellation.Token), Is.EqualTo(42));
        Assert.That(SqlInspectionCount() - before, Is.EqualTo(1));

        before = SqlInspectionCount();
        await command.ExecuteNonQueryAsync(cancellation.Token);
        Assert.That(SqlInspectionCount() - before, Is.EqualTo(1));
    }

    [TestCase("ExecuteReaderAsync(CommandBehavior)")]
    [TestCase("ExecuteReaderAsync(CommandBehavior, CancellationToken)")]
    [TestCase("DbCommand.ExecuteReaderAsync(CommandBehavior, CancellationToken)")]
    [NonParallelizable]
    public async Task MySqlData_ExecuteReaderAsync_InspectsOnce(string method)
    {
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        using var connection = new MySql.Data.MySqlClient.MySqlConnection(DatabaseService.ConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 42";

        var before = SqlInspectionCount();
        using DbDataReader reader = method switch
        {
            "ExecuteReaderAsync(CommandBehavior)" => await command.ExecuteReaderAsync(CommandBehavior.SingleRow),
            "ExecuteReaderAsync(CommandBehavior, CancellationToken)" => await command.ExecuteReaderAsync(CommandBehavior.SingleRow, CancellationToken.None),
            "DbCommand.ExecuteReaderAsync(CommandBehavior, CancellationToken)" => await ((DbCommand)command).ExecuteReaderAsync(CommandBehavior.SingleRow, CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };

        Assert.That(await reader.ReadAsync(), Is.True);
        Assert.That(reader.GetInt32(0), Is.EqualTo(42));
        Assert.That(SqlInspectionCount() - before, Is.EqualTo(1));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestWithZen_WhenSafePayload_ShouldSucceed()
    {
        // Arrange
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();

        var safePayload = new { Name = "Bobby" };

        // Act
        var response = await SampleAppClient.PostAsJsonAsync("/api/pets/create", safePayload);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(content, Does.Contain("rows"));
    }

    [TestCase("ExecuteReader()")]
    [TestCase("DbCommand.ExecuteReader(CommandBehavior)")]
    [TestCase("DbCommand.ExecuteReaderAsync(CommandBehavior, CancellationToken)")]
    [TestCase("ExecuteReaderAsync(CancellationToken)")]
    [TestCase("ExecuteReaderAsync(CommandBehavior, CancellationToken)")]
    [NonParallelizable]
    public async Task MySqlConnector_Readers_InspectOnce(string method)
    {
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        using var connection = new MySqlConnector.MySqlConnection(DatabaseService.ConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 42";

        var before = SqlInspectionCount();
        using DbDataReader reader = method switch
        {
            "ExecuteReader()" => command.ExecuteReader(),
            "DbCommand.ExecuteReader(CommandBehavior)" => ((DbCommand)command).ExecuteReader(CommandBehavior.SingleRow),
            "DbCommand.ExecuteReaderAsync(CommandBehavior, CancellationToken)" => await ((DbCommand)command).ExecuteReaderAsync(CommandBehavior.SingleRow, CancellationToken.None),
            "ExecuteReaderAsync(CancellationToken)" => await command.ExecuteReaderAsync(CancellationToken.None),
            "ExecuteReaderAsync(CommandBehavior, CancellationToken)" => await command.ExecuteReaderAsync(CommandBehavior.SingleRow, CancellationToken.None),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };

        Assert.That(await reader.ReadAsync(), Is.True);
        Assert.That(reader.GetInt32(0), Is.EqualTo(42));
        Assert.That(SqlInspectionCount() - before, Is.EqualTo(1));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestWithZen_WhenUnsafePayload_ShouldBlock()
    {
        // Arrange
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();

        var unsafePayload = new { Name = "Malicious Pet', 'Gru from the Minions'); -- " };

        // Act
        try
        {
            var response = await SampleAppClient.PostAsJsonAsync("/api/pets/create", unsafePayload);
            var content = await response.Content.ReadAsStringAsync();
            // Assert
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }
        catch (AikidoException ex)
        {
            Assert.That(ex.Message, Does.Contain("Zen has blocked an SQL injection"));
        }
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestWithoutZen_WhenSafePayload_ShouldSucceed()
    {
        // Arrange
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();

        var safePayload = new { Name = "Bobby" };

        // Act
        var response = await SampleAppClient.PostAsJsonAsync("/api/pets/create", safePayload);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(content, Does.Contain("rows"));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestWithoutZen_WhenUnsafePayload_ShouldNotBlock()
    {
        // Arrange
        await SetMode(false, false);
        SampleAppClient = CreateSampleAppFactory().CreateClient();

        var unsafePayload = new { Name = "Malicious Pet', 'Gru from the Minions'); -- " };

        // Act
        var response = await SampleAppClient.PostAsJsonAsync("/api/pets/create", unsafePayload);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestWithZen_WhenUnsafePayload_AndBlockingDisabled_ShouldNotBlock()
    {
        // Arrange
        await SetMode(false, false);
        SampleAppClient = CreateSampleAppFactory().CreateClient();

        var unsafePayload = new { Name = "Malicious Pet', 'Gru from the Minions'); -- " };

        // Act
        var response = await SampleAppClient.PostAsJsonAsync("/api/pets/create", unsafePayload);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestWithZenDisabled_WhenUnsafePayload_ShouldNotBlock()
    {
        // Arrange
        await SetMode(true, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();

        var unsafePayload = new { Name = "Malicious Pet', 'Gru from the Minions'); -- " };

        // Act
        var response = await SampleAppClient.PostAsJsonAsync("/api/pets/create", unsafePayload);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestCommandInjection_WithBlockingEnabled_ShouldBeBlocked()
    {
        // Arrange
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        var maliciousCommand = "ls $(echo)";

        // Act
        var response = await SampleAppClient.GetAsync("/api/pets/command?command=" + Uri.EscapeDataString(maliciousCommand));

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TestCommandInjection_WithBlockingDisabled_ShouldNotBeBlocked()
    {
        // Arrange
        await SetMode(false, false);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        var maliciousCommand = "ls $(echo)";

        // Act
        var response = await SampleAppClient.GetAsync("/api/pets/command?command=" + Uri.EscapeDataString(maliciousCommand));

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var responseContent = await response.Content.ReadAsStringAsync();
        Assert.That(responseContent, Does.Contain("command executed"), "The command injection was unexpectedly blocked.");
    }
}
