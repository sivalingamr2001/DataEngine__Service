namespace DataEngine.Core.Exceptions;

/// <summary>Base exception for all DataEngine errors with structured context.</summary>
public abstract class DataEngineException(string errorCode, string message, Exception? inner = null) : Exception(message, inner)
{
    public string ErrorCode { get; } = errorCode;
    public string? Context { get; init; }
}

/// <summary>Query execution failed — includes the query number or text that caused the failure.</summary>
public sealed class QueryExecutionException : DataEngineException
{
    public int? QueryNumber { get; }
    public string? QueryText { get; }

    public QueryExecutionException(int queryNumber, string message, Exception? inner = null)
        : base("QUERY_EXEC_001", $"[QueryNumber={queryNumber}] {message}", inner)
    {
        QueryNumber = queryNumber;
    }

    public QueryExecutionException(string queryText, string message, Exception? inner = null)
        : base("QUERY_EXEC_002", $"[DirectQuery] {message}. Query preview: {Truncate(queryText)}", inner)
    {
        QueryText = queryText;
    }

    private static string Truncate(string? text, int maxLen = 200)
        => text?.Length > maxLen ? text[..maxLen] + "..." : text ?? "(null)";
}

/// <summary>SQL did not pass security validation.</summary>
public sealed class SqlGuardianException(string violation, string? queryPreview = null) : DataEngineException("SQL_GUARD_001", $"SQL security validation failed: {violation}. Query: {queryPreview ?? "(not shown)"}")
{
    public string? Violation { get; } = violation;
}

/// <summary>Invalid or missing input parameters for a query.</summary>
public sealed class ParameterValidationException(string parameterName, string message) : DataEngineException("PARAM_001", $"Parameter validation failed for '{parameterName}': {message}")
{
    public string? ParameterName { get; } = parameterName;
}

/// <summary>Transaction processing failed with detailed context.</summary>
public sealed class TransactionProcessingException(string entityName, string transactionId, string operation, string message, Exception? inner = null) : DataEngineException("TXN_001", $"[Entity={entityName}, TxnId={transactionId}, Op={operation}] {message}", inner)
{
    public string EntityName { get; } = entityName;
    public string TransactionId { get; } = transactionId;
    public string Operation { get; } = operation;
}

/// <summary>Invalid database identifier (table/column name) detected.</summary>
public sealed class IdentifierValidationException(string identifier, string identifierType) : DataEngineException("IDENT_001", $"Invalid {identifierType} identifier: '{identifier}'. Only alphanumeric characters and underscores are permitted.")
{
    public string Identifier { get; } = identifier;
    public string IdentifierType { get; } = identifierType;
}

/// <summary>Pagination or page size limits exceeded.</summary>
public sealed class PaginationException(int requested, int maxAllowed, string parameterName) : DataEngineException("PAGE_001", $"{parameterName}={requested} exceeds maximum allowed value of {maxAllowed}.")
{
    public int RequestedValue { get; } = requested;
    public int MaxAllowed { get; } = maxAllowed;
}
