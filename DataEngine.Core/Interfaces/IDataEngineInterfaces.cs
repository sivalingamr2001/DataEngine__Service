using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using System.Data;

namespace DataEngine.Core.Interfaces;

// ─────────────────────────────────────────────────────────────────────────────
// Query Engine
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Executes read-only queries with full security validation, pagination, and optional enrichment.
/// </summary>
public interface IFetchQueryEngine
{
    /// <summary>
    /// Execute a read-only query based on <paramref name="config"/>.
    /// </summary>
    /// <exception cref="Exceptions.QueryExecutionException">Query number not found or execution failed.</exception>
    /// <exception cref="Exceptions.SqlGuardianException">Query failed security validation.</exception>
    /// <exception cref="Exceptions.ParameterValidationException">Missing or invalid parameters.</exception>
    /// <exception cref="Exceptions.PaginationException">Page size or number out of bounds.</exception>
    Task<FetchResult<Dictionary<string, object?>>> ExecuteQueryAsync(FetchConfig config, CancellationToken ct = default);
}

// ─────────────────────────────────────────────────────────────────────────────
// Transaction Engine
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Processes create, update, and delete transactions with field mapper-driven or model-binding paths.
/// </summary>
public interface ITransactionEngine
{
    /// <summary>
    /// Process a transaction request (INSERT, UPDATE, DELETE) atomically.
    /// </summary>
    /// <exception cref="Exceptions.TransactionProcessingException">Transaction failed at any stage.</exception>
    /// <exception cref="Exceptions.IdentifierValidationException">Invalid table or column identifier.</exception>
    Task<TransactionResult> ProcessTransactionAsync(TransactionRequest request, CancellationToken ct = default);
}

// ─────────────────────────────────────────────────────────────────────────────
// SQL Guardian (Security)
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Validates SQL queries and identifiers against injection attacks.
/// All methods are pure — no side effects.
/// </summary>
public interface ISqlGuardian
{
    /// <summary>Validate a stored query definition is read-only.</summary>
    /// <exception cref="Exceptions.SqlGuardianException">Query contains forbidden patterns.</exception>
    void ValidateReadOnlyQuery(string queryText);

    /// <summary>Validate a direct/raw SQL query with enhanced checks.</summary>
    /// <exception cref="Exceptions.SqlGuardianException">Query contains forbidden patterns.</exception>
    void ValidateDirectQuery(string queryText);

    /// <summary>Validate a database identifier (table/column name) against whitelist.</summary>
    /// <exception cref="Exceptions.IdentifierValidationException">Identifier contains illegal characters.</exception>
    string ValidateIdentifier(string identifier, string context);

    /// <summary>Validate that all required parameters are present in the query.</summary>
    /// <exception cref="Exceptions.ParameterValidationException">Missing required parameters.</exception>
    void ValidateInputParameters(string queryText, Dictionary<string, object?> parameters);

    /// <summary>Check if a string value contains suspicious SQL injection patterns.</summary>
    bool ContainsSuspiciousContent(string value);

    /// <summary>Sanitize a field name for use in ORDER BY or filter conditions.</summary>
    string SanitizeFieldName(string fieldName);
}

// ─────────────────────────────────────────────────────────────────────────────
// Repositories
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Retrieves stored query definitions by query number.</summary>
public interface IQueryRepository
{
    Task<QueryDefinition?> GetQueryDefinitionAsync(int queryNumber, CancellationToken ct = default);
}

/// <summary>Retrieves field mappers for a given entity/table name.</summary>
public interface IFieldMapperRepository
{
    Task<IReadOnlyList<FieldMapper>> GetFieldMappersAsync(string entityName, IDbTransaction? transaction = null, CancellationToken ct = default);
}

// ─────────────────────────────────────────────────────────────────────────────
// Data Provider (Abstraction over ADO.NET)
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Low-level database operations. Implementations wrap Dapper or raw ADO.NET.
/// </summary>
public interface IDataProvider
{
    Task<IReadOnlyList<Dictionary<string, object?>>> ExecuteQueryAsync(
        string sql,
        object? parameters,
        IDbTransaction? transaction = null,
        CancellationToken ct = default);

    Task<int> ExecuteNonQueryAsync(
        string sql,
        object? parameters,
        IDbTransaction? transaction = null,
        CancellationToken ct = default);

    Task<object?> ExecuteScalarAsync(
        string sql,
        object? parameters,
        IDbTransaction? transaction = null,
        CancellationToken ct = default);

    Task<T?> ExecuteInsertWithReturnAsync<T>(
        string tableName,
        string returnColumn,
        object parameters,
        IDbTransaction? transaction = null,
        CancellationToken ct = default);

    Task ExecuteInTransactionAsync(Func<IDbConnection, IDbTransaction, Task> action, CancellationToken ct = default);
    Task<T> ExecuteInTransactionAsync<T>(Func<IDbConnection, IDbTransaction, Task<T>> action, CancellationToken ct = default);

    string FormatTableName(string tableName);
    string GetParameterPlaceholder(string parameterName);
}

// ─────────────────────────────────────────────────────────────────────────────
// Supporting Services (Stubs for future expansion)
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Validates transaction data before persistence. Stub for future expansion.</summary>
public interface IValidationService
{
    Task<ValidationResult> ValidateAsync(
        string entityName,
        Dictionary<string, object> data,
        IDbTransaction? transaction = null,
        CancellationToken ct = default);
}

public sealed record ValidationResult
{
    public bool IsValid { get; init; }
    public IReadOnlyList<ValidationError> Errors { get; init; } = Array.Empty<ValidationError>();
}

/// <summary>Writes audit logs for data changes. Stub for future expansion.</summary>
public interface IAuditService
{
    Task AuditAsync(
        string tableName,
        object recordId,
        AuditOperation operation,
        string modifiedBy,
        Dictionary<string, object>? newData = null,
        Dictionary<string, object?>? oldData = null,
        CancellationToken ct = default);
}

/// <summary>Converts values between .NET types and database types.</summary>
public interface IDataTypeConverter
{
    object? ConvertValue(object? input, string dataType, string? defaultValue, string fieldName,
        string? sequenceName = null, string? properties = null);
}
