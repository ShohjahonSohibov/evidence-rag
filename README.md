# Evidence RAG

A production-shaped retrieval-augmented generation application for engineering knowledge. It ingests operational documents, runs hybrid retrieval, produces source-grounded answers, and exposes the ranking trace behind every result.

![Evidence RAG workspace](docs/workspace.png)

The application works without credentials using deterministic local embeddings and evidence synthesis. Set an OpenAI-compatible API key to use semantic embeddings and generated answers through the same pipeline.

## What is implemented

- Text ingestion with overlapping 150-word chunks
- Local feature-hashing embeddings or OpenAI-compatible embeddings
- Dense cosine similarity retrieval
- BM25-inspired keyword relevance
- Reciprocal rank fusion and query-coverage reranking
- Source-grounded answer generation with numbered citations
- Explicit abstention when evidence is insufficient
- Retrieval trace with dense, keyword, fusion, and final scores
- Persistent local knowledge base
- Seeded incident reports, runbooks, ADRs, and deployment guides
- Responsive reviewer-facing interface
- Docker and GitHub Actions build support

## Run it

Requirements: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```bash
dotnet run
```

Open the URL printed by ASP.NET Core. The seeded corpus and offline retrieval mode are ready immediately.

To enable OpenAI embeddings and answer generation:

```bash
export OPENAI_API_KEY="your-key"
dotnet run
```

Optional configuration:

```bash
export OPENAI_BASE_URL="https://api.openai.com/v1"
export OPENAI_CHAT_MODEL="gpt-4.1-mini"
export OPENAI_EMBEDDING_MODEL="text-embedding-3-small"
```

Or run the container:

```bash
docker compose up --build
```

Then open [http://localhost:8080](http://localhost:8080).

## Architecture

```mermaid
flowchart LR
    A[Engineering documents] --> B[Overlapping chunker]
    B --> C[Embedding provider]
    C --> D[Active knowledge index]
    Q[Question] --> E[Dense retrieval]
    Q --> F[Keyword retrieval]
    D --> E
    D --> F
    E --> G[Reciprocal rank fusion]
    F --> G
    G --> H[Coverage reranker]
    H --> I[Evidence context]
    I --> J[Grounded answer]
    J --> K[Citations and trace]
```

The code is organized by capability rather than technical layer:

```text
Features/
  Generation/     grounded and offline answer generation
  Ingestion/      deterministic overlapping chunking
  Retrieval/      embeddings, hybrid retrieval, fusion, reranking
Infrastructure/   knowledge documents, chunks, and persistence
wwwroot/           live product interface
```

## API

### Ask a question

```http
POST /api/ask
Content-Type: application/json

{
  "question": "Why did checkout latency increase?",
  "topK": 5
}
```

The response contains the grounded answer, citations, provider, duration, and the complete retrieval trace.

### Ingest a document

```http
POST /api/documents
Content-Type: application/json

{
  "title": "Runbook: Queue saturation",
  "source": "Operations handbook",
  "content": "..."
}
```

### Inspect the index

```http
GET /api/status
GET /api/documents
```

## Retrieval decisions

**Hybrid retrieval.** Dense similarity handles semantic matches while keyword relevance preserves exact identifiers, versions, error codes, and service names.

**Rank fusion.** Reciprocal rank fusion combines rankings without assuming that dense and lexical scores share a scale.

**Visible trace.** Each result returns intermediate scores. Retrieval failures can be inspected instead of being hidden behind the generated answer.

**Offline mode.** The default provider uses deterministic feature hashing so a reviewer can run the complete application without credentials. This is a local fallback, not presented as a substitute for a production embedding model.

**Evidence boundary.** The model prompt allows only supplied passages, requires citations, and asks the model to state what cannot be established.

## Current delivery boundary

This first public slice keeps persistence local and retrieval in-process so the entire system starts with one command. The natural scale-out path is PostgreSQL with `pgvector` or a dedicated search service, background ingestion, document-level authorization filters, an evaluation dataset, and OpenTelemetry traces.

## License

MIT
