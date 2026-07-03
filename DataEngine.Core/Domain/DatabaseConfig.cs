using DataEngine.Core.Enums;

namespace DataEngine.Core.Domain;

/// <summary>Database connection and behavior configuration.</summary>
public sealed record DatabaseConfig
{
    public required string ConnectionString { get; init; } = string.Empty;

    public DatabaseProvider Provider { get; init; } = DatabaseProvider.MySQL;

    public string? DefaultTimezone { get; init; } = "UTC";

    public bool AllowDirectQueryExecution { get; init; } = false;

    public int MaxPageSize { get; init; } = 1000;
    public int MaxDirectQueryLength { get; set; } = 10000;
    public List<string> ProhibitedDirectQueryPatterns { get; set; } = new();
    public int CommandTimeoutSeconds { get; init; } = 30;
    public List<string> AllowedDirectQueryPatterns { get; set; } = new();

    public int MaxRetryCount { get; init; } = 3;
    public int RetryDelayMs { get; init; } = 200;
}
