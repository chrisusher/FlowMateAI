# FlowMate Azure deployment

The browser app and Functions API deploy separately. The browser bundle targets Azure Static Web Apps Free; the API targets a .NET isolated Functions app on Flex Consumption. This repository only builds and deploys to resources that already exist.

## Local Aspire startup

`aspire start` runs the local app, including the API, MCP Function host, and web app, and provisions the Azure-backed dependencies in `rg-flowmateai-dev`. The MCP endpoint is available with the rest of the Aspire stack. The MCP host has its own Azurite storage resource and waits for its host storage and Cosmos database before starting. The AppHost creates this dedicated group when it does not exist. Storage runs locally through Azurite.

Set the Azure subscription and region once in the AppHost's local user secrets, then start from the repository root:

```powershell
aspire secret set "Azure:SubscriptionId" "<subscription-id>" --apphost AppHost\AppHost.csproj
aspire secret set "Azure:Location" "uksouth" --apphost AppHost\AppHost.csproj
aspire start --apphost AppHost\AppHost.csproj
```

Aspire also provisions a Microsoft Foundry resource, project and `coach` deployment of GPT-5.6 Luna (version `2026-07-09`, GlobalStandard, capacity 1). Ensure quota and model availability in the selected region; capacity 1 is 1,000 tokens per minute and may throttle Coach. Set `Foundry:Capacity` in AppHost configuration to a higher integer supported by the available quota before provisioning. The API receives the project endpoint and deployment name from Aspire. After the resource exists, store its API key in the ignored `.env` file as `FOUNDRY_API_KEY` or in AppHost user secrets as `Foundry:ApiKey`, then restart the AppHost. Aspire puts the key into its Key Vault and passes a secret reference to the API. Coach remains unavailable until the key is configured.

The signed-in Azure account needs permission to create resource groups and resources. Aspire's local Azure resources are billable. The separate GitHub Actions workflow below continues to deploy the Static Web App and Functions API to resources that already exist.

For local billing, keep these Stripe entries in the ignored `.env` file at the repository root: `STRIPE_SECRET_KEY`, `STRIPE_WEBHOOK_SECRET`, `STRIPE_MONTHLY_PRICE_ID`, and `STRIPE_ANNUAL_PRICE_ID`. AppHost adds the values as secret parameters in the `flowmate-secrets` Key Vault and passes Key Vault references to the API. Do not commit `.env` or copy these values into the browser app settings.

For local webhook tests, run `stripe listen --events customer.subscription.created,customer.subscription.updated,customer.subscription.deleted --forward-to http://localhost:<API-http-port>/api/v1/webhooks/stripe` and set `STRIPE_WEBHOOK_SECRET` to the `whsec_...` value printed by the CLI. The CLI secret is specific to that listener and differs from a Stripe Dashboard endpoint secret. Keep the listener running while testing.

## GitHub Actions settings

For the Auth0 dashboard setup and the exact frontend/API values, see [Auth0 setup for Azure](auth0-azure-setup.md).

Configure these repository secrets:

- `AZURE_STATIC_WEB_APPS_API_TOKEN`: deployment token for the Static Web App.
- `AZURE_FUNCTIONAPP_PUBLISH_PROFILE`: publish profile for the Flex Consumption Function App.
- `AZURE_MCP_FUNCTIONAPP_PUBLISH_PROFILE`: publish profile for the separate MCP Function App.

Configure this repository variable:

- `AZURE_FUNCTIONAPP_NAME`: existing Function App name.
- `AZURE_MCP_FUNCTIONAPP_NAME`: separate Linux Flex Consumption Function App for MCP.
- `MCP_ENDPOINT`: MCP endpoint URL including `/runtime/webhooks/mcp` for the Settings instructions.
- `SUPPORT_URL`: public HTTPS support page or `mailto:` address for the Integrations unavailable state. Verify that the destination is monitored before release.
- `API_BASE_URL`: HTTPS origin of the Functions API.
- `AUTH0_DOMAIN`, `AUTH0_CLIENT_ID`, `AUTH0_AUDIENCE`: browser-safe Auth0 SPA configuration. These values are public client settings, not secrets.

