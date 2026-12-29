using System.Text.Json;
using Aikido.Zen.Core.Models;
using Aikido.Zen.Core.Vulnerabilities;
using NUnit.Framework;

namespace Aikido.Zen.Test
{
    public class SQLInjectionDetectorTests
    {
        private const string InvalidSqlQuery = "SELECT * FROM users WHERE name = 'abc' OR 1=1 /*";
        private const string InvalidSqlUserInput = "abc' OR 1=1 /*";

        [TestCase("1")]
        [TestCase("21")]
        public void DetectSQLInjection_WhenInputMatchesEfParameterAndFinalSemicolon_ReturnsNotDetected(string parameterNumber)
        {
            var query = "SET IMPLICIT_TRANSACTIONS OFF;\n" +
                "SET NOCOUNT ON;\n" +
                "UPDATE [Records] SET [UpdatedAt] = @p0\n" +
                "OUTPUT 1\n" +
                $"WHERE [Id] = @p{parameterNumber};";

            var result = SQLInjectionDetector.DetectSQLInjection(query, "1;", SQLDialect.MicrosoftSQL);

            Assert.That(result, Is.EqualTo(SQLInjectionDetectionResult.NotDetected));
        }

        [TestCase(SQLDialect.Generic)]
        [TestCase(SQLDialect.MicrosoftSQL)]
        public void DetectSQLInjection_WhenSemicolonTruncatesStockCheck_ReturnsDetected(SQLDialect dialect)
        {
            var query = "UPDATE inventory SET reserved = reserved + 1 WHERE sku = 1; AND reserved < stock";

            var result = SQLInjectionDetector.DetectSQLInjection(query, "1;", dialect);

            Assert.That(result, Is.EqualTo(SQLInjectionDetectionResult.Detected));
        }

        [TestCaseSource(nameof(GetTestData))]
        public void IsSQLInjection_ShouldDetectInjection(string command, SQLDialect dialect, string userInput, string description, bool expectedResult)
        {
            // Act
            var result = SQLInjectionDetector.IsSQLInjection(command, userInput, dialect);

            // Assert
            Assert.That(result, Is.EqualTo(expectedResult), description);
        }

        [Test]
        public void IsSQLInjection_WithNullQuery_ReturnsFalse()
        {
            // Act
            var result = SQLInjectionDetector.IsSQLInjection(null, "input", SQLDialect.MySQL);

            // Assert
            Assert.That(result, Is.False);
        }

        [Test]
        public void IsSQLInjection_WithNullUserInput_ReturnsFalse()
        {
            // Act
            var result = SQLInjectionDetector.IsSQLInjection("SELECT * FROM users", null, SQLDialect.MySQL);

            // Assert
            Assert.That(result, Is.False);
        }

        [Test]
        public void IsSQLInjection_WithEmptyQuery_ReturnsFalse()
        {
            // Act
            var result = SQLInjectionDetector.IsSQLInjection("", "input", SQLDialect.MySQL);

            // Assert
            Assert.That(result, Is.False);
        }

        [Test]
        public void IsSQLInjection_WithEmptyUserInput_ReturnsFalse()
        {
            // Act
            var result = SQLInjectionDetector.IsSQLInjection("SELECT * FROM users", "", SQLDialect.MySQL);

            // Assert
            Assert.That(result, Is.False);
        }

        [Test]
        public void DetectSQLInjection_WhenInjectionDetected_ReturnsDetected()
        {
            // Act
            var result = SQLInjectionDetector.DetectSQLInjection(
                "SELECT * FROM users WHERE name = '1' OR '1'='1'",
                "1' OR '1'='1",
                SQLDialect.Generic);

            // Assert
            Assert.That(result, Is.EqualTo(SQLInjectionDetectionResult.Detected));
        }

        [Test]
        public void DetectSQLInjection_WhenQueryFailsTokenization_ReturnsFailedToTokenize()
        {
            // Act
            var result = SQLInjectionDetector.DetectSQLInjection(
                InvalidSqlQuery,
                InvalidSqlUserInput,
                SQLDialect.Generic);

            // Assert
            Assert.That(result, Is.EqualTo(SQLInjectionDetectionResult.FailedToTokenize));
        }

        [Test]
        public void IsSQLInjection_WithTrailingSpacesInUserInput_DetectsInjection()
        {
            // Attacker pads payload with trailing spaces; the trimmed payload must still be detected.
            var result = SQLInjectionDetector.IsSQLInjection(
                "INSERT INTO pets (name, owner) VALUES ('x', 'dummy'), ('injected', 'hacker'); --', 'owner')",
                "x', 'dummy'), ('injected', 'hacker'); --    ",
                SQLDialect.Generic
            );

            Assert.That(result, Is.True);
        }

        public static IEnumerable<TestCaseData> GetTestData()
        {
            var jsonData = File.ReadAllText("testdata/data.SQLInjectionDetector.json");
            var testCases = JsonSerializer.Deserialize<List<TestCase>>(jsonData, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            foreach (var testCase in testCases)
            {
                yield return new TestCaseData(
                    testCase.Command,
                    testCase.Dialect.ToSQLDialect(),
                    testCase.UserInput,
                    testCase.Description,
                    testCase.IsInjection
                ).SetName($"Test_{(SQLDialect)testCase.Dialect}_{testCase.Description}");
            }
        }

        private class TestCase
        {
            public string? Command { get; set; }
            public int Dialect { get; set; }
            public string? UserInput { get; set; }
            public string? Description { get; set; }
            public bool IsInjection { get; set; }
        }
    }
}
