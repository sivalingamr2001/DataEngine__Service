using DataEngine.Core.Domain;
using DataEngine.Core.Exceptions;
using DataEngine.Core.Interfaces;
using System.Text.RegularExpressions;

namespace DataEngine.Core.Services;

public class SqlValidator : ISqlValidator
{
    private static readonly string[] ProhibitedKeywords =
    {
        "INSERT", "UPDATE", "DELETE", "DROP", "CREATE", "ALTER", "TRUNCATE",
        "MERGE", "REPLACE", "EXEC", "EXECUTE", "CALL", "GRANT", "REVOKE",
        "COMMIT", "ROLLBACK", "SAVEPOINT", "SET", "DECLARE", "BEGIN",
        "END", "IF", "WHILE", "FOR", "LOOP", "CURSOR", "PROCEDURE",
        "FUNCTION", "TRIGGER", "INDEX", "VIEW", "SCHEMA", "DATABASE",
        "TABLE", "COLUMN", "CONSTRAINT", "SEQUENCE", "COMMENT"
    };

    private static readonly string[] AllowedKeywords =
    {
        "SELECT", "FROM", "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL",
        "OUTER", "ON", "AND", "OR", "NOT", "IN", "EXISTS", "BETWEEN",
        "LIKE", "IS", "NULL", "ORDER", "BY", "GROUP", "HAVING", "DISTINCT",
        "TOP", "LIMIT", "OFFSET", "UNION", "INTERSECT", "EXCEPT", "AS",
        "CASE", "WHEN", "THEN", "ELSE", "COUNT", "SUM", "AVG", "MIN", "MAX",
        "CAST", "CONVERT", "SUBSTRING", "UPPER", "LOWER", "TRIM", "COALESCE"
    };

    public void ValidateReadOnlyQuery(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new SqlValidationException("SQL query cannot be null or empty");
        }

        // Remove comments and normalize whitespace
        var cleanSql = RemoveComments(sql);
        cleanSql = NormalizeWhitespace(cleanSql);

        // Check for prohibited keywords
        ValidateProhibitedKeywords(cleanSql);

        // Ensure query starts with SELECT
        ValidateSelectOnly(cleanSql);

        // Check for suspicious patterns
        ValidateSuspiciousPatterns(cleanSql);

