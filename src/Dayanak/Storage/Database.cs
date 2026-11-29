using Npgsql;

namespace Dayanak.Storage;

public static class Database
{
    public static NpgsqlDataSource CreateDataSource(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.UseVector();
        return builder.Build();
    }

    /// <summary>
    /// Runs before the shared data source opens its first connection: that is when Npgsql loads the database's
    /// types, so the vector extension has to exist by then.
    /// </summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken ct)
    {
        await using var stream = typeof(Database).Assembly.GetManifestResourceStream("Dayanak.Storage.schema.sql")
            ?? throw new InvalidOperationException("schema.sql is not embedded.");
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync(ct);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
