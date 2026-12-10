using Aikido.Zen.Core.Models;

namespace Aikido.Zen.Core.Vulnerabilities
{
    internal enum SQLInjectionDetectionResult
    {
        NotDetected = 0,
        Detected = 1,
        FailedToTokenize = 3
    }

    /// <summary>
    /// Detector for SQL injection vulnerabilities in query strings
    /// </summary>
    internal static class SQLInjectionDetector
    {
        /// <summary>
        /// Detects potential SQL injection vulnerabilities in a query string
        /// the query and userInput are converted to lowercase before being processed
        /// </summary>
        /// <param name="query">The SQL query to analyze</param>
        /// <param name="userInput">The user input to check for injection attempts</param>
        /// <param name="dialect">The SQL dialect identifier</param>
        /// <returns>True if SQL injection is detected, false otherwise</returns>
        internal static bool IsSQLInjection(string query, string userInput, SQLDialect dialect)
        {
            return DetectSQLInjection(query, userInput, dialect) == SQLInjectionDetectionResult.Detected;
        }

        internal static SQLInjectionDetectionResult DetectSQLInjection(string query, string userInput, SQLDialect dialect)
        {
            query = query?.ToLower();
            userInput = userInput?.ToLower().Trim();
            return ZenInternals.DetectSQLInjection(query, userInput, dialect.ToRustDialectInt());
        }
    }
}
