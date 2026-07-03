using DataEngine.Core.Domain;
using Microsoft.Extensions.Logging;
using System.Data;

namespace DataEngine.Core.Repository;

internal class FieldMapperRepository
{
    private readonly IDatabaseConnectionFactory _connectionFactory;
    private readonly DatabaseConfig _databaseConfig;
    private readonly ILogger _logger;

    public FieldMapperRepository(
        IDatabaseConnectionFactory connectionFactory,
        DatabaseConfig databaseConfig,
        ILogger logger)
    {
        _connectionFactory = connectionFactory;
        _databaseConfig = databaseConfig;
        _logger = logger;
    }

    public async Task<List<FieldMapper>> GetFieldMappersAsync(string tableName)
    {
        return await GetFieldMappersForTablesAsync(new List<string> { tableName });
    }

    /// <summary>
    /// Get field mappers for multiple tables in a single database call (with caching)
    /// </summary>
    public async Task<List<FieldMapper>> GetFieldMappersForTablesAsync(List<string> tableNames)
    {
        if (!tableNames.Any())
            return new List<FieldMapper>();

        // Create cache key from sorted table names for consistency
        var sortedTables = tableNames.OrderBy(t => t).ToList();
        var cacheKey = $"fieldmappers_{string.Join("_", sortedTables)}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddFieldMappersAsync(
            cacheKey,
            async () => await GetFieldMappersFromDatabaseAsync(sortedTables),
            _logger
        );
    }

    /// <summary>
    /// Get field mappers for multiple tables using shared connection (with caching)
    /// </summary>
    public async Task<List<FieldMapper>> GetFieldMappersForTablesAsync(List<string> tableNames, IOperationScope operationScope)
    {
        if (!tableNames.Any())
            return new List<FieldMapper>();

        // Create cache key from sorted table names for consistency
        var sortedTables = tableNames.OrderBy(t => t).ToList();
        var cacheKey = $"fieldmappers_{string.Join("_", sortedTables)}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddFieldMappersAsync(
            cacheKey,
            async () => await GetFieldMappersFromDatabaseAsync(sortedTables, operationScope),
            _logger
        );
    }

    private async Task<List<FieldMapper>> GetFieldMappersFromDatabaseAsync(List<string> tableNames)
    {
        var fieldMappers = new List<FieldMapper>();

        try
        {
            using var connection = _connectionFactory.CreateConnection(_databaseConfig);

            // Use async open if available (for modern providers like Npgsql)
            if (connection is Npgsql.NpgsqlConnection npgsqlConnection)
            {
                await npgsqlConnection.OpenAsync();
            }
            else
            {
                connection.Open();
            }

            // Build parameterized query for multiple table names
            var tableParams = string.Join(", ", tableNames.Select((_, i) => $"@table{i}"));
            var query = $@"
                SELECT id, entityname, fieldname, lookuptable, lableidcolumn, lableiddatatype, labelcolumn, groupoptionkey
                FROM fieldmapper 
                WHERE entityname IN ({tableParams})
                  AND (lookuptable IS NOT NULL OR groupoptionkey IS NOT NULL)
                  AND isactive = true";

            using var command = connection.CreateCommand();
            command.CommandText = query;

            // Add table name parameters
            for (int i = 0; i < tableNames.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@table{i}";
                param.Value = tableNames[i];
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    fieldMappers.Add(new FieldMapper
                    {
                        Id = reader.GetInt32(0),
                        TableName = reader.GetString(1),
                        FieldName = reader.GetString(2),
                        LookupTable = reader.IsDBNull(3) ? null : reader.GetString(3),
                        LookupIdColumn = reader.IsDBNull(4) ? "id" : reader.GetString(4),
                        LookupIdColumnDataType = reader.IsDBNull(5) ? "int" : reader.GetString(5),
                        LabelColumn = reader.IsDBNull(6) ? null : reader.GetString(6),
                        GroupOptionKey = reader.IsDBNull(7) ? null : reader.GetInt32(7)
                    });
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    fieldMappers.Add(new FieldMapper
                    {
                        Id = reader.GetInt32(0),
                        TableName = reader.GetString(1),
                        FieldName = reader.GetString(2),
                        LookupTable = reader.IsDBNull(3) ? null : reader.GetString(3),
                        LookupIdColumn = reader.IsDBNull(4) ? "id" : reader.GetString(4),
                        LookupIdColumnDataType = reader.IsDBNull(5) ? "int" : reader.GetString(5),
                        LabelColumn = reader.IsDBNull(6) ? null : reader.GetString(6),
                        GroupOptionKey = reader.IsDBNull(7) ? null : reader.GetInt32(7)
                    });
                }
            }

            _logger.LogInformation("Retrieved {Count} field mappers for {TableCount} tables from database",
                fieldMappers.Count, tableNames.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving field mappers for tables: {TableNames}",
                string.Join(", ", tableNames));
            throw;
        }

        return fieldMappers;
    }

    private async Task<List<FieldMapper>> GetFieldMappersFromDatabaseAsync(List<string> tableNames, IOperationScope operationScope)
    {
        var fieldMappers = new List<FieldMapper>();

        try
        {
            await operationScope.EnsureConnectionOpenAsync();

            // Build parameterized query for multiple table names
            var tableParams = string.Join(", ", tableNames.Select((_, i) => $"@table{i}"));
            var query = $@"
                SELECT id, entityname, fieldname, lookuptable, lableidcolumn, lableiddatatype, labelcolumn, groupoptionkey
                FROM fieldmapper 
                WHERE entityname IN ({tableParams})
                  AND (lookuptable IS NOT NULL OR groupoptionkey IS NOT NULL)
                  AND isactive = true";

            using var command = await operationScope.CreateCommandAsync(query);

            // Add table name parameters
            for (int i = 0; i < tableNames.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@table{i}";
                param.Value = tableNames[i];
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    fieldMappers.Add(new FieldMapper
                    {
                        Id = reader.GetInt32(0),
                        TableName = reader.GetString(1),
                        FieldName = reader.GetString(2),
                        LookupTable = reader.IsDBNull(3) ? null : reader.GetString(3),
                        LookupIdColumn = reader.IsDBNull(4) ? "id" : reader.GetString(4),
                        LookupIdColumnDataType = reader.IsDBNull(5) ? "int" : reader.GetString(5),
                        LabelColumn = reader.IsDBNull(6) ? null : reader.GetString(6),
                        GroupOptionKey = reader.IsDBNull(7) ? null : reader.GetInt32(7)
                    });
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    fieldMappers.Add(new FieldMapper
                    {
                        Id = reader.GetInt32(0),
                        TableName = reader.GetString(1),
                        FieldName = reader.GetString(2),
                        LookupTable = reader.IsDBNull(3) ? null : reader.GetString(3),
                        LookupIdColumn = reader.IsDBNull(4) ? "id" : reader.GetString(4),
                        LookupIdColumnDataType = reader.IsDBNull(5) ? "int" : reader.GetString(5),
                        LabelColumn = reader.IsDBNull(6) ? null : reader.GetString(6),
                        GroupOptionKey = reader.IsDBNull(7) ? null : reader.GetInt32(7)
                    });
                }
            }

            _logger.LogInformation("Retrieved {Count} field mappers for {TableCount} tables from database using shared connection",
                fieldMappers.Count, tableNames.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving field mappers for tables: {TableNames}",
                string.Join(", ", tableNames));
            throw;
        }

        return fieldMappers;
    }

    public async Task<Dictionary<string, ReferenceLabel>> GetReferenceLabelsAsync(
        string lookupTable,
        string lookupIdColumn,
        string lookupIdColumnDataType,
        string labelColumn,
        List<object> ids)
    {
        if (!ids.Any())
            return new Dictionary<string, ReferenceLabel>();

        // Create cache key from table and sorted IDs
        var sortedIds = ids.Select(id => id.ToString()).OrderBy(id => id).ToList();
        var cacheKey = $"reflabels_{lookupTable}_{lookupIdColumn}_{string.Join("_", sortedIds.Take(10))}_{ids.Count}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddReferenceLabelsAsync(
            cacheKey,
            async () => await GetReferenceLabelsFromDatabaseAsync(
                lookupTable, lookupIdColumn, lookupIdColumnDataType, labelColumn, ids),
            _logger
        );
    }

    public async Task<Dictionary<string, ReferenceLabel>> GetReferenceLabelsAsync(
        string lookupTable,
        string lookupIdColumn,
        string lookupIdColumnDataType,
        string labelColumn,
        List<object> ids,
        IOperationScope operationScope)
    {
        if (!ids.Any())
            return new Dictionary<string, ReferenceLabel>();

        // Create cache key from table and sorted IDs
        var sortedIds = ids.Select(id => id.ToString()).OrderBy(id => id).ToList();
        var cacheKey = $"reflabels_{lookupTable}_{lookupIdColumn}_{string.Join("_", sortedIds.Take(10))}_{ids.Count}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddReferenceLabelsAsync(
            cacheKey,
            async () => await GetReferenceLabelsFromDatabaseAsync(
                lookupTable, lookupIdColumn, lookupIdColumnDataType, labelColumn, ids, operationScope),
            _logger
        );
    }

    private async Task<Dictionary<string, ReferenceLabel>> GetReferenceLabelsFromDatabaseAsync(
        string lookupTable,
        string lookupIdColumn,
        string lookupIdColumnDataType,
        string labelColumn,
        List<object> ids)
    {
        var referenceLabels = new Dictionary<string, ReferenceLabel>();

        try
        {
            using var connection = _connectionFactory.CreateConnection(_databaseConfig);

            // Use async open if available (for modern providers like Npgsql)
            if (connection is Npgsql.NpgsqlConnection npgsqlConnection)
            {
                await npgsqlConnection.OpenAsync();
            }
            else
            {
                connection.Open();
            }

            // Build parameterized query for multiple IDs
            var idParams = string.Join(", ", ids.Select((_, i) => $"@id{i}"));
            var query = $"SELECT {lookupIdColumn}, {labelColumn} FROM {lookupTable} WHERE {lookupIdColumn} IN ({idParams})";

            using var command = connection.CreateCommand();
            command.CommandText = query;

            for (int i = 0; i < ids.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@id{i}";
                param.Value = ConvertIdValueToProperType(ids[i], lookupIdColumnDataType);
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    var id = reader.GetValue(0);
                    var label = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

                    referenceLabels[id.ToString()!] = new ReferenceLabel
                    {
                        Id = id,
                        Label = label
                    };
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    var id = reader.GetValue(0);
                    var label = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

                    referenceLabels[id.ToString()!] = new ReferenceLabel
                    {
                        Id = id,
                        Label = label
                    };
                }
            }

            _logger.LogInformation("Retrieved {Count} reference labels from {LookupTable} from database",
                referenceLabels.Count, lookupTable);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving reference labels from {LookupTable}", lookupTable);
            throw;
        }

        return referenceLabels;
    }

    private async Task<Dictionary<string, ReferenceLabel>> GetReferenceLabelsFromDatabaseAsync(
        string lookupTable,
        string lookupIdColumn,
        string lookupIdColumnDataType,
        string labelColumn,
        List<object> ids,
        IOperationScope operationScope)
    {
        var referenceLabels = new Dictionary<string, ReferenceLabel>();

        try
        {
            await operationScope.EnsureConnectionOpenAsync();

            // Build parameterized query for multiple IDs
            var idParams = string.Join(", ", ids.Select((_, i) => $"@id{i}"));
            var query = $"SELECT {lookupIdColumn}, {labelColumn} FROM {lookupTable} WHERE {lookupIdColumn} IN ({idParams})";

            using var command = await operationScope.CreateCommandAsync(query);

            for (int i = 0; i < ids.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@id{i}";
                param.Value = ConvertIdValueToProperType(ids[i], lookupIdColumnDataType);
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    var id = reader.GetValue(0);
                    var label = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

                    referenceLabels[id.ToString()!] = new ReferenceLabel
                    {
                        Id = id,
                        Label = label
                    };
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    var id = reader.GetValue(0);
                    var label = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

                    referenceLabels[id.ToString()!] = new ReferenceLabel
                    {
                        Id = id,
                        Label = label
                    };
                }
            }

            _logger.LogInformation("Retrieved {Count} reference labels from {LookupTable} from database using shared connection",
                referenceLabels.Count, lookupTable);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving reference labels from {LookupTable}", lookupTable);
            throw;
        }

        return referenceLabels;
    }

    private object ConvertIdValueToProperType(object value, string dataType)
    {
        if (value == null || value == DBNull.Value)
            return DBNull.Value;

        var valueStr = value.ToString();
        if (string.IsNullOrEmpty(valueStr))
            return DBNull.Value;

        try
        {
            return dataType?.ToLower() switch
            {
                "int" or "integer" => Convert.ToInt32(value),
                "bigint" or "long" => Convert.ToInt64(value),
                "guid" or "uuid" => value is Guid ? value : Guid.Parse(valueStr),
                "string" or "varchar" or "text" => valueStr,
                "decimal" or "numeric" => Convert.ToDecimal(value),
                "float" or "double" => Convert.ToDouble(value),
                _ => value  // Return as-is if type is unknown
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to convert ID value '{Value}' to type '{DataType}'. Using original value.", value, dataType);
            return value;
        }
    }

    public async Task<Dictionary<int, SelectOption>> GetSelectOptionsAsync(
        int groupOptionKey,
        List<int> optionKeys)
    {
        if (!optionKeys.Any())
            return new Dictionary<int, SelectOption>();

        // Create cache key from group key and sorted option keys
        var sortedKeys = optionKeys.OrderBy(k => k).ToList();
        var cacheKey = $"selectopts_{groupOptionKey}_{string.Join("_", sortedKeys.Take(10))}_{optionKeys.Count}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddSelectOptionsAsync(
            cacheKey,
            async () => await GetSelectOptionsFromDatabaseAsync(groupOptionKey, optionKeys),
            _logger
        );
    }

    public async Task<Dictionary<int, SelectOption>> GetSelectOptionsAsync(
        int groupOptionKey,
        List<int> optionKeys,
        IOperationScope operationScope)
    {
        if (!optionKeys.Any())
            return new Dictionary<int, SelectOption>();

        // Create cache key from group key and sorted option keys
        var sortedKeys = optionKeys.OrderBy(k => k).ToList();
        var cacheKey = $"selectopts_{groupOptionKey}_{string.Join("_", sortedKeys.Take(10))}_{optionKeys.Count}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddSelectOptionsAsync(
            cacheKey,
            async () => await GetSelectOptionsFromDatabaseAsync(groupOptionKey, optionKeys, operationScope),
            _logger
        );
    }

    private async Task<Dictionary<int, SelectOption>> GetSelectOptionsFromDatabaseAsync(
        int groupOptionKey,
        List<int> optionKeys)
    {
        var selectOptions = new Dictionary<int, SelectOption>();

        try
        {
            using var connection = _connectionFactory.CreateConnection(_databaseConfig);

            // Use async open if available (for modern providers like Npgsql)
            if (connection is Npgsql.NpgsqlConnection npgsqlConnection)
            {
                await npgsqlConnection.OpenAsync();
            }
            else
            {
                connection.Open();
            }

            // Build parameterized query for multiple option keys
            var optionParams = string.Join(", ", optionKeys.Select((_, i) => $"@option{i}"));
            var query = $@"
                SELECT optionkey, code, translationkey 
                FROM selectoptions 
                WHERE groupkey = @groupKey 
                  AND optionkey IN ({optionParams})
                  AND isactive = true";

            using var command = connection.CreateCommand();
            command.CommandText = query;

            // Add groupKey parameter
            var groupParam = command.CreateParameter();
            groupParam.ParameterName = "@groupKey";
            groupParam.Value = groupOptionKey;
            command.Parameters.Add(groupParam);

            // Add option key parameters
            for (int i = 0; i < optionKeys.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@option{i}";
                param.Value = optionKeys[i];
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    var optionKey = reader.GetInt32(0);
                    var code = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    var translationKey = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);

                    selectOptions[optionKey] = new SelectOption
                    {
                        OptionKey = optionKey,
                        Code = code,
                        TranslationKey = translationKey
                    };
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    var optionKey = reader.GetInt32(0);
                    var code = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    var translationKey = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);

                    selectOptions[optionKey] = new SelectOption
                    {
                        OptionKey = optionKey,
                        Code = code,
                        TranslationKey = translationKey
                    };
                }
            }

            _logger.LogInformation("Retrieved {Count} select options for groupKey {GroupKey} from database",
                selectOptions.Count, groupOptionKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving select options for groupKey {GroupKey}", groupOptionKey);
            throw;
        }

        return selectOptions;
    }

    private async Task<Dictionary<int, SelectOption>> GetSelectOptionsFromDatabaseAsync(
        int groupOptionKey,
        List<int> optionKeys,
        IOperationScope operationScope)
    {
        var selectOptions = new Dictionary<int, SelectOption>();

        try
        {
            await operationScope.EnsureConnectionOpenAsync();

            // Build parameterized query for multiple option keys
            var optionParams = string.Join(", ", optionKeys.Select((_, i) => $"@option{i}"));
            var query = $@"
                SELECT optionkey, code, translationkey 
                FROM selectoptions 
                WHERE groupkey = @groupKey 
                  AND optionkey IN ({optionParams})
                  AND isactive = true";

            using var command = await operationScope.CreateCommandAsync(query);

            // Add groupKey parameter
            var groupParam = command.CreateParameter();
            groupParam.ParameterName = "@groupKey";
            groupParam.Value = groupOptionKey;
            command.Parameters.Add(groupParam);

            // Add option key parameters
            for (int i = 0; i < optionKeys.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@option{i}";
                param.Value = optionKeys[i];
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    var optionKey = reader.GetInt32(0);
                    var code = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    var translationKey = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);

                    selectOptions[optionKey] = new SelectOption
                    {
                        OptionKey = optionKey,
                        Code = code,
                        TranslationKey = translationKey
                    };
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    var optionKey = reader.GetInt32(0);
                    var code = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    var translationKey = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);

                    selectOptions[optionKey] = new SelectOption
                    {
                        OptionKey = optionKey,
                        Code = code,
                        TranslationKey = translationKey
                    };
                }
            }

            _logger.LogInformation("Retrieved {Count} select options for groupKey {GroupKey} from database using shared connection",
                selectOptions.Count, groupOptionKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving select options for groupKey {GroupKey}", groupOptionKey);
            throw;
        }

        return selectOptions;
    }

    // Optimized methods for connection multiplexing support

    /// <summary>
    /// Get field mappers for multiple tables using a provided connection for multiplexing
    /// </summary>
    public async Task<List<FieldMapper>> GetFieldMappersForTablesAsync(List<string> tableNames, IDbConnection connection)
    {
        if (!tableNames.Any())
            return new List<FieldMapper>();

        // Create cache key from sorted table names for consistency
        var sortedTables = tableNames.OrderBy(t => t).ToList();
        var cacheKey = $"fieldmappers_{string.Join("_", sortedTables)}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddFieldMappersAsync(
            cacheKey,
            async () => await GetFieldMappersFromDatabaseAsync(sortedTables, connection),
            _logger
        );
    }

    /// <summary>
    /// Get reference labels using a provided connection for multiplexing
    /// </summary>
    public async Task<Dictionary<string, ReferenceLabel>> GetReferenceLabelsAsync(
        string lookupTable,
        string lookupIdColumn,
        string lookupIdColumnDataType,
        string labelColumn,
        List<object> ids,
        IDbConnection connection)
    {
        if (!ids.Any())
            return new Dictionary<string, ReferenceLabel>();

        // Create cache key from table and sorted IDs
        var sortedIds = ids.Select(id => id.ToString()).OrderBy(id => id).ToList();
        var cacheKey = $"reflabels_{lookupTable}_{lookupIdColumn}_{string.Join("_", sortedIds.Take(10))}_{ids.Count}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddReferenceLabelsAsync(
            cacheKey,
            async () => await GetReferenceLabelsFromDatabaseAsync(
                lookupTable, lookupIdColumn, lookupIdColumnDataType, labelColumn, ids, connection),
            _logger
        );
    }

    /// <summary>
    /// Get select options using a provided connection for multiplexing
    /// </summary>
    public async Task<Dictionary<int, SelectOption>> GetSelectOptionsAsync(
        int groupOptionKey,
        List<int> optionKeys,
        IDbConnection connection)
    {
        if (!optionKeys.Any())
            return new Dictionary<int, SelectOption>();

        // Create cache key from group key and sorted option keys
        var sortedKeys = optionKeys.OrderBy(k => k).ToList();
        var cacheKey = $"selectopts_{groupOptionKey}_{string.Join("_", sortedKeys.Take(10))}_{optionKeys.Count}";

        // Use cache
        return await Services.FieldMapperCache.GetOrAddSelectOptionsAsync(
            cacheKey,
            async () => await GetSelectOptionsFromDatabaseAsync(groupOptionKey, optionKeys, connection),
            _logger
        );
    }

    private async Task<List<FieldMapper>> GetFieldMappersFromDatabaseAsync(List<string> tableNames, IDbConnection connection)
    {
        var fieldMappers = new List<FieldMapper>();

        try
        {
            // Build parameterized query for multiple table names
            var tableParams = string.Join(", ", tableNames.Select((_, i) => $"@table{i}"));
            var query = $@"
                SELECT id, entityname, fieldname, lookuptable, lableidcolumn, lableiddatatype, labelcolumn, groupoptionkey
                FROM fieldmapper 
                WHERE entityname IN ({tableParams})
                  AND (lookuptable IS NOT NULL OR groupoptionkey IS NOT NULL)
                  AND isactive = true";

            using var command = connection.CreateCommand();
            command.CommandText = query;

            // Add table name parameters
            for (int i = 0; i < tableNames.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@table{i}";
                param.Value = tableNames[i];
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    fieldMappers.Add(new FieldMapper
                    {
                        Id = reader.GetInt32(0),
                        TableName = reader.GetString(1),
                        FieldName = reader.GetString(2),
                        LookupTable = reader.IsDBNull(3) ? null : reader.GetString(3),
                        LookupIdColumn = reader.IsDBNull(4) ? "id" : reader.GetString(4),
                        LookupIdColumnDataType = reader.IsDBNull(5) ? "int" : reader.GetString(5),
                        LabelColumn = reader.IsDBNull(6) ? null : reader.GetString(6),
                        GroupOptionKey = reader.IsDBNull(7) ? null : reader.GetInt32(7)
                    });
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    fieldMappers.Add(new FieldMapper
                    {
                        Id = reader.GetInt32(0),
                        TableName = reader.GetString(1),
                        FieldName = reader.GetString(2),
                        LookupTable = reader.IsDBNull(3) ? null : reader.GetString(3),
                        LookupIdColumn = reader.IsDBNull(4) ? "id" : reader.GetString(4),
                        LookupIdColumnDataType = reader.IsDBNull(5) ? "int" : reader.GetString(5),
                        LabelColumn = reader.IsDBNull(6) ? null : reader.GetString(6),
                        GroupOptionKey = reader.IsDBNull(7) ? null : reader.GetInt32(7)
                    });
                }
            }

            _logger.LogInformation("Retrieved {Count} field mappers for {TableCount} tables from database using provided connection",
                fieldMappers.Count, tableNames.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving field mappers for tables: {TableNames}",
                string.Join(", ", tableNames));
            throw;
        }

        return fieldMappers;
    }

    private async Task<Dictionary<string, ReferenceLabel>> GetReferenceLabelsFromDatabaseAsync(
        string lookupTable,
        string lookupIdColumn,
        string lookupIdColumnDataType,
        string labelColumn,
        List<object> ids,
        IDbConnection connection)
    {
        var referenceLabels = new Dictionary<string, ReferenceLabel>();

        try
        {
            // Build parameterized query for multiple IDs
            var idParams = string.Join(", ", ids.Select((_, i) => $"@id{i}"));
            var query = $"SELECT {lookupIdColumn}, {labelColumn} FROM {lookupTable} WHERE {lookupIdColumn} IN ({idParams})";

            using var command = connection.CreateCommand();
            command.CommandText = query;

            for (int i = 0; i < ids.Count; i++)
            {
                var param = command.CreateParameter();
                param.ParameterName = $"@id{i}";
                param.Value = ConvertIdValueToProperType(ids[i], lookupIdColumnDataType);
                command.Parameters.Add(param);
            }

            using var reader = command.ExecuteReader();

            // Use async read if available (for modern providers like Npgsql)
            if (reader is Npgsql.NpgsqlDataReader npgsqlReader)
            {
                while (await npgsqlReader.ReadAsync())
                {
                    var id = reader.GetValue(0);
                    var label = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

                    referenceLabels[id.ToString()!] = new ReferenceLabel
                    {
                        Id = id,
                        Label = label
                    };
                }
            }
            else
            {
                // Fallback to synchronous read for other providers
                while (reader.Read())
                {
                    var id = reader.GetValue(0);
                    var label = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);

                    referenceLabels[id.ToString()!] = new ReferenceLabel
                    {
                        Id = id,
                        Label = label
                    };
                }
            }

            _logger.LogInformation("Retrieved {Count} reference labels from {LookupTable} from database using provided connection",
                referenceLabels.Count, lookupTable);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving reference labels from {LookupTable}", lookupTable);
            throw;
        }

        return referenceLabels;
    }
}
