using System.ComponentModel.DataAnnotations;

namespace Dayanak.Options;

/// <summary>Everything an operator can change, bound from the "Dayanak" section (env: Dayanak__Chat__Provider=...).</summary>
public sealed class DayanakOptions
{
    public const string Section = "Dayanak";

    /// <summary>Public demo: uploads and deletes are switched off, questions are rate limited harder.</summary>
    public bool DemoMode { get; set; }

    /// <summary>Required in the X-Admin-Key header for uploads and deletes. Empty means no check (trusted network only).</summary>
    public string AdminKey { get; set; } = "";

    /// <summary>
    /// Public address of this server (e.g. https://dayanak.example.com). Set it only when search engines should index it:
    /// robots.txt then allows crawling and sitemap.xml and llms.txt are served. Empty (a company's internal install):
    /// robots.txt disallows everything and every response carries X-Robots-Tag: noindex.
    /// </summary>
    [Url] public string? PublicUrl { get; set; }

    /// <summary>Folder whose files are loaded once when the library is empty (the demo's sample documents).</summary>
    public string SeedDirectory { get; set; } = "";

    [Required] public ChatOptions Chat { get; set; } = new();
    [Required] public EmbeddingOptions Embeddings { get; set; } = new();
    [Required] public RetrievalOptions Retrieval { get; set; } = new();
    [Required] public LimitOptions Limits { get; set; } = new();
    [Required] public ProviderEndpoints Providers { get; set; } = new();
}

public enum ChatProviderKind { Ollama, Anthropic, OpenAI }

public enum EmbeddingProviderKind { None, Ollama, OpenAI }

public sealed class ChatOptions
{
    /// <summary>Provider used when a question does not ask for one.</summary>
    public ChatProviderKind Provider { get; set; } = ChatProviderKind.Ollama;
    public string OllamaModel { get; set; } = "gemma3:4b";
    public string AnthropicModel { get; set; } = "claude-opus-5-5";
    public string OpenAIModel { get; set; } = "gpt-5-mini";
    [Range(256, 16000)] public int MaxOutputTokens { get; set; } = 1024;
}

public sealed class EmbeddingOptions
{
    /// <summary>None keeps search keyword-only; no embedding model has to be downloaded.</summary>
    public EmbeddingProviderKind Provider { get; set; } = EmbeddingProviderKind.Ollama;
    public string OllamaModel { get; set; } = "bge-m3";
    public string OpenAIModel { get; set; } = "text-embedding-3-small";
    [Range(1, 256)] public int BatchSize { get; set; } = 16;
}

public sealed class RetrievalOptions
{
    [Range(1, 20)] public int TopK { get; set; } = 6;
    /// <summary>Candidates taken from each search leg before fusion.</summary>
    [Range(1, 200)] public int CandidatesPerLeg { get; set; } = 30;
    [Range(200, 4000)] public int ChunkTargetChars { get; set; } = 1000;
    [Range(300, 8000)] public int ChunkMaxChars { get; set; } = 1600;
}

public sealed class LimitOptions
{
    [Range(1, 100)] public int MaxUploadMegabytes { get; set; } = 20;
    [Range(10, 4000)] public int MaxQuestionChars { get; set; } = 500;
    [Range(1, 10000)] public int QuestionsPerMinutePerIp { get; set; } = 20;
    [Range(1, 100000)] public int QuestionsPerDayPerIp { get; set; } = 500;

    /// <summary>Daily cap on cloud model spending in USD (UTC days). 0 means no cap. Local models are never capped.</summary>
    [Range(0, 100000)] public decimal CloudUsdPerDay { get; set; }
    /// <summary>Price of the capped cloud model per million tokens; used only to count spending against the cap.</summary>
    [Range(0, 1000)] public decimal CloudInputUsdPerMTok { get; set; }
    [Range(0, 1000)] public decimal CloudOutputUsdPerMTok { get; set; }
}

/// <summary>Keys always belong to the company running Dayanak. Nothing is baked into the image.</summary>
public sealed class ProviderEndpoints
{
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string AnthropicApiKey { get; set; } = "";
    public string OpenAIApiKey { get; set; } = "";
}
