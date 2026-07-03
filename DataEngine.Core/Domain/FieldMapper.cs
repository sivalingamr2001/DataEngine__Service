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

    public int Id { get; set; }
    public string TableName { get; set; } = string.Empty;
    public string? LookupTable { get; set; }  // Maps to lookuptable
    public string? LookupIdColumn { get; set; } = "id";  // Maps to lableidcolumn
    public string? LookupIdColumnDataType { get; set; } = "int";  // Maps to lableiddatatype (int, guid, string, bigint)
    public string? LabelColumn { get; set; }  // Maps to labelcolumn
    public int? GroupOptionKey { get; set; }  // Maps to groupoptionkey - for select options
    public DateTime CreatedAt { get; set; }
}