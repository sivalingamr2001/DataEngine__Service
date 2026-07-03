using Dapper;
using DataEngine.Core.Domain;
using DataEngine.Core.Interfaces;
using global::DataEngine.Core.Enums;
using Microsoft.Extensions.Logging;
using System.Data;
using System.Data.Common;

namespace DataEngine.Core.Services;

/// <summary>
/// Dapper-based implementation of <see cref="IDataProvider"/>.
/// Handles connection management, parameterized queries, and transaction scoping.
/// </summary>
public sealed class DapperDataProvider : IDataProvider
{
    private readonly DatabaseConfig _config;
    private readonly ILogger<DapperDataProvider> _logger;

    public DapperDataProvider(DatabaseConfig config, ILogger<DapperDataProvider> logger)
    {
        _config = config;
        _logger = logger;
    }

    public async Task<IReadOnlyList<Dictionary<string, object?>>> ExecuteQueryAsync(
        string sql, object? parameters, IDbTransaction? transaction = null, CancellationToken ct = default)
    {
        var connection = transaction?.Connection;
        var ownsConnection = connection == null;

        if (ownsConnection)
        {
            connection = CreateConnection();
            await ((DbConnection)connection).OpenAsync(ct);
        }

        try
        {
            var result = await connection.QueryAsync(sql, parameters, transaction,
                commandTimeout: _config.CommandTimeoutSeconds);

            return result.Select(row =>
            {
                var dict = new Dictionary<string, object?>();
                foreach (var kvp in (IDictionary<string, object>)row)
                {
                    dict[kvp.Key] = kvp.Value is DBNull ? null : kvp.Value;
                }
                return dict;
            }).ToList();
        }
        finally
        {
            if (ownsConnection)
            {
                connection.Dispose();
            }
        }
    }

    public async Task<int> ExecuteNonQueryAsync(
        string sql, object? parameters, IDbTransaction? transaction = null, CancellationToken ct = default)
    {
        var connection = transaction?.Connection;
        var ownsConnection = connection == null;

        if (ownsConnection)
        {
            connection = CreateConnection();
            await ((DbConnection)connection).OpenAsync(ct);
        }

        try
        {
            return await connection.ExecuteAsync(sql, parameters, transaction,
                commandTimeout: _config.CommandTimeoutSeconds);
        }
        finally
        {
            if (ownsConnection)
            {
                connection.Dispose();
            }
        }
    }

    public async Task<object?> ExecuteScalarAsync(
        string sql, object? parameters, IDbTransaction? transaction = null, CancellationToken ct = default)
    {
        var connection = transaction?.Connection;
        var ownsConnection = connection == null;

        if (ownsConnection)
        {
            connection = CreateConnection();
            await ((DbConnection)connection).OpenAsync(ct);
        }

        try
        {
            return await connection.ExecuteScalarAsync(sql, parameters, transaction,
                commandTimeout: _config.CommandTimeoutSeconds);
        }
        finally
        {
            if (ownsConnection)
            {
                connection.Dispose();
            }
        }
    }

    public async Task<T?> ExecuteInsertWithReturnAsync<T>(
        string tableName, string returnColumn, object parameters, IDbTransaction? transaction = null, CancellationToken ct = default)
    {
        var sql = _config.Provider switch
        {
            DatabaseProvider.PostgreSQL =>
                $"INSERT INTO {tableName} ({string.Join(", ", ((IDictionary<string, object>)parameters).Keys)}) " +
                $"VALUES ({string.Join(", ", ((IDictionary<string, object>)parameters).Keys.Select(k => $"@{k}"))}) " +
                $"RETURNING {returnColumn}",
            DatabaseProvider.SqlServer =>
                $"INSERT INTO {tableName} ({string.Join(", ", ((IDictionary<string, object>)parameters).Keys)}) " +
                $"OUTPUT INSERTED.{returnColumn} " +
                $"VALUES ({string.Join(", ", ((IDictionary<string, object>)parameters).Keys.Select(k => $"@{k}"))})",
            DatabaseProvider.MySQL =>
                $"INSERT INTO {tableName} ({string.Join(", ", ((IDictionary<string, object>)parameters).Keys)}) " +
                $"VALUES ({string.Join(", ", ((IDictionary<string, object>)parameters).Keys.Select(k => $"@{k}"))}); " +
                $"SELECT LAST_INSERT_ID();",
            _ => throw new NotSupportedException($"Provider {_config.Provider} not supported for insert-with-return.")
        };

        var result = await ExecuteScalarAsync(sql, parameters, transaction, ct);
        return result is not null ? (T)Convert.ChangeType(result, typeof(T)) : default;
    }

    public async Task ExecuteInTransactionAsync(Func<IDbConnection, IDbTransaction, Task> action, CancellationToken ct = default)
    {
        await ExecuteInTransactionAsync(async (conn, txn) =>
        {
            await action(conn, txn);
            return true;
        }, ct);
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<IDbConnection, IDbTransaction, Task<T>> action, CancellationToken ct = default)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        try
        {
            var result = await action(connection, (IDbTransaction)transaction);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Transaction failed, rolling back.");
            await transaction.RollbackAsync(ct);
            throw;
        }
    }

    public string FormatTableName(string tableName)
    {
        return _config.Provider switch
        {
            DatabaseProvider.PostgreSQL => $"\"{tableName}\"",
            DatabaseProvider.SqlServer => $"[{tableName}]",
            _ => tableName
        };
    }

    public string GetParameterPlaceholder(string parameterName)
    {
        return $"@{parameterName}";
    }

    private DbConnection CreateConnection()
    {
        return _config.Provider switch
        {
            DatabaseProvider.MySQL => new MySqlConnector.MySqlConnection(_config.ConnectionString),
            _ => throw new NotSupportedException($"Database provider {_config.Provider} is not supported.")
        };
    }
}
