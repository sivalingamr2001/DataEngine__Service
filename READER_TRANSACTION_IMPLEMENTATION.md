# IMPLEMENTATION_GUIDE.md
## Reader Service (all SELECT queries) & Transaction Service (Create/Update/Delete via Field Mapper OR Model Binding)

**Scope, exactly as requested:**
- **Two public methods only** — one per service.
- `IReaderService.ReadAsync(...)` → handles every kind of SELECT (stored query number, direct/raw SQL, filtered, paginated, searched) with maximum execution speed.
- `ITransactionService.ExecuteAsync(...)` → handles Create/Update/Delete, dispatching internally to either the **field-mapper (dynamic, schema-driven)** path or the **model-binding (strongly-typed POCO)** path — caller picks the mode, the method signature never changes.
- Only the models actually required to support these two methods are introduced below. Everything reuses what already exists in the codebase (`FetchConfig`, `FetchResult<T>`, `ISqlGuardian`, `IDataProvider`, `IFieldMapperRepository`) rather than duplicating it.

---

## 1. Reader Service

### 1.1 Interface

`DataEngine.Core/Interfaces/IReaderService.cs`

```csharp
namespace DataEngine.Core.Interfaces;

/// <summary>
/// Single entry point for every read/SELECT operation in the engine —
/// stored query, direct query, filtered, paginated, or searched.
/// Optimized for minimum allocation and maximum throughput.
/// </summary>
public interface IReaderService
{
    Task<FetchResult<Dictionary<string, object?>>> ReadAsync(
        ReaderQuery query, CancellationToken ct = default);
}
```

### 1.2 Model needed

`ReaderQuery` **is** the existing `FetchConfig` record (`DataEngine.Core/Domain/FetchConfig.cs`) — no new model required here, since it already covers every read scenario (`QueryNumber`, `QueryText` + `EnableDirectQueryExecution`, `InputParameters`, pagination, sorting, filtering, search, timezone). Alias it for a clean public name if you want the service-facing type to read independently of the internal engine:

```csharp
namespace DataEngine.Core.Domain;

/// <summary>Public-facing alias of FetchConfig for IReaderService callers.</summary>
public sealed record ReaderQuery : FetchConfig;
```

### 1.3 Implementation — built for speed

`DataEngine.Core/Services/ReaderService.cs`

The implementation is the existing `FetchQueryEngine` logic (validation → build SQL → execute), consolidated behind the one method, plus four concrete speed upgrades:

