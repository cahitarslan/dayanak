using Npgsql;
using NpgsqlTypes;
using Pgvector;
using Dayanak.Search;

namespace Dayanak.Storage;

/// <summary>All SQL lives here. Raw Npgsql: a handful of queries, two tables, no ORM needed.</summary>
public sealed class DocumentStore(NpgsqlDataSource db)
{
    private const string InfoColumns =
        "id, file_name, title, content_type, size_bytes, status, error, chunk_count, created_at, indexed_at";

    /// <returns>The new document, or null when the same file (by SHA-256) is already stored.</returns>
    public async Task<DocumentInfo?> AddAsync(string fileName, string title, string contentType, byte[] content, string sha256, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand($"""
            INSERT INTO documents (id, file_name, title, content_type, size_bytes, sha256, content, status)
            VALUES ($1, $2, $3, $4, $5, $6, $7, 'pending')
            ON CONFLICT (sha256) DO NOTHING
            RETURNING {InfoColumns}
            """);
        cmd.Parameters.Add(new() { Value = Guid.CreateVersion7() });
        cmd.Parameters.Add(new() { Value = fileName });
        cmd.Parameters.Add(new() { Value = title });
        cmd.Parameters.Add(new() { Value = contentType });
        cmd.Parameters.Add(new() { Value = (long)content.Length });
        cmd.Parameters.Add(new() { Value = sha256 });
        cmd.Parameters.Add(new() { Value = content, NpgsqlDbType = NpgsqlDbType.Bytea });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadInfo(reader) : null;
    }

