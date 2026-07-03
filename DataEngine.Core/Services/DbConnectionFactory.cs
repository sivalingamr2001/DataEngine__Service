using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Interfaces;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Polly;
using System.Data;
using System.Data.Common;

namespace DataEngine.Core.Services;

public sealed class DbConnectionFactory : IDbConnectionFactory
{
    private readonly DatabaseConfig _config;
    private readonly AsyncPolicy<IDbConnection> _retryPolicy;
    private readonly ILogger<DbConnectionFactory> _logger;

    public DbConnectionFactory(
        DatabaseConfig config,
        ILogger<DbConnectionFactory> logger)
    {
        _config = config;
        _logger = logger;

        _retryPolicy = Policy<IDbConnection>
            .Handle<Exception>(IsTransient)
            .WaitAndRetryAsync(
                retryCount: config.MaxRetryCount,
                sleepDurationProvider: attempt => TimeSpan.FromMilliseconds(config.RetryDelayMs * Math.Pow(2, attempt - 1)),
                onRetry: (delegateResult, delay, attempt, ctx) =>
                {
                    _logger.LogWarning(
                        delegateResult.Exception,
                        "DbConnectionFactory retry {Attempt} after {Delay}ms",
                        attempt,
                        delay.TotalMilliseconds);
                });
    }

    public Task<IDbConnection> OpenAsync(CancellationToken ct = default)
    {
        return _retryPolicy.ExecuteAsync(async (ctx, token) =>
        {
            var conn = CreateConnection();

            // Native MySqlConnection derives from DbConnection, enabling fast async initialization
            if (conn is DbConnection dbConn)
            {
                await dbConn.OpenAsync(token).ConfigureAwait(false);
            }
            else
            {
                await Task.Run(() => conn.Open(), token).ConfigureAwait(false);
            }

            return conn;
        }, new Polly.Context(), ct);
    }

    public async Task<(IDbConnection, IDbTransaction)> OpenTransactionAsync(
        IsolationLevel isolation = IsolationLevel.ReadCommitted,
        CancellationToken ct = default)
    {
        var conn = await OpenAsync(ct);
        var tx = conn.BeginTransaction(isolation);
        return (conn, tx);
    }

    private IDbConnection CreateConnection()
    {
        if (_config.Provider != DatabaseProvider.MySQL)
        {
            throw new NotSupportedException($"Provider '{_config.Provider}' is not supported. Only MySQL is enabled.");
        }

        return new MySqlConnection(_config.ConnectionString);
    }

    private static bool IsTransient(Exception ex) => ex is
        TimeoutException or
        MySqlException { Number: 1213 or 2013 or 1040 }; // 1213: Deadlock, 2013: Lost connection, 1040: Too many connections
}