```csharp
public sealed class ReaderService : IReaderService
{
    private readonly IQueryRepository _queryRepository;
    private readonly IDataProvider _dataProvider;
    private readonly ISqlGuardian _sqlGuardian;
    private readonly DatabaseConfig _databaseConfig;
    private readonly IMemoryCache _sqlCache;              // ① compiled-SQL cache
    private readonly ILogger<ReaderService> _logger;

    public ReaderService(
        IQueryRepository queryRepository, IDataProvider dataProvider, ISqlGuardian sqlGuardian,
        DatabaseConfig databaseConfig, IMemoryCache sqlCache, ILogger<ReaderService> logger)
    {
        _queryRepository = queryRepository; _dataProvider = dataProvider; _sqlGuardian = sqlGuardian;
        _databaseConfig = databaseConfig; _sqlCache = sqlCache; _logger = logger;
    }

    public async Task<FetchResult<Dictionary<string, object?>>> ReadAsync(
        ReaderQuery query, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        ValidateQuery(query);

        var parameters = ExtractParameters(query.InputParameters);

        // ① Compiled SQL cache: identical QueryNumber/Direct-hash + filter/sort shape
        //    never re-runs regex-based query building twice.
        var cacheKey = BuildCacheKey(query);
        var built = _sqlCache.GetOrCreate(cacheKey, entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(10);
            return BuildQueries(query, parameters); // resolves QueryDefinition, applies filters, paginates
        })!;

        foreach (var p in built.PaginationParams) parameters[p.Key] = p.Value;

        _sqlGuardian.ValidateReadOnlyQuery(built.PaginatedQuery);

        // ② Parallel data + count execution — unchanged from existing engine, already optimal:
        //    one round trip pair instead of sequential round trips.
        var dataTask = ExecuteDataAsync(query, built.PaginatedQuery, parameters, ct);
        var countTask = query.SkipTotalCount
            ? Task.FromResult<object?>(null)
            : _dataProvider.ExecuteScalarAsync(built.CountQuery, parameters, null, ct);

        await Task.WhenAll(dataTask, countTask).ConfigureAwait(false);

        var data = dataTask.Result;
        var totalCount = countTask.Result is not null ? Convert.ToInt32(countTask.Result) : data.Count;

        if (!string.IsNullOrWhiteSpace(query.SearchText) && data.Count > 0)
            data = ApplySearchTextFiltering(data, query.SearchText);

        sw.Stop();
        return new FetchResult<Dictionary<string, object?>>
        {
            Success = true, Data = data, TotalCount = totalCount,
            PageNumber = query.PageNumber, PageSize = query.Count, ExecutionTime = sw.Elapsed,
            Message = $"Query executed in {sw.ElapsedMilliseconds}ms. Returned {data.Count} of {totalCount} records."
        };
    }

    // ③ Streaming path for large exports — avoids materializing the whole result set.
    private async Task<IReadOnlyList<Dictionary<string, object?>>> ExecuteDataAsync(
        ReaderQuery query, string sql, Dictionary<string, object?> parameters, CancellationToken ct)
    {
        if (query.Count <= _databaseConfig.StreamingThreshold)
            return await _dataProvider.ExecuteQueryAsync(sql, parameters, null, ct).ConfigureAwait(false);

        // Large page/export request: use unbuffered Dapper reader (SequentialAccess) via IDataProvider.
        return await _dataProvider.ExecuteQueryUnbufferedAsync(sql, parameters, null, ct).ConfigureAwait(false);
    }

    // ...ValidateQuery / ExtractParameters / BuildQueries / ApplySearchTextFiltering / BuildCacheKey
    // are the same private helpers already written in FetchQueryEngine.cs — moved here verbatim.
}
```

**Speed techniques applied (④ summary):**

| Technique | Why it matters |
|---|---|
| **SQL/plan caching (`IMemoryCache`)** | Pagination + filter-condition SQL building uses `Regex` today (`FetchQueryEngine.BuildPaginatedQuery`/`ApplyFilterConditions`) on every call. Caching the built SQL by a shape-fingerprint (query number + filter fields + sort + page size) removes repeated regex work from the hot path — this is the single biggest win for high-QPS dashboards hitting the same report repeatedly. |
| **Parallel data+count** | Already correct in the existing engine — kept, not changed. |
| **`SkipTotalCount` opt-out** | Infinite-scroll / "load more" UIs don't need `COUNT(*)` on every page; skipping it halves round trips for that use case. Add `bool SkipTotalCount { get; init; } = false;` to `ReaderQuery`. |
| **Unbuffered streaming above a threshold** | Add `Task<IReadOnlyList<Dictionary<string,object?>>> ExecuteQueryUnbufferedAsync(...)` to `IDataProvider`, implemented with Dapper's `QueryAsync(..., buffered: false)` and `CommandBehavior.SequentialAccess`, so large exports don't spike memory or block the connection pool. Add `int StreamingThreshold { get; init; } = 500;` to `DatabaseConfig`. |
| **`ConfigureAwait(false)`** throughout | Avoids unnecessary sync-context marshaling on ASP.NET Core's thread pool (already the default in newer ASP.NET Core, but explicit is safer for a library). |

No behavior changes vs. today's `FetchQueryEngine` — same validation (`ISqlGuardian`), same pagination dialect handling, same filter/search logic. It is a consolidation + performance pass, not a rewrite of business rules.

---

## 2. Transaction Service

### 2.1 Interface

`DataEngine.Core/Interfaces/ITransactionService.cs`

