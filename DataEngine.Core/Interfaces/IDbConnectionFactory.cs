using System.Data;

namespace DataEngine.Core.Interfaces;

public interface IDbConnectionFactory
{
    /// <summary>
    /// Opens and returns a vendor-specific connection.
    /// Caller disposes via using/await using.
    /// </summary>
    Task<IDbConnection> OpenAsync(CancellationToken ct = default);

    /// <summary>
    /// Opens a connection bound to an explicit transaction scope.
    /// Used when the engine participates in a caller-managed transaction.
    /// </summary>
    Task<(IDbConnection Connection, IDbTransaction Transaction)> OpenTransactionAsync(
        IsolationLevel isolation = IsolationLevel.ReadCommitted,
        CancellationToken ct = default);
}