**English** | [Türkçe](README.tr.md)

<p align="center"><img src="docs/img/banner.png" alt="Dayanak: ask your company documents in Turkish, get answers with sources" width="100%"></p>

<p align="center">
  <a href="https://github.com/cahitarslan/dayanak/actions/workflows/ci.yml"><img src="https://github.com/cahitarslan/dayanak/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/PostgreSQL-pgvector-336791" alt="PostgreSQL + pgvector">
  <img src="https://img.shields.io/badge/models-Ollama%20%7C%20Claude%20%7C%20OpenAI-2E8B85" alt="Ollama, Claude, OpenAI">
  <img src="https://img.shields.io/badge/license-MIT-E0A43A" alt="MIT">
</p>

# Dayanak

*Dayanak* is Turkish for "basis" or "grounds": every answer stands on a source.

A self-hosted search box for company documents. Upload PDFs and Word files, ask in Turkish, and get a short answer where every sentence points at the passage it came from. When the documents do not hold the answer, it says so instead of guessing.

- **Runs on your own server.** With the default local model (Ollama) no document, question or answer leaves the machine and no API key is needed. That is the point for companies that take KVKK (Turkey's GDPR) seriously.
- **Or bring your own key.** A company can add its own Claude or OpenAI key and pick the model per question. No key is baked into the image.
- **Built for Turkish.** Turkish casing (I/ı, İ/i) and prefix stemming for keyword search, a multilingual embedding model for meaning, both fused into one ranking.
- **One command.** `docker compose up -d` starts the app, PostgreSQL and the local model, and loads five sample documents.

## How it works

<p align="center"><img src="docs/img/how-it-works.png" alt="Interactive how-it-works page: chunks in embedding space, keyword and vector hits fused with RRF" width="100%"></p>

The app ships an interactive page (`/nasil-calisir.html`, Three.js) that walks through the pipeline below. Its ranking table is computed live with the same fusion formula the server uses.

```mermaid
flowchart LR
    U[PDF / Word / text] -->|type checked from bytes| P[Parser<br/>pages + headings]
    P --> C[Chunker<br/>~1000 chars, never across pages]
    C --> K[(PostgreSQL<br/>tsvector of Turkish terms)]
    C --> E[Embedding model<br/>bge-m3 on Ollama] --> V[(pgvector)]
    Q[Question] --> KS[Keyword search] & VS[Vector search]
    K --> KS
    V --> VS
    KS & VS --> F[Reciprocal rank fusion<br/>top 6 passages]
    F --> L[Model: Ollama, Claude or OpenAI<br/>answer only from numbered sources]
    L -->|streamed, with 1 2 citations| UI[Browser]
```

| Decision | Why |
|---|---|
| Keyword **and** vector search, fused with RRF | Keywords catch exact terms ("14 gün", article numbers); vectors catch paraphrases ("tatil" for "izin"). RRF merges ranks, so the two scores never need to be comparable. |
| Terms built in .NET, indexed with Postgres `simple` | Postgres lower-cases by server locale and gets Turkish `I` wrong. Five-letter prefix stemming comes from the [grounded-qa benchmark](https://github.com/cahitarslan/grounded-qa-benchmark) that came before this project. |
| A passage never spans two pages or sections | A citation then points at one page and one heading that are true for all of it. |
| Background indexing with an in-process queue | A CPU-only embedding model can take minutes on a long PDF. The database is the source of truth; a restart re-queues unfinished documents. |
| No match, no model call | If search returns nothing, the answer is "not in the documents" without asking a model that might guess. |
| Same prompt for every provider | Local and cloud models are compared on equal terms. Passages cannot close their own tag and pose as instructions. |
| Degrades instead of failing | If the embedding model is down, search falls back to keywords only and logs a warning. |

## Run it

```sh
git clone https://github.com/cahitarslan/dayanak && cd dayanak
cp .env.example .env        # set POSTGRES_PASSWORD and DAYANAK_ADMIN_KEY
docker compose up -d        # first start downloads ~4 GB of models
open http://localhost:8080
```

The library starts with five documents of a fictional company (staff handbook, travel policy, security policy, claims procedure, privacy notice) so there is something to ask right away. Set `DAYANAK_SEED_DIRECTORY=` to start empty.

To use a cloud model with your own key, set `ANTHROPIC_API_KEY` or `OPENAI_API_KEY` in `.env`. The UI then shows a model picker and tells the user, per question, whether anything leaves the server. To keep a public installation from running up the bill, `Dayanak__Limits__CloudUsdPerDay` sets a daily spending cap (with the model's prices in `CloudInputUsdPerMTok` / `CloudOutputUsdPerMTok`); once it is reached, cloud questions are refused until the next UTC day and the local model keeps answering.

| Setting (`.env`) | Default | Notes |
|---|---|---|
| `OLLAMA_CHAT_MODEL` | `gemma3:4b` | `gemma3:1b` is faster on small CPUs, `gemma3:12b` writes better Turkish with a GPU |
| `OLLAMA_EMBED_MODEL` | `bge-m3` | Multilingual, 1024 dimensions |
| `DAYANAK_ADMIN_KEY` | empty | Required for uploads and deletes when set. Leave empty only on a trusted network. |
| `DAYANAK_DEMO_MODE` | `false` | Public demo: uploads off, strict per-IP limits |
| `DAYANAK_PUBLIC_URL` | empty | Set only if search engines should index this server: serves `sitemap.xml` and `llms.txt` and allows crawling. Empty keeps it out of search (`robots.txt` disallows all, `X-Robots-Tag: noindex`). |
| `DAYANAK_EMBEDDINGS` | `Ollama` | `None` for keyword search only, `OpenAI` with your key |

Behind a reverse proxy, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so rate limits see the real client IP.

## API

| Method | Path | |
|---|---|---|
| `GET` | `/api/info` | Providers configured on this server, limits, demo mode |
| `GET` | `/api/documents` | Library with indexing status |
| `POST` | `/api/documents` | Multipart upload (`file`), `X-Admin-Key` header when configured |
| `DELETE` | `/api/documents/{id}` | Removes the document and its passages |
| `GET` | `/api/search?q=` | Passages only, no model |
| `POST` | `/api/ask` | `{ "question": "...", "provider": "Ollama" }`, answers as server-sent events: `sources`, `delta`, `done` |
| `GET` | `/health` | PostgreSQL check |

## Measuring local vs cloud

[`eval/`](eval/) holds 46 Turkish questions about the sample documents: 36 with a known answer and 10 traps whose answer is not in any document. Grading is deterministic (each required fact must appear, written any of several ways), so a run costs only the model calls and can be repeated by anyone.

```sh
dotnet run --project eval/Dayanak.Eval -- recall                          # retrieval only
dotnet run --project eval/Dayanak.Eval -- run --providers Ollama,Anthropic # full comparison
```

The report lists correct, declined and wrong answers, traps caught, whether the citation points at the right document, first-token and total latency (p50/p90) and cost per 100 questions. Every answer is stored as JSON Lines next to it.

First result: keyword search alone puts the passage with the answer in the top six for 35 of 36 questions (97%). The miss is "16 yıldır çalışıyorum, kaç gün iznim var?", where the document says "15 yıl ve daha fazla" and only the vector leg can help. Hybrid search (keyword + bge-m3) finds it for all 36.

Measured on the public demo (gemma3:1b, 2 CPU cores, no GPU, 29 November 2026):

| Setup | Correct | Declined | Wrong | Traps caught | Cites right doc | First token p50 | Total p50 |
|---|---|---|---|---|---|---|---|
| 6 passages, no format example | 42% | 42% | 17% | 80% | 47% | 26.7 s | 28.4 s |
| 3 passages, one citation example | 81% | 11% | 8% | 80% | 76% | 19.5 s | 24.1 s |
| same, off-topic example | 81% | 0% | 19% | 70% | 90% | 19.9 s | 23.4 s |
| **Claude Haiku 5.5, same 3 passages (live default)** | **100%** | 0% | 0% | **100%** | **100%** | **0.7 s** | **0.8 s** |

Search was never the problem: the right passage was in the prompt for every question. A 1B model gets lost in six passages and skips citations unless it sees the format once; cutting to three passages and showing one example doubled the correct answers. The first example sentence leaked into answers; an off-topic one does not, but the model then stopped saying "not in the documents" and guessed instead. A 1B model on two cores is at its limit here. With the same search and prompt, Claude Haiku 5.5 answered all 46 correctly, caught every trap and cost about 1.5 cents per 100 questions (54,860 input and 2,524 output tokens for the run). The demo now answers with Haiku under a daily cap; the local model stays selectable. Grading is string matching on a small, fictional set, so read 100% as "no misses here", not as a guarantee. Latency on two CPU cores is mostly the model reading the prompt. A cloud model comparison is the next run.

## Development

```sh
dotnet test Dayanak.slnx    # 35 tests; integration tests start PostgreSQL with Testcontainers
python3 scripts/build-samples.py   # rebuild the sample PDFs and Word files from samples/source/
```

Project layout: `src/Dayanak` (ASP.NET Core minimal API + static UI), `tests/Dayanak.Tests`, `eval/Dayanak.Eval`, `samples/`.

## Limits

- Scanned PDFs need OCR first; the parser reads text layers only.
- Vector search is exact (no ANN index). That is fast up to tens of thousands of passages, which covers most company handbooks.
- One library per installation. There are no users or per-document permissions yet; put it behind your company login if documents differ by team.
- A small local model on a CPU is slower and makes more mistakes than a large cloud model. The eval exists to show by how much.

## License

MIT. The sample documents describe a fictional company and are not legal advice.