```csharp
namespace DataEngine.Core.Interfaces;

/// <summary>
/// Single entry point for every Create/Update/Delete operation.
/// Dispatches internally to the field-mapper (dynamic) path or the
/// model-binding (strongly-typed POCO) path based on <see cref="TransactionCommand.Mode"/>.
/// </summary>
public interface ITransactionService
{
    Task<TransactionResult> ExecuteAsync(TransactionCommand command, CancellationToken ct = default);
}
```

### 2.2 Models needed

`DataEngine.Core/Enums/Enums.cs` — add:

```csharp
public enum BindingMode { FieldMapper, Model }
public enum TransactionOperationType { Insert, Update, Delete }
```

`DataEngine.Core/Domain/TransactionCommand.cs` — **new**, the single input model for the one method:

```csharp
namespace DataEngine.Core.Domain;

/// <summary>
/// Unified input for ITransactionService.ExecuteAsync. Exactly one of the two
/// payload shapes below is populated, selected by <see cref="Mode"/>.
/// </summary>
public sealed record TransactionCommand
{
    public required string EntityName { get; init; }
    public required TransactionOperationType Operation { get; init; }
    public required BindingMode Mode { get; init; }

    // ── FieldMapper mode: reuses the existing dynamic request shape ──────────
    public TransactionRequest? FieldMapperPayload { get; init; }

    // ── Model mode: any POCO decorated with the attributes in §2.3 ───────────
    public object? Model { get; init; }

    public string? TransactionId { get; init; }
    public string? UserId { get; init; }
}
```

> `FieldMapperPayload` is the existing `TransactionRequest` (`ExtendedProperties`/`RenProps`/`DelProps`) — unchanged, so all current field-mapper behavior (child records, deletions, audit) keeps working exactly as it does today. `Model` is new and only used when `Mode == BindingMode.Model`.

`DataEngine.Core/Domain/ModelBindingAttributes.cs` — **new**, minimal attribute set for the model-binding path:

```csharp
namespace DataEngine.Core.Domain;

[AttributeUsage(AttributeTargets.Class)]
public sealed class DbTableAttribute(string name) : Attribute { public string Name { get; } = name; }

[AttributeUsage(AttributeTargets.Property)]
public sealed class DbColumnAttribute(string name) : Attribute { public string Name { get; } = name; }

[AttributeUsage(AttributeTargets.Property)]
public sealed class DbKeyAttribute(bool autoGenerated = true) : Attribute { public bool AutoGenerated { get; } = autoGenerated; }

[AttributeUsage(AttributeTargets.Property)]
public sealed class DbIgnoreAttribute : Attribute { }
```

`DataEngine.Core/Domain/ModelMetadata.cs` — **new**, the reflected-once, cached shape of a bound POCO:

```csharp
namespace DataEngine.Core.Domain;

public sealed record ModelColumn(string PropertyName, string ColumnName, PropertyInfo Property, bool IsKey, bool AutoGenerated);

public sealed record ModelMetadata(string TableName, IReadOnlyList<ModelColumn> Columns, ModelColumn? KeyColumn);
```

`DataEngine.Core/Interfaces/IModelBinder.cs` — **new**, one method, reflection cached per `Type`:

```csharp
namespace DataEngine.Core.Interfaces;

public interface IModelBinder
{
    ModelMetadata GetMetadata(Type modelType);
}
```

```csharp
public sealed class ModelBinder : IModelBinder
{
    private static readonly ConcurrentDictionary<Type, ModelMetadata> Cache = new();

    public ModelMetadata GetMetadata(Type modelType) => Cache.GetOrAdd(modelType, BuildMetadata);

    private static ModelMetadata BuildMetadata(Type type)
    {
        var tableAttr = type.GetCustomAttribute<DbTableAttribute>()
            ?? throw new InvalidOperationException($"Type '{type.Name}' used for model-binding transactions must have a [DbTable] attribute.");

        var columns = new List<ModelColumn>();
        ModelColumn? key = null;

        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetCustomAttribute<DbIgnoreAttribute>() != null) continue;

            var keyAttr = prop.GetCustomAttribute<DbKeyAttribute>();
            var colAttr = prop.GetCustomAttribute<DbColumnAttribute>();
            var column = new ModelColumn(prop.Name, colAttr?.Name ?? prop.Name, prop, keyAttr != null, keyAttr?.AutoGenerated ?? false);

            columns.Add(column);
            if (keyAttr != null) key = column;
        }

        return new ModelMetadata(tableAttr.Name, columns, key);
        // Reflected exactly once per Type, then served from the ConcurrentDictionary on every
        // subsequent call — same cost profile as the field-mapper repository cache, so the
        // model-binding path is not slower than the dynamic path once warmed up.
    }
}
```

