using DataEngine.Core.Domain;
using DataEngine.Core.Interfaces;
using Microsoft.Extensions.Logging;
using System.Data;
using System.Data.Common;

namespace DataEngine.Core.Repository;

public class QueryRepository : IQueryRepository
{
    private readonly IDatabaseConnectionFactory _connectionFactory;
    private readonly DatabaseConfig _databaseConfig;
    private readonly ISqlValidator _sqlValidator;
    private readonly ILogger<QueryRepository> _logger;

    public QueryRepository(
        IDatabaseConnectionFactory connectionFactory,
        DatabaseConfig databaseConfig,
        ISqlValidator sqlValidator,
        ILogger<QueryRepository> logger)
    {
        _connectionFactory = connectionFactory;
        _databaseConfig = databaseConfig;
        _sqlValidator = sqlValidator;
        _logger = logger;
    }

    // Replace the problematic lines in the GetQueryDefinitionAsync and GetAllQueryDefinitionsAsync methods

    public async Task<QueryDefinition?> GetQueryDefinitionAsync(int queryNumber)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection(_databaseConfig);

            // Use consistent async connection opening
            await ((DbConnection)connection).OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT query_number, query_text, description FROM query_definitions WHERE query_number = @queryNumber";

            var parameter = command.CreateParameter();
            parameter.ParameterName = "@queryNumber";
            parameter.Value = queryNumber;
            command.Parameters.Add(parameter);

            // Cast command to DbCommand to use ExecuteReaderAsync
            using var reader = await ((DbCommand)command).ExecuteReaderAsync();

            if (await reader.ReadAsync())
            {
                return new QueryDefinition
                {
                    QueryNumber = reader.GetInt32("query_number"),
                    QueryText = reader.IsDBNull("query_text") ? string.Empty : reader.GetString("query_text"),
                    Description = reader.GetString("description")
                };
            }

            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving query definition for query number {QueryNumber}", queryNumber);
            throw;
        }
    }

    public async Task<List<QueryDefinition>> GetAllQueryDefinitionsAsync()
    {
        var queries = new List<QueryDefinition>();

        try
        {
            using var connection = _connectionFactory.CreateConnection(_databaseConfig);

            // Use consistent async connection opening
            await ((DbConnection)connection).OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT query_number, query_text, fetch_json, is_fetch_json, description FROM query_definitions ORDER BY query_number";

            // Cast command to DbCommand to use ExecuteReaderAsync
            using var reader = await ((DbCommand)command).ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                queries.Add(new QueryDefinition
                {
                    QueryNumber = reader.GetInt32("query_number"),
                    QueryText = reader.IsDBNull("query_text") ? string.Empty : reader.GetString("query_text"),
                    Description = reader.GetString("description")
                });
            }

            return queries;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving all query definitions");
            throw;
        }
    }

    /// <summary>
    /// Optimized method to get query definition using a provided connection
    /// for connection multiplexing and read replica support
    /// </summary>
    public async Task<QueryDefinition?> GetQueryDefinitionAsync(int queryNumber, IDbConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT query_number, query_text, description FROM query_definitions WHERE query_number = @queryNumber";

            var parameter = command.CreateParameter();
            parameter.ParameterName = "@queryNumber";
            parameter.Value = queryNumber;
            command.Parameters.Add(parameter);

            // Cast command to DbCommand to use ExecuteReaderAsync
            using var reader = await ((DbCommand)command).ExecuteReaderAsync();

            if (await reader.ReadAsync())
            {
                return new QueryDefinition
                {
                    QueryNumber = reader.GetInt32("query_number"),
                    QueryText = reader.IsDBNull("query_text") ? string.Empty : reader.GetString("query_text"),
                    Description = reader.GetString("description")
                };
            }

            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving query definition for query number {QueryNumber} using provided connection", queryNumber);
            throw;
        }
    }

    /// <summary>
    /// Optimized method to get all query definitions using a provided connection
    /// </summary>
    public async Task<List<QueryDefinition>> GetAllQueryDefinitionsAsync(IDbConnection connection)
    {
        var queries = new List<QueryDefinition>();

        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT query_number, query_text, fetch_json, is_fetch_json, description FROM query_definitions ORDER BY query_number";

            // Cast command to DbCommand to use ExecuteReaderAsync
            using var reader = await ((DbCommand)command).ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                queries.Add(new QueryDefinition
                {
                    QueryNumber = reader.GetInt32("query_number"),
                    QueryText = reader.IsDBNull("query_text") ? string.Empty : reader.GetString("query_text"),
                    Description = reader.GetString("description")
                });
            }

            return queries;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving all query definitions using provided connection");
            throw;
        }
    }
}
