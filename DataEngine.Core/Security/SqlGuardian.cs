using DataEngine.Core.Exceptions;
using DataEngine.Core.Interfaces;
using System.Text.RegularExpressions;

namespace DataEngine.Core.Security;

/// <summary>
/// Security-first SQL validation. All methods are pure — no side effects.
/// Whitelist-based identifier validation. Blacklist-based content scanning.
/// </summary>
public sealed class SqlGuardian : ISqlGuardian
{
    // Whitelist: valid SQL identifiers — letters, digits, underscore, dot for qualified names
    private static readonly Regex ValidIdentifierRegex = new(
        @"^[a-zA-Z_][a-zA-Z0-9_]*(?:\.[a-zA-Z_][a-zA-Z0-9_]*)*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Forbidden SQL patterns (blacklist for content scanning)
    private static readonly string[] ForbiddenPatterns =
    {
        @";\s*(DROP|DELETE|INSERT|UPDATE|CREATE|ALTER|TRUNCATE|EXEC|EXECUTE|MERGE|GRANT|REVOKE)",
        @"--",
        @"/\*",
        @"\*/",
        @"xp_cmdshell",
        @"sp_executesql",
        @"sp_oamethod",
        @"sp_oacreate",
        @"UNION\s+ALL\s+SELECT",
        @"UNION\s+SELECT",
        @"INTO\s+(OUTFILE|DUMPFILE)",
        @"LOAD_FILE",
        @"BULK\s+INSERT",
        @"OPENROWSET",
        @"OPENDATASOURCE",
    };

    // Read-only query validation: must start with SELECT and not contain DML/DDL
    private static readonly Regex SelectOnlyRegex = new(
        @"^\s*SELECT\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex DmlDdlRegex = new(
        @"\b(INSERT|UPDATE|DELETE|DROP|CREATE|ALTER|TRUNCATE|MERGE|GRANT|REVOKE)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Parameter placeholder pattern: {paramName} or @paramName
    private static readonly Regex ParameterPattern = new(
        @"\{(\w+)\}",
        RegexOptions.Compiled);

    public void ValidateReadOnlyQuery(string queryText)
    {
        if (string.IsNullOrWhiteSpace(queryText))
            throw new SqlGuardianException("Query text is empty or whitespace.", queryText);

        if (!SelectOnlyRegex.IsMatch(queryText))
            throw new SqlGuardianException("Query must start with SELECT.", Truncate(queryText));

        if (DmlDdlRegex.IsMatch(queryText))
            throw new SqlGuardianException("Query contains forbidden DML/DDL keywords.", Truncate(queryText));

        ScanForSuspiciousPatterns(queryText);
    }

    public void ValidateDirectQuery(string queryText)
    {
        if (string.IsNullOrWhiteSpace(queryText))
            throw new SqlGuardianException("Direct query text is empty or whitespace.", queryText);

        if (!SelectOnlyRegex.IsMatch(queryText))
            throw new SqlGuardianException("Direct query must start with SELECT.", Truncate(queryText));

        if (DmlDdlRegex.IsMatch(queryText))
            throw new SqlGuardianException("Direct query contains forbidden DML/DDL keywords.", Truncate(queryText));

        ScanForSuspiciousPatterns(queryText);

        if (queryText.Contains(';') && !queryText.TrimEnd().EndsWith(';'))
            throw new SqlGuardianException("Direct query contains semicolons (possible statement chaining).", Truncate(queryText));
    }

    public string ValidateIdentifier(string identifier, string context)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new IdentifierValidationException(identifier ?? "(null)", context);

        var trimmed = identifier.Trim();

        if (!ValidIdentifierRegex.IsMatch(trimmed))
            throw new IdentifierValidationException(trimmed, context);

        if (IsSqlKeyword(trimmed))
            throw new IdentifierValidationException(trimmed, $"{context} (reserved SQL keyword)");

        return trimmed;
    }

    public void ValidateInputParameters(string queryText, Dictionary<string, object?> parameters)
    {
        var matches = ParameterPattern.Matches(queryText);
        var requiredParams = matches.Cast<Match>()
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();

        foreach (var requiredParam in requiredParams)
        {
            if (!parameters.ContainsKey(requiredParam))
            {
                throw new ParameterValidationException(requiredParam,
                    $"Required parameter '{requiredParam}' is missing from input parameters. Query requires: {string.Join(", ", requiredParams)}");
            }
        }

        foreach (var param in parameters)
        {
            var paramValue = param.Value?.ToString() ?? "";
            if (ContainsSuspiciousContent(paramValue))
            {
                throw new ParameterValidationException(param.Key,
                    $"Parameter '{param.Key}' contains suspicious content that could be used for SQL injection.");
            }
        }
    }

    public bool ContainsSuspiciousContent(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        return ForbiddenPatterns.Any(pattern =>
            Regex.IsMatch(value, pattern, RegexOptions.IgnoreCase));
    }

    public string SanitizeFieldName(string fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
            return string.Empty;

        var sanitized = Regex.Replace(fieldName, @"[^a-zA-Z0-9_.]", "");
        return sanitized;
    }

    private void ScanForSuspiciousPatterns(string queryText)
    {
        foreach (var pattern in ForbiddenPatterns)
        {
            if (Regex.IsMatch(queryText, pattern, RegexOptions.IgnoreCase))
            {
                throw new SqlGuardianException(
                    $"Query matches forbidden pattern: {pattern}",
                    Truncate(queryText));
            }
        }
    }

    private static bool IsSqlKeyword(string identifier)
    {
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SELECT", "FROM", "WHERE", "INSERT", "UPDATE", "DELETE", "DROP", "CREATE",
            "ALTER", "TABLE", "INDEX", "VIEW", "TRIGGER", "PROCEDURE", "FUNCTION",
            "JOIN", "INNER", "OUTER", "LEFT", "RIGHT", "FULL", "CROSS", "ON", "AND", "OR",
            "NOT", "NULL", "TRUE", "FALSE", "UNION", "INTERSECT", "EXCEPT", "ORDER", "GROUP",
            "HAVING", "LIMIT", "OFFSET", "TOP", "DISTINCT", "ALL", "AS", "BY", "ASC", "DESC",
            "VALUES", "SET", "INTO", "EXEC", "EXECUTE", "DECLARE", "CURSOR", "FETCH"
        };
        return keywords.Contains(identifier);
    }

    private static string Truncate(string? text, int maxLen = 300)
        => text?.Length > maxLen ? text[..maxLen] + "..." : text ?? "(null)";
}