### 2.3 Implementation — one method, two internal paths

`DataEngine.Core/Services/TransactionService.cs`

```csharp
public sealed class TransactionService : ITransactionService
{
    private readonly IDataProvider _dataProvider;
    private readonly ISqlGuardian _sqlGuardian;
    private readonly IFieldMapperRepository _fieldMapperRepository;
    private readonly IDataTypeConverter _dataTypeConverter;
    private readonly IModelBinder _modelBinder;
    private readonly IAuditService? _auditService;
    private readonly ILogger<TransactionService> _logger;

    public TransactionService(
        IDataProvider dataProvider, ISqlGuardian sqlGuardian, IFieldMapperRepository fieldMapperRepository,
        IDataTypeConverter dataTypeConverter, IModelBinder modelBinder,
        ILogger<TransactionService> logger, IAuditService? auditService = null)
    {
        _dataProvider = dataProvider; _sqlGuardian = sqlGuardian; _fieldMapperRepository = fieldMapperRepository;
        _dataTypeConverter = dataTypeConverter; _modelBinder = modelBinder; _logger = logger; _auditService = auditService;
    }

    public async Task<TransactionResult> ExecuteAsync(TransactionCommand command, CancellationToken ct = default)
    {
        var transactionId = string.IsNullOrWhiteSpace(command.TransactionId) ? Guid.NewGuid().ToString("N") : command.TransactionId;
        ValidateCommand(command);

        return await _dataProvider.ExecuteInTransactionAsync(async (connection, transaction) =>
        {
            return command.Mode switch
            {
                BindingMode.FieldMapper => await ExecuteFieldMapperPathAsync(command, transaction, transactionId, ct),
                BindingMode.Model       => await ExecuteModelPathAsync(command, transaction, transactionId, ct),
                _ => throw new NotSupportedException($"Binding mode '{command.Mode}' is not supported.")
            };
        }, ct).ConfigureAwait(false);
    }

    // ── Path 1: field mapper (dynamic, schema-driven) ─────────────────────────
    // This is the existing TransactionEngine logic (InsertMainRecordAsync / UpdateMainRecordAsync /
    // ProcessChildRecordsAsync / ProcessDeletionsAsync), moved here unchanged — it already handles
    // Insert vs Update detection, child records (RenProps), deletions (DelProps), and audit logging.
    private async Task<TransactionResult> ExecuteFieldMapperPathAsync(
        TransactionCommand command, IDbTransaction transaction, string transactionId, CancellationToken ct)
    {
        var request = command.FieldMapperPayload
            ?? throw new TransactionProcessingException(command.EntityName, transactionId, "Validate",
                "FieldMapperPayload is required when Mode is BindingMode.FieldMapper.");

        var mappers = await _fieldMapperRepository.GetFieldMappersAsync(request.TransactionEntityName, transaction, ct);
        if (mappers.Count == 0)
            throw new TransactionProcessingException(request.TransactionEntityName, transactionId, "ResolveMappers",
                $"No field mappers found for entity '{request.TransactionEntityName}'.");

        var (recordId, opType) = command.Operation switch
        {
            TransactionOperationType.Delete => (await DeleteViaFieldMapperAsync(request, transaction, ct), "Delete"),
            TransactionOperationType.Update => ((await UpdateMainRecordAsync(request, mappers, transaction, transactionId, ct)).RecordId, "Update"),
            _                                => (await InsertMainRecordAsync(request, mappers, transaction, transactionId, ct), "Insert")
        };

        if (request.RenProps.Count > 0) await ProcessChildRecordsAsync(request, recordId, transaction, transactionId, ct);
        if (request.DelProps.Count > 0) await ProcessDeletionsAsync(request, transaction, transactionId, ct);

        return new TransactionResult
        {
            Success = true, TransactionId = transactionId, Message = $"Transaction completed. Operation: {opType}.",
            Data = new Dictionary<string, object> { ["RecordId"] = recordId }
        };
        // InsertMainRecordAsync / UpdateMainRecordAsync / ProcessChildRecordsAsync / ProcessDeletionsAsync /
        // DeleteViaFieldMapperAsync are the private helpers already implemented in the current
        // DataEngine.Core/Services/TransactionEngine.cs — copy them into this class as-is.
    }

    // ── Path 2: strongly-typed model binding (new) ────────────────────────────
    private async Task<TransactionResult> ExecuteModelPathAsync(
        TransactionCommand command, IDbTransaction transaction, string transactionId, CancellationToken ct)
    {
        var model = command.Model
            ?? throw new TransactionProcessingException(command.EntityName, transactionId, "Validate",
                "Model is required when Mode is BindingMode.Model.");

        var metadata = _modelBinder.GetMetadata(model.GetType());
        var tableName = _sqlGuardian.ValidateIdentifier(metadata.TableName, "table name");

        var sql = command.Operation switch
        {
            TransactionOperationType.Insert => BuildInsertSql(tableName, metadata, model, out var insertParams),
            TransactionOperationType.Update => BuildUpdateSql(tableName, metadata, model, out var updateParams),
            TransactionOperationType.Delete => BuildDeleteSql(tableName, metadata, model, out var deleteParams),
            _ => throw new NotSupportedException($"Operation '{command.Operation}' is not supported.")
        };

        // (sql, parameters) — see helper signatures below; each returns the built statement
        // and outputs a Dictionary<string, object> of bound parameter values.
        var (statement, parameters, recordId) = BuildModelStatement(tableName, metadata, model, command.Operation);

        var rowsAffected = await _dataProvider.ExecuteNonQueryAsync(statement, parameters, transaction, ct);
        if (rowsAffected == 0 && command.Operation != TransactionOperationType.Insert)
            throw new TransactionProcessingException(tableName, transactionId, command.Operation.ToString(),
                $"No record affected for key '{recordId}' in table '{tableName}'.");

        if (_auditService != null)
        {
            var auditOp = command.Operation switch
            {
                TransactionOperationType.Insert => AuditOperation.Create,
                TransactionOperationType.Update => AuditOperation.Update,
                _ => AuditOperation.Delete
            };
            _ = _auditService.AuditAsync(tableName, recordId!, auditOp, command.UserId ?? string.Empty, null, null, ct);
        }

        return new TransactionResult
        {
            Success = true, TransactionId = transactionId,
            Message = $"Transaction completed. Operation: {command.Operation}.",
            Data = new Dictionary<string, object> { ["RecordId"] = recordId! }
        };
    }

    // BuildInsertSql / BuildUpdateSql / BuildDeleteSql: walk metadata.Columns, skip AutoGenerated
    // key on insert (or generate it the same way GenerateId(...) does today), use
    // _sqlGuardian.ValidateIdentifier on every column name and _dataProvider.GetParameterPlaceholder
    // for every value placeholder — identical security posture to the field-mapper path, just
    // reading column names from ModelMetadata instead of from FieldMapper rows.

    private void ValidateCommand(TransactionCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.EntityName))
            throw new TransactionProcessingException("(unknown)", command.TransactionId ?? "(null)", "Validate", "EntityName is required.");

        if (command.Mode == BindingMode.FieldMapper && command.FieldMapperPayload == null)
            throw new TransactionProcessingException(command.EntityName, command.TransactionId ?? "(null)", "Validate",
                "FieldMapperPayload is required for BindingMode.FieldMapper.");

        if (command.Mode == BindingMode.Model && command.Model == null)
            throw new TransactionProcessingException(command.EntityName, command.TransactionId ?? "(null)", "Validate",
                "Model is required for BindingMode.Model.");
    }
}
```

