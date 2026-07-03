using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Exceptions;
using DataEngine.Core.Interfaces;
using Microsoft.Extensions.Logging;
using System.Data;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DataEngine.Core.Services;

/// <summary>
/// Executes read-only queries with full security validation, pagination, and optional enrichment.
/// Cache implementation is intentionally omitted — to be added later.
/// </summary>
public sealed class FetchQueryEngine : IFetchQueryEngine
{
    private readonly IQueryRepository _queryRepository;
    private readonly IDataProvider _dataProvider;
    private readonly ISqlGuardian _sqlGuardian;
    private readonly DatabaseConfig _databaseConfig;
    private readonly ILogger<FetchQueryEngine> _logger;

    public FetchQueryEngine(
        IQueryRepository queryRepository,
        IDataProvider dataProvider,
        ISqlGuardian sqlGuardian,
        DatabaseConfig databaseConfig,
        ILogger<FetchQueryEngine> logger)
    {
        _queryRepository = queryRepository;
        _dataProvider = dataProvider;
        _sqlGuardian = sqlGuardian;
        _databaseConfig = databaseConfig;
        _logger = logger;
    }

    public async Task<FetchResult<Dictionary<string, object?>>> ExecuteQueryAsync(
        FetchConfig config, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        try
        {
            ValidateConfig(config);

            string paginatedQuery;
            string countQuery;
            var parameters = ExtractParameters(config.InputParameters);

            if (config.EnableDirectQueryExecution)
            {
                if (!_databaseConfig.AllowDirectQueryExecution)
                    throw new QueryExecutionException(config.QueryText ?? "(null)",
                        "Direct query execution is disabled in database configuration.");

                if (string.IsNullOrWhiteSpace(config.QueryText))
                    throw new QueryExecutionException("(null)",
                        "QueryText is required when EnableDirectQueryExecution is true.");

                _logger.LogDebug("Processing direct query execution.");
                _sqlGuardian.ValidateDirectQuery(config.QueryText);
                _sqlGuardian.ValidateInputParameters(config.QueryText, parameters);

                var queryWithFilters = config.QueryText;
                if (config.EnableServerSideFiltering && config.FilterConditions.Count > 0)
                {
                    queryWithFilters = ApplyFilterConditions(config.QueryText, config.FilterConditions, parameters);
                }

                paginatedQuery = BuildPaginatedQuery(queryWithFilters, config, out var paginationParams);
                foreach (var p in paginationParams)
                    parameters[p.Key] = p.Value;

                countQuery = ExtractCountQuery(queryWithFilters);
                _sqlGuardian.ValidateReadOnlyQuery(paginatedQuery);
            }
            else
            {
                if (config.QueryNumber is null or <= 0)
                    throw new QueryExecutionException(config.QueryNumber ?? 0,
                        "QueryNumber must be greater than 0 when not using direct query execution.");

                var queryDef = await _queryRepository.GetQueryDefinitionAsync(config.QueryNumber.Value, ct) ?? throw new QueryExecutionException(config.QueryNumber.Value,
                        $"Query number {config.QueryNumber.Value} not found in query repository.");
                _logger.LogDebug("Retrieved query definition: {Description}", queryDef.Description);
                _sqlGuardian.ValidateReadOnlyQuery(queryDef.QueryText);
                _sqlGuardian.ValidateInputParameters(queryDef.QueryText, parameters);

                var queryWithFilters = queryDef.QueryText;
                if (config.EnableServerSideFiltering && config.FilterConditions.Count > 0)
                {
                    queryWithFilters = ApplyFilterConditions(queryDef.QueryText, config.FilterConditions, parameters);
                }

                paginatedQuery = BuildPaginatedQuery(queryWithFilters, config, out var paginationParams);
                foreach (var p in paginationParams)
                    parameters[p.Key] = p.Value;

                countQuery = ExtractCountQuery(queryWithFilters);
                _sqlGuardian.ValidateReadOnlyQuery(paginatedQuery);
            }

            // Execute paginated query and count query
            var dataTask = _dataProvider.ExecuteQueryAsync(paginatedQuery, parameters, null, ct);
            var countTask = _dataProvider.ExecuteScalarAsync(countQuery, parameters, null, ct);

            await Task.WhenAll(dataTask, countTask);

            var data = dataTask.Result;
            var totalCount = countTask.Result is not null ? Convert.ToInt32(countTask.Result) : 0;

            // Apply server-side search text filtering (post-query, in-memory)
            if (!string.IsNullOrWhiteSpace(config.SearchText) && data.Count > 0)
            {
                data = ApplySearchTextFiltering(data, config.SearchText);
            }

            sw.Stop();

            var result = new FetchResult<Dictionary<string, object?>>
            {
                Success = true,
                Data = data,
                TotalCount = totalCount,
                PageNumber = config.PageNumber,
                PageSize = config.Count,
                ExecutionTime = sw.Elapsed,
                Message = $"Query executed successfully. Returned {data.Count} of {totalCount} total records."
            };

            _logger.LogInformation("Query executed in {ElapsedMs}ms. Page {PageNumber}/{TotalPages}, {RecordCount} records.",
                sw.ElapsedMilliseconds, result.PageNumber, result.TotalPages, data.Count);

            return result;
        }
        catch (DataEngineException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var queryRef = config.EnableDirectQueryExecution
                ? $"DirectQuery: {Truncate(config.QueryText, 100)}"
                : $"QueryNumber: {config.QueryNumber}";

            _logger.LogError(ex, "Unexpected error executing query [{QueryRef}] after {ElapsedMs}ms.",
                queryRef, sw.ElapsedMilliseconds);

            throw new QueryExecutionException(
                config.EnableDirectQueryExecution ? (config.QueryText ?? "(null)") : config.QueryNumber?.ToString() ?? "(null)",
                $"Unexpected error: {ex.Message}", ex);
        }
    }

