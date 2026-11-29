using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;
using Dayanak.Llm;
using Dayanak.Options;

namespace Dayanak.Tests;

/// <summary>One real PostgreSQL with pgvector for the whole class; model calls are faked.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();
    public Task InitializeAsync() => Container.StartAsync();
    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

public sealed class DayanakFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null, bool withEmbedder = true,
    ChatProviderKind chatKind = ChatProviderKind.Ollama) : WebApplicationFactory<Program>
{
    public FakeChat Chat { get; } = new(chatKind);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", connectionString);
        builder.UseSetting("Dayanak:Embeddings:Provider", "None");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>()) builder.UseSetting(key, value);
        builder.ConfigureTestServices(s =>
        {
            if (withEmbedder) s.AddSingleton<IEmbedder, FakeEmbedder>();
            s.AddSingleton(new ChatProviders([Chat], chatKind));
        });
    }
}

public class ApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static MultipartFormDataContent FileForm(string sample)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", sample);
        var file = new ByteArrayContent(File.ReadAllBytes(path));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent { { file, "file", sample } };
    }

    private static async Task WaitUntilReadyAsync(HttpClient client, int expected)
    {
        for (var i = 0; i < 100; i++)
        {
            var docs = await client.GetFromJsonAsync<JsonElement[]>("/api/documents", Json);
            Assert.DoesNotContain(docs!, d => d.GetProperty("status").GetString() == "Failed");
            if (docs!.Count(d => d.GetProperty("status").GetString() == "Ready") >= expected) return;
            await Task.Delay(100);
        }
        throw new TimeoutException("Documents were not indexed in time.");
    }

    /// <summary>Reads the SSE stream into (event, json) pairs.</summary>
    private static async Task<List<(string Event, JsonElement Data)>> AskAsync(HttpClient client, string question)
    {
        using var response = await client.PostAsJsonAsync("/api/ask", new { question });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var events = new List<(string, JsonElement)>();
        string? name = null;
        foreach (var line in (await response.Content.ReadAsStringAsync()).Split('\n'))
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal)) name = line[7..];
            else if (line.StartsWith("data: ", StringComparison.Ordinal)) events.Add((name!, JsonDocument.Parse(line[6..]).RootElement.Clone()));
        }
        return events;
    }

    [Fact]
    public async Task Uploaded_documents_are_searchable_and_answers_cite_them()
    {
        await using var app = new DayanakFactory(pg.Container.GetConnectionString());
        var client = app.CreateClient();
        foreach (var sample in new[] { "personel-yonetmeligi.pdf", "masraf-ve-seyahat-politikasi.docx", "kvkk-calisan-aydinlatma-metni.md" })
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/documents", FileForm(sample))).StatusCode);
        await WaitUntilReadyAsync(client, 3);

        var events = await AskAsync(client, "Kamera görüntüleri ne kadar süre saklanıyor?");

        var sources = events.First(e => e.Event == "sources").Data.GetProperty("sources");
        Assert.True(sources.GetArrayLength() > 0);
        Assert.Contains("Aydınlatma Metni", sources[0].GetProperty("document").GetString(), StringComparison.Ordinal);
        Assert.Contains("30 gün", sources[0].GetProperty("text").GetString(), StringComparison.Ordinal);

        Assert.Equal("Kaynağa göre cevap budur [1]. ", string.Concat(events.Where(e => e.Event == "delta").Select(e => e.Data.GetProperty("text").GetString())));
        var done = events.Last().Data;
        Assert.Equal("done", events.Last().Event);
        Assert.Equal([1], done.GetProperty("cited").EnumerateArray().Select(c => c.GetInt32()));
        Assert.True(done.GetProperty("answered").GetBoolean());
        Assert.Contains("<kaynak no=\"1\"", app.Chat.LastUserPrompt);
    }

    [Fact]
    public async Task Cloud_model_stops_answering_once_the_daily_budget_is_spent()
    {
        // Own database: the spend table and the extra document must not leak into the other tests.
        var cs = new NpgsqlConnectionStringBuilder(pg.Container.GetConnectionString());
        await using (var admin = new NpgsqlConnection(cs.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand("CREATE DATABASE budget_test", admin);
            await create.ExecuteNonQueryAsync();
        }
        cs.Database = "budget_test";

        // The fake reports 120 input + 8 output tokens: at 1000 USD per million that is 0.128 USD, over a 0.1 USD cap.
        await using var app = new DayanakFactory(cs.ConnectionString, new Dictionary<string, string?>
        {
            ["Dayanak:Limits:CloudUsdPerDay"] = "0.1",
            ["Dayanak:Limits:CloudInputUsdPerMTok"] = "1000",
            ["Dayanak:Limits:CloudOutputUsdPerMTok"] = "1000",
        }, chatKind: ChatProviderKind.Anthropic);
        var client = app.CreateClient();
        var upload = await client.PostAsync("/api/documents", FileForm("bilgi-guvenligi-politikasi.pdf"));
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        await WaitUntilReadyAsync(client, 1);

        Assert.Equal("done", (await AskAsync(client, "Kişisel USB bellek kullanılabilir mi?")).Last().Event);

        var second = await AskAsync(client, "Kişisel USB bellek kullanılabilir mi?");
        Assert.Equal("error", second.Last().Event);
        Assert.Contains("bütçe", second.Last().Data.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_file_twice_is_rejected_and_wrong_types_are_refused()
    {
        await using var app = new DayanakFactory(pg.Container.GetConnectionString());
        var client = app.CreateClient();
        await client.PostAsync("/api/documents", FileForm("iade-ve-hasar-proseduru.docx"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/documents", FileForm("iade-ve-hasar-proseduru.docx"))).StatusCode);

        var fake = new ByteArrayContent("MZ this is an exe"u8.ToArray());
        var form = new MultipartFormDataContent { { fake, "file", "rapor.pdf" } };
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync("/api/documents", form)).StatusCode);
    }

    [Fact]
    public async Task Question_with_no_matching_passage_is_not_sent_to_the_model()
    {
        await using var app = new DayanakFactory(pg.Container.GetConnectionString(), withEmbedder: false);
        var events = await AskAsync(app.CreateClient(), "zzqx wvyq qqxz");

        Assert.Equal(0, events.Single(e => e.Event == "sources").Data.GetProperty("sources").GetArrayLength());
        Assert.Equal("Belgelerde bu sorunun cevabı yok.", events.Single(e => e.Event == "delta").Data.GetProperty("text").GetString());
        Assert.False(events.Single(e => e.Event == "done").Data.GetProperty("answered").GetBoolean());
        Assert.Null(app.Chat.LastUserPrompt);
    }

    [Fact]
    public async Task Demo_mode_closes_uploads_and_admin_key_guards_them()
    {
        await using (var demo = new DayanakFactory(pg.Container.GetConnectionString(), new Dictionary<string, string?> { ["Dayanak:DemoMode"] = "true" }))
        {
            var response = await demo.CreateClient().PostAsync("/api/documents", FileForm("personel-yonetmeligi.pdf"));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var info = await demo.CreateClient().GetFromJsonAsync<JsonElement>("/api/info", Json);
            Assert.False(info.GetProperty("uploadsEnabled").GetBoolean());
        }

        await using var guarded = new DayanakFactory(pg.Container.GetConnectionString(), new Dictionary<string, string?> { ["Dayanak:AdminKey"] = "s3cret" });
        var client = guarded.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync($"/api/documents/{Guid.NewGuid()}")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Admin-Key", "s3cret");
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/documents/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Questions_are_validated_and_rate_limited_per_ip()
    {
        await using var app = new DayanakFactory(pg.Container.GetConnectionString(), new Dictionary<string, string?> { ["Dayanak:Limits:QuestionsPerMinutePerIp"] = "2" });
        var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/ask", new { question = "a" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/ask", new { question = new string('a', 501) })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/ask", new { question = "izin kaç gün" })).StatusCode);
    }
}