**Why this satisfies "field mapper OR model binding" with one method:** the public surface is exactly `ExecuteAsync(TransactionCommand, CancellationToken)`. `TransactionCommand.Mode` is the only thing that changes which internal path runs — callers never call two different methods, and both paths share the same transaction scope, the same `ISqlGuardian` identifier/value validation, and the same audit hook.

---

## 3. DI Registration

`DataEngine.Core/DataEngineServiceCollectionExtensions.cs` — add:

```csharp
services.AddMemoryCache();                                    // for ReaderService's SQL cache
services.AddSingleton<IModelBinder, ModelBinder>();
services.AddScoped<IReaderService, ReaderService>();
services.AddScoped<ITransactionService, TransactionService>();
```

> `IFetchQueryEngine`/`ITransactionEngine` can stay registered in parallel during migration (mark `[Obsolete]` on them) so existing controllers keep compiling while you move callers over to `IReaderService`/`ITransactionService` incrementally.

---

## 4. Usage examples

**Read (any SELECT):**

```csharp
var result = await readerService.ReadAsync(new ReaderQuery
{
    QueryNumber = 42,
    Count = 50,
    PageNumber = 1,
    EnableServerSideFiltering = true,
    FilterConditions = [ new FilterCondition { Field = "status", Operator = "eq", Value = "active" } ]
}, ct);
```

