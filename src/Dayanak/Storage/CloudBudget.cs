using Dayanak.Options;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Dayanak.Storage;

/// <summary>
/// Optional daily spending cap for cloud models, so a public installation cannot run up the key owner's bill.
/// Checked before a question and charged after it, so parallel questions can overshoot by a few cents; that is
/// the trade for not holding a lock across a streamed answer.
/// </summary>
public sealed class CloudBudget(NpgsqlDataSource db, IOptions<DayanakOptions> options, TimeProvider time)
{
    private readonly LimitOptions _limits = options.Value.Limits;

    public bool Enabled => _limits.CloudUsdPerDay > 0;

    public decimal CostUsd(long? inputTokens, long? outputTokens) =>
        ((inputTokens ?? 0) * _limits.CloudInputUsdPerMTok + (outputTokens ?? 0) * _limits.CloudOutputUsdPerMTok) / 1_000_000m;

    public async Task<bool> IsExhaustedAsync(CancellationToken ct)
    {
        if (!Enabled) return false;
        await using var cmd = db.CreateCommand("SELECT usd FROM cloud_spend WHERE day = $1");
        cmd.Parameters.Add(new() { Value = Today });
        return await cmd.ExecuteScalarAsync(ct) is decimal spent && spent >= _limits.CloudUsdPerDay;
    }

    public async Task ChargeAsync(decimal usd, CancellationToken ct)
    {
        if (!Enabled || usd <= 0) return;
        await using var cmd = db.CreateCommand("""
            INSERT INTO cloud_spend (day, usd) VALUES ($1, $2)
            ON CONFLICT (day) DO UPDATE SET usd = cloud_spend.usd + EXCLUDED.usd
            """);
        cmd.Parameters.Add(new() { Value = Today });
        cmd.Parameters.Add(new() { Value = usd });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
}
