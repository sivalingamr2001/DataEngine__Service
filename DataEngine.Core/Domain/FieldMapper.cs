namespace DataEngine.Core.Domain;

/// <summary>Maps a logical field to a database column with type conversion rules.</summary>
public sealed record FieldMapper
{
    public required string FieldName { get; init; }

    public required string ColumnName { get; init; }

    public required string DataType { get; init; }

    public string? DefaultValue { get; init; }

    public string? SequenceName { get; init; }

    public string Properties { get; init; } = string.Empty;

    public bool IsActive { get; init; } = true;

    public bool AllowUpdate { get; init; } = true;
}