    public async Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand($"SELECT {InfoColumns} FROM documents ORDER BY created_at DESC");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<DocumentInfo>();
        while (await reader.ReadAsync(ct)) list.Add(ReadInfo(reader));
        return list;
    }

    public async Task<DocumentInfo?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand($"SELECT {InfoColumns} FROM documents WHERE id = $1");
        cmd.Parameters.Add(new() { Value = id });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadInfo(reader) : null;
    }

    public async Task<byte[]?> GetContentAsync(Guid id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT content FROM documents WHERE id = $1");
        cmd.Parameters.Add(new() { Value = id });
        return await cmd.ExecuteScalarAsync(ct) as byte[];
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("DELETE FROM documents WHERE id = $1");
        cmd.Parameters.Add(new() { Value = id });
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>Documents a crash or restart left half-done; the worker picks them up again on start.</summary>
    public async Task<IReadOnlyList<Guid>> UnfinishedAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT id FROM documents WHERE status IN ('pending', 'processing') ORDER BY created_at");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetGuid(0));
        return ids;
    }

    public async Task SetStatusAsync(Guid id, DocumentStatus status, string? error, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("UPDATE documents SET status = $2, error = $3 WHERE id = $1");
        cmd.Parameters.Add(new() { Value = id });
        cmd.Parameters.Add(new() { Value = ToDb(status) });
        cmd.Parameters.Add(new() { Value = (object?)error ?? DBNull.Value });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Replaces a document's chunks in one transaction, so a re-index never leaves a half-indexed document searchable.</summary>
    public async Task ReplaceChunksAsync(Guid documentId, string? title, IReadOnlyList<ChunkDraft> chunks, IReadOnlyList<float[]>? embeddings, string? embeddingModel, CancellationToken ct)
    {
        if (embeddings is not null && embeddings.Count != chunks.Count)
            throw new ArgumentException("One embedding per chunk is required.", nameof(embeddings));

        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var del = new NpgsqlCommand("DELETE FROM chunks WHERE document_id = $1", conn, tx))
        {
            del.Parameters.Add(new() { Value = documentId });
            await del.ExecuteNonQueryAsync(ct);
        }

        var batch = new NpgsqlBatch(conn, tx);
        await using (batch)
        {
            for (var i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                var cmd = new NpgsqlBatchCommand("""
                    INSERT INTO chunks (document_id, ordinal, page, heading, text, terms, embedding, embedding_model)
                    VALUES ($1, $2, $3, $4, $5, to_tsvector('simple', $6), $7, $8)
                    """);
                cmd.Parameters.Add(new() { Value = documentId });
                cmd.Parameters.Add(new() { Value = c.Ordinal });
                cmd.Parameters.Add(new() { Value = (object?)c.Page ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
                cmd.Parameters.Add(new() { Value = (object?)c.Heading ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                cmd.Parameters.Add(new() { Value = c.Text });
                // The heading is indexed with the text: it is a short, dense summary of the passage.
                cmd.Parameters.Add(new() { Value = TurkishText.IndexText($"{c.Heading} {c.Text}") });
                cmd.Parameters.Add(embeddings is null
                    ? new NpgsqlParameter { Value = DBNull.Value, DataTypeName = "vector" }
                    : new NpgsqlParameter { Value = new Vector(embeddings[i]) });
                cmd.Parameters.Add(new() { Value = (object?)embeddingModel ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                batch.BatchCommands.Add(cmd);
            }
            if (batch.BatchCommands.Count > 0) await batch.ExecuteNonQueryAsync(ct);
        }

        await using (var done = new NpgsqlCommand(
            "UPDATE documents SET status = 'ready', error = NULL, chunk_count = $2, indexed_at = now(), title = COALESCE($3, title) WHERE id = $1", conn, tx))
        {
            done.Parameters.Add(new() { Value = documentId });
            done.Parameters.Add(new() { Value = chunks.Count });
            done.Parameters.Add(new() { Value = (object?)title ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await done.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    /// <summary>Keyword leg: ts_rank_cd over the prefix-stemmed terms.</summary>
    public async Task<IReadOnlyList<long>> KeywordSearchAsync(string tsQuery, int limit, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT c.id FROM chunks c JOIN documents d ON d.id = c.document_id
            WHERE d.status = 'ready' AND c.terms @@ to_tsquery('simple', $1)
            ORDER BY ts_rank_cd(c.terms, to_tsquery('simple', $1), 1) DESC, c.id
            LIMIT $2
            """);
        cmd.Parameters.Add(new() { Value = tsQuery });
        cmd.Parameters.Add(new() { Value = limit });
        return await ReadIdsAsync(cmd, ct);
    }

    /// <summary>
    /// Vector leg: exact cosine distance. Only chunks embedded with the current model are compared; vectors from
    /// different models live in different spaces. Exact search stays fast up to tens of thousands of chunks.
    /// </summary>
    public async Task<IReadOnlyList<long>> VectorSearchAsync(float[] query, string embeddingModel, int limit, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT c.id FROM chunks c JOIN documents d ON d.id = c.document_id
            WHERE d.status = 'ready' AND c.embedding_model = $2 AND vector_dims(c.embedding) = $4
            ORDER BY c.embedding <=> $1, c.id
            LIMIT $3
            """);
        cmd.Parameters.Add(new() { Value = new Vector(query) });
        cmd.Parameters.Add(new() { Value = embeddingModel });
        cmd.Parameters.Add(new() { Value = limit });
        cmd.Parameters.Add(new() { Value = query.Length });
        return await ReadIdsAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<Passage>> GetPassagesAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        await using var cmd = db.CreateCommand("""
            SELECT c.id, c.document_id, d.title, c.page, c.heading, c.text
            FROM chunks c JOIN documents d ON d.id = c.document_id
            WHERE c.id = ANY($1)
            """);
        cmd.Parameters.Add(new() { Value = ids.ToArray() });
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var byId = new Dictionary<long, Passage>();
        while (await reader.ReadAsync(ct))
        {
            var p = new Passage(reader.GetInt64(0), reader.GetGuid(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5));
            byId[p.ChunkId] = p;
        }
        // Keep the ranking order the caller asked for.
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    private static async Task<IReadOnlyList<long>> ReadIdsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var ids = new List<long>();
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetInt64(0));
        return ids;
    }

    private static DocumentInfo ReadInfo(NpgsqlDataReader r) => new(
        r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4),
        FromDb(r.GetString(5)), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt32(7),
        r.GetFieldValue<DateTimeOffset>(8), r.IsDBNull(9) ? null : r.GetFieldValue<DateTimeOffset>(9));

    private static string ToDb(DocumentStatus s) => s.ToString().ToLowerInvariant();
    private static DocumentStatus FromDb(string s) => Enum.Parse<DocumentStatus>(s, ignoreCase: true);
}
