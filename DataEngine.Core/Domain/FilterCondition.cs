using DataEngine.Core.Enums;

namespace DataEngine.Core.Domain;

public sealed record FilterCondition
{
    /// <summary>Column name — validated via schema whitelist before query build.</summary>
    public string Column { get; init; } = string.Empty;
    /// <summary>Column name — validated against INFORMATION_SCHEMA whitelist.</summary>
    public required string Field { get; init; }
    public string? Operator { get; init; }
    /// <summary>Value is always bound as a parameter — never interpolated.</summary>
    public object? Value { get; init; }
}
