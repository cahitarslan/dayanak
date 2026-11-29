namespace Dayanak.Storage;

public enum DocumentStatus { Pending, Processing, Ready, Failed }

public sealed record DocumentInfo(
    Guid Id, string FileName, string Title, string ContentType, long SizeBytes,
    DocumentStatus Status, string? Error, int ChunkCount, DateTimeOffset CreatedAt, DateTimeOffset? IndexedAt);

/// <summary>A passage ready to be stored. Page is set for PDFs, Heading for documents with headings.</summary>
public sealed record ChunkDraft(int Ordinal, int? Page, string? Heading, string Text);

/// <summary>A passage returned by search, with the document it came from.</summary>
public sealed record Passage(long ChunkId, Guid DocumentId, string DocumentTitle, int? Page, string? Heading, string Text);