## Function App settings

Set `Auth0__Authority` to the Auth0 tenant issuer including `https://` and the trailing slash, and `Auth0__Audience` to the API audience registered in Auth0. Set `Cors__AllowedOrigins__0` to the exact Static Web App origin, with no path or trailing slash. Also configure `Database__AccountEndpoint`, `Database__Key`, `Database__DatabaseName`, and `ConnectionStrings__Storage` from server-side settings or a secret store. The current Cosmos provider uses the account key, so supply it through a protected Function App setting or Key Vault reference.

Set `Stripe__SecretKey`, `Stripe__WebhookSecret`, `Stripe__MonthlyPriceId`, `Stripe__AnnualPriceId`, and `WebApp__Origin` on the Function App. In Stripe Workbench, create a snapshot event destination for your account at `https://<function-app-host>/api/v1/webhooks/stripe`, and subscribe to `customer.subscription.created`, `customer.subscription.updated`, and `customer.subscription.deleted`. The API reads the subscription from the event's `data.object`, so configure snapshot payloads rather than thin events. Use the signing secret shown for that specific endpoint and mode as `Stripe__WebhookSecret`. Configure `Foundry__Endpoint`, `Foundry__ApiKey`, and `Foundry__Deployment` on the Function App; the coach sends the user's own tasks, projects, and focus totals to that deployment.

Authenticated API write limits use the existing per-user `McpUsage` Cosmos container and apply across Function App instances. Defaults are 60 workspace saves, 5 coach requests, and 10 billing requests per minute per user. Override them with `ApiLimits__WorkspaceWrite`, `ApiLimits__CoachRequest`, and `ApiLimits__BillingRequest`; values are clamped to 1–1000. When the rate-limit store is unavailable, these operations fail closed with a retryable service-unavailable response. Workspace snapshots are limited to 2 MB; coach requests are limited to 16 KB and billing requests to 4 KB. The coach further caps the workspace context, conversation history, outbound request duration, and completion size.

Set the web app's `ApiBaseUrl` to the HTTPS Functions API origin. Configure the Auth0 SPA client with the Static Web App origin and callback/logout URLs. Register separate Google, GitHub, Microsoft personal, and Microsoft work/school connections in Auth0. Keep Stripe, Foundry, Cosmos, and storage credentials in server-side app settings or Key Vault; do not add them to the Blazor app settings. `API/appsettings.example.json` lists the expected server-side keys.

Cosmos stores account data as native structured properties. Project records and their active-slot index are authoritative in the `/UserId`-partitioned `Projects` container for new empty workspaces and accounts that have completed the guarded cutover; other collections and timer state remain authoritative in the workspace. Legacy workspace JSON strings remain readable. Workspace saves synchronise tasks, sessions and conversations to separate user-partitioned containers; those separate writes are not atomic. Completed focus records are also archived as immutable JSON blobs under the private `flowmate-activity` container; reports do not scan the blob archive. Stop all old and new workspace writers and follow the [account cutover and backup procedure](administrative-cli.md) before switching existing accounts. Deploy project-aware API and MCP readers together, grant MCP read access to `Projects`, and require updated clients before resuming writers. The API uses the per-user `McpUsage` container for authenticated request limits. See [infrastructure setup](../infra/README.md) and [MCP server setup](mcp-server.md) for containers and permissions.

The web app reads workspace metadata and revision separately from the projects, tasks, sessions, conversations and timer endpoints. The child requests run concurrently, and their hashes must match the metadata before the app replaces its local copy. List endpoints compare the collection projection with the authoritative workspace and serve that collection from the workspace when a legacy or interrupted projection differs. This compatibility read still loads the workspace document on the server; it can be removed only after the storage and concurrency model no longer relies on that document. A change during the parallel reads can require a retry. Deploy the API routes before the web app.

The included workflow runs on `main` and on manual dispatch. It does not create Azure resources. Static Web Apps' Free plan does not provide a linked Functions `/api` backend, so the API remains a separately hosted app and browser CORS must list the exact site origin.
