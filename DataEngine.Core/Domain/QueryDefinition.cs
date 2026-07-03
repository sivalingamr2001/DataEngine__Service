namespace DataEngine.Core.Domain;

/// <summary>
/// Pre-validated query definition stored in the database.
/// </summary>
public sealed class QueryDefinition
{
    public int QueryNumber { get; set; }
    public string Description { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public int Id { get; init; }
    public string DefinitionKey { get; init; } = string.Empty;
    public string TableName { get; init; } = string.Empty;
    public bool IsActive { get; init; } = true;
}
