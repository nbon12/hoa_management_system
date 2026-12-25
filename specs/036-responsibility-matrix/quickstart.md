# Quickstart: Who's Responsible

```bash
docker compose up -d db minio
dotnet run --project HOAManagementCompany
```

```bash
cd neko-hoa && npm ci && npm start          # http://localhost:4200
```

Sign in as a board member, open **Documents**, then **Who's responsible**. The seed has two rows to check and two in use for Sakura Heights, and three in use for its master association.

Drafting needs a Claude API key, as conversion does. In a deployed environment, see the [033 quickstart](../033-document-knowledge/quickstart.md). Locally:

```bash
Anthropic__ApiKey="<your key>" dotnet run --project HOAManagementCompany
```

Without a key everything else works, and rows are added by hand.

## Test it

```bash
dotnet test --filter "FullyQualifiedName~ResponsibilityTests"
```

```bash
cd neko-hoa && npm run test:ci
```