**Create/Update/Delete — field mapper (dynamic, e.g. generic admin-screen tables):**

```csharp
var result = await transactionService.ExecuteAsync(new TransactionCommand
{
    EntityName = "customers",
    Operation = TransactionOperationType.Update,
    Mode = BindingMode.FieldMapper,
    FieldMapperPayload = new TransactionRequest { TransactionEntityName = "customers", TransactionId = "123", ExtendedProperties = { ["name"] = "Acme Corp" } },
    UserId = "user-42"
}, ct);
```

**Create/Update/Delete — strongly-typed model (compile-time known entities, e.g. internal services):**

```csharp
[DbTable("customers")]
public sealed class Customer
{
    [DbKey(autoGenerated: true)] public int Id { get; set; }
    [DbColumn("customer_name")] public string Name { get; set; } = "";
    public string Email { get; set; } = "";
}

var result = await transactionService.ExecuteAsync(new TransactionCommand
{
    EntityName = "customers",
    Operation = TransactionOperationType.Insert,
    Mode = BindingMode.Model,
    Model = new Customer { Name = "Acme Corp", Email = "billing@acme.com" },
    UserId = "user-42"
}, ct);
```

---

## 5. Checklist

- [ ] Add `IDataProvider.ExecuteQueryUnbufferedAsync(...)` and implement with Dapper `buffered: false`.
- [ ] Add `StreamingThreshold` to `DatabaseConfig`, `SkipTotalCount` to `ReaderQuery`.
- [ ] Move `FetchQueryEngine`'s private helpers into `ReaderService` verbatim; add the `IMemoryCache` SQL-shape cache.
- [ ] Move `TransactionEngine`'s field-mapper private helpers into `TransactionService` verbatim (Path 1).
- [ ] Implement `ModelBinder`, `BuildInsertSql`/`BuildUpdateSql`/`BuildDeleteSql` (Path 2), reusing `ISqlGuardian.ValidateIdentifier` and `IDataProvider.GetParameterPlaceholder` for every generated statement (no string-interpolated values, ever).
- [ ] Unit test: same `QueryNumber` called twice with different filter values produces correctly-parameterized SQL from cache (not a stale cached value baked into the string).
- [ ] Unit test: model-binding Insert/Update/Delete round trip against a real table, including the `AutoGenerated` key case.
- [ ] Load test: `ReaderService.ReadAsync` under concurrent load to confirm the SQL cache reduces P99 latency vs. the current per-call regex build.
