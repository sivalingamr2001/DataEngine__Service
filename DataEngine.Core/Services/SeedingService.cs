using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using DataEngine.Core.Interfaces;
using System.Data;
using System.Data.Common;

namespace DataEngine.Core.Services;

public sealed class SeedingService : ISeedingService
{
    private readonly IDbConnectionFactory _connectionFactory;
    private readonly DatabaseConfig _config;

    public SeedingService(IDbConnectionFactory connectionFactory, DatabaseConfig config)
    {
        _connectionFactory = connectionFactory;
        _config = config;
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var connectionAndTx = await _connectionFactory.OpenTransactionAsync(IsolationLevel.ReadCommitted, ct);
        using var conn = connectionAndTx.Item1;
        using var tx = connectionAndTx.Item2;

        try
        {
            // 1. Create tables in the correct order
            await ExecuteScriptAsync(conn, tx, GetFieldMappersTableScript(), ct);
            await ExecuteScriptAsync(conn, tx, GetApplicationsTableScript(), ct);
            await ExecuteScriptAsync(conn, tx, GetQueryDefinitionsTableScript(), ct);
            await ExecuteScriptAsync(conn, tx, GetTransactionAuditTableScript(), ct);
            await ExecuteScriptAsync(conn, tx, GetPortalConfigTableScript(), ct);

            // 2. Populate initial records
            await SeedInitialDataAsync(conn, tx, ct);
            await SeedPortalConfigAsync(conn, tx, ct);

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    private async Task SeedInitialDataAsync(IDbConnection conn, IDbTransaction tx, CancellationToken cancellationToken)
    {
        const string checkSql = "SELECT COUNT(1) FROM field_mappers WHERE table_name = @TableName AND field_name = @FieldName;";
        var checkCmd = conn.CreateCommand();
        checkCmd.Transaction = tx;
        checkCmd.CommandText = checkSql;

        AddParameter(checkCmd, "@TableName", "de_query_definitions");
        AddParameter(checkCmd, "@FieldName", "definition_key");

        var exists = Convert.ToInt32(checkCmd.ExecuteScalar() ?? 0) > 0;
        if (!exists)
        {
            const string insertSql = @"
                INSERT INTO field_mappers (table_name, field_name, lookup_table, lookup_id_column, lookup_id_column_datatype, label_column)
                VALUES (@TableName, @FieldName, NULL, 'id', 'string', NULL);";

            var insertCmd = conn.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText = insertSql;

            AddParameter(insertCmd, "@TableName", "de_query_definitions");
            AddParameter(insertCmd, "@FieldName", "definition_key");
            insertCmd.ExecuteNonQuery();
        }

        await SeedQueryDefinitionAsync(conn, tx);
    }

    private static async Task SeedPortalConfigAsync(IDbConnection conn, IDbTransaction tx, CancellationToken ct)
    {
        const string checkSql = "SELECT COUNT(1) FROM de_portal_config WHERE portal_key = @PortalKey;";
        using var checkCmd = conn.CreateCommand();
        checkCmd.Transaction = tx;
        checkCmd.CommandText = checkSql;
        AddParameter(checkCmd, "@PortalKey", "default-portal");

        var scalarResult = checkCmd is DbCommand dbCheckCmd
            ? await dbCheckCmd.ExecuteScalarAsync(ct)
            : checkCmd.ExecuteScalar();

        if (Convert.ToInt32(scalarResult ?? 0) > 0) return;

        const string insertSql = @"
            INSERT INTO de_portal_config (portal_key, portal_name, base_url, settings, is_active)
            VALUES (@PortalKey, @PortalName, @BaseUrl, @Settings, @IsActive);";

        using var insertCmd = conn.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = insertSql;

        AddParameter(insertCmd, "@PortalKey", "default-portal");
        AddParameter(insertCmd, "@PortalName", "Main Administration Portal");
        AddParameter(insertCmd, "@BaseUrl", "https://dataengine.local");
        AddParameter(insertCmd, "@Settings", "{\"theme\": \"dark\", \"sessionTimeoutMinutes\": 30, \"enableRegistration\": false}");
        AddParameter(insertCmd, "@IsActive", 1);

        if (insertCmd is DbCommand dbInsertCmd)
            await dbInsertCmd.ExecuteNonQueryAsync(ct);
        else
            insertCmd.ExecuteNonQuery();
    }

    private static async Task SeedQueryDefinitionAsync(
        IDbConnection conn,
        IDbTransaction tx,
        CancellationToken ct = default)
    {
        const string checkSql = @"
        SELECT COUNT(1)
        FROM de_query_definitions
        WHERE definition_key = @DefinitionKey;";

        using var checkCmd = conn.CreateCommand();
        checkCmd.Transaction = tx;
        checkCmd.CommandText = checkSql;

        AddParameter(checkCmd, "@DefinitionKey", "default-query-1");

        object? result;

        if (checkCmd is DbCommand dbCheckCmd)
            result = await dbCheckCmd.ExecuteScalarAsync(ct);
        else
            result = checkCmd.ExecuteScalar();

        var exists = Convert.ToInt32(result ?? 0) > 0;

        if (exists)
            return;

        const string insertSql = @"
        INSERT INTO de_query_definitions
        (
            definition_key,
            table_name,
            description,
            query_text,
            is_active
        )
        VALUES
        (
            @DefinitionKey,
            @TableName,
            @Description,
            @QueryText,
            @IsActive
        );";

        using var insertCmd = conn.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = insertSql;

        AddParameter(insertCmd, "@DefinitionKey", "default-query-1");
        AddParameter(insertCmd, "@TableName", "de_query_definitions");
        AddParameter(insertCmd, "@Description",
            "Default query that returns seeded query definitions.");

        AddParameter(insertCmd, "@QueryText",
            "SELECT id, definition_key, table_name, description, query_text, is_active FROM de_query_definitions WHERE is_active = 1");

        AddParameter(insertCmd, "@IsActive", 1);

        if (insertCmd is DbCommand dbInsertCmd)
            await dbInsertCmd.ExecuteNonQueryAsync(ct);
        else
            insertCmd.ExecuteNonQuery();
    }

    private static async Task ExecuteScriptAsync(IDbConnection conn, IDbTransaction tx, string script, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(script)) return;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = script;

        if (cmd is System.Data.Common.DbCommand dbCmd)
        {
            await dbCmd.ExecuteNonQueryAsync();
        }
        else
        {
            cmd.ExecuteNonQuery();
        }
    }

    private static void AddParameter(IDbCommand cmd, string name, object value)
    {
        var param = cmd.CreateParameter();
        param.ParameterName = name;
        param.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(param);
    }

    private string GetFieldMappersTableScript() => _config.Provider switch
    {
        DatabaseProvider.MySQL => @"
            CREATE TABLE IF NOT EXISTS field_mappers (
                id                        INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
                table_name                VARCHAR(100) NOT NULL,
                field_name                VARCHAR(100) NOT NULL,
                lookup_table              VARCHAR(100),
                lookup_id_column          VARCHAR(100)  DEFAULT 'id',
                lookup_id_column_datatype VARCHAR(50)   DEFAULT 'int',
                label_column              VARCHAR(100),
                group_option_key          VARCHAR(128),
                created_at                DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                UNIQUE KEY uq_table_field (table_name, field_name),
                INDEX idx_table_name (table_name)
            );",
        _ => throw new NotSupportedException($"Provider {_config.Provider} not supported.")
    };

    private string GetApplicationsTableScript() => _config.Provider switch
    {
        DatabaseProvider.MySQL => @"
            CREATE TABLE IF NOT EXISTS de_applications (
                id              INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
                app_code        VARCHAR(64)  NOT NULL UNIQUE,
                app_name        VARCHAR(128) NOT NULL,
                allowed_tables  JSON         NOT NULL,
                is_active       TINYINT(1)   NOT NULL DEFAULT 1,
                created_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
                updated_at      DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
                INDEX idx_app_code (app_code)
            );",
        _ => throw new NotSupportedException($"Provider {_config.Provider} not supported.")
    };
    private string GetQueryDefinitionsTableScript() => _config.Provider switch
    {
        DatabaseProvider.MySQL => @"
        CREATE TABLE IF NOT EXISTS de_query_definitions (
            id              INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
            definition_key  VARCHAR(128) NOT NULL UNIQUE,
            table_name      VARCHAR(128) NOT NULL,
            description     TEXT,
            query_text      TEXT NOT NULL,
            is_active       TINYINT(1) NOT NULL DEFAULT 1,
            created_at      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP
        );",
        _ => throw new NotSupportedException($"Provider {_config.Provider} not supported.")
    };

    private string GetTransactionAuditTableScript() => _config.Provider switch
    {
        DatabaseProvider.MySQL => @"
            CREATE TABLE IF NOT EXISTS de_transaction_audit (
                id            BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
                operation     ENUM('INSERT','UPDATE','DELETE') NOT NULL,
                table_name    VARCHAR(128) NOT NULL,
                database_name VARCHAR(128) NOT NULL,
                record_id     VARCHAR(255),
                old_values    JSON,
                new_values    JSON,
                executed_by   VARCHAR(255),
                executed_at   DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
                correlation_id VARCHAR(64),
                INDEX idx_table_op (table_name, operation),
                INDEX idx_executed_at (executed_at),
                INDEX idx_correlation (correlation_id)
            );",
        _ => throw new NotSupportedException($"Provider {_config.Provider} not supported.")
    };

    private string GetPortalConfigTableScript() => _config.Provider switch
    {
        DatabaseProvider.MySQL => @"
        CREATE TABLE IF NOT EXISTS de_portal_config (
            id              INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
            portal_key      VARCHAR(64) NOT NULL UNIQUE,
            portal_name     VARCHAR(128) NOT NULL,
            base_url        VARCHAR(255),
            settings        JSON NOT NULL,
            is_active       TINYINT(1) NOT NULL DEFAULT 1,
            created_at      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
            INDEX idx_portal_key (portal_key)
        );",
        _ => throw new NotSupportedException($"Provider {_config.Provider} not supported.")
    };

}
