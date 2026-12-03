using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Anthropic;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using OpenAI.Chat;
using OpenAI.Embeddings;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Dayanak;
using Dayanak.Answering;
using Dayanak.Api;
using Dayanak.Ingestion;
using Dayanak.Llm;
using Dayanak.Options;
using Dayanak.Search;
using Dayanak.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<DayanakOptions>().Bind(builder.Configuration.GetSection(DayanakOptions.Section))
    .ValidateDataAnnotations().ValidateOnStart();
var options = builder.Configuration.GetSection(DayanakOptions.Section).Get<DayanakOptions>() ?? new DayanakOptions();
var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings__Postgres is not set.");

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(_ => Database.CreateDataSource(connectionString));
builder.Services.AddSingleton<DocumentStore>();
builder.Services.AddSingleton<IngestionQueue>();
builder.Services.AddSingleton<Telemetry>();
builder.Services.AddSingleton<HybridSearch>();
builder.Services.AddSingleton<CloudBudget>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AnswerService>();
builder.Services.AddHostedService<IngestionWorker>();

// Upload size: Kestrel, multipart parsing and our own check all agree (+1 MB for multipart overhead).
var maxBody = (options.Limits.MaxUploadMegabytes + 1) * 1024L * 1024L;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = maxBody);
builder.Services.Configure<FormOptions>(f => f.MultipartBodyLengthLimit = maxBody);

// Model providers. Ollama needs only a URL; Claude and OpenAI are offered only when the company gave its own key.
builder.Services.AddHttpClient<OllamaClient>(http =>
{
    http.BaseAddress = new Uri(options.Providers.OllamaUrl);
    http.Timeout = TimeSpan.FromMinutes(10); // CPU-only servers: a long answer or a big embedding batch is slow, not broken
});
builder.Services.AddSingleton(sp =>
{
    var chat = options.Chat;
    var keys = options.Providers;
    var list = new List<IChatProvider> { new OllamaChatProvider(sp.GetRequiredService<OllamaClient>(), chat.OllamaModel, chat.MaxOutputTokens) };
    if (keys.AnthropicApiKey.Length > 0)
        list.Add(new AnthropicChatProvider(new AnthropicClient { ApiKey = keys.AnthropicApiKey }, chat.AnthropicModel, chat.MaxOutputTokens));
    if (keys.OpenAIApiKey.Length > 0)
        list.Add(new OpenAIChatProvider(new ChatClient(chat.OpenAIModel, keys.OpenAIApiKey), chat.OpenAIModel, chat.MaxOutputTokens));
    return new ChatProviders(list, chat.Provider);
});
switch (options.Embeddings.Provider)
{
    case EmbeddingProviderKind.Ollama:
        builder.Services.AddSingleton<IEmbedder>(sp => new OllamaEmbedder(sp.GetRequiredService<OllamaClient>(), options.Embeddings.OllamaModel));
        break;
    case EmbeddingProviderKind.OpenAI when options.Providers.OpenAIApiKey.Length > 0:
        builder.Services.AddSingleton<IEmbedder>(_ => new OpenAIEmbedder(
            new EmbeddingClient(options.Embeddings.OpenAIModel, options.Providers.OpenAIApiKey), options.Embeddings.OpenAIModel));
        break;
    case EmbeddingProviderKind.OpenAI:
        throw new InvalidOperationException("OpenAI embeddings need Dayanak__Providers__OpenAIApiKey.");
    // None: keyword search only.
}

// Questions cost model time, so they are rate limited per client IP: per minute against bursts, per day against abuse.
// Behind a reverse proxy set ASPNETCORE_FORWARDEDHEADERS_ENABLED=true so the client IP is the real one.
builder.Services.AddRateLimiter(r =>
{
    r.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    r.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        PerIp(TimeSpan.FromMinutes(1), options.Limits.QuestionsPerMinutePerIp, "m"),
        PerIp(TimeSpan.FromDays(1), options.Limits.QuestionsPerDayPerIp, "d"));
});

builder.Services.AddHealthChecks().AddCheck<PostgresHealthCheck>("postgres");

if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(r => r.AddService("dayanak"))
        .WithTracing(t => t.AddSource(Telemetry.Name).AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddOtlpExporter())
        .WithMetrics(m => m.AddMeter(Telemetry.Name).AddAspNetCoreInstrumentation().AddOtlpExporter());
}

var app = builder.Build();

await Database.MigrateAsync(connectionString, app.Lifetime.ApplicationStopping);
var startup = app.Services.GetRequiredService<IOptions<DayanakOptions>>().Value;
if (!startup.DemoMode && startup.AdminKey.Length == 0)
    app.Logger.LogWarning("Dayanak__AdminKey is empty: anyone who can reach this server can upload and delete documents");

app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h["Referrer-Policy"] = "no-referrer";
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'";
    await next();
});
app.UseNoIndexUnlessPublic(startup);
app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapHealthChecks("/health");
app.MapDiscovery();
app.MapDayanak();
app.Run();

static PartitionedRateLimiter<HttpContext> PerIp(TimeSpan window, int permits, string suffix) =>
    PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        Endpoints.RateLimitedPaths.Any(p => ctx.Request.Path.StartsWithSegments(p))
            ? RateLimitPartition.GetFixedWindowLimiter($"{ctx.Connection.RemoteIpAddress}:{suffix}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 })
            : RateLimitPartition.GetNoLimiter("none"));

public partial class Program;
