using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Interfaces;
using DataEngine.Core.Services;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Oracle.ManagedDataAccess.Client;
using System.Data;

namespace DataEngine.Core.Factories;

public class DatabaseConnectionFactory : IDatabaseConnectionFactory
{
    private readonly ILogger<DatabaseConnectionFactory>? _logger;

    public DatabaseConnectionFactory(ILogger<DatabaseConnectionFactory>? logger = null)
    {
        _logger = logger;
    }

    public IDbConnection CreateConnection(DatabaseConfig config)
    {
        if (config == null)
        {
            throw new ArgumentNullException(nameof(config), "Database configuration cannot be null.");
        }

        var connectionString = BuildConnectionString(config);

        try
        {
            return config.Provider switch
            {
                DatabaseProvider.MySQL => new MySqlConnection(connectionString),
                DatabaseProvider.Oracle => new OracleConnection(connectionString),
                _ => throw new NotSupportedException($"Database provider '{config.Provider}' is not supported by this engine.")
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to instantiate an IDbConnection for provider type: {Provider}", config.Provider);
            throw;
        }
    }

    private string BuildConnectionString(DatabaseConfig config)
    {
        // Adopted your exact model directly. 
        // Passes the config's raw ConnectionString parameter to the respective provider adapters.
        if (string.IsNullOrWhiteSpace(config.ConnectionString))
        {
            throw new ArgumentException("ConnectionString property cannot be null or empty in the provided DatabaseConfig.", nameof(config));
        }

        return config.Provider switch
        {
            DatabaseProvider.MySQL => BuildMySqlConnectionString(config.ConnectionString),
            DatabaseProvider.Oracle => BuildOracleConnectionString(config.ConnectionString),
            _ => throw new NotSupportedException($"Cannot compile connection rules for provider '{config.Provider}'.")
        };
    }

    private static string BuildMySqlConnectionString(string rawConnectionString)
    {
        // Initializes the native builder using your exact raw connection string.
        // This ensures options like connection pooling are enforced implicitly.
        var builder = new MySqlConnectionStringBuilder(rawConnectionString)
        {
            Pooling = true
        };

        return builder.ConnectionString;
    }

    private static string BuildOracleConnectionString(string rawConnectionString)
    {
        // Initializes the native Oracle builder using your exact raw connection string.
        var builder = new OracleConnectionStringBuilder(rawConnectionString)
        {
            Pooling = true
        };

        return builder.ConnectionString;
    }

    public IOperationScope CreateOperationScope(DatabaseConfig config)
    {
        ILogger<OperationScope> logger = _logger != null
            ? (ILogger<OperationScope>)Microsoft.Extensions.Logging.Abstractions.NullLogger<OperationScope>.Instance
            : Microsoft.Extensions.Logging.Abstractions.NullLogger<OperationScope>.Instance;

        return new OperationScope(this, config, logger);
    }
}
