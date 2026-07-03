using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Exceptions;
using DataEngine.Core.Interfaces;
using Microsoft.Extensions.Logging;
using System.Data;

namespace DataEngine.Core.Services;

/// <summary>
/// Processes create, update, and delete transactions with security-first SQL generation.
/// All identifiers are whitelist-validated. All values are parameterized.
/// </summary>
public sealed class TransactionEngine : ITransactionEngine
{
    private readonly IDataProvider _dataProvider;
    private readonly ISqlGuardian _sqlGuardian;
    private readonly IFieldMapperRepository _fieldMapperRepository;
    private readonly IDataTypeConverter _dataTypeConverter;
    private readonly IValidationService? _validationService;
    private readonly IAuditService? _auditService;
    private readonly ILogger<TransactionEngine> _logger;

    public TransactionEngine(
        IDataProvider dataProvider,
        ISqlGuardian sqlGuardian,
        IFieldMapperRepository fieldMapperRepository,
        IDataTypeConverter dataTypeConverter,
        ILogger<TransactionEngine> logger,
        IValidationService? validationService = null,
        IAuditService? auditService = null)
    {
        _dataProvider = dataProvider;
        _sqlGuardian = sqlGuardian;
        _fieldMapperRepository = fieldMapperRepository;
        _dataTypeConverter = dataTypeConverter;
        _logger = logger;
        _validationService = validationService;
        _auditService = auditService;
    }

