-- Idempotent: applied on every start. Small enough that a migration tool would be overdesign.
CREATE EXTENSION IF NOT EXISTS vector;

CREATE TABLE IF NOT EXISTS documents (
    id           uuid PRIMARY KEY,
    file_name    text        NOT NULL,
    title        text        NOT NULL,
    content_type text        NOT NULL,
    size_bytes   bigint      NOT NULL,
    sha256       text        NOT NULL UNIQUE,  -- same file twice is rejected, not indexed twice
    content      bytea       NOT NULL,
    status       text        NOT NULL,         -- pending | processing | ready | failed
    error        text,
    chunk_count  int         NOT NULL DEFAULT 0,
    created_at   timestamptz NOT NULL DEFAULT now(),
    indexed_at   timestamptz
);

CREATE TABLE IF NOT EXISTS chunks (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    document_id     uuid    NOT NULL REFERENCES documents(id) ON DELETE CASCADE,
    ordinal         int     NOT NULL,
    page            int,
    heading         text,
    text            text    NOT NULL,
    -- Turkish-normalised, prefix-stemmed terms (see TurkishText). 'simple' keeps Postgres from re-stemming them.
    terms           tsvector NOT NULL,
    embedding       vector,
    embedding_model text,
    UNIQUE (document_id, ordinal)
);

CREATE INDEX IF NOT EXISTS chunks_terms_idx ON chunks USING gin (terms);
CREATE INDEX IF NOT EXISTS chunks_document_idx ON chunks (document_id);

-- Money spent on cloud models per UTC day, for the optional daily cap (Limits.CloudUsdPerDay).
CREATE TABLE IF NOT EXISTS cloud_spend (
    day date    PRIMARY KEY,
    usd numeric NOT NULL
);
