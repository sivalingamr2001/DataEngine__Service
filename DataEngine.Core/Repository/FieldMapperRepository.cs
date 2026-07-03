
using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Exceptions;
using DataEngine.Core.Interfaces;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using System.Data;
using System.Data.Common;

namespace DataEngine.Core.Repository;

/// <summary>
/// Retrieves field mapper configurations from the database.
/// No caching, no reference labels, no select options — pure field-to-column mapping.
/// Supports MySQL and Oracle only.
/// </summary>
public sealed class FieldMapperRepository : IFieldMapperRepository
{
    private readonly DatabaseConfig _databaseConfig;
    private readonly ISqlGuardian _sqlGuardian;
    private readonly ILogger<FieldMapperRepository> _logger;

    public FieldMapperRepository(
        DatabaseConfig databaseConfig,
        ISqlGuardian sqlGuardian,
        ILogger<FieldMapperRepository> logger)
    {
        _databaseConfig = databaseConfig;
        _sqlGuardian = sqlGuardian;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FieldMapper>> GetFieldMappersAsync(string entityName, IDbTransaction? transaction = null, CancellationToken ct = default)
    {
        var fieldMappers = new List<FieldMapper>();

        if (string.IsNullOrWhiteSpace(entityName) || string.IsNullOrWhiteSpace(_databaseConfig.ConnectionString))
        {
            return fieldMappers;
        }

        try
        {
            // 1. Establish direct connection using the raw connection string
            using var connection = new MySqlConnection(_databaseConfig.ConnectionString);
            await connection.OpenAsync();

            // 2. Simplified single table matching query
            const string query = @"
            SELECT 
                field_name,
                column_name,
                data_type,
                NULL AS default_value,
                NULL AS sequence_name,
                '' AS properties,
                1 AS is_active,
                allow_update
            FROM field_mappers 
            WHERE table_name = @entityName";

            using var command = connection.CreateCommand();
            command.CommandText = query;

            // 3. Add single parameter binding safely
            var param = command.CreateParameter();
            param.ParameterName = "@tableName";
            param.Value = entityName;
            command.Parameters.Add(param);

            // 4. Run asynchronous reader mapping sequence
            using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                string fieldName = reader.IsDBNull(reader.GetOrdinal("field_name")) ? string.Empty : reader.GetString(reader.GetOrdinal("field_name"));
                string columnName = reader.IsDBNull(reader.GetOrdinal("column_name")) ? fieldName : reader.GetString(reader.GetOrdinal("column_name"));
                string dataType = reader.IsDBNull(reader.GetOrdinal("data_type")) ? "varchar" : reader.GetString(reader.GetOrdinal("data_type"));

                fieldMappers.Add(new FieldMapper
                {
                    FieldName = fieldName,
                    ColumnName = columnName,
                    DataType = dataType,
                    DefaultValue = reader.IsDBNull(reader.GetOrdinal("default_value")) ? null : reader.GetString(reader.GetOrdinal("default_value")),
                    SequenceName = reader.IsDBNull(reader.GetOrdinal("sequence_name")) ? null : reader.GetString(reader.GetOrdinal("sequence_name")),
                    Properties = reader.IsDBNull(reader.GetOrdinal("properties")) ? string.Empty : reader.GetString(reader.GetOrdinal("properties")),
                    IsActive = reader.IsDBNull(reader.GetOrdinal("is_active")) || reader.GetBoolean(reader.GetOrdinal("is_active")),
                    AllowUpdate = reader.IsDBNull(reader.GetOrdinal("allow_update")) || reader.GetBoolean(reader.GetOrdinal("allow_update"))
                });
            }

            _logger.LogInformation("Retrieved {Count} field mappers for table '{TableName}' from database.",
                fieldMappers.Count, entityName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving field mappers for table: {TableName}", entityName);
            throw;
        }

        return fieldMappers;
    }

    // ── Private Helpers ────────────────────────────────────────────────────────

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
        // Parameter prefix is handled by the SQL itself; this is just the name
        return name;
    }

    private static void AddParameter(DbCommand command, string parameterName, object value)
    {
        var param = command.CreateParameter();
        param.ParameterName = parameterName;
        param.Value = value ?? DBNull.Value;
        command.Parameters.Add(param);
    }

    private FieldMapper? MapFromReader(DbDataReader reader)
    {
        try
        {
            var fieldName = reader.GetString(0);
            var columnName = reader.GetString(1);
            var dataType = reader.GetString(2);

            if (string.IsNullOrWhiteSpace(fieldName) || string.IsNullOrWhiteSpace(columnName))
            {
                _logger.LogWarning("Skipping field mapper with empty fieldName or columnName.");
                return null;
            }

            return new FieldMapper
            {
                FieldName = fieldName,
                ColumnName = columnName,
                DataType = dataType,
                DefaultValue = reader.IsDBNull(3) ? null : reader.GetString(3),
                SequenceName = reader.IsDBNull(4) ? null : reader.GetString(4),
                Properties = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
                IsActive = reader.IsDBNull(6) || reader.GetBoolean(6),
                AllowUpdate = reader.IsDBNull(7) || reader.GetBoolean(7),
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to map field mapper row — skipping.");
            return null;
        }
    }
}
