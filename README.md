# Identity

[![Build and deploy ASP.Net Core app to Azure Web App - crgolden-identity](https://github.com/crgolden/Identity/actions/workflows/main_crgolden-identity.yml/badge.svg)](https://github.com/crgolden/Identity/actions/workflows/main_crgolden-identity.yml)

[![Mutation testing badge](https://img.shields.io/endpoint?style=flat&url=https%3A%2F%2Fbadge-api.stryker-mutator.io%2Fgithub.com%2Fcrgolden%2FIdentity%2Fmain)](https://dashboard.stryker-mutator.io/reports/github.com/crgolden/Identity/main)

[![Quality gate](https://sonarcloud.io/api/project_badges/quality_gate?project=crgolden_Identity)](https://sonarcloud.io/summary/new_code?id=crgolden_Identity)

A standalone **OpenID Connect identity provider** built with [Duende IdentityServer](https://duendesoftware.com/products/identityserver)
and ASP.NET Core Identity. It signs users in (passwords, passkeys, Google, two-factor) and issues the tokens other
applications validate.

How the parts fit together (routing, authentication flows, the data layer, observability, security, CI/CD):
[ARCHITECTURE.md](ARCHITECTURE.md). The visual design rules: [DESIGN.md](DESIGN.md). Every test tier, the
fixtures and mutation testing: [TESTING.md](TESTING.md).

## Features

- **OIDC/OAuth2** authorization server via Duende IdentityServer 8
- **Local accounts** with email confirmation (sent through an Azure Service Bus queue)
- **Google** external login (OpenID Connect)
- **Passkeys / WebAuthn** (ASP.NET Core Identity's built-in support)
- **TOTP two-factor authentication** with recovery codes
- **Gravatar** profile avatars
- **reCAPTCHA v3**: bot scoring on sign-in and registration, failing closed when unreachable
- **Consent**, **grants management**, **device authorization**, **CIBA** and **server-side session** pages
- **Admin UI** (`/Admin`, `Admin` role): CRUD over every IdentityServer configuration and operational store, plus
  users and roles. The SAML entity editors are storage only; Identity does not serve the SAML protocol
- **OpenTelemetry** traces and metrics, **Serilog** to Elasticsearch, and **Data Protection** keys in Blob Storage
  protected by Key Vault, in production

## Technologies

| Layer | Technology |
|---|---|
| Framework | .NET 11 (`global.json`), ASP.NET Core Razor Pages |
| Auth server | Duende IdentityServer 8 |
| Identity | ASP.NET Core Identity (`IdentityUser<Guid>`) |
| Database | SQL Server through EF Core 10; schema in a SQL Database Project (`Identity.Data`, a dacpac) |
| Email | Azure Service Bus (a separate worker delivers the queue) |
| Front-end scripts | vanilla JavaScript in `Identity/wwwroot/js`, with jQuery and its validation plugins vendored in `Identity/wwwroot/lib` |
| Tests | xUnit v3, Reqnroll with Playwright (E2E), Stryker.NET, ReSharper `jb inspectcode`, SonarCloud |
| Hosting | Azure App Service; Key Vault references |

## Prerequisites

- The .NET 11 SDK and SqlPackage (`dotnet tool install --global microsoft.sqlpackage`).
- A GitHub personal access token with the `read:packages` scope: `NuGet.Config` reads the `crgolden` GitHub Packages
  feed, which asks for a token even for a public package. Store it outside the repo:

  ```powershell
  dotnet nuget update source GitHub --username <your GitHub user> --password <token> --store-password-in-clear-text --configfile "$env:APPDATA\NuGet\NuGet.Config"
  ```
- SQL Server: LocalDB (`appsettings.Development.json`'s default) or any instance.
- A Google OAuth 2.0 client and a reCAPTCHA v3 site and secret key.
- An Azure Service Bus namespace or connection string with an `email` queue, to send confirmation email.
- A trusted ASP.NET Core development certificate (`dotnet dev-certs https --trust`).

## Clone and build

```powershell
git clone https://github.com/crgolden/Identity.git
cd Identity
dotnet tool restore
dotnet build
```

## Configuration

Settings come from `appsettings*.json`, then User Secrets in Development (id
`aspnet-Identity-149346d0-999f-4a74-8ff7-2a92d39790f2`), then environment variables. A missing required setting stops
the app at startup.

| Setting | Required | Purpose |
|---|---|---|
| `GoogleClientId`, `GoogleClientSecret` | always | Google external login |
| `ReCAPTCHASiteKey`, `ReCAPTCHASecretKey` | always | reCAPTCHA v3 |
| `SqlConnectionStringBuilder` section (`DataSource`, `InitialCatalog`, and `UserID`/`Password` or `IntegratedSecurity`) | always | the database |
| `PasskeyOrigin` | always | the origin passkey ceremonies must come from (scheme and host) |
| `CallerRateLimitOptions` section (`RequestsPerMinute`, `CredentialRequestsPerMinute`) | always | how many requests one caller may send a minute, in all and to sign in or get a token |
| `ServiceBusConnectionString` | outside Production | the email queue |
| `CorsPolicy`, `AccountEmailSettings`, `AuthenticatorOptions`, `ConsentOptions`, `TelemetryOptions`, `AdminSections`, `ManageSections`, `ErrorExplanations`, `RecaptchaVerifyEndpoint`, `RecaptchaScriptEndpoint` | always (in `appsettings.json`) | the app's configuration data |
| `DefaultAzureCredentialOptions`, `ServiceBusNamespace`, `BlobUri`, `DataProtectionKeyIdentifier`, `ElasticsearchNode`, `ElasticsearchUsername`, `ElasticsearchPassword`, `AlloyEndpoint`, `WEBSITE_SITE_NAME` | Production only | managed identity, email, data protection, logs, traces and metrics |

```powershell
dotnet user-secrets set GoogleClientId "<client id>" --project Identity
dotnet user-secrets set GoogleClientSecret "<client secret>" --project Identity
dotnet user-secrets set ReCAPTCHASiteKey "<site key>" --project Identity
dotnet user-secrets set ReCAPTCHASecretKey "<secret key>" --project Identity
dotnet user-secrets set ServiceBusConnectionString "<connection string>" --project Identity
```

In production each secret is an App Service setting holding a Key Vault reference, which the platform resolves at
startup; the app makes no vault calls of its own. **A setting's name is its configuration key**: the two SQL
credentials bind into the `SqlConnectionStringBuilder` section (`SqlConnectionStringBuilder:UserID`,
`SqlConnectionStringBuilder:Password`), so a secret set under any other name does nothing.

## Set up the database

The `Identity.Data` project owns the schema; there are no EF Core migrations.

```powershell
dotnet build Identity.Data/Identity.Data.sqlproj --configuration Release
sqlpackage /Action:Publish /SourceFile:Identity.Data/bin/Release/Identity.Data.dacpac /TargetConnectionString:"<connection string>"
```

Configuration-store rows (clients, resources, scopes) are data you add for your own applications, through the Admin
UI or SQL.

## Run locally

```powershell
dotnet run --project Identity     # https://localhost:7261
```

## Tests

```powershell
dotnet test --project Identity.Tests.Unit -- --filter-trait "Category=Unit"
```

The unit tier needs nothing else. The E2E, Integration and Load tiers host the app against a SQL database whose
catalog name ends in `Test`, published from the dacpac; [TESTING.md](TESTING.md) has the setup.

## Gate

`gate.ps1` is the maintainers' gate. The steps it runs are data: `gate.steps.psd1` lists each one by its workflow
step name, with its command, the files it reads and how its result is judged, and the scripts under `scripts/gate/`
hold what a step needs beyond one command (the test database, the browser, the S101 control, the E2E floor). `gate.ps1` hands that list to the `Invoke-RepoGate.ps1` script beside the gate library that the
`GATE_LIBRARY` environment variable names; unset, as in a plain clone, it stops at once with `GATE: FAILED` and records
nothing. To gate with a library of your own, set `GATE_LIBRARY` to a script in a folder that holds an
`Invoke-RepoGate.ps1` taking `-RepoPath` and `-Only` and reading `gate.steps.psd1`. To gate your own change without one, run the checks CI runs, in this order, from the repo root (the hosted tiers
with `ASPNETCORE_ENVIRONMENT=CI` and the settings above pointing at a `*Test` database):

```powershell
dotnet tool restore
dotnet build --no-incremental --configuration Release -warnaserror
dotnet jb inspectcode Identity.slnx --no-build -e=WARNING --output=inspectcode.sarif
dotnet test --project Identity.Tests.Unit --no-build --configuration Release -- --filter-trait "Category=Unit"
sqlpackage /Action:Publish /SourceFile:Identity.Data/bin/Release/Identity.Data.dacpac /TargetConnectionString:"<test database>"
pwsh Identity.Tests.E2E/bin/Release/net11.0/playwright.ps1 install --with-deps chromium
dotnet dev-certs https
dotnet test --project Identity.Tests.E2E --no-build --configuration Release -- --filter-trait "Category=E2E"
dotnet test --project Identity.Tests.Integration --no-build --configuration Release -- --filter-trait "Category=Integration"
dotnet stryker --config-file ../stryker-config.json    # from Identity/
```

Every command must exit 0, and `inspectcode.sarif` must hold no results. CI additionally runs a SonarCloud analysis
and fails on any open issue.

## Project structure

| Path | What it holds |
|---|---|
| `Identity/` | the web app: Razor Pages, the DbContext, IdentityServer and Identity wiring |
| `Identity.Data/` | the SQL Server Database Project, the schema's source of truth |
| `Identity.Tests.Unit/` | unit tests |
| `Identity.Tests.Integration/` | endpoint and service tests over `HttpClient` against a hosted app |
| `Identity.Tests.E2E/` | browser journeys as Gherkin (Reqnroll and Playwright), and the synthetic walker |
| `Identity.Tests.Load/` | throughput tests, run on manual dispatch |

## Deployment

`.github/workflows/main_crgolden-identity.yml` builds, inspects and tests on every push and pull request, publishing
the dacpac to the E2E database first. On `main` the deploy job publishes the dacpac to the production database, then
the app to Azure App Service over OIDC federated credentials, so the schema is always ahead of or equal to the code.
A `mutation` job runs Stryker in parallel; it is not a deploy dependency. `synthetic.yml` walks the deployed app on a
schedule ([TESTING.md](TESTING.md#synthetic-walker)).

| Repository secret or variable | Used by |
|---|---|
| `PACKAGES_READ_TOKEN` (secret) | restoring from GitHub Packages |
| `SONAR_TOKEN` (secret); `SONAR_PROJECT_KEY`, `SONAR_ORGANIZATION` (variables) | the SonarCloud steps |
| `DB_USERID`, `DB_PASSWORD` (secrets); `DB_SERVER`, `DB_NAME_E2E`, `DB_NAME` (variables) | the test and production databases |
| `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `RECAPTCHA_SITE_KEY_E2E`, `RECAPTCHA_SECRET_KEY`, `SERVICE_BUS_CONNECTION_STRING` (secrets) | the hosted test tiers |
| `PLAYWRIGHT_*`, `E2E_INDEPENDENTLY_PINNED_ADMIN_CARD_COUNT`, `LOAD_*` (variables) | test-tier settings |
| `TEST_RESULTS_PGPASSWORD` (secret); `TEST_RESULTS_PGHOST`, `TEST_RESULTS_PGDATABASE`, `TEST_RESULTS_PGUSER`, `TEST_RESULTS_PGSSLMODE`, `TEST_RESULTS_APP` (variables) | publishing the E2E scenario results |
| `STRYKER_DASHBOARD_API_KEY` (secret) | the mutation report |
| `AZUREAPPSERVICE_CLIENTID_*`, `AZUREAPPSERVICE_TENANTID_*`, `AZUREAPPSERVICE_SUBSCRIPTIONID_*` | the deploy job |
| `WALKER_*`, `PLAYWRIGHT_*` (variables); `PASSKEY_CREDENTIAL1`, `PASSKEY_CREDENTIAL3` (secrets) | the synthetic walker |
