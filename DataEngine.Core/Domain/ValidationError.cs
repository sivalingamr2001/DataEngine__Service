using System;
using System.Collections.Generic;
using System.Text;

namespace DataEngine.Core.Domain;

public sealed record ValidationError
{
    public required string FieldName { get; init; }
    public required string ErrorMessage { get; init; }
    public string? Rule { get; init; }
}