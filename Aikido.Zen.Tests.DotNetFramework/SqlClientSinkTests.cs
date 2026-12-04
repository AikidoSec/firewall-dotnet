using System;
using System.Data.Common;
using System.Data.Odbc;
using System.Data.OleDb;
using System.Data.SqlClient;
using Aikido.Zen.Core.Models;
using Aikido.Zen.Core.Sinks;
using Aikido.Zen.Core.Vulnerabilities;
using NUnit.Framework;

namespace Aikido.Zen.Tests.DotNetFramework
{
    public class SqlClientSinkTests
    {
        [Test]
        public void SqlCommand_BracketedAliasMatchingRequestInput_IsAllowed()
        {
            using (var command = new SqlCommand("SELECT 42 AS [Order Total]"))
            {
                var method = typeof(DbCommand).GetMethod(nameof(DbCommand.ExecuteScalarAsync), Type.EmptyTypes);
                var dialect = SqlClientSink.GetDialect(command, method);

                var result = SQLInjectionDetector.DetectSQLInjection(command.CommandText, "Order Total", dialect);

                Assert.That(result, Is.EqualTo(SQLInjectionDetectionResult.NotDetected));
            }
        }

        [TestCase(typeof(OdbcCommand))]
        [TestCase(typeof(OleDbCommand))]
        public void OtherSystemDataProviders_UseGenericDialect(Type commandType)
        {
            using (var command = (DbCommand)Activator.CreateInstance(commandType))
            {
                var method = typeof(DbCommand).GetMethod(nameof(DbCommand.ExecuteScalarAsync), Type.EmptyTypes);
                Assert.That(SqlClientSink.GetDialect(command, method), Is.EqualTo(SQLDialect.Generic));
            }
        }
    }
}