    // ── Validation ───────────────────────────────────────────────────────────

    private void ValidateConfig(FetchConfig config)
    {
        if (config.Count <= 0 || config.Count > _databaseConfig.MaxPageSize)
            throw new PaginationException(config.Count, _databaseConfig.MaxPageSize, nameof(config.Count));

        if (config.PageNumber <= 0)
            throw new PaginationException(config.PageNumber, int.MaxValue, nameof(config.PageNumber));

        if (!config.EnableDirectQueryExecution && (config.QueryNumber is null or <= 0))
            throw new ParameterValidationException(nameof(config.QueryNumber),
                "QueryNumber is required when not using direct query execution.");

        if (config.EnableDirectQueryExecution && string.IsNullOrWhiteSpace(config.QueryText))
            throw new ParameterValidationException(nameof(config.QueryText),
                "QueryText is required when EnableDirectQueryExecution is true.");
    }

    // ── Parameter Extraction ─────────────────────────────────────────────────

    private static Dictionary<string, object?> ExtractParameters(JsonDocument? inputParameters)
    {
        var result = new Dictionary<string, object?>();
        if (inputParameters?.RootElement is not JsonElement root)
            return result;

        foreach (var prop in root.EnumerateObject())
        {
            result[prop.Name] = ConvertJsonElement(prop.Value);
        }
        return result;
    }

