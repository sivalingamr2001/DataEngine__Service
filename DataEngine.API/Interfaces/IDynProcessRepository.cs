using DataEngine.Core.Domain;
using DataEngine.Core.Interfaces;

namespace DataEngine.API.Interfaces;

/// <summary>
/// Unifies the Fetch Query Engine and Transaction Engine interfaces 
/// for dynamic data processing and transaction management.
/// </summary>
public interface IDynProcessRepository : IFetchQueryEngine, ITransactionEngine
{
    // Inherited from IFetchQueryEngine:
     Task<FetchResult<Dictionary<string, object?>>> ExecuteQueryAsync(FetchConfig config, CancellationToken ct = default);

    // Inherited from ITransactionEngine:
    Task<TransactionResult> ProcessTransactionAsync(TransactionRequest request, CancellationToken ct = default);
}