        // Validate parentheses balance (prevent injection through subqueries)
        ValidateParenthesesBalance(cleanSql);
    }

    public void ValidateDirectQuery(string sql, DatabaseConfig config)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new SqlValidationException("Direct query cannot be null or empty");
        }

        // Check if direct query execution is allowed
        if (!config.AllowDirectQueryExecution)
        {
            throw new SqlValidationException("Direct query execution is not enabled. Please contact your administrator.");
        }

        // Check query length limits
        if (sql.Length > config.MaxDirectQueryLength)
        {
            throw new SqlValidationException($"Query exceeds maximum allowed length of {config.MaxDirectQueryLength} characters");
        }

        // Perform standard read-only validation
        ValidateReadOnlyQuery(sql);

        // Additional validation for direct queries
        ValidateDirectQueryPatterns(sql, config);
        ValidateDirectQueryComplexity(sql);
        ValidateDirectQuerySecurity(sql);
    }

    private void ValidateDirectQueryPatterns(string sql, DatabaseConfig config)
    {
        var cleanSql = RemoveComments(sql);
        cleanSql = NormalizeWhitespace(cleanSql);

        // Check prohibited patterns specific to direct queries
        if (config.ProhibitedDirectQueryPatterns.Any())
        {
            foreach (var pattern in config.ProhibitedDirectQueryPatterns)
            {
                if (Regex.IsMatch(cleanSql, pattern, RegexOptions.IgnoreCase))
                {
                    throw new SqlValidationException($"Query contains prohibited pattern: {pattern}");
                }
            }
        }

        // Check allowed patterns (if specified, query must match at least one)
        if (config.AllowedDirectQueryPatterns.Any())
        {
            bool matchesAllowedPattern = config.AllowedDirectQueryPatterns
                .Any(pattern => Regex.IsMatch(cleanSql, pattern, RegexOptions.IgnoreCase));

            if (!matchesAllowedPattern)
            {
                throw new SqlValidationException("Query does not match any allowed patterns for direct execution");
            }
        }
    }

    private void ValidateDirectQueryComplexity(string sql)
    {
        var cleanSql = RemoveComments(sql);

        // Limit number of JOINs to prevent overly complex queries
        var joinCount = Regex.Matches(cleanSql, @"\bJOIN\b", RegexOptions.IgnoreCase).Count;
        if (joinCount > 10)
        {
            throw new SqlValidationException($"Query contains too many JOINs ({joinCount}). Maximum allowed is 10.");
        }

        // Limit number of subqueries
        var subqueryCount = Regex.Matches(cleanSql, @"\bSELECT\b", RegexOptions.IgnoreCase).Count - 1;
        if (subqueryCount > 5)
        {
            throw new SqlValidationException($"Query contains too many subqueries ({subqueryCount}). Maximum allowed is 5.");
        }

        // Limit number of UNION operations
        var unionCount = Regex.Matches(cleanSql, @"\bUNION\b", RegexOptions.IgnoreCase).Count;
        if (unionCount > 3)
        {
            throw new SqlValidationException($"Query contains too many UNION operations ({unionCount}). Maximum allowed is 3.");
        }
    }

    private void ValidateDirectQuerySecurity(string sql)
    {
        var cleanSql = RemoveComments(sql);

        // Enhanced security patterns for direct queries
        var enhancedSuspiciousPatterns = new[]
        {
            @"\bxp_cmdshell\b",           // SQL Server command execution
            @"\bsp_executesql\b",         // Dynamic SQL execution
            @"\bEXEC\s*\(",              // Execute with parentheses
            @"\bEXECUTE\s*\(",           // Execute with parentheses
            @";\s*--",                   // Statement termination with comment
            @"\bUNION\s+ALL\s+SELECT\b", // Potential injection pattern
            @"\bINTO\s+OUTFILE\b",       // MySQL file operations
            @"\bLOAD_FILE\b",            // MySQL file operations
            @"\bINTO\s+DUMPFILE\b",      // MySQL file operations
            @"\bSLEEP\s*\(",             // Time-based attacks
            @"\bWAITFOR\s+DELAY\b",      // SQL Server time delays
            @"\bBENCHMARK\s*\(",         // MySQL benchmark function
            @"\bPG_SLEEP\s*\(",          // PostgreSQL sleep function
            @"@@\w+",                    // System variables
            @"\bINFORMATION_SCHEMA\b",   // Schema information
            @"\bSYS\.\w+",               // System objects
            @"\bMASTER\.\w+",            // Master database objects
            @"0x[0-9a-fA-F]+",           // Hexadecimal values (potential obfuscation)
            @"\bCHAR\s*\(\s*\d+\s*\)",  // CHAR function with numbers
            @"\bASCII\s*\(",             // ASCII function
            @"\bCONCAT\s*\(",            // String concatenation
            @"'\s*\+\s*'",               // String concatenation with quotes
            @"\|\|",                     // String concatenation operator
            @"\bCAST\s*\(\s*0x",         // Casting hexadecimal
            @"\bCONVERT\s*\(\s*\w+\s*,\s*0x", // Converting hexadecimal
        };

        foreach (var pattern in enhancedSuspiciousPatterns)
        {
            if (Regex.IsMatch(cleanSql, pattern, RegexOptions.IgnoreCase))
            {
                throw new SqlValidationException($"Direct query contains potentially dangerous constructs and cannot be executed.");
            }
        }

        // Check for potential blind SQL injection patterns
        ValidateBlindInjectionPatterns(cleanSql);

        // Check for potential time-based injection patterns
        ValidateTimeBasedInjectionPatterns(cleanSql);
    }

    private void ValidateBlindInjectionPatterns(string sql)
    {
        var blindInjectionPatterns = new[]
        {
            @"1\s*=\s*1",                // Always true condition
            @"1\s*=\s*2",                // Always false condition
            @"'\s*=\s*'",                // String comparison
            @"'\s*OR\s*'1'\s*=\s*'1",   // Classic OR injection
            @"'\s*AND\s*'1'\s*=\s*'1",  // Classic AND injection
            @"\bOR\s+1\s*=\s*1\b",      // Numeric OR injection
            @"\bAND\s+1\s*=\s*1\b",     // Numeric AND injection
            @"'\s*OR\s*'.*?'\s*=\s*'",  // Generic OR string injection
            @"'\s*AND\s*'.*?'\s*=\s*'", // Generic AND string injection
        };

        foreach (var pattern in blindInjectionPatterns)
        {
            if (Regex.IsMatch(sql, pattern, RegexOptions.IgnoreCase))
            {
                throw new SqlValidationException("Direct query contains patterns commonly used in SQL injection attacks.");
            }
        }
    }

    private void ValidateTimeBasedInjectionPatterns(string sql)
    {
        var timeBasedPatterns = new[]
        {
            @"\bIF\s*\(",                // Conditional statements
            @"\bCASE\s+WHEN\b",          // Case statements
            @"\bWAITFOR\b",              // SQL Server wait
            @"\bSLEEP\b",                // MySQL sleep
            @"\bPG_SLEEP\b",             // PostgreSQL sleep
            @"\bBENCHMARK\b",            // MySQL benchmark
            @"\bHEAVY_QUERY\b",          // Custom heavy operations
        };

        foreach (var pattern in timeBasedPatterns)
        {
            if (Regex.IsMatch(sql, pattern, RegexOptions.IgnoreCase))
            {
                throw new SqlValidationException("Direct query contains time-based patterns that could be used for injection attacks.");
            }
        }
    }

    private string RemoveComments(string sql)
    {
        // Remove single-line comments (-- comment)
        sql = Regex.Replace(sql, @"--.*$", "", RegexOptions.Multiline);

        // Remove multi-line comments (/* comment */)
        sql = Regex.Replace(sql, @"/\*.*?\*/", "", RegexOptions.Singleline);

        return sql;
    }

    private string NormalizeWhitespace(string sql)
    {
        // Replace multiple whitespace characters with single space
        return Regex.Replace(sql.Trim(), @"\s+", " ");
    }

    private void ValidateProhibitedKeywords(string sql)
    {
        foreach (var keyword in ProhibitedKeywords)
        {
            // Use word boundaries to match whole words only
            var pattern = $@"\b{Regex.Escape(keyword)}\b";
            if (Regex.IsMatch(sql, pattern, RegexOptions.IgnoreCase))
            {
                throw new SqlValidationException($"Prohibited SQL keyword detected: {keyword}. Only SELECT queries are allowed.");
            }
        }
    }

    private void ValidateSelectOnly(string sql)
    {
        // Check if the query starts with SELECT (after removing whitespace)
        var trimmedSql = sql.TrimStart();
        if (!trimmedSql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            throw new SqlValidationException("Only SELECT statements are allowed. Query must start with SELECT.");
        }

        // Check for multiple statements (semicolon separation)
        var statements = sql.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (statements.Length > 1)
        {
            // Allow only if the last statement is empty (trailing semicolon)
            var nonEmptyStatements = statements.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            if (nonEmptyStatements.Length > 1)
            {
                throw new SqlValidationException("Multiple SQL statements are not allowed. Only single SELECT queries are permitted.");
            }
        }
    }

    private void ValidateSuspiciousPatterns(string sql)
    {
        var suspiciousPatterns = new[]
        {
            @"\bxp_cmdshell\b",           // SQL Server command execution
            @"\bsp_executesql\b",         // Dynamic SQL execution
            @"\bEXEC\s*\(",              // Execute with parentheses
            @"\bEXECUTE\s*\(",           // Execute with parentheses
            @";\s*--",                   // Statement termination with comment
            @"\bUNION\s+ALL\s+SELECT\b", // Potential injection pattern
            @"\bINTO\s+OUTFILE\b",       // MySQL file operations
            @"\bLOAD_FILE\b",            // MySQL file operations
            @"\bINTO\s+DUMPFILE\b"       // MySQL file operations
        };

        foreach (var pattern in suspiciousPatterns)
        {
            if (Regex.IsMatch(sql, pattern, RegexOptions.IgnoreCase))
            {
                throw new SqlValidationException($"Suspicious SQL pattern detected. This query contains potentially dangerous constructs.");
            }
        }
    }

    private void ValidateParenthesesBalance(string sql)
    {
        int openCount = 0;
        int closeCount = 0;

        foreach (char c in sql)
        {
            if (c == '(') openCount++;
            if (c == ')') closeCount++;
        }

        if (openCount != closeCount)
        {
            throw new SqlValidationException("Unbalanced parentheses detected in SQL query.");
        }
    }
}