    private static object? ConvertJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.String => DateTimeOffset.TryParse(element.GetString(), out var dto) ? dto : element.GetString(),
            _ => element.GetRawText()
        };
    }

    // ── Pagination ─────────────────────────────────────────────────────────────

    private string BuildPaginatedQuery(string baseQuery, FetchConfig config, out Dictionary<string, object> paginationParams)
    {
        paginationParams = new Dictionary<string, object>
        {
            ["__p_limit"] = config.Count,
            ["__p_offset"] = (config.PageNumber - 1) * config.Count
        };

        return _databaseConfig.Provider switch
        {
            DatabaseProvider.PostgreSQL => $"{baseQuery} LIMIT @__p_limit OFFSET @__p_offset",
            DatabaseProvider.SqlServer => $"{baseQuery} ORDER BY (SELECT NULL) OFFSET @__p_offset ROWS FETCH NEXT @__p_limit ROWS ONLY",
            DatabaseProvider.MySQL => $"{baseQuery} LIMIT @__p_limit OFFSET @__p_offset",
            _ => throw new NotSupportedException($"Pagination not supported for {_databaseConfig.Provider}")
        };
    }

    private static string ExtractCountQuery(string originalQuery)
    {
        var queryWithoutOrderBy = Regex.Replace(
            originalQuery, @"\s+ORDER\s+BY\s+[^;]*", "", RegexOptions.IgnoreCase);
        return $"SELECT COUNT(*) FROM ({queryWithoutOrderBy}) AS count_query";
    }

    // ── Filtering ────────────────────────────────────────────────────────────

    private string ApplyFilterConditions(string baseQuery, IReadOnlyList<FilterCondition> filterConditions, Dictionary<string, object?> parameters)
    {
        if (filterConditions.Count == 0)
            return baseQuery;

        var whereClauses = new List<string>();
        var paramCounter = 0;

        var groupedByField = filterConditions.GroupBy(fc => fc.Field);

        foreach (var fieldGroup in groupedByField)
        {
            var fieldName = _sqlGuardian.SanitizeFieldName(fieldGroup.Key);
            if (string.IsNullOrEmpty(fieldName))
                continue;

            _sqlGuardian.ValidateIdentifier(fieldName, "filter field");

            var conditions = fieldGroup.ToList();

            // Optimize: multiple "eq" on same field -> use IN clause
            if (conditions.All(c => string.Equals(c.Operator, "eq", StringComparison.OrdinalIgnoreCase)))
            {
                var values = conditions.Select(c => c.Value).Where(v => v != null).ToList();
                if (values.Count > 0)
                {
                    var paramNames = new List<string>();
                    foreach (var value in values)
                    {
                        var paramName = $"filter_{fieldName}_{paramCounter++}";
                        paramNames.Add($"@{paramName}");
                        parameters[paramName] = value!;
                    }
                    whereClauses.Add($"{fieldName} IN ({string.Join(", ", paramNames)})");
                }
            }
            else
            {
                foreach (var condition in conditions)
                {
                    if (condition.Value == null)
                        continue;

                    var paramName = $"filter_{fieldName}_{paramCounter++}";
                    var (operatorClause, paramValue) = BuildOperatorClause(
                        condition.Operator, $"@{paramName}", condition.Value);

                    parameters[paramName] = paramValue;
                    whereClauses.Add($"{fieldName} {operatorClause}");
                }
            }
        }

        if (whereClauses.Count == 0)
            return baseQuery;

        var whereClause = string.Join(" AND ", whereClauses);
        return AppendWhereClause(baseQuery, whereClause);
    }

    private static string AppendWhereClause(string baseQuery, string whereClause)
    {
        var whereMatch = Regex.Match(baseQuery, @"\bWHERE\s+", RegexOptions.IgnoreCase);

        if (whereMatch.Success)
        {
            var afterWhere = baseQuery.Substring(whereMatch.Index + whereMatch.Length);
            var nextClause = Regex.Match(
                afterWhere, @"\s+(GROUP\s+BY|HAVING|ORDER\s+BY|LIMIT|OFFSET)\s+", RegexOptions.IgnoreCase);

            if (nextClause.Success)
            {
                var insertPos = whereMatch.Index + whereMatch.Length + nextClause.Index;
                return baseQuery.Insert(insertPos, $" AND ({whereClause}) ");
            }
            return baseQuery.TrimEnd() + $" AND ({whereClause})";
        }

        var insertBefore = new[]
        {
            @"\s+ORDER\s+BY\s+",
            @"\s+GROUP\s+BY\s+",
            @"\s+HAVING\s+",
            @"\s+LIMIT\s+"
        };

        foreach (var pattern in insertBefore)
        {
            var match = Regex.Match(baseQuery, pattern, RegexOptions.IgnoreCase);
            if (match.Success)
                return baseQuery.Insert(match.Index, $" WHERE {whereClause}");
        }

        return $"{baseQuery} WHERE {whereClause}";
    }

    private static (string Clause, object Value) BuildOperatorClause(string? operatorName, string placeholder, object? originalValue)
    {
        if (string.IsNullOrWhiteSpace(operatorName))
            return ($"= {placeholder}", originalValue ?? DBNull.Value);

        var op = operatorName.ToLowerInvariant();
        var valueStr = originalValue?.ToString() ?? "";

        return op switch
        {
            "eq" => ($"= {placeholder}", originalValue ?? DBNull.Value),
            "neq" => ($"!= {placeholder}", originalValue ?? DBNull.Value),
            "gt" => ($"> {placeholder}", originalValue ?? DBNull.Value),
            "gte" => ($">= {placeholder}", originalValue ?? DBNull.Value),
            "lt" => ($"< {placeholder}", originalValue ?? DBNull.Value),
            "lte" => ($"<= {placeholder}", originalValue ?? DBNull.Value),
            "contains" or "like" => ($"LIKE {placeholder}", $"%{valueStr}%"),
            "startswith" => ($"LIKE {placeholder}", $"{valueStr}%"),
            "endswith" => ($"LIKE {placeholder}", $"%{valueStr}"),
            _ => ($"= {placeholder}", originalValue ?? DBNull.Value)
        };
    }

    // ── Search Text Filtering ──────────────────────────────────────────────────

    private static IReadOnlyList<Dictionary<string, object?>> ApplySearchTextFiltering(
        IReadOnlyList<Dictionary<string, object?>> data, string searchText)
    {
        var searchLower = searchText.Trim().ToLowerInvariant();
        var filtered = data.Where(row =>
            row.Values.Any(v => v?.ToString()?.ToLowerInvariant().Contains(searchLower) == true)
        ).ToList();

        return filtered;
    }

    private static string Truncate(string? text, int maxLen)
        => text?.Length > maxLen ? text[..maxLen] + "..." : text ?? "(null)";
}
