# Quickstart: Ask About Your Documents

## Turn it on

The chat needs a Claude API key, the same one that converts scans (033). Locally:

```bash
docker compose up -d db minio
Anthropic__ApiKey="<your key>" dotnet run --project HOAManagementCompany
```

```bash
cd neko-hoa && npm ci && npm start          # http://localhost:4200
```

Sign in as a board member and open **Ask your documents**. Without a key the page says that asking isn't available.

In a deployed environment, add the key as a new version of the environment's `anthropic-api-key` secret, as in the [033 quickstart](../033-document-knowledge/quickstart.md). The next revision reads it.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `DocumentChat:Enabled` | `true` | Kill switch. |
| `DocumentChat:Model` | `claude-opus-5-5` | Cheaper choices: `claude-sonnet-5-5`, `claude-haiku-5-5`. |
| `DocumentChat:QuestionsPerPersonPerDay` | `30` | Per UTC day, in all communities together. |
| `DocumentChat:QuestionsPerCommunityPerMonth` | `500` | Per UTC month. |
| `DocumentChat:MaxLookups` | `8` | Tool calls for one question. |
| `DocumentChat:MaxQuestionCharacters` | `2000` | |
| `DocumentChat:MaxHistoryCharacters` | `40000` | Beyond it, the oldest turns are left out. |
| `DocumentChat:MaxAnswerTokens` | `16000` | For one AI call, thinking included. |
| `DocumentChat:TimeLimitSeconds` | `240` | Must stay under Cloud Run's 300. |
| `DocumentChat:KeepAliveSeconds` | `15` | Longest silence while the AI thinks. Cloudflare drops a response after about 100 seconds of it. |

## See what it costs

Each question leaves one row in `DocumentChatUsages`, with token counts and no text:

```sql
SELECT "CommunityId", "Model", count(*), sum("InputTokens"), sum("OutputTokens")
FROM "DocumentChatUsages" GROUP BY 1, 2;
```

## Test it

```bash
dotnet test --filter "FullyQualifiedName~DocumentChat"
```

```bash
cd neko-hoa && npm run test:ci
```

The question set in `specs/035-document-chat/fixtures/questions.yaml` always checks that search finds the right pages. To have a real AI answer it, which costs money:

```bash
CHAT_EVAL_API_KEY="<your key>" dotnet test --filter "FullyQualifiedName~AnswerEvalTests"
```

Set `CHAT_EVAL_MODEL` to try another model.
