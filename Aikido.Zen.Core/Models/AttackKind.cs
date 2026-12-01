using System;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace Aikido.Zen.Core.Models
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum AttackKind
    {
        // leave this out for now, until we cover nosql attacks
        // NosqlInjection,
        SqlInjection,
        ShellInjection,
        PathTraversal,
        Ssrf,
        StoredSsrf,
        OutboundConnectionBlocked,
    }

    internal static class AttackKindExtensions
    {
        internal static string ToJsonName(this AttackKind kind)
        {
            switch (kind)
            {
                // leave this out for now, until we cover nosql attacks
                // case AttackKind.NosqlInjection:
                //     return "a NoSQL injection";
                case AttackKind.SqlInjection:
                    return "sql_injection";
                case AttackKind.ShellInjection:
                    return "shell_injection";
                case AttackKind.PathTraversal:
                    return "path_traversal";
                case AttackKind.Ssrf:
                    return "ssrf";
                case AttackKind.StoredSsrf:
                    return "stored_ssrf";
                case AttackKind.OutboundConnectionBlocked:
                    return "outbound_connection_blocked";
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        internal static string ToHumanName(this AttackKind kind)
        {
            switch (kind)
            {
                // leave this out for now, until we cover nosql attacks
                // case AttackKind.NosqlInjection:
                //     return "a NoSQL injection";
                case AttackKind.SqlInjection:
                    return "an SQL injection";
                case AttackKind.ShellInjection:
                    return "a shell injection";
                case AttackKind.PathTraversal:
                    return "a path traversal attack";
                case AttackKind.Ssrf:
                    return "a server-side request forgery";
                case AttackKind.StoredSsrf:
                    return "a stored server-side request forgery";
                case AttackKind.OutboundConnectionBlocked:
                    return "an outbound connection block";
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }
}
