using DataEngine.Core.Domain;
using DataEngine.Core.Interfaces;
using Microsoft.Extensions.Logging;
using MySqlConnector;                   // Powers MySQL Native IDbConnection
using Oracle.ManagedDataAccess.Client; // Powers Oracle Native IDbConnection
using System;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;

namespace DataEngine.Core.Services;

/// <summary>
/// Implementation of IOperationScope that manages a shared database connection
/// for multiple operations within a single logical scope.
/// </summary>
public class OperationScope : IOperationScope
{
    private readonly IDatabaseConnectionFactory _connectionFactory;
    private readonly DatabaseConfig _databaseConfig;
    private readonly ILogger<OperationScope> _logger;
    private IDbConnection? _connection;
    private bool _disposed = false;

    public OperationScope(
        IDatabaseConnectionFactory connectionFactory,
        DatabaseConfig databaseConfig,
        ILogger<OperationScope> logger)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _databaseConfig = databaseConfig ?? throw new ArgumentNullException(nameof(databaseConfig));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Constructor that takes a pre-created connection for enhanced connection factory usage
    /// </summary>
    public OperationScope(
        IDbConnection connection,
        ILogger<OperationScope> logger)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _connectionFactory = null!; // Not needed when connection is provided
        _databaseConfig = null!; // Not needed when connection is provided
    }

    /// <inheritdoc />
    public IDbConnection Connection
    {
        get
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(OperationScope));

            if (_connection == null)
            {
                if (_connectionFactory == null)
                    throw new InvalidOperationException("Connection factory is not available and no connection was provided");

                _connection = _connectionFactory.CreateConnection(_databaseConfig);
                _logger.LogDebug("Created new database connection for operation scope");
            }

            return _connection;
        }
    }

    /// <inheritdoc />
    public bool IsConnectionOpen => _connection?.State == ConnectionState.Open;

    /// <inheritdoc />
    public async Task EnsureConnectionOpenAsync()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(OperationScope));

        var connection = Connection; // This will create the connection if it doesn't exist

        if (connection.State != ConnectionState.Open)
        {
            // Leverages async open via DbConnection base type for MySql and Oracle
            if (connection is DbConnection dbConnection)
            {
                await dbConnection.OpenAsync();

                string providerName = connection switch
                {
                    MySqlConnection => "MySQL",
                    OracleConnection => "Oracle",
                    _ => "Generic DbConnection"
                };

                _logger.LogDebug("Opened {ProviderName} connection asynchronously", providerName);
            }
            else
            {
                // Fallback to synchronous open for older providers
                connection.Open();
                _logger.LogDebug("Opened database connection synchronously");
            }
        }
    }

    /// <inheritdoc />
    public async Task<IDbCommand> CreateCommandAsync(string commandText)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(OperationScope));

        if (string.IsNullOrWhiteSpace(commandText))
            throw new ArgumentException("Command text cannot be null or empty", nameof(commandText));

        await EnsureConnectionOpenAsync();

        var command = Connection.CreateCommand();
        command.CommandText = commandText;

        // Automatically set the configured CommandTimeout if available from our configuration reference
        if (_databaseConfig != null && command is DbCommand dbCommand)
        {
            dbCommand.CommandTimeout = _databaseConfig.CommandTimeoutSeconds;
        }

        _logger.LogDebug("Created database command with text: {CommandText}",
            commandText.Length > 100 ? commandText[..100] + "..." : commandText);

        return command;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        try
        {
            if (_connection != null)
            {
                // Uses clean async disposal available natively in both MySqlConnector and Oracle.ManagedDataAccess
                if (_connection is IAsyncDisposable asyncDisposableConnection)
                {
                    await asyncDisposableConnection.DisposeAsync();
                    _logger.LogDebug("Disposed database connection asynchronously");
                }
                else
                {
                    _connection.Dispose();
                    _logger.LogDebug("Disposed database connection synchronously");
                }

                _connection = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error occurred while disposing operation scope connection");
            // Don't rethrow - disposal should not fail
        }
        finally
        {
            _disposed = true;
        }
    }
}
