using DataEngine.Core.Domain;
using DataEngine.Core.Infrastructure;
using DataEngine.Core.Interfaces;
using DataEngine.Core.Repository;
using DataEngine.Core.Security;
using DataEngine.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DataEngine.Core;

/// <summary>
/// Extension methods for registering DataEngine services with Microsoft.Extensions.DependencyInjection.
/// </summary>
public static class DataEngineServiceCollectionExtensions
{
    /// <summary>
    /// Registers all DataEngine core services: query engine, transaction engine, SQL guardian, and data provider.
    /// </summary>
    public static IServiceCollection AddDataEngineCore(this IServiceCollection services, DatabaseConfig databaseConfig)
    {
        // 1. Core Config & Security
        services.AddSingleton(databaseConfig);
        services.AddSingleton<ISqlGuardian, SqlGuardian>();
        services.AddSingleton<IDataTypeConverter, DataTypeConverter>();

        // 2. Infrastructure and data access
        services.AddScoped<IDbConnectionFactory, DbConnectionFactory>();
        services.AddScoped<IDataProvider, DapperDataProvider>();
        services.AddScoped<IQueryRepository, QueryRepository>();
        services.AddScoped<IFieldMapperRepository, FieldMapperRepository>();
        services.AddScoped<ISeedingService, SeedingService>();

        // 3. High-Level Processing Engines
        services.AddScoped<IFetchQueryEngine, FetchQueryEngine>();
        services.AddScoped<ITransactionEngine, TransactionEngine>();

        return services;
    }
}
