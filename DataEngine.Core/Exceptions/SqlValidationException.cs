namespace DataEngine.Core.Exceptions;

public class SqlValidationException : Exception
{
    public SqlValidationException(string message) : base(message)
    {
    }

    public SqlValidationException(string message, Exception innerException) : base(message, innerException)
    {
    }
}