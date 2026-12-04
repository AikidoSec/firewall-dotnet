using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using Aikido.Zen.Core.Exceptions;
using DotNet.Testcontainers.Containers;
using Aikido.Zen.DotNetCore;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using NUnit.Framework;
using SqlServerSampleApp;

namespace Aikido.Zen.Test.End2End;

[TestFixture]
public class SqlServerSampleAppTests : WebApplicationTestBase
{
    private IContainer? _sqlServerContainer;

    private WebApplicationFactory<SqlServerStartup> CreateSampleAppFactory()
    {
        var factory = new WebApplicationFactory<SqlServerStartup>()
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
        _sqlServerContainer = await CreateSqlServerContainer();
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

    [TestCase("ExecuteNonQueryAsync(CancellationToken)")]
    [TestCase("ExecuteScalarAsync(CancellationToken)", 2)]
    [TestCase("ExecuteReaderAsync()")]
    [TestCase("ExecuteReaderAsync(CommandBehavior)")]
    [TestCase("ExecuteReaderAsync(CancellationToken)")]
    [TestCase("ExecuteReaderAsync(CommandBehavior, CancellationToken)")]
    [TestCase("DbCommand.ExecuteReaderAsync()", 2)]
    [TestCase("DbCommand.ExecuteReaderAsync(CancellationToken)", 2)]
    [TestCase("DbCommand.ExecuteReaderAsync(CommandBehavior)", 3)]
    [TestCase("DbCommand.ExecuteReaderAsync(CommandBehavior, CancellationToken)", 2)]
    [TestCase("BeginExecuteReader")]
    [TestCase("BeginExecuteNonQuery")]
    [NonParallelizable]
    public async Task SqlCommand_AsyncExecution_InspectsQuery(string method, int maxInspections = 1)
    {
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        using var connection = new SqlConnection(DatabaseService.ConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 42";
        using var cancellation = new CancellationTokenSource();

        var before = SqlInspectionCount();
        if (method == "ExecuteNonQueryAsync(CancellationToken)")
        {
            Assert.That(await command.ExecuteNonQueryAsync(cancellation.Token), Is.EqualTo(-1));
        }
        else if (method == "ExecuteScalarAsync(CancellationToken)")
        {
            Assert.That(await command.ExecuteScalarAsync(cancellation.Token), Is.EqualTo(42));
        }
        else if (method == "BeginExecuteNonQuery")
        {
            Assert.That(command.EndExecuteNonQuery(command.BeginExecuteNonQuery()), Is.EqualTo(-1));
        }
        else
        {
            DbCommand dbCommand = command;
            using var reader = method switch
            {
                "ExecuteReaderAsync()" => await command.ExecuteReaderAsync(),
                "ExecuteReaderAsync(CommandBehavior)" => await command.ExecuteReaderAsync(CommandBehavior.SingleRow),
                "ExecuteReaderAsync(CancellationToken)" => await command.ExecuteReaderAsync(cancellation.Token),
                "ExecuteReaderAsync(CommandBehavior, CancellationToken)" => await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellation.Token),
                "DbCommand.ExecuteReaderAsync()" => await dbCommand.ExecuteReaderAsync(),
                "DbCommand.ExecuteReaderAsync(CancellationToken)" => await dbCommand.ExecuteReaderAsync(cancellation.Token),
                "DbCommand.ExecuteReaderAsync(CommandBehavior)" => await dbCommand.ExecuteReaderAsync(CommandBehavior.SingleRow),
                "DbCommand.ExecuteReaderAsync(CommandBehavior, CancellationToken)" => await dbCommand.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellation.Token),
                "BeginExecuteReader" => command.EndExecuteReader(command.BeginExecuteReader(CommandBehavior.SingleRow)),
                _ => throw new ArgumentOutOfRangeException(nameof(method))
            };
            Assert.That(await reader.ReadAsync(), Is.True);
            Assert.That(reader.GetInt32(0), Is.EqualTo(42));
        }
        Assert.That(SqlInspectionCount() - before, Is.InRange(1, maxInspections));
    }

    [TestCase(nameof(SqlCommand.ExecuteXmlReader))]
    [TestCase(nameof(SqlCommand.ExecuteXmlReaderAsync))]
    [TestCase(nameof(SqlCommand.BeginExecuteXmlReader))]
    [NonParallelizable]
    public async Task SqlCommand_XmlReaders_InspectOnce(string method)
    {
        await SetMode(false, true);
        SampleAppClient = CreateSampleAppFactory().CreateClient();
        using var connection = new SqlConnection(DatabaseService.ConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 42 AS [@value] FOR XML PATH('row')";

        var before = SqlInspectionCount();
        using var reader = method switch
        {
            nameof(SqlCommand.ExecuteXmlReader) => command.ExecuteXmlReader(),
            nameof(SqlCommand.ExecuteXmlReaderAsync) => await command.ExecuteXmlReaderAsync(),
            nameof(SqlCommand.BeginExecuteXmlReader) => command.EndExecuteXmlReader(command.BeginExecuteXmlReader()),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
        reader.MoveToContent();
        Assert.That(reader.GetAttribute("value"), Is.EqualTo("42"));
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