    public async Task<TransactionResult> ProcessTransactionAsync(TransactionRequest request, CancellationToken ct = default)
    {
        var transactionId = string.IsNullOrWhiteSpace(request.TransactionId)
            ? Guid.NewGuid().ToString("N")
            : request.TransactionId;

        _logger.LogInformation("Starting transaction {TransactionId} for entity {EntityName}",
            transactionId, request.TransactionEntityName);

        try
        {
            ValidateRequest(request);

            // Optional: pre-transaction validation
            if (_validationService != null)
            {
                var validationResult = await _validationService.ValidateAsync(
                    request.TransactionEntityName, request.ExtendedProperties, null, ct);

                if (!validationResult.IsValid)
                {
                    var errorMessages = string.Join("; ", validationResult.Errors.Select(e => e.ErrorMessage));
                    _logger.LogWarning("Validation failed for transaction {TransactionId}: {Errors}",
                        transactionId, errorMessages);

                    return new TransactionResult
                    {
                        Success = false,
                        TransactionId = transactionId,
                        Message = $"Validation failed: {errorMessages}",
                        ValidationErrors = validationResult.Errors.ToList()
                    };
                }
            }

            // Execute within transaction scope
            var result = await _dataProvider.ExecuteInTransactionAsync(
                async (connection, transaction) =>
                {
                    var mappers = await _fieldMapperRepository.GetFieldMappersAsync(
                        request.TransactionEntityName, transaction, ct);

                    if (mappers.Count == 0)
                    {
                        throw new TransactionProcessingException(
                            request.TransactionEntityName, transactionId, "ResolveMappers",
                            $"No field mappers found for entity '{request.TransactionEntityName}'. " +
                            "Ensure the entity is registered in the field mapper configuration.");
                    }

                    // Determine operation type and execute
                    var (operationType, recordId, previousData) = await ExecuteMainRecordAsync(
                        request, mappers, transaction, transactionId, ct);

                    // Process child records
                    if (request.RenProps.Count > 0)
                    {
                        await ProcessChildRecordsAsync(request, recordId, transaction, transactionId, ct);
                    }

                    // Process deletions
                    if (request.DelProps.Count > 0)
                    {
                        await ProcessDeletionsAsync(request, transaction, transactionId, ct);
                    }

                    return new TransactionResult
                    {
                        Success = true,
                        TransactionId = transactionId,
                        Message = $"Transaction completed successfully. Operation: {operationType}.",
                        Data = new Dictionary<string, object> { ["RecordId"] = recordId }
                    };
                }, ct).ConfigureAwait(false);

            _logger.LogInformation("Transaction {TransactionId} completed successfully.", transactionId);
            return result;
        }
        catch (DataEngineException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Transaction {TransactionId} failed for entity {EntityName}",
                transactionId, request.TransactionEntityName);

            throw new TransactionProcessingException(
                request.TransactionEntityName, transactionId, "ProcessTransaction",
                $"Unexpected error: {ex.Message}", ex);
        }
    }

    // ── Main Record Operations ─────────────────────────────────────────────────

    private async Task<(string OperationType, object RecordId, Dictionary<string, object?>? PreviousData)> ExecuteMainRecordAsync(
        TransactionRequest request,
        IReadOnlyList<FieldMapper> mappers,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct)
    {
        var operationType = DetermineOperationType(request, mappers);
        object recordId;
        Dictionary<string, object?>? previousData = null;

        if (operationType == "Update")
        {
            (recordId, previousData) = await UpdateMainRecordAsync(request, mappers, transaction, transactionId, ct);
        }
        else
        {
            recordId = await InsertMainRecordAsync(request, mappers, transaction, transactionId, ct);
        }

        return (operationType, recordId, previousData);
    }

    private async Task<object> InsertMainRecordAsync(
        TransactionRequest request,
        IReadOnlyList<FieldMapper> mappers,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct)
    {
        var tableName = _sqlGuardian.ValidateIdentifier(request.TransactionEntityName, "table name");
        var parameters = new Dictionary<string, object>();
        var columns = new List<string>();
        var placeholders = new List<string>();
        object? recordId = null;

        foreach (var mapper in mappers.Where(m => m.IsActive))
        {
            if (mapper.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase))
            {
                recordId = GenerateId(mapper.DataType);
                columns.Add(_sqlGuardian.ValidateIdentifier(mapper.ColumnName, "column name"));
                placeholders.Add(_dataProvider.GetParameterPlaceholder(mapper.ColumnName));
                parameters[mapper.ColumnName] = recordId;
                continue;
            }

            var value = await ResolveFieldValueAsync(request.ExtendedProperties, mapper, recordId, transactionId);
            if (value != null)
            {
                columns.Add(_sqlGuardian.ValidateIdentifier(mapper.ColumnName, "column name"));
                placeholders.Add(_dataProvider.GetParameterPlaceholder(mapper.ColumnName));
                parameters[mapper.ColumnName] = value;
            }
        }

        // Audit fields
        AddAuditColumnsForInsert(columns, placeholders, parameters, request);

        var sql = $"INSERT INTO {tableName} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", placeholders)})";

        _logger.LogDebug("Executing INSERT for transaction {TransactionId}: {Sql}", transactionId, sql);
        await _dataProvider.ExecuteNonQueryAsync(sql, parameters, transaction, ct);

        _logger.LogInformation("Inserted record into {TableName} with ID {RecordId} for transaction {TransactionId}",
            tableName, recordId, transactionId);

        // Audit log (fire-and-forget)
        if (_auditService != null)
        {
            _ = _auditService.AuditAsync(tableName, recordId!, AuditOperation.Create,
                request.UserId, request.ExtendedProperties, null, ct);
        }

        return recordId!;
    }

    private async Task<(object RecordId, Dictionary<string, object?>? PreviousData)> UpdateMainRecordAsync(
        TransactionRequest request,
        IReadOnlyList<FieldMapper> mappers,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct)
    {
        var tableName = _sqlGuardian.ValidateIdentifier(request.TransactionEntityName, "table name");
        var idMapper = mappers.First(m =>
            m.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase));

        if (!request.ExtendedProperties.TryGetValue(idMapper.FieldName, out var idValue) || idValue == null)
        {
            throw new TransactionProcessingException(
                request.TransactionEntityName, transactionId, "Update",
                $"Primary key field '{idMapper.FieldName}' is required for UPDATE operations but was not provided.");
        }

        var recordId = _dataTypeConverter.ConvertValue(idValue, idMapper.DataType, null, idMapper.FieldName);
        if (recordId == null)
        {
            throw new TransactionProcessingException(
                request.TransactionEntityName, transactionId, "Update",
                $"Primary key value for '{idMapper.FieldName}' could not be converted to type '{idMapper.DataType}'.");
        }

        // Capture previous data for audit
        Dictionary<string, object?>? previousData = null;
        if (_auditService != null)
        {
            previousData = await ReadExistingDataAsync(tableName, recordId, transaction, ct);
        }

        var parameters = new Dictionary<string, object>();
        var setClauses = new List<string>();
        parameters[idMapper.ColumnName] = recordId;

        foreach (var mapper in mappers.Where(m => m.IsActive && !m.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase)))
        {
            if (!mapper.AllowUpdate)
            {
                _logger.LogDebug("Skipping field {FieldName} — updates not allowed.", mapper.FieldName);
                continue;
            }

            var value = await ResolveFieldValueAsync(request.ExtendedProperties, mapper, recordId, transactionId);
            if (value != null)
            {
                setClauses.Add($"{_sqlGuardian.ValidateIdentifier(mapper.ColumnName, "column name")} = {_dataProvider.GetParameterPlaceholder(mapper.ColumnName)}");
                parameters[mapper.ColumnName] = value;
            }
        }

        if (setClauses.Count == 0)
        {
            _logger.LogWarning("No fields to update for entity {EntityName} in transaction {TransactionId}",
                request.TransactionEntityName, transactionId);
            return (recordId, previousData);
        }

        // Audit fields
        AddAuditColumnsForUpdate(setClauses, parameters, request);

        var idColumn = _sqlGuardian.ValidateIdentifier(idMapper.ColumnName, "column name");
        var sql = $"UPDATE {tableName} SET {string.Join(", ", setClauses)} WHERE {idColumn} = {_dataProvider.GetParameterPlaceholder(idMapper.ColumnName)}";

        _logger.LogDebug("Executing UPDATE for transaction {TransactionId}: {Sql}", transactionId, sql);
        var rowsAffected = await _dataProvider.ExecuteNonQueryAsync(sql, parameters, transaction, ct);

        if (rowsAffected == 0)
        {
            throw new TransactionProcessingException(
                request.TransactionEntityName, transactionId, "Update",
                $"No record found with {idMapper.ColumnName} = {recordId} in table '{tableName}'. Update failed.");
        }

        _logger.LogInformation("Updated record in {TableName} with ID {RecordId} for transaction {TransactionId}",
            tableName, recordId, transactionId);

        // Audit log (fire-and-forget)
        if (_auditService != null)
        {
            _ = _auditService.AuditAsync(tableName, recordId, AuditOperation.Update,
                request.UserId, request.ExtendedProperties, previousData, ct);
        }

        return (recordId, previousData);
    }

    // ── Child Record Operations ────────────────────────────────────────────────

    private async Task ProcessChildRecordsAsync(
        TransactionRequest request,
        object parentId,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct,
        int depth = 1)
    {
        const int MaxDepth = 5;
        if (depth > MaxDepth)
        {
            _logger.LogWarning("Maximum child recursion depth {MaxDepth} reached for transaction {TransactionId}.",
                MaxDepth, transactionId);
            return;
        }

        foreach (var childEntity in request.RenProps)
        {
            var childTableName = childEntity.Key;
            var childRecords = childEntity.Value;

            _logger.LogInformation("Processing {Count} child records for table {TableName} at depth {Depth} in transaction {TransactionId}",
                childRecords.Count, childTableName, depth, transactionId);

            var childMappers = await _fieldMapperRepository.GetFieldMappersAsync(childTableName, transaction, ct);
            if (childMappers.Count == 0)
            {
                _logger.LogWarning("No field mappers found for child entity {EntityName}. Skipping.", childTableName);
                continue;
            }

            foreach (var childRecord in childRecords)
            {
                var childId = await ProcessSingleChildRecordAsync(
                    childTableName, childRecord, childMappers, parentId, transaction, transactionId, depth, ct);

                // Handle nested RenProps recursively
                if (childRecord.TryGetValue("RenProps", out var nestedValue) && nestedValue != null)
                {
                    _logger.LogDebug("Nested RenProps detected for child record {ChildId} — deferred to future implementation.", childId);
                }
            }
        }
    }

    private async Task<object> ProcessSingleChildRecordAsync(
        string tableName,
        Dictionary<string, object> recordData,
        IReadOnlyList<FieldMapper> mappers,
        object parentId,
        IDbTransaction transaction,
        string transactionId,
        int depth,
        CancellationToken ct)
    {
        var safeTableName = _sqlGuardian.ValidateIdentifier(tableName, "child table name");
        var idMapper = mappers.FirstOrDefault(m =>
            m.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase));

        var isUpdate = idMapper != null &&
                       recordData.TryGetValue(idMapper.FieldName, out var idValue) &&
                       idValue != null &&
                       !string.IsNullOrWhiteSpace(idValue.ToString()) &&
                       idValue.ToString() != "00000000-0000-0000-0000-000000000000";

        if (isUpdate)
        {
            return await UpdateChildRecordAsync(safeTableName, recordData, mappers, transaction, transactionId, ct);
        }
        else
        {
            return await InsertChildRecordAsync(safeTableName, recordData, mappers, parentId, transaction, transactionId, ct);
        }
    }

    private async Task<object> InsertChildRecordAsync(
        string tableName,
        Dictionary<string, object> recordData,
        IReadOnlyList<FieldMapper> mappers,
        object parentId,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct)
    {
        var parameters = new Dictionary<string, object>();
        var columns = new List<string>();
        var placeholders = new List<string>();
        object? recordId = null;

        foreach (var mapper in mappers.Where(m => m.IsActive))
        {
            if (mapper.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase))
            {
                recordId = GenerateId(mapper.DataType);
                columns.Add(_sqlGuardian.ValidateIdentifier(mapper.ColumnName, "column name"));
                placeholders.Add(_dataProvider.GetParameterPlaceholder(mapper.ColumnName));
                parameters[mapper.ColumnName] = recordId;
                continue;
            }

            var value = ResolveChildFieldValue(recordData, mapper, parentId);
            if (value != null)
            {
                columns.Add(_sqlGuardian.ValidateIdentifier(mapper.ColumnName, "column name"));
                placeholders.Add(_dataProvider.GetParameterPlaceholder(mapper.ColumnName));
                parameters[mapper.ColumnName] = value;
            }
        }

        if (recordData.ContainsKey("userid"))
        {
            columns.Add("createdby");
            placeholders.Add(_dataProvider.GetParameterPlaceholder("createdby"));
            parameters["createdby"] = recordData["userid"]!;
        }

        if (!columns.Any(c => c.Equals("createdon", StringComparison.OrdinalIgnoreCase)))
        {
            columns.Add("createdon");
            placeholders.Add(_dataProvider.GetParameterPlaceholder("createdon"));
            parameters["createdon"] = DateTime.UtcNow;
        }

        var sql = $"INSERT INTO {tableName} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", placeholders)})";

        _logger.LogDebug("Executing child INSERT for transaction {TransactionId}: {Sql}", transactionId, sql);
        await _dataProvider.ExecuteNonQueryAsync(sql, parameters, transaction, ct);

        _logger.LogInformation("Inserted child record into {TableName} with ID {RecordId} for transaction {TransactionId}",
            tableName, recordId, transactionId);

        return recordId!;
    }

    private async Task<object> UpdateChildRecordAsync(
        string tableName,
        Dictionary<string, object> recordData,
        IReadOnlyList<FieldMapper> mappers,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct)
    {
        var idMapper = mappers.First(m =>
            m.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase));

        if (!recordData.TryGetValue(idMapper.FieldName, out var idValue) || idValue == null)
        {
            throw new TransactionProcessingException(
                tableName, transactionId, "UpdateChild",
                $"Primary key '{idMapper.FieldName}' is required for child record UPDATE.");
        }

        var recordId = _dataTypeConverter.ConvertValue(idValue, idMapper.DataType, null, idMapper.FieldName);
        var parameters = new Dictionary<string, object>();
        var setClauses = new List<string>();
        parameters[idMapper.ColumnName] = recordId!;

        foreach (var mapper in mappers.Where(m => m.IsActive && !m.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase)))
        {
            if (!mapper.AllowUpdate) continue;

            var value = ResolveChildFieldValue(recordData, mapper, null);
            if (value != null)
            {
                setClauses.Add($"{_sqlGuardian.ValidateIdentifier(mapper.ColumnName, "column name")} = {_dataProvider.GetParameterPlaceholder(mapper.ColumnName)}");
                parameters[mapper.ColumnName] = value;
            }
        }

        setClauses.Add("modifiedon = " + _dataProvider.GetParameterPlaceholder("modifiedon"));
        parameters["modifiedon"] = DateTime.UtcNow;

        var idColumn = _sqlGuardian.ValidateIdentifier(idMapper.ColumnName, "column name");
        var sql = $"UPDATE {tableName} SET {string.Join(", ", setClauses)} WHERE {idColumn} = {_dataProvider.GetParameterPlaceholder(idMapper.ColumnName)}";

        _logger.LogDebug("Executing child UPDATE for transaction {TransactionId}: {Sql}", transactionId, sql);
        var rowsAffected = await _dataProvider.ExecuteNonQueryAsync(sql, parameters, transaction, ct);

        if (rowsAffected == 0)
        {
            throw new TransactionProcessingException(
                tableName, transactionId, "UpdateChild",
                $"No child record found with {idMapper.ColumnName} = {recordId} in table '{tableName}'.");
        }

        _logger.LogInformation("Updated child record in {TableName} with ID {RecordId} for transaction {TransactionId}",
            tableName, recordId, transactionId);

        return recordId!;
    }

    // ── Deletion Operations ────────────────────────────────────────────────────

    private async Task ProcessDeletionsAsync(
        TransactionRequest request,
        IDbTransaction transaction,
        string transactionId,
        CancellationToken ct)
    {
        foreach (var deleteOp in request.DelProps)
        {
            var tableName = _sqlGuardian.ValidateIdentifier(deleteOp.Key, "delete table name");
            var recordsToDelete = deleteOp.Value;

            _logger.LogInformation("Deleting {Count} records from table {TableName} for transaction {TransactionId}",
                recordsToDelete.Count, tableName, transactionId);

            foreach (var recordData in recordsToDelete)
            {
                if (!recordData.TryGetValue("id", out var idValue) || idValue == null)
                {
                    _logger.LogWarning("Skipping delete record — no 'id' field found in table {TableName} for transaction {TransactionId}",
                        tableName, transactionId);
                    continue;
                }

                var recordId = Guid.TryParse(idValue.ToString(), out var guidId) ? guidId : idValue;

                // Audit before delete
                if (_auditService != null)
                {
                    _ = _auditService.AuditAsync(tableName, recordId, AuditOperation.Delete,
                        request.UserId, null, null, ct);
                }

                var sql = $"DELETE FROM {tableName} WHERE id = {_dataProvider.GetParameterPlaceholder("id")}";
                var parameters = new Dictionary<string, object> { ["id"] = recordId };

                var rowsAffected = await _dataProvider.ExecuteNonQueryAsync(sql, parameters, transaction, ct);

                if (rowsAffected == 0)
                {
                    _logger.LogWarning("No record found with ID {RecordId} to delete from table {TableName} for transaction {TransactionId}",
                        recordId, tableName, transactionId);
                }
                else
                {
                    _logger.LogInformation("Deleted record with ID {RecordId} from table {TableName} for transaction {TransactionId}",
                        recordId, tableName, transactionId);
                }
            }
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private string DetermineOperationType(TransactionRequest request, IReadOnlyList<FieldMapper> mappers)
    {
        // Check explicit transaction ID first
        if (!string.IsNullOrWhiteSpace(request.TransactionId) &&
            request.TransactionId != "00000000-0000-0000-0000-000000000000" &&
            request.TransactionId != "0")
        {
            return "Update";
        }

        // Check ID field in extended properties
        var idMapper = mappers.FirstOrDefault(m =>
            m.Properties.Contains("AutoGenerated", StringComparison.OrdinalIgnoreCase));

        if (idMapper != null &&
            request.ExtendedProperties.TryGetValue(idMapper.FieldName, out var idValue) &&
            idValue != null &&
            !string.IsNullOrWhiteSpace(idValue.ToString()) &&
            idValue.ToString() != "00000000-0000-0000-0000-000000000000" &&
            idValue.ToString() != "0")
        {
            return "Update";
        }

        return "Insert";
    }

    private async Task<object?> ResolveFieldValueAsync(
        Dictionary<string, object> properties,
        FieldMapper mapper,
        object? recordId,
        string transactionId)
    {
        // Handle special placeholders
        if (properties.TryGetValue(mapper.FieldName, out var rawValue) && rawValue != null)
        {
            var stringValue = rawValue.ToString();
            if (stringValue == "|RENGUID|")
                return recordId;
            if (stringValue?.Equals("now", StringComparison.OrdinalIgnoreCase) == true)
                return DateTime.UtcNow;
        }

        // Handle sequence-based auto-number
        if (mapper.Properties.Contains("Sequence", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(mapper.SequenceName))
        {
            _logger.LogDebug("Generating auto-number for field {FieldName} using sequence {SequenceName}",
                mapper.FieldName, mapper.SequenceName);
            // Stub: would call AutoNumberService here
            return $"SEQ_{Guid.NewGuid():N}";
        }

        return _dataTypeConverter.ConvertValue(
            rawValue, mapper.DataType, mapper.DefaultValue, mapper.FieldName,
            mapper.SequenceName, mapper.Properties);
    }

    private object? ResolveChildFieldValue(Dictionary<string, object> recordData, FieldMapper mapper, object? parentId)
    {
        if (recordData.TryGetValue(mapper.FieldName, out var rawValue) && rawValue != null)
        {
            var stringValue = rawValue.ToString();
            if (stringValue == "|RENGUID|")
                return parentId;
            if (stringValue?.Equals("now", StringComparison.OrdinalIgnoreCase) == true)
                return DateTime.UtcNow;
        }

        return _dataTypeConverter.ConvertValue(
            rawValue, mapper.DataType, mapper.DefaultValue, mapper.FieldName,
            mapper.SequenceName, mapper.Properties);
    }

    private static object GenerateId(string dataType)
    {
        var type = dataType.ToLowerInvariant();
        return type switch
        {
            "int" or "integer" or "serial" => 0,
            "bigint" or "bigserial" => 0L,
            "decimal" or "numeric" or "money" => 0m,
            "guid" or "uuid" => Guid.NewGuid(),
            "string" or "varchar" or "text" => Guid.NewGuid().ToString("N"),
            _ => Guid.NewGuid()
        };
    }

    private static void AddAuditColumnsForInsert(List<string> columns, List<string> placeholders, Dictionary<string, object> parameters, TransactionRequest request)
    {
        if (!columns.Any(c => c.Equals("createdon", StringComparison.OrdinalIgnoreCase)))
        {
            columns.Add("createdon");
            placeholders.Add("@createdon");
            parameters["createdon"] = DateTime.UtcNow;
        }
    }

    private static void AddAuditColumnsForUpdate(List<string> setClauses, Dictionary<string, object> parameters, TransactionRequest request)
    {
        setClauses.Add("modifiedon = @modifiedon");
        parameters["modifiedon"] = DateTime.UtcNow;

        if (!string.IsNullOrEmpty(request.UserId))
        {
            setClauses.Add("modifiedby = @modifiedby");
            parameters["modifiedby"] = request.UserId;
        }
    }

    private async Task<Dictionary<string, object?>?> ReadExistingDataAsync(
        string tableName, object recordId, IDbTransaction transaction, CancellationToken ct)
    {
        try
        {
            var safeTable = _sqlGuardian.ValidateIdentifier(tableName, "table name");
            var sql = $"SELECT * FROM {safeTable} WHERE id = @id";
            var result = await _dataProvider.ExecuteQueryAsync(sql, new { id = recordId }, transaction, ct);
            return result.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read existing data for audit from table {TableName}, ID {RecordId}",
                tableName, recordId);
            return null;
        }
    }

    private void ValidateRequest(TransactionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TransactionEntityName))
            throw new TransactionProcessingException("(unknown)", request.TransactionId ?? "(null)", "Validate",
                "TransactionEntityName is required.");

        _sqlGuardian.ValidateIdentifier(request.TransactionEntityName, "transaction entity name");
    }
}