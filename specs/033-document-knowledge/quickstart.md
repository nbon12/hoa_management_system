# Quickstart: Document Knowledge Base

## Run it locally

```bash
docker compose up -d db minio
dotnet run --project HOAManagementCompany
```

```bash
cd neko-hoa && npm ci && npm start          # http://localhost:4200
```

The dev seed adds invented documents for a master association and one sub-association. Sign in as `board@nekohoa.dev` / `Password1!` and open **Documents** in the board menu. `resident@nekohoa.dev` sees only the Owner documents, on the community Documents page.

Without an AI key, scanned PDFs can't be converted, and the chat (035) and drafting of responsibility rows (036) are off. Everything else works: a PDF with a text layer is converted by reading that text.

## Switch on AI conversion

| Setting | Default | Meaning |
| --- | --- | --- |
| `Anthropic:ApiKey` | `unset` | The API key. `unset` or empty means not configured. |
| `Documents:AiConversionEnabled` | `true` | Kill switch for AI conversion and for drafting responsibility rows (036). |
| `Documents:ConversionModel` | `claude-opus-5-5` | The model that converts pages and drafts summaries and responsibility rows. |

The other limits (file size, pages, concurrency) are in `HOAManagementCompany/Infrastructure/Configuration/DocumentKnowledgeOptions.cs`.

Locally, set the key with `dotnet user-secrets` or the `Anthropic__ApiKey` environment variable. Never commit it.

In a deployed environment the key lives in Secret Manager. OpenTofu creates the secret with the value `unset` and never changes it afterwards. To set it in Dev:

```bash
printf '%s' "$ANTHROPIC_API_KEY" | gcloud secrets versions add dev-anthropic-api-key --data-file=- --project <dev-project-id>
```

The next deployed Cloud Run revision reads it.

## Test it

```bash
dotnet test --filter "FullyQualifiedName~Documents|FullyQualifiedName~DocumentKnowledge"
```

```bash
cd neko-hoa && npm run test:ci
```
