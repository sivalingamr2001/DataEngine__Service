using DataEngine.Core.Domain;
using DataEngine.Core.Interfaces;

namespace DataEngine.API.Interfaces;

/// <summary>
/// Concrete implementation of IDynProcessRepository that delegates to the core engines.
/// This class serves as a unified interface for fetch queries and transactions.
/// </summary>
public class DynProcessRepository : IDynProcessRepository
{
    private readonly IFetchQueryEngine _fetchQueryEngine;
    private readonly ITransactionEngine _transactionEngine;

    public DynProcessRepository(IFetchQueryEngine fetchQueryEngine, ITransactionEngine transactionEngine)
    {
        _fetchQueryEngine = fetchQueryEngine;
        _transactionEngine = transactionEngine;
    }

    /// <summary>
    /// Executes a query based on the provided fetch configuration.
    /// Delegates to IFetchQueryEngine.
    /// </summary>
    public Task<FetchResult<Dictionary<string, object?>>> ExecuteQueryAsync(FetchConfig config, CancellationToken ct = default)
    {
        return _fetchQueryEngine.ExecuteQueryAsync(config, ct);
    }

    /// <summary>
    /// Processes a transaction based on the provided transaction request.
    /// Delegates to ITransactionEngine.
    /// </summary>
    public Task<TransactionResult> ProcessTransactionAsync(TransactionRequest request, CancellationToken ct = default)
    {
        return _transactionEngine.ProcessTransactionAsync(request, ct);
    }
}
