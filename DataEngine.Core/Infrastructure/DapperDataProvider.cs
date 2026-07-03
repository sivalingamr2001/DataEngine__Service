using DataEngine.Core.Interfaces;

namespace DataEngine.Core.Infrastructure;

/// <summary>
/// Converts .NET input values to database-appropriate types based on field mapper configuration.
/// </summary>
public sealed class DataTypeConverter : IDataTypeConverter
{
    public object? ConvertValue(object? input, string dataType, string? defaultValue, string fieldName,
        string? sequenceName = null, string? properties = null)
    {
        if (input == null || (input is string s && string.IsNullOrWhiteSpace(s)))
        {
            // Apply default value if configured
            if (!string.IsNullOrWhiteSpace(defaultValue))
            {
                return ConvertDefaultValue(defaultValue, dataType);
            }
            return DBNull.Value;
        }

        var type = dataType.ToLowerInvariant();
        var stringInput = input.ToString()!;

        try
        {
            return type switch
            {
                "int" or "integer" or "serial" => int.TryParse(stringInput, out var intVal) ? intVal : input,
                "bigint" or "bigserial" => long.TryParse(stringInput, out var longVal) ? longVal : input,
                "decimal" or "numeric" or "money" => decimal.TryParse(stringInput, out var decVal) ? decVal : input,
                "float" or "real" or "double" => double.TryParse(stringInput, out var dblVal) ? dblVal : input,
                "bool" or "boolean" => bool.TryParse(stringInput, out var boolVal) ? boolVal : input,
                "date" => DateTime.TryParse(stringInput, out var dateVal) ? dateVal.Date : input,
                "datetime" or "timestamp" or "timestamptz" => DateTime.TryParse(stringInput, out var dtVal) ? dtVal : input,
                "guid" or "uuid" => Guid.TryParse(stringInput, out var guidVal) ? guidVal : input,
                "json" or "jsonb" => stringInput, // Pass through as string
                "bytea" or "binary" => input is byte[]? input : Convert.FromBase64String(stringInput),
                _ => stringInput // Default: string
            };
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to convert value '{stringInput}' to type '{dataType}' for field '{fieldName}'.", ex);
        }
    }

    private static object? ConvertDefaultValue(string defaultValue, string dataType)
    {
        var type = dataType.ToLowerInvariant();
        var dv = defaultValue.ToLowerInvariant();

        if (dv == "null" || dv == "dbnull")
            return DBNull.Value;

        if (dv == "now" || dv == "current_timestamp" || dv == "getdate()")
            return DateTime.UtcNow;

        if (dv == "newid()" || dv == "gen_random_uuid()")
            return Guid.NewGuid();

        return type switch
        {
            "int" or "integer" => int.TryParse(defaultValue, out var i) ? i : 0,
            "bigint" => long.TryParse(defaultValue, out var l) ? l : 0L,
            "decimal" or "numeric" => decimal.TryParse(defaultValue, out var d) ? d : 0m,
            "bool" or "boolean" => bool.TryParse(defaultValue, out var b) ? b : false,
            "date" or "datetime" or "timestamp" => DateTime.TryParse(defaultValue, out var dt) ? dt : DateTime.UtcNow,
            "guid" or "uuid" => Guid.TryParse(defaultValue, out var g) ? g : Guid.NewGuid(),
            _ => defaultValue
        };
    }
}
