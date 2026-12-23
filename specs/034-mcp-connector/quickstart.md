# Quickstart: Connect Your Own AI

## Connect an AI

Sign in to the portal, open **Connect your AI** in the menu, choose your assistant and follow the steps. In Dev the address to paste is `https://api-dev.nekohoa.com/mcp`.

## Try it locally

```bash
docker compose up -d db minio
dotnet run --project HOAManagementCompany
```

```bash
cd neko-hoa && npm ci && npm start          # http://localhost:4200
```

With Claude Code on the same computer:

```bash
claude mcp add --transport http nekohoa http://localhost:5212/mcp
```

Then enter `/mcp` in Claude Code, choose **nekohoa** and sign in as `resident@nekohoa.dev` / `Password1!`. Claude and ChatGPT on the web can't reach `localhost`; use Dev for those.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `AiConnections:Enabled` | `false` | Kill switch. Off: `/mcp` and the sign-in endpoints answer `404`, and the page says so. |
| `AiConnections:PublicBaseUrl` | none | This API's own public origin. Required when enabled. Tokens are bound to `<origin>/mcp`, so changing it ends every connection. |
| `AiConnections:AccessTokenMinutes` | `60` | Life of an access token. |
| `AiConnections:RefreshTokenDays` | `60` | How long an unused connection lasts. |

In a deployed environment OpenTofu sets the first two. The feature is on where the API has its own domain.

## Test it

```bash
dotnet test --filter "FullyQualifiedName~AiConnection|FullyQualifiedName~OAuthClients"
```

```bash
cd neko-hoa && npm run test:ci
```

## Where the assistants' steps come from

The steps on the page are in `neko-hoa/src/app/features/ai-connections/assistants.ts`. Check them against these when an assistant changes its settings:

- Claude: <https://support.claude.com/en/articles/11175166>
- Claude Code: <https://code.claude.com/docs/en/mcp>
- ChatGPT: <https://help.openai.com/en/articles/12584461-developer-mode-and-full-mcp-connectors-in-chatgpt-beta>
