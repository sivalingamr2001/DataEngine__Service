
using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Exceptions;
using DataEngine.Core.Infrastructure;
using DataEngine.Core.Interfaces;
using DataEngine.Core.Security;
using DataEngine.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Data.Common;

namespace DataEngine.Core.Repository;

/// <summary>
/// Retrieves stored query definitions from the database.
/// Supports MySQL and Oracle only. No caching.
/// </summary>
public sealed class QueryRepository : IQueryRepository
{
    private readonly DatabaseConfig _databaseConfig;
    private readonly ISqlGuardian _sqlGuardian;
    private readonly ILogger<QueryRepository> _logger;

    public QueryRepository(
        DatabaseConfig databaseConfig,
        ISqlGuardian sqlGuardian,
        ILogger<QueryRepository> logger)
    {
        _databaseConfig = databaseConfig;
        _sqlGuardian = sqlGuardian;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<QueryDefinition?> GetQueryDefinitionAsync(int queryNumber, CancellationToken ct = default)
    {
        if (queryNumber <= 0)
        {
            _logger.LogWarning("GetQueryDefinitionAsync called with invalid queryNumber: {QueryNumber}", queryNumber);
            return null;
        }

        // Fixed: Selected ONLY existing columns from your schema definition.
        // Maps your 'id' column to bind with the input parameter.
        var sql = _databaseConfig.Provider switch
        {
            DatabaseProvider.MySQL => """
            SELECT id, definition_key, table_name, description, query_text, is_active
            FROM de_query_definitions
            WHERE id = @queryNumber
            """,

            DatabaseProvider.Oracle => """
            SELECT id, definition_key, table_name, description, query_text, is_active
            FROM de_query_definitions
            WHERE id = :queryNumber
            """,

            _ => throw new NotSupportedException(
                $"Database provider '{_databaseConfig.Provider}' is not supported. Use MySQL or Oracle.")
        };

        try
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(ct);

            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            AddParameter(command, GetParameterName("queryNumber"), queryNumber);

            await using var reader = await command.ExecuteReaderAsync(ct);

            // 1. Advance the cursor to the first record safely
            if (await reader.ReadAsync(ct))
            {
                // 2. Extract values cleanly while the reader cursor is open and active
                var queryDef = new QueryDefinition
                {
                    QueryNumber = reader.GetInt32(reader.GetOrdinal("id")),
                    DefinitionKey = reader.GetString(reader.GetOrdinal("definition_key")),
                    TableName = reader.GetString(reader.GetOrdinal("table_name")),
                    Description = reader.IsDBNull(reader.GetOrdinal("description")) ? null : reader.GetString(reader.GetOrdinal("description")),
                    QueryText = reader.GetString(reader.GetOrdinal("query_text")),
                    IsActive = reader.GetBoolean(reader.GetOrdinal("is_active"))
                };

                _logger.LogDebug("Retrieved query definition {QueryNumber}: {Description}",
                    queryDef.QueryNumber, queryDef.Description);

                return queryDef;
            }

            _logger.LogWarning("Query definition not found for queryNumber: {QueryNumber}", queryNumber);
            return null;
        }
        catch (Exception ex) when (ex is not DataEngineException)
        {
            _logger.LogError(ex, "Failed to retrieve query definition for queryNumber: {QueryNumber}", queryNumber);
            throw;
        }
    }

    /// <summary>
    /// Get all query definitions. Optional — for admin/management use.
    /// </summary>
    public async Task<IReadOnlyList<QueryDefinition>> GetAllQueryDefinitionsAsync(CancellationToken ct = default)
    {
        var sql = _databaseConfig.Provider switch
        {
            DatabaseProvider.MySQL => """
                SELECT query_number, query_text, description, is_fetch_json, fetch_json
                FROM de_query_definitions
                ORDER BY query_number
                """,

            DatabaseProvider.Oracle => """
                SELECT query_number, query_text, description, is_fetch_json, fetch_json
                FROM de_query_definitions
                ORDER BY query_number
                """,

            _ => throw new NotSupportedException(
                $"Database provider '{_databaseConfig.Provider}' is not supported. Use MySQL or Oracle.")
        };

        try
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(ct);

            await using var command = connection.CreateCommand();
            command.CommandText = sql;

            var queries = new List<QueryDefinition>();
            await using var reader = await command.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                var queryDef = MapFromReader(reader);
                queries.Add(queryDef);
            }

            _logger.LogInformation("Retrieved {Count} query definitions from {Provider}.",
                queries.Count, _databaseConfig.Provider);

            return queries;
        }
        catch (Exception ex) when (ex is not DataEngineException)
        {
            _logger.LogError(ex, "Failed to retrieve all query definitions from {Provider}.", _databaseConfig.Provider);
            throw;
        }
    }

    // ── Private Helpers ──────────────────────────────────────────────────────

    private DbConnection CreateConnection()
    {
        return _databaseConfig.Provider switch
        {
            DatabaseProvider.MySQL => new MySqlConnector.MySqlConnection(_databaseConfig.ConnectionString),
            DatabaseProvider.Oracle => new Oracle.ManagedDataAccess.Client.OracleConnection(_databaseConfig.ConnectionString),
            _ => throw new NotSupportedException($"Provider '{_databaseConfig.Provider}' is not supported.")
        };
    }

    private static string GetParameterName(string name)
    {
        return name;
    }

    private static void AddParameter(DbCommand command, string parameterName, object value)
    {
        var param = command.CreateParameter();
        param.ParameterName = parameterName;
        param.Value = value ?? DBNull.Value;
        command.Parameters.Add(param);
    }

    private QueryDefinition MapFromReader(DbDataReader reader)
    {
        return new QueryDefinition
        {
            QueryNumber = reader.GetInt32(0),
            QueryText = reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
            Description = reader.IsDBNull(2) ? null : reader.GetString(2)
        };
    }
}
