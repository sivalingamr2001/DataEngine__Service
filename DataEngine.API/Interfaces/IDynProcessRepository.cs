using DataEngine.Core.Domain;
using DataEngine.Core.Interfaces;

namespace DataEngine.API.Interfaces;

/// <summary>
/// Unifies the Fetch Query Engine and Transaction Engine interfaces 
/// for dynamic data processing and transaction management.
/// </summary>
public interface IDynProcessRepository : IFetchQueryEngine, ITransactionEngine
{
    // This interface inherits all members from IFetchQueryEngine and ITransactionEngine
    // - ExecuteQueryAsync(FetchConfig config, CancellationToken ct)
    // - ProcessTransactionAsync(TransactionRequest request, CancellationToken ct)
}
