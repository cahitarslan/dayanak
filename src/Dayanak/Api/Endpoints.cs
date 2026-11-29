using System.Net.ServerSentEvents;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Dayanak.Answering;
using Dayanak.Ingestion;
using Dayanak.Llm;
using Dayanak.Options;
using Dayanak.Search;
using Dayanak.Storage;

namespace Dayanak.Api;

public sealed record AskRequest(string Question, ChatProviderKind? Provider);
public sealed record ProviderView(string Kind, string Model);
public sealed record InfoView(bool DemoMode, bool UploadsEnabled, bool AdminKeyRequired, int MaxUploadMegabytes, int MaxQuestionChars,
    string DefaultProvider, IReadOnlyList<ProviderView> Providers, string? EmbeddingModel);

public static class Endpoints
{
    /// <summary>Paths that cost model time and are rate limited per IP.</summary>
    public static readonly string[] RateLimitedPaths = ["/api/ask", "/api/search"];

    public static void MapDayanak(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/info", (IOptions<DayanakOptions> o, ChatProviders providers, IServiceProvider sp) =>
        {
            var opt = o.Value;
            return new InfoView(opt.DemoMode, !opt.DemoMode, opt.AdminKey.Length > 0, opt.Limits.MaxUploadMegabytes, opt.Limits.MaxQuestionChars,
                providers.Default.Kind.ToString(), providers.Available.Select(p => new ProviderView(p.Kind.ToString(), p.Model)).ToList(),
                sp.GetService<IEmbedder>()?.Model);
        });

        api.MapGet("/documents", (DocumentStore store, CancellationToken ct) => store.ListAsync(ct));

        api.MapGet("/documents/{id:guid}/file", async (Guid id, DocumentStore store, CancellationToken ct) =>
        {
            var doc = await store.GetAsync(id, ct);
            var content = doc is null ? null : await store.GetContentAsync(id, ct);
            return doc is null || content is null ? Results.NotFound() : Results.File(content, doc.ContentType, doc.FileName);
        });

        api.MapPost("/documents", UploadAsync).AddEndpointFilter(AdminOnly).DisableAntiforgery();
        api.MapDelete("/documents/{id:guid}", async (Guid id, DocumentStore store, CancellationToken ct) =>
            await store.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound()).AddEndpointFilter(AdminOnly);

        // Search only, no model: what the keyword + vector legs return for a question. Used by the eval's recall check.
        api.MapGet("/search", async (string q, HybridSearch search, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q) || q.Length > 500) return Results.Problem("q 1-500 karakter olmalı.", statusCode: 400);
            var found = await search.SearchAsync(q.Trim(), ct);
            return Results.Ok(new SourcesEvent(
                found.Passages.Select((p, i) => new SourceView(i + 1, p.DocumentId, p.DocumentTitle, p.Page, p.Heading, p.Text)).ToList(),
                found.UsedVectors, found.ElapsedMs));
        });

        api.MapPost("/ask", (AskRequest request, AnswerService answers, IOptions<DayanakOptions> o, CancellationToken ct) =>
        {
            var question = request.Question?.Trim() ?? "";
            var max = o.Value.Limits.MaxQuestionChars;
            if (question.Length < 3) return Results.Problem("Soru çok kısa.", statusCode: 400);
            if (question.Length > max) return Results.Problem($"Soru en fazla {max} karakter olabilir.", statusCode: 400);
            return TypedResults.ServerSentEvents(ToSse(answers.AskAsync(question, request.Provider, ct)));
        });
    }

    private static async IAsyncEnumerable<SseItem<AnswerEvent>> ToSse(IAsyncEnumerable<AnswerEvent> events)
    {
        await foreach (var e in events)
        {
            var type = e switch
            {
                SourcesEvent => "sources",
                DeltaEvent => "delta",
                DoneEvent => "done",
                ErrorEvent => "error",
                _ => throw new InvalidOperationException(e.GetType().Name),
            };
            yield return new SseItem<AnswerEvent>(e, type);
        }
    }

    private static async Task<IResult> UploadAsync(IFormFile file, DocumentStore store, IngestionQueue queue,
        IOptions<DayanakOptions> o, ILoggerFactory logs, CancellationToken ct)
    {
        var maxBytes = o.Value.Limits.MaxUploadMegabytes * 1024L * 1024L;
        if (file.Length == 0) return Results.Problem("Dosya boş.", statusCode: 400);
        if (file.Length > maxBytes) return Results.Problem($"Dosya en fazla {o.Value.Limits.MaxUploadMegabytes} MB olabilir.", statusCode: 413);

        var fileName = Path.GetFileName(file.FileName);
        var content = new byte[file.Length];
        await using (var stream = file.OpenReadStream()) await stream.ReadExactlyAsync(content, ct);

        var kind = DocumentParser.Detect(fileName, content.AsSpan(0, Math.Min(content.Length, 512)));
        if (kind is null) return Results.Problem("Yalnızca PDF, Word (.docx), .txt ve .md dosyaları yüklenebilir.", statusCode: 415);

        var sha = Convert.ToHexStringLower(SHA256.HashData(content));
        var doc = await store.AddAsync(fileName, Path.GetFileNameWithoutExtension(fileName), DocumentParser.ContentType(kind.Value), content, sha, ct);
        if (doc is null) return Results.Problem("Bu dosya zaten yüklü.", statusCode: 409);

        await queue.EnqueueAsync(doc.Id, ct);
        logs.CreateLogger("Upload").LogInformation("Queued {FileName} ({Bytes} bytes) as {DocumentId}", fileName, content.Length, doc.Id);
        return Results.Created($"/api/documents/{doc.Id}", doc);
    }

    /// <summary>Uploads and deletes: closed in demo mode, and behind X-Admin-Key when one is configured.</summary>
    private static async ValueTask<object?> AdminOnly(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var o = context.HttpContext.RequestServices.GetRequiredService<IOptions<DayanakOptions>>().Value;
        if (o.DemoMode) return Results.Problem("Demoda belge yükleme ve silme kapalı.", statusCode: 403);
        if (o.AdminKey.Length > 0)
        {
            var given = context.HttpContext.Request.Headers["X-Admin-Key"].ToString();
            // Constant-time comparison: response timing must not reveal how much of the key matched.
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(o.AdminKey)))
                return Results.Problem("Yönetici anahtarı hatalı.", statusCode: 401);
        }
        return await next(context);
    }
}
