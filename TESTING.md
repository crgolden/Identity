# Testing Documentation

Maps every application path to the tests that cover it.

Run `dotnet test` from the repo root, naming the project. Set `ASPNETCORE_ENVIRONMENT` explicitly for the hosted tiers (`Development` locally, `CI` in CI); the app reads its Azure-only settings under `Production` alone.

---

Unit tests use `MockBehavior.Strict` mocks, verify the arguments a mock received, use `SetupSequence` for successive calls, and carry no control flow (no `if`, loop or `try` in a test body).

---

## Running Tests Locally

User Secrets ID: `aspnet-Identity-149346d0-999f-4a74-8ff7-2a92d39790f2`

### Unit Tests (`Identity.Tests.Unit`)

No Azure credentials required, no Playwright dependency. All unit test classes must carry `[Collection(UnitCollection.Name)]` (required by Stryker MTP coverage capture). Collections run in parallel (`parallelizeTestCollections: true`) since there's no longer a shared Kestrel/Playwright fixture to serialize around.

```powershell
dotnet build Identity.Tests.Unit --configuration Debug
.\Identity.Tests.Unit\bin\Debug\net11.0\Identity.Tests.Unit.exe -trait "Category=Unit" -showLiveOutput
```

A `PageModel` test whose handler calls `Url.Page(...)` or `Url.RouteUrl(...)` must set up the mocked `IUrlHelper`'s `ActionContext` (`urlHelperMock.SetupGet(u => u.ActionContext).Returns(new ActionContext(new DefaultHttpContext(), routeData, new ActionDescriptor()))`) even though the test never reads it: `UrlHelperExtensions.Page`/`RouteUrl` read it on every call and throw on null. `Pages/Account/ExternalLoginTests.cs` is the pattern.

### E2E and Integration Tests (local, `Identity.Tests.E2E`, `Identity.Tests.Integration`)

Both host the app in-process through the same `IdentityHostFixture` and therefore need the same setup. They require a running SQL Server with test database `IdentityTest` and configured User Secrets. No `az login` needed: Azure credentials are only constructed inside `IsProduction()` in `Program.cs`, which is never reached in Development.

**Check that the server is actually up first — a stopped one fails as something else entirely.** Locally it is `(localdb)\MSSQLLocalDB` (`appsettings.Development.json`), which auto-creates but does **not** auto-start reliably under load. A stopped instance surfaces as `SqlException : Connection Timeout Expired ... pre-login handshake` with a multi-second `initialization=` figure, on every test at once, which reads like the suite or the app is broken. `sqllocaldb info MSSQLLocalDB` reports `State:`; `sqllocaldb start MSSQLLocalDB` fixes it. Cold-starting it while a build, a test run or a browser suite is competing for the box is what produces the slowest version of this.

```powershell
sqllocaldb info MSSQLLocalDB     # State: Running, or start it first
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:SqlConnectionStringBuilder__InitialCatalog = "IdentityTest"
$env:PasskeyOrigin = "https://127.0.0.1"
dotnet build Identity.Tests.E2E --configuration Debug
.\Identity.Tests.E2E\bin\Debug\net11.0\Identity.Tests.E2E.exe -trait "Category=E2E" -showLiveOutput
dotnet build Identity.Tests.Integration --configuration Debug
.\Identity.Tests.Integration\bin\Debug\net11.0\Identity.Tests.Integration.exe -trait "Category=Integration" -showLiveOutput

# Redirect output for in-flight inspection
cmd /c "Identity.Tests.E2E\bin\Debug\net11.0\Identity.Tests.E2E.exe -trait ""Category=E2E"" -showLiveOutput > C:\temp\identity-e2e.txt 2>&1"
```

**`PasskeyOrigin` is not optional either, and `appsettings.Development.json`'s value is the wrong one
here.** `Program.cs` reads it with `GetRequired` while the app builds, so an unset value aborts startup and
every E2E test fails with "The entry point exited without ever building an IHost" — the in-memory config in
`IdentityWebApplicationFactory` cannot supply it, because `WebApplicationFactory` applies
`ConfigureAppConfiguration` after those reads have run. The value must be `https://127.0.0.1`: the Kestrel
test host binds loopback **by IP** on a random port, while `appsettings.Development.json` carries
`https://localhost:7261` for `dotnet run`. Origin validation compares scheme and host and ignores port, so
the port does not matter but `localhost` versus `127.0.0.1` does.

**The test host must call `UseStaticWebAssets()`, or every script and stylesheet is served empty outside
Development.** `WebApplicationFactory` inherits the generic host's behaviour of loading the static web
assets manifest **only when the environment is Development**. CI runs as `CI`, so without the explicit call
in `IdentityWebApplicationFactory` every fingerprinted asset returned `200` with a **zero-byte body and no
`Content-Type`** — jQuery, Tabler, the fonts and every `wwwroot` script alike. Nothing errors: the request
succeeds, the browser gets an empty file, and no console message is produced, so the whole E2E suite ran
against pages with no JavaScript and no CSS while still reporting green. A deployed app is unaffected
because publishing copies the assets physically into `wwwroot`, which is why production served the same
file at full size throughout.

The measurement that settles it is the response length in the request log, compared across environments:
`- 200 7646 text/javascript` when the manifest is loaded versus `- 200 0 -` when it is not. Any E2E
assertion that depends on client-side behaviour is vacuous in the second state.

**A local E2E run is not configured the way CI is, so "it passes locally" is weak evidence about a CI-only
failure.** CI sets `ASPNETCORE_ENVIRONMENT: CI` and **no `appsettings.CI.json` exists**, so the app there is
configured by `appsettings.json` plus environment variables alone. A local run under `Development`
additionally loads `appsettings.Development.json` *and* User Secrets. When reproducing a CI failure, set the
same environment variables CI sets rather than relying on the Development file — and note that an
environment variable outranks both files, which is why an explicit `PasskeyOrigin` makes the two agree on the
one setting that gates origin validation.

**`-trait "Category=E2E"` is not optional.** `Identity.Tests.E2E` also holds the `Category=Walker` suite,
written to run against a **deployed** target. The walker skips when `WalkerBaseUrl` is unset, but it still
inflates an unfiltered total, so **the E2E tier alone is the count to compare** against the last green run.
The gate asserts a floor per tier: the E2E floor is `executedTestFloor` in
`Identity.Tests.E2E/e2e-settings.json`, and **28** Integration tests (`gate.steps.psd1`). The gate's
`scripts/gate/Assert-E2eFloor.ps1` and CI's "Assert E2E executed at least its floor" step read that one file, and both also require one `testCaseFinished` per floor scenario in the Cucumber
messages report, whose path both derive from `reqnroll.json`. A run that executes fewer fails, and a floor changes
only in the same edit that deliberately adds or removes a scenario or test.

**The gate's S101 dictionary control runs before `Begin Sonar analysis`, never inside the Sonar window.** It
proves `CustomDictionary.xml` is what silences S101 on the `CAPTCHA` type names by building `Identity.csproj`
without its `AdditionalFiles` include, and the SonarScanner collects the analysis of every build between
`begin` and `end`: inside the window, that deliberately broken build uploads four S101 issues to the local
Sonar branch and fails `Fail on open Sonar issues`. The deployed site's account journeys are the synthetic walker's; see
[Synthetic walker](#synthetic-walker).

### Single Test (by method name)

```powershell
.\Identity.Tests.Unit\bin\Debug\net11.0\Identity.Tests.Unit.exe -method "*MethodName*" -showLiveOutput
.\Identity.Tests.E2E\bin\Debug\net11.0\Identity.Tests.E2E.exe -method "*MethodName*" -showLiveOutput
.\Identity.Tests.Integration\bin\Debug\net11.0\Identity.Tests.Integration.exe -method "*MethodName*" -showLiveOutput
```

---

## Test tiers

Four test projects, one layer each:

- **`Identity.Tests.Unit`** — xUnit page-model / service / API tests (`Category=Unit`); includes property-based (`PropertyBased/`) sub-folder. No Playwright/`Microsoft.AspNetCore.Mvc.Testing` dependency.
- **`Identity.Tests.E2E`**: browser journeys written as Gherkin features (`Category=E2E`), one folder per slice: `SignIn/`, `Registration/`, `PasswordReset/`, `AccountManagement/`, `TwoFactor/`, `PasskeySignIn/`, `GoogleSignIn/`, `ApplicationConsent/`, `Home/`, `AdminArea/`, `AdminClients/`, `AdminResources/`, `AdminProviders/`, `AdminPeople/`, `AdminGrants/`. Every test here is a journey; a test that drives an endpoint or a service belongs in `Identity.Tests.Integration`.
- **`Identity.Tests.Integration`**: xunit tests over `HttpClient` and the host's services (`Category=Integration`), with no browser: OIDC discovery (`Oidc/`), `GrantsTests`, `ServerSideSessionsTests`, `PasskeyTests`, `AccessTests` (unauthenticated and non-admin redirects), `SingleQueryClientStoreTests`, `IdentityWebApplicationFactoryTests`, and `Security/` (`AntiforgeryTests`, `ConcurrentLockoutTests`, `PasskeyRequestOptionsTests`). `Infrastructure/AccountSession` signs a client in by posting the login form with its antiforgery token and never follows a redirect, so a test asserts the `Location` path itself.
- **`Identity.Tests.Load`**: throughput / failure-rate tests using `Parallel.ForEachAsync` + `HttpClient` (`Category=Load`, `LoadTests.cs`); run separately, on `workflow_dispatch` only. The folder also holds the k6 [live limit check](#live-limit-check-identitytestsloadlimitsts), which runs against the deployed site
- **`Identity.Tests.E2E`, Walker**: the scheduled synthetic walker (`Category=Walker`, `Synthetic/`), which walks the **deployed** site's menus as a member account and then as an admin. Skips unless `WalkerBaseUrl` is set

**One host fixture, three projects.** `IdentityHostFixture` (in `Identity.Tests.E2E/Infrastructure/`) owns the `IdentityWebApplicationFactory`, the seed and lookup helpers and the database cleanup; `PlaywrightFixture` derives from it and adds the browser, while `IntegrationFixture` and `LoadFixture` derive from it unchanged. Microsoft.Testing.Platform test projects cannot reference one another, so `Identity.Tests.Integration` and `Identity.Tests.Load` compile the host files in through `<Compile Include="..\Identity.Tests.E2E\Infrastructure\..." Link="Host\..." />` rather than a `ProjectReference`; a host file added to the fixture's dependency graph needs a link line in both csproj files.

**Test infrastructure**
- **`IdentityWebApplicationFactory`** (extends `WebApplicationFactory<Program>`) — starts a real Kestrel HTTPS server on a random port for Playwright; replaces `IAzureClientFactory<ServiceBusClient>` with `TestServiceBusClientFactory` (captures sent email via `EmailCaptureSender` instead of calling Azure Service Bus); replaces `IAvatarService` with `NullAvatarService` (no real Gravatar HTTP calls); replaces `ICAPTCHAService` with an always-pass stub returning a passing `CAPTCHAVerdict` (no real Google reCAPTCHA calls); reduces the password hasher's PBKDF2 iteration count to 1 (default 600k iterations is CPU-prohibitive across a whole suite of logins); in Development, replaces the Serilog `ILoggerFactory` with a console logger (avoids an Elasticsearch connection at startup); ignores background-service exceptions (IdentityServer key refresh, token cleanup) so a transient one can't tear down the Kestrel host mid-run.
- **`PlaywrightFixture`** (an `IdentityHostFixture`): installs Chromium on first run, warms up the server, provides `NewPageAsync()` per test, and stubs client-side `grecaptcha` so form submissions are synchronous; the database cleanup it runs is the host fixture's. **The stub is a hermetic test double, not a production bypass**: it pairs with the DI-swapped `AlwaysPassCAPTCHAService` so an in-process run never calls Google at all. The fixture is in-process only; the walker has its own fixture (`Synthetic/IdentityWalkerFixture`), so the two concerns never share a mode flag. Every test creates its own confirmed user via `CreateConfirmedUserAsync()`, and there is no shared long-lived account: a suite-wide account couples every test to one login's outcome, so a single failed first login fails tests that have nothing to do with it.
- **E2E journeys are Gherkin scenarios run by Reqnroll** (`Reqnroll.xunit.v3`): one folder per vertical slice holds `<Slice>.feature`, `<Slice>Steps.cs` and `<Slice>Feature.cs`. Reqnroll generates each feature's xunit class into `obj/` (`ReqnrollUseIntermediateOutputPathForCodeBehind`), so no generated code sits in the tree. The feature's `@E2E` tag becomes the class's `Category=E2E` trait, which is what `--filter-trait "Category=E2E"` selects. **`<Slice>Feature.cs` is the generated class's other `partial` half, and its only job is `[Collection(E2ECollection.Name)]`**: that puts every scenario in the one E2E collection, so `BrowserScenario` reaches the one shared `PlaywrightFixture` through `TestContext.Current.GetFixture<PlaywrightFixture>()` and fails naming the fix when a feature lacks it. `BrowserScenario` opens a page per scenario and, in `[AfterScenario]`, disposes every session and then finalizes the scenario's artifacts itself: any `ScenarioExecutionStatus` but `OK` (an undefined or pending step and a binding error included), or an exception from the disposal itself, keeps them under `PlaywrightArtifacts/E2E/<scenario>` with `failure.json`, and a pass deletes them. **The assembly-level `PlaywrightArtifactFinalizerAttribute` cannot do this for a scenario**: the generated class runs `[AfterScenario]` from its `DisposeAsync` (`OnScenarioEndAsync` in `TestTearDownAsync`), after xunit's `After` has already finalized, and a session registers its artifacts only when it is disposed, so the attribute finds nothing and every session's video, trace and screenshot would stay in `.tmp`. The attribute remains for the plain `[Fact]` walker, which disposes its session inside the test method. `reqnroll.json` writes the Cucumber HTML report and the Cucumber Messages NDJSON under `TestResults/cucumber-report/` in the output folder.
- Test collections run serially (`parallelizeTestCollections: false` in `xunit.runner.json`, in every project that hosts the app) to prevent `WebApplicationFactory` startup from timing out Key Vault calls when the thread pool is saturated.
- Tests that drive `/connect/authorize` against a client with a fake `redirect_uri` (e.g. `https://localhost:9999/callback` — nothing listens there) must capture the final redirect from the browser's own `Request` event via `page.RunAndWaitForRequestAsync(...)` *before* triggering the click that causes it, rather than awaiting navigation afterward — by the time a post-navigation wait would resolve, the browser has already failed the connection to the fake host (`ERR_CONNECTION_REFUSED`) and the URL is unavailable. The same before-not-after ordering applies to `page.WaitForResponseAsync(...)`: register the listener before the click that triggers the POST, or a fast response can complete before the listener attaches.
- `page.WaitForURLAsync(...)` can miss a navigation that completes before the listener registers (common right after a form POST that renders in place, e.g. 2FA setup/reset flows). Prefer polling for a DOM element that only appears on the destination page (`Assertions.Expect(page.Locator(...)).ToBeVisibleAsync(...)`) over `WaitForURLAsync` in those spots.

**Coverage legend**
| Symbol | Meaning |
|---|---|
| ✅ | Unit **and** E2E coverage |
| 🟡 | Unit tests only |
| 🔵 | Constructor / instantiation test only |
| ❌ | No tests |

---

## Synthetic walker

`Identity.Tests.E2E/Synthetic/` is a **seeded random walk of the deployed Identity**, and it is what replaced
the retired post-deploy smoke suite. One run covers both authorization tiers: it signs in as a member account
(slot 3), walks the member menus, signs out, signs in as the admin account (slot 1), and walks the admin
menus. Every action is read-only — Identity is the fleet's authentication authority and the walker never
writes to it.

It is gated by `[Trait("Category", "Walker")]`, which CI's `Category=E2E` filter does not match, and it skips
entirely unless `WalkerBaseUrl` is set. It runs on the schedule in `.github/workflows/synthetic.yml`, from the build
the deploy workflow published ([ARCHITECTURE.md § CI/CD Pipeline](ARCHITECTURE.md#cicd-pipeline)), and is
**never a merge gate**. A walker fix reaches the scheduled walk when it deploys.

| Variable | Meaning |
|---|---|
| `WalkerBaseUrl` | Deployed Identity URL; absent means skip |
| `SYNTHETIC_SEED` | **Required** decimal uint32; the whole walk derives from it |
| `SYNTHETIC_STEPS` | Optional step budget (default 40, split evenly between the two tiers) |
| `PASSKEY_CREDENTIAL1` | Admin account's passkey |
| `PASSKEY_CREDENTIAL3` | Member account's passkey |

**This walker is C#, while the other three are TypeScript.** Identity has no npm toolchain, and
`Microsoft.Playwright` 1.62 exposes the same virtual-authenticator API (`IBrowserContext.Credentials`) as the
Node build, so a small engine here was cheaper than adding npm, a GitHub Packages token and a second browser
install to a .NET repo. `WalkerRng` is the same mulberry32 as the shared engine and `Walker.WalkAsync` the same
weighted-availability loop, so a change to the walk's rules lands in both.

**Login is by passkey and nothing is bypassed.** The passkey branch in `Login.cshtml.cs` is evaluated *before*
the CAPTCHA, so the walker exercises a first-class production auth path. Enroll a passkey for each walker account
and store the virtual authenticator's credential in the secrets above.

Replay a failed walk with the seed from the job summary:

```powershell
$env:SYNTHETIC_SEED = '<seed>'; $env:WalkerBaseUrl = 'https://crgolden-identity.azurewebsites.net'
.\Identity.Tests.E2E\bin\Debug\net11.0\Identity.Tests.E2E.exe -trait "Category=Walker" -showLiveOutput
```

**A walk's recordings hold live session cookies, and this repository's artifacts are public.** The workflow
therefore uploads only `synthetic-walk-encrypted`, a tar archive encrypted to the certificate in the
`WALKER_ARTIFACTS_CERTIFICATE` variable. Reading it needs the matching private key:

```powershell
gh run download <run-id> --repo crgolden/Identity --name synthetic-walk-encrypted --dir <folder>
openssl cms -decrypt -binary -inform DER -in <folder>/walk.tar.gz.cms -inkey <private key> -out <folder>/walk.tar.gz
```

---

## CI pipeline

`.github/workflows/main_crgolden-identity.yml` runs, on every push and pull request: the
build with warnings as errors, `jb inspectcode`, the unit tier under `coverlet`, the `.dacpac` to the E2E database,
the E2E tier with its floor check, the integration tier, and SonarCloud with a check that fails on any open issue.
The load tier runs on `workflow_dispatch` only, the [live limit check](#live-limit-check-identitytestsloadlimitsts) after every deployment, the mutation job on every push and same-repository pull request, and
the synthetic walker on its own schedule (`synthetic.yml`). The full step list, and which steps Dependabot skips:
[ARCHITECTURE.md § CI/CD Pipeline](ARCHITECTURE.md#cicd-pipeline).

---

## Table of Contents

1. [Application Overview](#1-application-overview)
2. [Registration & Email Confirmation](#2-registration--email-confirmation)
3. [Authentication — Login](#3-authentication--login)
4. [Password Recovery](#4-password-recovery)
5. [Two-Factor Authentication](#5-two-factor-authentication)
6. [Passkeys (WebAuthn)](#6-passkeys-webauthn)
7. [External Login — Google OIDC](#7-external-login--google-oidc)
8. [Account Management — Profile & Phone](#8-account-management--profile--phone)
9. [Account Management — Email Change](#9-account-management--email-change)
10. [Account Management — Password](#10-account-management--password)
11. [Account Management — External Logins](#11-account-management--external-logins)
12. [Account Management — Personal Data](#12-account-management--personal-data)
13. [Minimal API — Passkey Endpoints](#13-minimal-api--passkey-endpoints)
14. [Services](#14-services)
15. [Root & Utility Pages](#15-root--utility-pages)
16. [IdentityServer UI Pages](#16-identityserver-ui-pages)
17. [Security Tests](#17-security-tests)
18. [Coverage Summary Matrix](#18-coverage-summary-matrix)
19. [Load & Property-Based Tests](#19-load--property-based-tests)
20. [Mutation Testing (Stryker)](#20-mutation-testing-stryker)
21. [Admin UI Pages](#21-admin-ui-pages)
22. [Playwright Reporting](#22-playwright-reporting)

---

## 1. Application Overview

```mermaid
flowchart LR
    classDef auth fill:#dbeafe,stroke:#2563eb
    classDef manage fill:#dcfce7,stroke:#16a34a
    classDef recovery fill:#fef9c3,stroke:#ca8a04
    classDef api fill:#f3e8ff,stroke:#9333ea
    classDef service fill:#fce7f3,stroke:#db2777
    classDef root fill:#f1f5f9,stroke:#64748b

    subgraph AuthFlows["Authentication"]
        Register:::auth
        Login:::auth
        ExternalLogin:::auth
        LoginWith2fa:::auth
        LoginWithRecoveryCode:::auth
        Lockout:::auth
    end

    subgraph RecoveryFlows["Password Recovery"]
        ForgotPassword:::recovery
        ResetPassword:::recovery
    end

    subgraph ManageFlows["Account Management"]
        Profile:::manage
        Email:::manage
        ChangePassword:::manage
        TwoFA["TwoFactorAuthentication"]:::manage
        Passkeys:::manage
        ExtLogins["ExternalLogins"]:::manage
        PersonalData:::manage
    end

    subgraph APIs["Minimal APIs"]
        PasskeyCreationOpts["POST /Account/PasskeyCreationOptions"]:::api
        PasskeyRequestOpts["POST /Account/PasskeyRequestOptions"]:::api
    end

    subgraph Svc["Services"]
        Gravatar:::service
        EmailSvc["ServiceBusSender"]:::service
    end

    Register -->|"confirm email"| Login
    Login --> LoginWith2fa
    Login --> LoginWithRecoveryCode
    Login --> Lockout
    Login --> ExternalLogin
    Login -->|"passkey sign-in"| PasskeyRequestOpts
    ForgotPassword --> ResetPassword
    Profile --> Gravatar
    Register --> EmailSvc
    ForgotPassword --> EmailSvc
    Email --> EmailSvc
    Passkeys -->|"WebAuthn creation"| PasskeyCreationOpts
```

---

## 2. Registration & Email Confirmation

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c
    classDef noTest fill:#fee2e2,stroke:#dc2626

    RegisterGET["GET /Account/Register"]:::unitOnly

    RegisterPOST{"POST /Account/Register"}

    InvalidModel["Return page"]:::unitOnly

    CreateUser{"CreateUser\nsucceeds?"}

    RequireConfirm{"RequireConfirmed\nAccount?"}

    RegConfirm["GET /Account/RegisterConfirmation"]:::covered

    EmailSent["EmailSender sends confirmation link"]:::covered

    SignInDirect["Signed in directly (no confirm required)"]:::unitOnly

    ConfirmEmailGET["GET /Account/ConfirmEmail"]:::covered

    ConfirmSuccess["Email confirmed ➜ /Index"]:::covered

    ConfirmFail["Error message on page"]:::unitOnly

    NullParams["Redirect to /Index"]:::unitOnly

    ResendGET["GET /Account/ResendEmailConfirmation"]:::partial

    ResendPOST["POST /Account/ResendEmailConfirmation"]:::partial

    RegisterGET --> RegisterPOST
    RegisterPOST -->|"invalid"| InvalidModel
    InvalidModel --> RegisterGET
    RegisterPOST --> CreateUser
    CreateUser -->|"yes"| RequireConfirm
    CreateUser -->|"no — errors shown"| RegisterGET
    RequireConfirm -->|"true"| RegConfirm
    RequireConfirm -->|"false"| SignInDirect
    RegConfirm --> EmailSent
    EmailSent --> ConfirmEmailGET
    ConfirmEmailGET -->|"null userId or code"| NullParams
    ConfirmEmailGET -->|"valid token"| ConfirmSuccess
    ConfirmEmailGET -->|"invalid token"| ConfirmFail
    RegConfirm -->|"resend link"| ResendGET
    ResendGET --> ResendPOST
```

### Registration Tests

| Path | File | Test Method |
|---|---|---|
| GET /Account/Register: return URL variants | `Pages/Account/RegisterTests.cs` | `OnGetAsync_NullOrEmptyReturnUrl_AssignsReturnUrlAndDoesNotThrow`, `OnGetAsync_WhitespaceReturnUrl_AssignsReturnUrlAndDoesNotThrow`, `OnGetAsync_SingleCharacterReturnUrl_AssignsReturnUrlAndDoesNotThrow`, `OnGetAsync_PunctuatedReturnUrl_AssignsReturnUrlAndDoesNotThrow`, `OnGetAsync_OverlongReturnUrl_AssignsReturnUrlAndDoesNotThrow` |
| GET /Account/Register: external scheme population | `Pages/Account/RegisterTests.cs` | `OnGetAsync_ExternalSchemesReturned_PopulatesExternalLogins`, `OnGetAsync_SeveralExternalSchemesReturned_PopulatesExternalLogins` |
| POST /Account/Register: invalid model | `Pages/Account/RegisterTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPage` |
| POST /Account/Register: create with or without RequireConfirmedAccount | `Pages/Account/RegisterTests.cs` | `OnPostAsync_CreateSucceedsAndConfirmationRequired_RedirectsToRegisterConfirmationWithoutSigningIn`, `OnPostAsync_CreateSucceedsAndConfirmationNotRequired_SignsInAndRedirectsLocally`, `OnPostAsync_CreateSucceedsWithANonLocalReturnUrl_RedirectsToTheContentRoot` |
| POST /Account/Register: reCAPTCHA score below threshold | `Pages/Account/RegisterTests.cs` | `OnPostAsync_RecaptchaScoreBelowThreshold_ReturnsPageWithModelError` |
| GET /Account/ConfirmEmail: null, empty or whitespace user id or code redirects | `Pages/Account/ConfirmEmailTests.cs` | `OnGetAsync_NullUserId_RedirectsToIndex`, `OnGetAsync_NullCode_RedirectsToIndex`, `OnGetAsync_NullUserIdAndCode_RedirectsToIndex`, `OnGetAsync_EmptyUserId_RedirectsToIndex`, `OnGetAsync_WhitespaceUserId_RedirectsToIndex`, `OnGetAsync_EmptyCode_RedirectsToIndex`, `OnGetAsync_WhitespaceCode_RedirectsToIndex` |
| GET /Account/ConfirmEmail: constructor | `Pages/Account/ConfirmEmailTests.cs` | `ConfirmEmailModel_Constructor_ValidUserManager_InstanceCreatedAndStatusMessageIsNull` |
| Full register → confirm → login | `Registration/Registration.feature` (E2E) | A visitor registers, confirms their email and signs in |
| E2E: resend confirmation + confirm with new link | `Registration/Registration.feature` (E2E) | A new member asks for another confirmation email and uses it to confirm |

---

## 3. Authentication — Login

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c
    classDef noTest fill:#fee2e2,stroke:#dc2626

    LoginGET["GET /Account/Login"]:::unitOnly

    LoginPOST{"POST /Account/Login\nMethod?"}

    PasswordPath{"PasswordSignInAsync\nresult"}

    PasskeyPath["POST (passkey credential JSON)"]:::unitOnly

    ModelInvalid["Return page (no sign-in)"]:::unitOnly

    SignInSuccess["Redirect to returnUrl / /"]:::covered

    Requires2FA["Redirect to /Account/LoginWith2fa"]:::covered

    LockedOut["Redirect to /Account/Lockout"]:::covered

    SignInFailed["Return page with error"]:::covered

    LockoutPage["GET /Account/Lockout"]:::partial

    LoginWith2faPage["GET /Account/LoginWith2fa"]:::unitOnly

    LoginWith2faPOST{"POST /Account/LoginWith2fa\nresult"}

    TwoFASuccess["Redirect authenticated"]:::covered

    TwoFAInvalid["Return page with error"]:::unitOnly

    TwoFANoUser["Throws InvalidOperationException"]:::unitOnly

    RecoveryLink["Link to /Account/LoginWithRecoveryCode"]

    RecoveryGET["GET /Account/LoginWithRecoveryCode"]:::unitOnly

    RecoveryPOST{"POST /Account/LoginWithRecoveryCode\nresult"}

    RecoverySuccess["Redirect authenticated"]:::covered

    RecoveryInvalid["Return page with error"]:::unitOnly

    LogoutGET["GET /Account/Logout"]:::covered

    LogoutPOST["POST /Account/Logout"]:::covered

    LogoutPrompt["Show logout confirmation prompt\n(ShowLogoutPrompt = true)"]:::covered

    SignedOut["Return page with signed-out view\n(PostLogoutRedirectUri + SignOutIFrameUrl\nfrom IdentityServer logout context, if any)"]:::covered

    LoginGET --> LoginPOST
    LoginPOST -->|"password"| PasswordPath
    LoginPOST -->|"passkey"| PasskeyPath
    LoginPOST -->|"ModelState invalid"| ModelInvalid
    PasswordPath -->|"Succeeded"| SignInSuccess
    PasswordPath -->|"RequiresTwoFactor"| Requires2FA
    PasswordPath -->|"IsLockedOut"| LockedOut
    PasswordPath -->|"Failed"| SignInFailed
    PasskeyPath --> SignInSuccess
    LockedOut --> LockoutPage
    Requires2FA --> LoginWith2faPage
    LoginWith2faPage --> LoginWith2faPOST
    LoginWith2faPage --> RecoveryLink
    LoginWith2faPOST -->|"Succeeded"| TwoFASuccess
    LoginWith2faPOST -->|"Invalid code"| TwoFAInvalid
    LoginWith2faPOST -->|"No 2FA user"| TwoFANoUser
    RecoveryLink --> RecoveryGET
    RecoveryGET --> RecoveryPOST
    RecoveryPOST -->|"Succeeded"| RecoverySuccess
    RecoveryPOST -->|"Invalid"| RecoveryInvalid
    SignInSuccess --> LogoutGET
    SignInSuccess --> LogoutPOST
    LogoutGET -->|"authenticated"| LogoutPrompt
    LogoutGET -->|"unauthenticated"| SignedOut
    LogoutPOST --> SignedOut
```

### Login Tests

**The two lockout tests read `IdentityOptions.Lockout.MaxFailedAccessAttempts` out of the running app; do not put the number back.** The "Repeated wrong passwords lock the account" step in `SignIn/SignInSteps.cs` and `Identity.Tests.Integration/Security/ConcurrentLockoutTests` resolve `IOptions<IdentityOptions>` from `fixture.Factory.Services`, which is the same options instance the app signs in against, so raising or lowering the policy moves both tests with it; a restated literal (ASP.NET Identity's default of 5) would keep asserting the old threshold while still passing. `ConcurrentLockoutTests` overshoots it by a generated multiple rather than by a second hardcoded count. A policy threshold the app owns is read from the app, never restated in a test.

| Path | File | Test Method |
|---|---|---|
| GET /Account/Login — error message | `Pages/Account/LoginTests.cs` | `OnGetAsync_WithErrorMessage_AddsModelError` |
| GET /Account/Login — no error | `Pages/Account/LoginTests.cs` | `OnGetAsync_WithoutErrorMessage_DoesNotAddModelError` |
| GET /Account/Login — return URL | `Pages/Account/LoginTests.cs` | `OnGetAsync_WithReturnUrl_SetsReturnUrl` |
| GET /Account/Login — default return URL | `Pages/Account/LoginTests.cs` | `OnGetAsync_WithoutReturnUrl_DefaultsToRoot` |
| GET /Account/Login — external schemes | `Pages/Account/LoginTests.cs` | `OnGetAsync_ExternalSchemesAvailable_PopulatesExternalLogins` |
| POST — password success | `Pages/Account/LoginTests.cs` | `OnPostAsync_PasswordSignIn_Succeeded_ReturnsLocalRedirect` |
| POST — requires 2FA | `Pages/Account/LoginTests.cs` | `OnPostAsync_PasswordSignIn_RequiresTwoFactor_RedirectsToLoginWith2fa` |
| POST — locked out | `Pages/Account/LoginTests.cs` | `OnPostAsync_PasswordSignIn_IsLockedOut_RedirectsToLockout` |
| POST — password failed | `Pages/Account/LoginTests.cs` | `OnPostAsync_PasswordSignIn_Failed_ReturnsPageWithModelError` |
| POST — passkey success | `Pages/Account/LoginTests.cs` | `OnPostAsync_PasskeySignIn_Succeeded_ReturnsLocalRedirect` |
| POST — invalid model | `Pages/Account/LoginTests.cs` | `OnPostAsync_InvalidModelState_ReturnsPageWithoutSignIn` |
| GET /Account/LoginWith2fa: valid state, per remember-me and return URL | `Pages/Account/LoginWith2faTests.cs` | `OnGetAsync_ValidUser_SetsPropertiesAndReturnsPageResult`, `OnGetAsync_ValidUserRememberedWithLocalReturnUrl_SetsPropertiesAndReturnsPageResult`, `OnGetAsync_ValidUserRememberedWithWhitespaceReturnUrl_SetsPropertiesAndReturnsPageResult`, `OnGetAsync_ValidUserNotRememberedWithOverlongReturnUrl_SetsPropertiesAndReturnsPageResult`, `OnGetAsync_ValidUserRememberedWithControlAndSymbolReturnUrl_SetsPropertiesAndReturnsPageResult` |
| GET /Account/LoginWith2fa: null user | `Pages/Account/LoginWith2faTests.cs` | `OnGetAsync_UserIsNull_ThrowsInvalidOperationException` |
| POST /Account/LoginWith2fa: invalid model | `Pages/Account/LoginWith2faTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPage` |
| POST /Account/LoginWith2fa: locked out | `Pages/Account/LoginWith2faTests.cs` | `OnPostAsync_LockedOut_RedirectsToLockoutPage` |
| POST /Account/LoginWith2fa: invalid code | `Pages/Account/LoginWith2faTests.cs` | `OnPostAsync_InvalidCode_AddsModelErrorAndReturnsPage` |
| POST /Account/LoginWith2fa: no 2FA user | `Pages/Account/LoginWith2faTests.cs` | `OnPostAsync_NoTwoFactorUser_ThrowsInvalidOperationException` |
| GET /Account/LoginWithRecoveryCode: 2FA user, per return URL | `Pages/Account/LoginWithRecoveryCodeTests.cs` | `OnGetAsync_TwoFactorUserExists_SetsReturnUrlAndReturnsPage`, `OnGetAsync_TwoFactorUserExistsWithWhitespaceReturnUrl_SetsReturnUrlAndReturnsPage`, `OnGetAsync_TwoFactorUserExistsWithLocalReturnUrlAndQuery_SetsReturnUrlAndReturnsPage`, `OnGetAsync_TwoFactorUserExistsWithNestedReturnUrlAndControlAndSymbolQueryValue_SetsReturnUrlAndReturnsPage`, `OnGetAsync_TwoFactorUserExistsWithOverlongReturnUrl_SetsReturnUrlAndReturnsPage` |
| GET /Account/LoginWithRecoveryCode: no 2FA user | `Pages/Account/LoginWithRecoveryCodeTests.cs` | `OnGetAsync_NoTwoFactorUser_ThrowsInvalidOperationException` |
| POST /Account/LoginWithRecoveryCode: invalid model | `Pages/Account/LoginWithRecoveryCodeTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPageResult` |
| POST /Account/LoginWithRecoveryCode: succeeded, locked out, invalid code, no 2FA user | `Pages/Account/LoginWithRecoveryCodeTests.cs` | `OnPostAsync_Succeeded_RedirectsToRoot`, `OnPostAsync_LockedOut_RedirectsToLockoutPage`, `OnPostAsync_InvalidCode_AddsModelErrorAndReturnsPage`, `OnPostAsync_NoTwoFactorUser_ThrowsInvalidOperationException` |
| GET /Account/Logout — authenticated user shows prompt | `Pages/Account/LogoutTests.cs` | `OnGetAsync_AuthenticatedUser_ShowsPromptWithoutCallingInteractionService` |
| GET /Account/Logout — unauthenticated, no logoutId | `Pages/Account/LogoutTests.cs` | `OnGetAsync_UnauthenticatedNoLogoutId_ReturnsPageWithoutCallingInteractionService` |
| GET /Account/Logout — unauthenticated with logoutId, sets context | `Pages/Account/LogoutTests.cs` | `OnGetAsync_UnauthenticatedWithLogoutId_SetsContextProperties` |
| POST /Account/Logout: no logoutId redirects without calling the interaction service | `Pages/Account/LogoutTests.cs` | `OnPostAsync_NoLogoutId_SignsOutAndRedirectsWithoutCallingInteractionService` |
| POST /Account/Logout: empty or whitespace logoutId redirects without calling the interaction service | `Pages/Account/LogoutTests.cs` | `OnPostAsync_EmptyLogoutId_DoesNotCallInteractionService`, `OnPostAsync_WhitespaceLogoutId_DoesNotCallInteractionService` |
| POST /Account/Logout: with logoutId redirects to itself carrying it | `Pages/Account/LogoutTests.cs` | `OnPostAsync_WithLogoutId_SignsOutAndRedirectsToSelfWithLogoutId` |
| POST /Account/Logout: signs the user out | `Pages/Account/LogoutTests.cs` | `OnPostAsync_SignsTheUserOut` |
| E2E: logout clears session | `SignIn/SignIn.feature` (E2E) | A member signs out and must sign in again to manage their account |
| E2E: valid credentials | `SignIn/SignIn.feature` (E2E) | A member signs in with their password |
| E2E: wrong password | `SignIn/SignIn.feature` (E2E) | A wrong password is refused |
| E2E: empty submit renders client validation without a script error | `SignIn/SignIn.feature` (E2E) | An empty form is caught before it is sent |
| E2E: lockout after the maximum failed attempts | `SignIn/SignIn.feature` (E2E) | Repeated wrong passwords lock the account |
| E2E: TOTP 2FA login | `TwoFactor/TwoFactor.feature` (E2E) | A member turns off two-factor sign-in and is no longer asked for a code (its sign-in step enters a TOTP code) |
| E2E: recovery code login | `TwoFactor/TwoFactor.feature` (E2E) | A member with two-factor on signs in with a recovery code |

---

## 4. Password Recovery

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    ForgotGET["GET /Account/ForgotPassword"]:::unitOnly

    ForgotPOST{"POST /Account/ForgotPassword"}

    ForgotInvalid["Return page"]:::unitOnly

    ForgotNoUser["Redirect to Confirmation (no email sent — security)"]:::unitOnly

    ForgotSendEmail["Generate token, send reset link"]:::covered

    ForgotConfirmPage["GET /Account/ForgotPasswordConfirmation"]:::partial

    ResetGET{"GET /Account/ResetPassword\ncode present?"}

    ResetNullCode["Returns BadRequest"]:::unitOnly

    ResetMalformed["Throws FormatException"]:::unitOnly

    ResetForm["Show reset form"]:::unitOnly

    ResetPOST{"POST /Account/ResetPassword"}

    ResetInvalid["Return page"]:::unitOnly

    ResetNoUser["Redirect to Confirmation (no error revealed)"]:::unitOnly

    ResetFails["Return page with errors"]:::unitOnly

    ResetSuccess["Redirect to /Account/ResetPasswordConfirmation"]:::covered

    ResetConfirmPage["GET /Account/ResetPasswordConfirmation"]:::partial

    ForgotGET --> ForgotPOST
    ForgotPOST -->|"invalid"| ForgotInvalid
    ForgotInvalid --> ForgotGET
    ForgotPOST -->|"user not found\nor unconfirmed"| ForgotNoUser
    ForgotPOST -->|"user found\nand confirmed"| ForgotSendEmail
    ForgotNoUser --> ForgotConfirmPage
    ForgotSendEmail --> ForgotConfirmPage
    ForgotConfirmPage --> ResetGET
    ResetGET -->|"no code"| ResetNullCode
    ResetGET -->|"malformed code"| ResetMalformed
    ResetGET -->|"valid code"| ResetForm
    ResetForm --> ResetPOST
    ResetPOST -->|"invalid model"| ResetInvalid
    ResetInvalid --> ResetForm
    ResetPOST -->|"user not found"| ResetNoUser
    ResetPOST -->|"reset fails"| ResetFails
    ResetFails --> ResetForm
    ResetPOST -->|"success"| ResetSuccess
    ResetNoUser --> ResetConfirmPage
    ResetSuccess --> ResetConfirmPage
```

### Password Recovery Tests

| Path | File | Test Method |
|---|---|---|
| POST — invalid model | `Pages/Account/ForgotPasswordTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPage` |
| POST: unknown or unconfirmed email | `Pages/Account/ForgotPasswordTests.cs` | `OnPostAsync_UnknownEmail_RedirectsToConfirmationWithoutSendingEmail`, `OnPostAsync_UnconfirmedEmail_RedirectsToConfirmationWithoutSendingEmail` |
| GET /ResetPassword — no code | `Pages/Account/ResetPasswordTests.cs` | `OnGet_CodeIsNull_ReturnsBadRequestWithMessage` |
| GET /ResetPassword: malformed code, a character outside base64url at the start or the end. A trailing `%` is not malformed: since .NET 9 `WebEncoders.Base64UrlDecode` goes through `Base64Url`, which reads `%` as padding | `Pages/Account/ResetPasswordTests.cs` | `OnGet_CodeEndingInAnInvalidBase64UrlCharacter_ThrowsFormatException`, `OnGet_CodeStartingWithAnInvalidBase64UrlCharacter_ThrowsFormatException` |
| GET /ResetPassword: valid code | `Pages/Account/ResetPasswordTests.cs` | `OnGet_EncodedEmailConfirmationToken_SetsInputCodeAndReturnsPage`, `OnGet_EncodedPasswordShapedCode_SetsInputCodeAndReturnsPage`, `OnGet_EncodedControlAndSymbolCode_SetsInputCodeAndReturnsPage` |
| POST /ResetPassword — invalid model | `Pages/Account/ResetPasswordTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPage` |
| POST /ResetPassword — reset fails | `Pages/Account/ResetPasswordTests.cs` | `OnPostAsync_ResetPasswordFails_AddsModelErrorsAndReturnsPage` |
| POST /ResetPassword: unknown email or success | `Pages/Account/ResetPasswordTests.cs` | `OnPostAsync_UnknownEmail_RedirectsToConfirmationWithoutResettingAPassword`, `OnPostAsync_ResetSucceeds_RedirectsToConfirmation` |
| E2E: full forgot/reset flow | `PasswordReset/PasswordReset.feature` (E2E) | A member who forgot their password resets it by email and signs in with the new one; After a reset, the old password is refused |

---

## 5. Two-Factor Authentication

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    TwoFAPage["GET /Account/Manage/TwoFactorAuthentication"]:::unitOnly

    EnableAuthGET{"GET /Account/Manage/EnableAuthenticator\nuser found?"}

    EnableNotFound["NotFoundObjectResult"]:::unitOnly

    EnableForm["Show QR code + shared key"]:::covered

    EnablePOST{"POST /Account/Manage/EnableAuthenticator"}

    EnableUserNotFound["NotFoundObjectResult"]:::unitOnly

    EnableInvalid["Return page with error"]:::unitOnly

    EnableSuccess["Redirect to ShowRecoveryCodes"]:::covered

    ShowCodes{"GET /Account/Manage/ShowRecoveryCodes\ncodes present?"}

    ShowCodesEmpty["Redirect to /Account/Manage/TwoFactorAuthentication"]:::unitOnly

    ShowCodesPage["Display recovery codes"]:::covered

    GenCodesGET{"GET /Account/Manage/GenerateRecoveryCodes\nstate check"}

    GenCodesNotFound["NotFoundObjectResult"]:::unitOnly

    Gen2faDisabled["Throws InvalidOperationException"]:::unitOnly

    GenCodesPOST["POST — generate new codes"]:::covered

    Disable2faGET{"GET /Account/Manage/Disable2fa\nstate check"}

    DisableNotFound["NotFoundObjectResult"]:::unitOnly

    Disable2faNotEnabled["Throws InvalidOperationException"]:::unitOnly

    Disable2faForm["Show confirmation form"]:::unitOnly

    Disable2faPOST{"POST /Account/Manage/Disable2fa"}

    DisableFails["Throws InvalidOperationException"]:::unitOnly

    DisableSuccess["Redirect to /Account/Manage/TwoFactorAuthentication"]:::unitOnly

    ResetAuthGET["GET /Account/Manage/ResetAuthenticator"]:::unitOnly

    ResetAuthPOST["POST — reset authenticator"]:::unitOnly

    TwoFAPage -->|"setup TOTP"| EnableAuthGET
    TwoFAPage -->|"generate new codes"| GenCodesGET
    TwoFAPage -->|"disable 2FA"| Disable2faGET
    TwoFAPage -->|"reset authenticator"| ResetAuthGET
    EnableAuthGET -->|"not found"| EnableNotFound
    EnableAuthGET -->|"found"| EnableForm
    EnableForm --> EnablePOST
    EnablePOST -->|"user not found"| EnableUserNotFound
    EnablePOST -->|"invalid code"| EnableInvalid
    EnableInvalid --> EnableForm
    EnablePOST -->|"valid code"| EnableSuccess
    EnableSuccess --> ShowCodes
    ShowCodes -->|"empty"| ShowCodesEmpty
    ShowCodesEmpty --> TwoFAPage
    ShowCodes -->|"has codes"| ShowCodesPage
    GenCodesGET -->|"not found"| GenCodesNotFound
    GenCodesGET -->|"2FA disabled"| Gen2faDisabled
    GenCodesGET -->|"2FA enabled"| GenCodesPOST
    GenCodesPOST --> ShowCodes
    Disable2faGET -->|"user not found"| DisableNotFound
    Disable2faGET -->|"2FA not enabled"| Disable2faNotEnabled
    Disable2faGET -->|"2FA enabled"| Disable2faForm
    Disable2faForm --> Disable2faPOST
    Disable2faPOST -->|"fails"| DisableFails
    Disable2faPOST -->|"success"| DisableSuccess
    DisableSuccess --> TwoFAPage
    ResetAuthGET --> ResetAuthPOST
    ResetAuthPOST --> TwoFAPage
```

### 2FA Tests

| Path | File | Test Method |
|---|---|---|
| GET /TwoFactorAuthentication: user found, per authenticator/2FA/recovery-code state | `Pages/Account/Manage/TwoFactorAuthenticationTests.cs` | `OnGetAsync_UserWithNothingConfigured_ReportsNoAuthenticatorNo2faAndNoRecoveryCodes`, `OnGetAsync_UserWithAuthenticator2faAndRememberedMachine_ReportsAllEnabledWithRecoveryCodesLeft`, `OnGetAsync_UserWithAuthenticatorAndMaximumRecoveryCodesButNo2fa_ReportsAuthenticatorAndRememberedMachine`, `OnGetAsync_UserWith2faButNoAuthenticatorAndMinimumRecoveryCodes_ReportsNoAuthenticator` |
| GET /TwoFactorAuthentication — user not found | `Pages/Account/Manage/TwoFactorAuthenticationTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFoundObjectResult` |
| GET /EnableAuthenticator — user not found | `Pages/Account/Manage/EnableAuthenticatorTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFoundWithMessage` |
| POST /EnableAuthenticator — user not found | `Pages/Account/Manage/EnableAuthenticatorTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundObjectResult` |
| POST /EnableAuthenticator — invalid code | `Pages/Account/Manage/EnableAuthenticatorTests.cs` | `OnPostAsync_InvalidVerificationCode_AddsModelErrorAndReturnsPage` |
| POST /EnableAuthenticator: valid token, redirect by recovery codes left | `Pages/Account/Manage/EnableAuthenticatorTests.cs` | `OnPostAsync_ValidTokenAndNoRecoveryCodesLeft_RedirectsToShowRecoveryCodes`, `OnPostAsync_ValidTokenAndRecoveryCodesRemaining_RedirectsToTwoFactorAuthentication` |
| GET /ShowRecoveryCodes: empty | `Pages/Account/Manage/ShowRecoveryCodesTests.cs` | `OnGet_RecoveryCodesEmpty_RedirectsToTwoFactorAuthentication` |
| GET /ShowRecoveryCodes: has codes | `Pages/Account/Manage/ShowRecoveryCodesTests.cs` | `OnGet_SingleRecoveryCode_ReturnsPageResult`, `OnGet_DuplicateRecoveryCodes_ReturnsPageResult`, `OnGet_EmptyAndWhitespaceRecoveryCodes_ReturnsPageResult`, `OnGet_LargeNumberOfRecoveryCodes_ReturnsPageResult` |
| GET /GenerateRecoveryCodes — user not found | `Pages/Account/Manage/GenerateRecoveryCodesTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFoundWithUserIdMessage` |
| POST /GenerateRecoveryCodes — 2FA disabled | `Pages/Account/Manage/GenerateRecoveryCodesTests.cs` | `OnPostAsync_TwoFactorDisabled_ThrowsInvalidOperationException` |
| POST /GenerateRecoveryCodes — generate | `Pages/Account/Manage/GenerateRecoveryCodesTests.cs` | `OnPostAsync_TwoFactorEnabled_GeneratesCodesAndRedirects` |
| GET /Disable2fa: 2FA enabled or not | `Pages/Account/Manage/Disable2faTests.cs` | `OnGet_TwoFactorEnabled_ReturnsPageResult`, `OnGet_TwoFactorNotEnabled_ThrowsInvalidOperationException` |
| GET /Disable2fa — user null | `Pages/Account/Manage/Disable2faTests.cs` | `OnGet_UserIsNull_ReturnsNotFoundWithUserIdInMessage` |
| POST /Disable2fa — fails | `Pages/Account/Manage/Disable2faTests.cs` | `OnPostAsync_DisableFails_ThrowsInvalidOperationException` |
| POST /Disable2fa: user not found | `Pages/Account/Manage/Disable2faTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundObjectResult` |
| POST /Disable2fa: success | `Pages/Account/Manage/Disable2faTests.cs` | `OnPostAsync_Succeeds_RedirectsAndSetsStatusMessage` |
| GET /ResetAuthenticator: user exists or missing | `Pages/Account/Manage/ResetAuthenticatorTests.cs` | `OnGet_UserExists_ReturnsPage`, `OnGet_UserMissing_ReturnsNotFoundNamingTheUserId` |
| POST /ResetAuthenticator: reset succeeds or fails, both redirect | `Pages/Account/Manage/ResetAuthenticatorTests.cs` | `OnPostAsync_ResetSucceeds_ResetsKeyAndRedirectsToEnableAuthenticator`, `OnPostAsync_ResetFails_StillResetsKeyAndRedirectsToEnableAuthenticator` |
| POST /ResetAuthenticator — user not found | `Pages/Account/Manage/ResetAuthenticatorTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundWithExpectedMessage` |
| E2E: TOTP setup | `TwoFactor/TwoFactor.feature` (E2E) | A member sets up an authenticator app |
| E2E: recovery code login | `TwoFactor/TwoFactor.feature` (E2E) | A member with two-factor on signs in with a recovery code |
| E2E: reset authenticator disables 2FA and returns to setup | `TwoFactor/TwoFactor.feature` (E2E) | A member resets their authenticator and is taken back to set it up |
| E2E: disable 2FA, subsequent login skips challenge | `TwoFactor/TwoFactor.feature` (E2E) | A member turns off two-factor sign-in and is no longer asked for a code |

---

## 6. Passkeys (WebAuthn)

### Diagnosing a registration ceremony that mints no credential

`OnPostAddPasskeyAsync` sets a different `StatusMessage` per branch, and that message identifies which half of the ceremony broke without needing a client-side trace:

| Status message | What actually happened |
|---|---|
| `Could not add a passkey: <error>` | `passkey-submit.js` ran, threw, and posted `Input.Passkey.Error`. Everything inside `obtainAndSubmitCredential`'s `try` lands here — the `browserSupportsPasskeys` feature check, an unknown `operation`, and a `Headers` constructor `TypeError` from an empty `request-token-name`. The `<error>` text names which. |
| `The browser did not provide a passkey.` | Neither `CredentialJson` **nor** `Error` reached the server, so the custom element's `setFormValue` never ran. The form posted **natively** — the `submit` listener in `connectedCallback` never intercepted. |
| `Could not add the passkey: <failure>` | The ceremony completed and Identity rejected the attestation. |

The second row is the easy one to misread. Its fingerprint is a small `application/x-www-form-urlencoded` body (antiforgery token plus `__passkeySubmit=`), a valid ModelState, a 302, and **zero** `/Account/PasskeyCreationOptions` requests anywhere in the log — because no ceremony code executed at all. An empty token *value* does not produce it: the fetch still fires and shows a 400. Only a listener that never attached, or an element that never upgraded, does.

The `PasskeySignIn/PasskeySignIn.feature` step "they add a passkey to their account" probes these prerequisites before clicking and reports them on failure. Confirm the probe still discriminates by suppressing the upgrade — `page.AddInitScriptAsync("customElements.define('passkey-submit', class extends HTMLElement {});")` pre-empts the real registration, and the probe must go red with `elementUpgraded:false, elementSeesForm:false` while every other value stays true.

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c
    classDef noTest fill:#fee2e2,stroke:#dc2626

    PasskeysGET{"GET /Account/Manage/Passkeys\nuser found?"}

    PasskeysNotFound["NotFoundObjectResult"]:::unitOnly

    PasskeysList["Show passkey list"]:::unitOnly

    CreationOptsEndpoint{"POST /Account/PasskeyCreationOptions\nuser found?"}

    CreationOpts404["404 Not Found"]:::unitOnly

    CreationOpts200["200 JSON creation options"]:::unitOnly

    WebAuthnCeremony["Browser performs WebAuthn creation ceremony"]:::noTest

    AddPasskeyPOST{"POST /Account/Manage/Passkeys\nAddPasskey handler — user found?"}

    AddNotFound["NotFoundObjectResult"]:::unitOnly

    AttestFails["Redirect with failure message (skipped)"]:::partial

    AddOrUpdateFails["Redirect with failure message (skipped)"]:::partial

    AddSuccess["Redirect to /Account/Manage/RenamePasskey (skipped)"]:::partial

    RenameGET{"GET /Account/Manage/RenamePasskey?id\nstate check"}

    RenameInvalidB64["Redirect to Passkeys + status"]:::unitOnly

    RenameNotFound["NotFoundObjectResult"]:::unitOnly

    RenameForm["Show rename form"]:::unitOnly

    RenamePOST["POST — update passkey name"]:::unitOnly

    UpdatePasskeyPOST["POST /Account/Manage/Passkeys\nUpdatePasskey handler"]:::unitOnly

    RequestOptsEndpoint{"POST /Account/PasskeyRequestOptions\nusername provided?"}

    RequestOptsNull["Options with null user"]:::unitOnly

    RequestOptsUser["Find user, options with user entity"]:::unitOnly

    PasskeySignIn["POST /Account/Login (passkey credential JSON)"]:::unitOnly

    PasskeysGET -->|"not found"| PasskeysNotFound
    PasskeysGET -->|"found"| PasskeysList
    PasskeysList -->|"add passkey"| CreationOptsEndpoint
    CreationOptsEndpoint -->|"not found"| CreationOpts404
    CreationOptsEndpoint -->|"found"| CreationOpts200
    CreationOpts200 --> WebAuthnCeremony
    WebAuthnCeremony --> AddPasskeyPOST
    AddPasskeyPOST -->|"not found"| AddNotFound
    AddPasskeyPOST -->|"attestation fails"| AttestFails
    AddPasskeyPOST -->|"add/update fails"| AddOrUpdateFails
    AddPasskeyPOST -->|"success"| AddSuccess
    AddSuccess --> RenameGET
    RenameGET -->|"invalid base64 id"| RenameInvalidB64
    RenameInvalidB64 --> PasskeysList
    RenameGET -->|"passkey not found"| RenameNotFound
    RenameGET -->|"found"| RenameForm
    RenameForm --> RenamePOST
    RenamePOST --> PasskeysList
    PasskeysList -->|"update passkey"| UpdatePasskeyPOST
    RequestOptsEndpoint -->|"null or whitespace"| RequestOptsNull
    RequestOptsEndpoint -->|"username provided"| RequestOptsUser
    RequestOptsNull --> PasskeySignIn
    RequestOptsUser --> PasskeySignIn
```

### Passkey Tests

| Path | File | Test Method |
|---|---|---|
| POST /PasskeyCreationOptions — user not found | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyCreationOptions_UserNotFound_Returns404` |
| POST /PasskeyCreationOptions — 200 + JSON | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyCreationOptions_UserFound_ReturnsOkWithJson` |
| POST /PasskeyCreationOptions — user entity | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyCreationOptions_UserFound_PassesUserEntityToSignInManager` |
| POST /PasskeyCreationOptions: no user name falls back to a display name | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyCreationOptions_NullUserName_UsesUserAsFallbackDisplayName` |
| POST /PasskeyRequestOptions — null username | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyRequestOptions_NullUsername_MakesRequestOptionsWithNullUser` |
| POST /PasskeyRequestOptions — whitespace | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyRequestOptions_WhitespaceUsername_MakesRequestOptionsWithNullUser` |
| POST /PasskeyRequestOptions — with username | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyRequestOptions_UsernameProvided_FindsUserAndMakesRequestOptions` |
| POST /PasskeyRequestOptions — 200 | `EndpointRouteBuilderExtensionsTests.cs` | `PasskeyRequestOptions_ReturnsOkWithJson` |
| GET /Manage/Passkeys: constructor | `Pages/Account/Manage/PasskeysTests.cs` | `Constructor_ValidManagers_InitializesProperties` |
| GET /Manage/Passkeys: user not found or found | `Pages/Account/Manage/PasskeysTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFound`, `OnGetAsync_UserFound_LoadsPasskeysAndReturnsPage` |
| AddPasskey: user not found | `Pages/Account/Manage/PasskeysTests.cs` | `OnPostAddPasskeyAsync_UserNotFound_ReturnsNotFound` |
| AddPasskey: browser error, no credential, attestation fails, add or update fails | `Pages/Account/Manage/PasskeysTests.cs` | `OnPostAddPasskeyAsync_BrowserReportedError_SetsStatusAndRedirects`, `OnPostAddPasskeyAsync_NoCredentialJson_SetsStatusAndRedirects`, `OnPostAddPasskeyAsync_AttestationFails_SetsStatusAndRedirects`, `OnPostAddPasskeyAsync_AddOrUpdateFails_SetsStatusAndRedirects` |
| AddPasskey: success | `Pages/Account/Manage/PasskeysTests.cs` | `OnPostAddPasskeyAsync_Success_RedirectsToRenamePasskey` |
| UpdatePasskey: user not found | `Pages/Account/Manage/PasskeysTests.cs` | `OnPostUpdatePasskeyAsync_UserNotFound_ReturnsNotFound` |
| UpdatePasskey: blank or malformed credential id, unknown action | `Pages/Account/Manage/PasskeysTests.cs` | `OnPostUpdatePasskeyAsync_BlankCredentialId_SetsStatusAndRedirects`, `OnPostUpdatePasskeyAsync_InvalidFormatCredentialId_SetsStatusAndRedirects`, `OnPostUpdatePasskeyAsync_UnknownAction_SetsStatusAndRedirects` |
| UpdatePasskey: rename, delete, delete fails | `Pages/Account/Manage/PasskeysTests.cs` | `OnPostUpdatePasskeyAsync_ActionRename_RedirectsToRenamePasskey`, `OnPostUpdatePasskeyAsync_ActionDelete_Success_RemovesAndRedirects`, `OnPostUpdatePasskeyAsync_ActionDelete_RemoveFails_Throws` |
| RenamePasskey: constructor | `Pages/Account/Manage/RenamePasskeyTests.cs` | `Constructor_ValidDependencies_InitializesInput` |
| GET /RenamePasskey: user not found, malformed id, passkey not found, passkey found | `Pages/Account/Manage/RenamePasskeyTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFound`, `OnGetAsync_InvalidFormatId_RedirectsToPasskeys`, `OnGetAsync_PasskeyNotFound_ReturnsNotFound`, `OnGetAsync_PasskeyFound_PopulatesInputAndReturnsPage` |
| POST /RenamePasskey: user not found, malformed id, passkey not found | `Pages/Account/Manage/RenamePasskeyTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFound`, `OnPostAsync_InvalidFormatCredentialId_RedirectsToPasskeys`, `OnPostAsync_PasskeyNotFound_ReturnsNotFound` |
| POST /RenamePasskey: add or update fails or succeeds | `Pages/Account/Manage/RenamePasskeyTests.cs` | `OnPostAsync_AddOrUpdateFails_Throws`, `OnPostAsync_AddOrUpdateSucceeds_RenamesThePasskeyAndRedirects` |

> **Note:** The WebAuthn browser ceremony (navigator.credentials.create/get) has no automated test coverage; the three skip-marked tests represent intended future coverage.

---

## 7. External Login — Google OIDC

Google always returns a verified `email` claim (`AddGoogleOpenIdConnect` requests `openid email profile` by
default), so the callback never shows an editable email field for this provider — it acts immediately on
the claim it already trusts. The editable-email confirmation page (`Input.Email` +
`OnPostConfirmationAsync`) only runs as a fallback for a provider that supplies no email claim at all.
Full claim list and policy: [ARCHITECTURE.md](ARCHITECTURE.md#google-openid-connect).

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    LoginPage["GET /Account/Login (Google button visible)"]:::covered

    GoogleChallenge["Challenge Google OIDC provider"]:::covered

    GoogleCallback{"GET /Account/ExternalLogin\n?callback — remote error?"}

    RemoteError["Redirect to /Account/Login with error message"]:::covered

    InfoNull["Redirect to /Account/Login with error message"]:::covered

    NoEmailClaim["No email claim — show editable-email fallback page"]:::unitOnly

    HasEmailClaim{"Email claim present\n— existing account?"}

    ExistingAccount["Redirect to /Account/Login: log in & link instead, no account created"]:::covered

    CreateUser{"Create user\n+ AddLogin\n+ sync provider claims\nsucceeds?"}

    EmailVerifiedCheck{"email_verified\nclaim true?"}

    SignInDirect["EmailConfirmed set at creation — sign in immediately, no confirmation email"]:::covered

    ConfirmFlow["Send confirmation email — redirect to RegisterConfirmation (RequireConfirmedAccount)"]:::covered

    CreateFail["Redirect to Login with error"]:::covered

    LoginPage -->|"click Google button"| GoogleChallenge
    GoogleChallenge --> GoogleCallback
    GoogleCallback -->|"remote error"| RemoteError
    GoogleCallback -->|"info null"| InfoNull
    GoogleCallback -->|"no email claim"| NoEmailClaim
    GoogleCallback -->|"has email claim"| HasEmailClaim
    HasEmailClaim -->|"account exists"| ExistingAccount
    HasEmailClaim -->|"no account"| CreateUser
    CreateUser -->|"failure"| CreateFail
    CreateUser -->|"success"| EmailVerifiedCheck
    EmailVerifiedCheck -->|"true"| SignInDirect
    EmailVerifiedCheck -->|"false"| ConfirmFlow
    RemoteError --> LoginPage
    InfoNull --> LoginPage
    ExistingAccount --> LoginPage
```

Linking Google to an *already logged-in* existing account (`Manage/ExternalLogins.cshtml.cs`,
`OnGetLinkLoginCallbackAsync`) runs the same provider-claims sync as new-user creation, but only adds claim
types the user doesn't already have — an existing claim value (e.g. one set by an admin) is never
overwritten. See `UserManagerExtensions.AddMissingClaimsAsync`.

### External Login Tests

| Path | File | Test Method |
|---|---|---|
| GET /Login — external schemes | `Pages/Account/LoginTests.cs` | `OnGetAsync_ExternalSchemesAvailable_PopulatesExternalLogins` |
| Callback — remote error | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_RemoteError_RedirectsToLogin` |
| Callback — info null | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_InfoNull_RedirectsToLogin` |
| Callback — locked out | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_LockedOut_RedirectsToLockout` |
| Callback — no email claim, fallback page | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_RequiresRegistration_NoEmailClaim_ReturnsPageWithoutInputEmail` |
| Callback — email claim, no existing user, auto-creates + signs in | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_WithEmailClaim_NoExistingUser_CreatesAccountAndSignsIn` |
| Callback — email claim, existing user, blocks registration | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_WithEmailClaim_ExistingUser_RedirectsToLoginWithoutCreatingAccount` |
| Callback — `email_verified=true` skips confirmation email | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_EmailVerifiedClaimTrue_SkipsConfirmationEmailAndSignsInImmediately` |
| Callback — `email_verified=false` still confirms by email | `Pages/Account/ExternalLoginTests.cs` | `OnGetCallbackAsync_EmailVerifiedClaimFalse_DoesNotConfirmEmail` |
| Confirmation fallback — model invalid | `Pages/Account/ExternalLoginTests.cs` | `OnPostConfirmationAsync_ModelStateInvalid_ReturnsPage` |
| Confirmation fallback — info null | `Pages/Account/ExternalLoginTests.cs` | `OnPostConfirmationAsync_InfoNull_RedirectsToLogin` |
| Confirmation fallback — existing user, blocks | `Pages/Account/ExternalLoginTests.cs` | `OnPostConfirmationAsync_ExistingUser_RedirectsToLoginWithoutCreatingAccount` |
| Confirmation fallback — create + add login variants | `Pages/Account/ExternalLoginTests.cs` | `OnPostConfirmationAsync_CreateSucceeds_*`, `OnPostConfirmationAsync_CreateFails_AddsErrorsAndReturnsPage` |
| Link to existing logged-in user: add login succeeds or fails | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnGetLinkLoginCallbackAsync_AddLoginSucceeds_RedirectsWithAddedStatusMessage`, `OnGetLinkLoginCallbackAsync_AddLoginFails_RedirectsWithNotAddedStatusMessage` |
| Claim-sync contract (add missing, never overwrite) | `Extensions/UserManagerExtensionsTests.cs` | `AddMissingClaimsAsync_*` |

E2E (`Category=E2E`, `GoogleSignIn/GoogleSignIn.feature`) exercises the real button-click → challenge → callback path
end to end against a real Kestrel host and SQL Server, without a live Google account —
`FakeGoogleSchemeProvider` decorates `IAuthenticationSchemeProvider` to resolve the Google scheme to
`FakeExternalAuthenticationHandler`, which signs into the external cookie scheme with a claim set the test
controls (via the `E2E-Google-Claims` cookie), then production code (`ExternalLogin`,
`ExternalLogins`, `SignInManager`) runs unmodified from there. See
`Identity.Tests.E2E/Infrastructure/FakeGoogleSchemeProvider.cs` and
`FakeExternalAuthenticationHandler.cs`.

| Scenario | Test Method |
|---|---|
| New account, `email_verified=true` — created, signed in, provider claims persisted (`sub` excluded — see ARCHITECTURE.md) | `Register_NewGoogleAccount_EmailVerified_CreatesAccountSignsInAndPersistsAllClaims` |
| New account, `email_verified=false` — requires the confirmation email | `Register_NewGoogleAccount_EmailNotVerified_RequiresConfirmationEmail` |
| Email already registered — registration blocked, no second account, no login added | `Register_GoogleAccount_EmailAlreadyRegistered_BlocksRegistrationAndInstructsToLinkInstead` |
| Linking to an existing logged-in user — missing claim types added, existing claim value untouched | `LinkGoogleToExistingLoggedInUser_AddsMissingClaimsWithoutOverwritingExistingOnes` |

---

## 8. Account Management — Profile & Phone

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    ProfileGET{"GET /Account/Manage/Index\nuser found?"}

    ProfileNotFound["NotFoundObjectResult"]:::unitOnly

    ProfilePage["Show profile form (username, phone, Gravatar avatar)"]:::unitOnly

    ProfilePOST{"POST /Account/Manage/Index\nstate check"}

    ProfileUserNotFound["NotFoundObjectResult"]:::unitOnly

    ProfileModelInvalid["Return page"]:::unitOnly

    ProfileSaved["Update phone, RefreshSignIn"]:::covered

    GravatarService["GravatarService.GetAvatarUrlAsync()"]:::unitOnly

    ProfileGET -->|"not found"| ProfileNotFound
    ProfileGET -->|"found"| ProfilePage
    ProfilePage --> GravatarService
    ProfilePage --> ProfilePOST
    ProfilePOST -->|"not found"| ProfileUserNotFound
    ProfilePOST -->|"invalid model"| ProfileModelInvalid
    ProfileModelInvalid --> ProfilePage
    ProfilePOST -->|"success"| ProfileSaved
```

### Profile Tests

| Path | File | Test Method |
|---|---|---|
| GET — user not found | `Pages/Account/Manage/IndexTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFoundObjectResult` |
| GET: user found | `Pages/Account/Manage/IndexTests.cs` | `OnGetAsync_UserWithUserNameAndPhoneNumber_LoadsBothAndReturnsPage`, `OnGetAsync_UserWithEmptyUserNameAndPhoneNumber_LoadsBothAndReturnsPage`, `OnGetAsync_UserWithWhitespaceUserNameAndControlAndSymbolPhoneNumber_LoadsBothAndReturnsPage`, `OnGetAsync_UserWithOverlongUserNameAndNoPhoneNumber_LoadsBothAndReturnsPage` |
| POST — user not found | `Pages/Account/Manage/IndexTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundWithUserIdMessage` |
| POST — invalid model | `Pages/Account/Manage/IndexTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPageAndDoesNotChangePhoneOrSignIn` |
| POST: phone number unchanged, blank or cleared | `Pages/Account/Manage/IndexTests.cs` | `OnPostAsync_NoStoredPhoneNumberAndBlankInput_RefreshesSignInWithoutSettingPhoneNumber`, `OnPostAsync_InputPhoneNumberEqualsStored_RefreshesSignInWithoutSettingPhoneNumber`, `OnPostAsync_StoredPhoneNumberAndNullInput_RefreshesSignInWithoutSettingPhoneNumber` |
| POST: phone number changed, set succeeds or fails | `Pages/Account/Manage/IndexTests.cs` | `OnPostAsync_PhoneNumberChangedAndSetSucceeds_SetsPhoneNumberAndRefreshesSignIn`, `OnPostAsync_PhoneNumberChangedAndSetFails_ReportsErrorAndDoesNotRefreshSignIn` |

Gravatar URL construction is covered in § 14 "Service Tests".

`Index.OnPostAsync` calls `SetPhoneNumberAsync` only when the submitted phone number differs from the stored one; the five POST phone tests above cover each branch of that condition.

---

## 9. Account Management — Email Change

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    EmailGET{"GET /Account/Manage/Email\nuser found?"}

    EmailNotFound["NotFoundObjectResult"]:::unitOnly

    EmailPage["Show current email + change form"]:::unitOnly

    SendVerifPOST{"POST (SendVerificationEmail handler)\nstate check"}

    SendVerifInvalid["Return page"]:::unitOnly

    SendVerifNotFound["NotFoundObjectResult"]:::unitOnly

    SendVerifSuccess["Send email, redirect"]:::unitOnly

    ChangeEmailPOST["POST (ChangeEmail handler)"]:::unitOnly

    ConfirmEmailChangeGET{"GET /Account/ConfirmEmailChange\nparams valid?"}

    ConfirmNull["Redirect to /Account/Manage/Index"]:::unitOnly

    ConfirmEmptyEmail["Redirect to /Account/Manage/Index"]:::unitOnly

    ConfirmChangeFails["Return page with error"]:::unitOnly

    ConfirmSetUserNameFails["Return page with error"]:::unitOnly

    ConfirmChangeSuccess["Change email, RefreshSignIn"]:::unitOnly

    EmailGET -->|"not found"| EmailNotFound
    EmailGET -->|"found"| EmailPage
    EmailPage --> SendVerifPOST
    EmailPage --> ChangeEmailPOST
    SendVerifPOST -->|"invalid model"| SendVerifInvalid
    SendVerifInvalid --> EmailPage
    SendVerifPOST -->|"not found"| SendVerifNotFound
    SendVerifPOST -->|"valid"| SendVerifSuccess
    SendVerifSuccess -->|"email link"| ConfirmEmailChangeGET
    ChangeEmailPOST -->|"email link"| ConfirmEmailChangeGET
    ConfirmEmailChangeGET -->|"null params"| ConfirmNull
    ConfirmNull -->|"redirect"| EmailPage
    ConfirmEmailChangeGET -->|"empty or whitespace email"| ConfirmEmptyEmail
    ConfirmEmptyEmail -->|"redirect"| EmailPage
    ConfirmEmailChangeGET -->|"change email fails"| ConfirmChangeFails
    ConfirmEmailChangeGET -->|"set username fails"| ConfirmSetUserNameFails
    ConfirmEmailChangeGET -->|"success"| ConfirmChangeSuccess
```

### Email Change Tests

**"No confirmation was sent" is asserted against the capture, not the page.** `ChangeEmail_SameEmail_DoesNotSendConfirmation` used to read the whole body and assert it did not contain the words "confirmation link has been sent", which coupled the test to production copy and would have passed silently if the banner were reworded while an email *was* still enqueued. `EmailCaptureSender.HasEmailFor(address)` answers the actual question — whether anything reached the `email` queue — and `TakeEmail` throws on an empty queue, so it cannot express the negative case.

| Path | File | Test Method |
|---|---|---|
| GET — constructor defaults | `Pages/Account/Manage/EmailTests.cs` | `Constructor_ValidDependencies_InitializesDefaults` |
| POST SendVerification — invalid model | `Pages/Account/Manage/EmailTests.cs` | `OnPostSendVerificationEmailAsync_InvalidModelState_ReturnsPage` |
| POST SendVerification — user not found | `Pages/Account/Manage/EmailTests.cs` | `OnPostSendVerificationEmailAsync_UserNotFound_ReturnsNotFoundWithUserId` |
| POST SendVerification: success | `Pages/Account/Manage/EmailTests.cs` | `OnPostSendVerificationEmailAsync_ValidUserWithEmailAddress_SendsEmailAndRedirects`, `OnPostSendVerificationEmailAsync_ValidUserWithTaggedEmailAddress_SendsEmailAndRedirects` |
| POST ChangeEmail — user not found | `Pages/Account/Manage/EmailTests.cs` | `OnPostChangeEmailAsync_UserNotFound_ReturnsNotFound` |
| GET /ConfirmEmailChange: null params | `Pages/Account/ConfirmEmailChangeTests.cs` | `OnGetAsync_NullUserId_RedirectsToIndex`, `OnGetAsync_NullEmail_RedirectsToIndex`, `OnGetAsync_NullCode_RedirectsToIndex` |
| GET /ConfirmEmailChange — special char email | `Pages/Account/ConfirmEmailChangeTests.cs` | `OnGetAsync_SpecialCharacterEmail_ProceedsAndReturnSuccess` |
| GET /ConfirmEmailChange: empty or whitespace email | `Pages/Account/ConfirmEmailChangeTests.cs` | `OnGetAsync_EmptyEmail_RedirectsToIndex`, `OnGetAsync_WhitespaceEmail_RedirectsToIndex` |
| GET /ConfirmEmailChange — change fails | `Pages/Account/ConfirmEmailChangeTests.cs` | `OnGetAsync_ChangeEmailFails_ReturnsPageAndSetsStatusMessage` |
| GET /ConfirmEmailChange — set username fails | `Pages/Account/ConfirmEmailChangeTests.cs` | `OnGetAsync_SetUserNameFails_ReturnsPageAndSetsStatusMessage` |
| GET /ConfirmEmailChange — success | `Pages/Account/ConfirmEmailChangeTests.cs` | `OnGetAsync_AllOperationsSucceed_RefreshesSignInAndSetsSuccessMessage` |
| E2E: change email, confirm, new email works and the old one is refused | `AccountManagement/AccountManagement.feature` (E2E) | A member changes their email and signs in with the new address only |
| E2E: changing to the current email sends no confirmation | `AccountManagement/AccountManagement.feature` (E2E) | Changing to the email already on the account sends nothing |

---

## 10. Account Management — Password

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    ChangePwdGET{"GET /Account/Manage/ChangePassword\nuser found?"}

    ChangePwdNotFound["NotFoundObjectResult"]:::unitOnly

    ChangePwdForm["Show change password form"]:::unitOnly

    ChangePwdPOST{"POST /Account/Manage/ChangePassword\nstate check"}

    ChangePwdInvalid["Return page"]:::unitOnly

    ChangePwdUserNotFound["NotFoundObjectResult"]:::unitOnly

    ChangePwdSuccess["RefreshSignIn, redirect"]:::covered

    SetPwdGET{"GET /Account/Manage/SetPassword\nstate check"}

    SetPwdNotFound["NotFoundObjectResult"]:::unitOnly

    SetPwdHasPwd["Redirect to ChangePassword"]:::unitOnly

    SetPwdForm["Show set password form"]:::unitOnly

    SetPwdPOST{"POST /Account/Manage/SetPassword\nstate check"}

    SetPwdInvalid["Return page"]:::unitOnly

    SetPwdNotFoundPost["NotFoundObjectResult"]:::unitOnly

    SetPwdSuccess["Set password, RefreshSignIn"]:::unitOnly

    ChangePwdGET -->|"not found"| ChangePwdNotFound
    ChangePwdGET -->|"found"| ChangePwdForm
    ChangePwdForm --> ChangePwdPOST
    ChangePwdPOST -->|"invalid model"| ChangePwdInvalid
    ChangePwdInvalid --> ChangePwdForm
    ChangePwdPOST -->|"user not found"| ChangePwdUserNotFound
    ChangePwdPOST -->|"success"| ChangePwdSuccess
    SetPwdGET -->|"not found"| SetPwdNotFound
    SetPwdGET -->|"has password"| SetPwdHasPwd
    SetPwdHasPwd -->|"redirect"| ChangePwdGET
    SetPwdGET -->|"no password"| SetPwdForm
    SetPwdForm --> SetPwdPOST
    SetPwdPOST -->|"invalid model"| SetPwdInvalid
    SetPwdInvalid --> SetPwdForm
    SetPwdPOST -->|"user not found"| SetPwdNotFoundPost
    SetPwdPOST -->|"success"| SetPwdSuccess
```

### Password Management Tests

| Path | File | Test Method |
|---|---|---|
| GET /ChangePassword: user not found | `Pages/Account/Manage/ChangePasswordTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFound` |
| GET /ChangePassword: user with or without a password | `Pages/Account/Manage/ChangePasswordTests.cs` | `OnGetAsync_UserHasPassword_ReturnsPage`, `OnGetAsync_UserHasNoPassword_RedirectsToSetPassword` |
| POST /ChangePassword: invalid model | `Pages/Account/Manage/ChangePasswordTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPage`, `OnPostAsync_NullOldPassword_ReturnsPageWithoutCallingGetUser` |
| POST /ChangePassword: user not found | `Pages/Account/Manage/ChangePasswordTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundWithUserId` |
| POST /ChangePassword: change fails or succeeds | `Pages/Account/Manage/ChangePasswordTests.cs` | `OnPostAsync_ChangePasswordFails_ReturnsPageWithModelErrors`, `OnPostAsync_ChangePasswordSucceeds_SetsStatusMessageAndRedirects` |
| GET /SetPassword: user not found | `Pages/Account/Manage/SetPasswordTests.cs` | `OnGetAsync_UserNotFound_ReturnsNotFoundWithUserIdInMessage` |
| GET /SetPassword: user with or without a password | `Pages/Account/Manage/SetPasswordTests.cs` | `OnGetAsync_UserAlreadyHasPassword_RedirectsToChangePassword`, `OnGetAsync_UserHasNoPassword_ReturnsPage` |
| POST /SetPassword: invalid model | `Pages/Account/Manage/SetPasswordTests.cs` | `OnPostAsync_ModelStateInvalid_ReturnsPage` |
| POST /SetPassword: user not found | `Pages/Account/Manage/SetPasswordTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundWithMessage` |
| POST /SetPassword: add fails or succeeds | `Pages/Account/Manage/SetPasswordTests.cs` | `OnPostAsync_AddPasswordFails_AddsModelErrorsAndReturnsPage`, `OnPostAsync_AddPasswordSucceeds_RefreshesSignInAndRedirects` |
| E2E: change password, old no longer works | `AccountManagement/AccountManagement.feature` (E2E) | A member changes their password and only the new one works |

---

## 11. Account Management — External Logins

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c
    classDef noTest fill:#fee2e2,stroke:#dc2626

    ExtLoginsGET{"GET /Account/Manage/ExternalLogins\nuser found?"}

    ExtLoginsNotFound["NotFoundObjectResult"]:::unitOnly

    ExtLoginsPage["Show linked / available providers"]:::unitOnly

    LinkLoginPOST["POST LinkLogin handler — challenge provider"]:::unitOnly

    GoogleRedirect["Browser redirects to Google"]:::noTest

    LinkCallbackGET{"GET LinkLoginCallback\nstate check"}

    CallbackNoInfo["Throws InvalidOperationException"]:::unitOnly

    CallbackNotFound["NotFoundObjectResult"]:::unitOnly

    CallbackAddResult["Update status message, redirect"]:::unitOnly

    RemoveLoginPOST{"POST RemoveLogin handler\nuser found?"}

    RemoveNotFound["NotFoundObjectResult"]:::unitOnly

    RemoveFails["Set failure message, redirect"]:::unitOnly

    RemoveSuccess["RefreshSignIn, set success message"]:::unitOnly

    ExtLoginsGET -->|"not found"| ExtLoginsNotFound
    ExtLoginsGET -->|"found"| ExtLoginsPage
    ExtLoginsPage -->|"link provider"| LinkLoginPOST
    LinkLoginPOST --> GoogleRedirect
    GoogleRedirect --> LinkCallbackGET
    LinkCallbackGET -->|"no info"| CallbackNoInfo
    LinkCallbackGET -->|"user not found"| CallbackNotFound
    LinkCallbackGET -->|"add result"| CallbackAddResult
    CallbackAddResult --> ExtLoginsPage
    ExtLoginsPage -->|"remove login"| RemoveLoginPOST
    RemoveLoginPOST -->|"not found"| RemoveNotFound
    RemoveLoginPOST -->|"remove fails"| RemoveFails
    RemoveLoginPOST -->|"success"| RemoveSuccess
    RemoveFails --> ExtLoginsPage
    RemoveSuccess --> ExtLoginsPage
```

### External Logins Management Tests

| Path | File | Test Method |
|---|---|---|
| POST LinkLogin: challenge | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnPostLinkLoginAsync_SchemeNameProvider_ReturnsChallengeAndSignsOut`, `OnPostLinkLoginAsync_EmptyProvider_ReturnsChallengeAndSignsOut`, `OnPostLinkLoginAsync_WhitespaceProvider_ReturnsChallengeAndSignsOut`, `OnPostLinkLoginAsync_PunctuatedProvider_ReturnsChallengeAndSignsOut` |
| GET Callback — no info | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnGetLinkLoginCallbackAsync_NoExternalLoginInfo_ThrowsInvalidOperationException` |
| GET Callback — user not found | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnGetLinkLoginCallbackAsync_UserNotFound_ReturnsNotFoundObjectResult` |
| GET Callback: add login result | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnGetLinkLoginCallbackAsync_AddLoginSucceeds_RedirectsWithAddedStatusMessage`, `OnGetLinkLoginCallbackAsync_AddLoginFails_RedirectsWithNotAddedStatusMessage` |
| POST RemoveLogin — user not found | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnPostRemoveLoginAsync_UserNotFound_ReturnsNotFound` |
| POST RemoveLogin: fails | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnPostRemoveLoginAsync_RemoveLoginFailsForEmptyLoginProvider_SetsFailureMessageAndRedirects`, `OnPostRemoveLoginAsync_RemoveLoginFailsForWhitespaceLoginProviderAndProviderKey_SetsFailureMessageAndRedirects`, `OnPostRemoveLoginAsync_RemoveLoginFailsForEmptyProviderKey_SetsFailureMessageAndRedirects`, `OnPostRemoveLoginAsync_RemoveLoginFailsForOverlongProviderKey_SetsFailureMessageAndRedirects` |
| POST RemoveLogin — success | `Pages/Account/Manage/ExternalLoginsTests.cs` | `OnPostRemoveLoginAsync_RemoveLoginSucceeds_RefreshesSignInAndSetsSuccessMessage` |

---

## 12. Account Management — Personal Data

```mermaid
flowchart TD
    classDef covered fill:#bbf7d0,stroke:#15803d
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c

    PersonalDataGET["GET /Account/Manage/PersonalData"]:::unitOnly

    DownloadPOST{"POST /Account/Manage/DownloadPersonalData\nuser found?"}

    DownloadNotFound["NotFoundObjectResult"]:::unitOnly

    DownloadSuccess["Returns JSON file download (user data, claims, logins, recovery codes)"]:::partial

    DeleteGET{"GET /Account/Manage/DeletePersonalData\nuser found?"}

    DeleteGetNotFound["NotFoundObjectResult"]:::unitOnly

    DeleteForm["Show confirmation form"]:::unitOnly

    DeletePOST{"POST /Account/Manage/DeletePersonalData\nstate check"}

    DeleteModelInvalid["Return page"]:::unitOnly

    DeletePostNotFound["NotFoundObjectResult"]:::unitOnly

    DeleteSuccess["Delete user, sign out, redirect"]:::covered

    PersonalDataGET -->|"download link"| DownloadPOST
    PersonalDataGET -->|"delete link"| DeleteGET
    DownloadPOST -->|"not found"| DownloadNotFound
    DownloadPOST -->|"found"| DownloadSuccess
    DeleteGET -->|"not found"| DeleteGetNotFound
    DeleteGET -->|"found"| DeleteForm
    DeleteForm --> DeletePOST
    DeletePOST -->|"invalid model"| DeleteModelInvalid
    DeleteModelInvalid --> DeleteForm
    DeletePOST -->|"not found"| DeletePostNotFound
    DeletePOST -->|"success"| DeleteSuccess
```

### Personal Data Tests

| Path | File | Test Method |
|---|---|---|
| GET /PersonalData — constructor | `Pages/Account/Manage/PersonalDataTests.cs` | `PersonalDataModel_WithValidDependencies_DoesNotThrowAndCreatesInstance` |
| GET /PersonalData — multiple instances | `Pages/Account/Manage/PersonalDataTests.cs` | `PersonalDataModel_WithDifferentLoggerInstances_CreatesDistinctInstances` |
| GET /DownloadPersonalData: not an endpoint | `Pages/Account/Manage/DownloadPersonalDataTests.cs` | `OnGet_DefaultState_ReturnsNotFoundResult`, `Constructor_WithValidDependencies_InstanceCreatedAndOnGetReturnsNotFound` |
| POST /DownloadPersonalData: not found | `Pages/Account/Manage/DownloadPersonalDataTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFoundObjectResult` |
| DeletePersonalData: constructor | `Pages/Account/Manage/DeletePersonalDataTests.cs` | `Constructor_ValidDependencies_InitializesDefaults` |
| GET /DeletePersonalData: user not found or found | `Pages/Account/Manage/DeletePersonalDataTests.cs` | `OnGet_UserNotFound_ReturnsNotFound`, `OnGet_UserFound_SetsRequirePasswordAndReturnsPage` |
| POST /DeletePersonalData: not found | `Pages/Account/Manage/DeletePersonalDataTests.cs` | `OnPostAsync_UserNotFound_ReturnsNotFound` |
| POST /DeletePersonalData: password required and blank or wrong | `Pages/Account/Manage/DeletePersonalDataTests.cs` | `OnPostAsync_PasswordRequired_BlankPassword_AddsModelErrorAndReturnsPage`, `OnPostAsync_PasswordRequired_WrongPassword_AddsModelErrorAndReturnsPage` |
| POST /DeletePersonalData: deletes, signs out and redirects | `Pages/Account/Manage/DeletePersonalDataTests.cs` | `OnPostAsync_NoPasswordRequired_DeletesSignsOutAndRedirects`, `OnPostAsync_PasswordRequired_CorrectPassword_DeletesSignsOutAndRedirects` |
| POST /DeletePersonalData: delete fails | `Pages/Account/Manage/DeletePersonalDataTests.cs` | `OnPostAsync_DeleteFails_Throws` |
| E2E: delete account, login fails | `AccountManagement/AccountManagement.feature` (E2E) | A member deletes their account and can no longer sign in |

---

## 13. Minimal API — Passkey Endpoints

```mermaid
flowchart LR
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef noTest fill:#fee2e2,stroke:#dc2626

    subgraph CreationOpts["POST /Account/PasskeyCreationOptions"]
        CO_Guard["Null endpoint builder\nthrows ArgumentNullException"]:::unitOnly

        CO_Auth["Requires authenticated user\n+ antiforgery token"]:::noTest

        CO_NotFound["GetUserAsync returns null\n404"]:::unitOnly

        CO_Found["Build PasskeyUserEntity\nMakePasskeyCreationOptionsAsync\n200 JSON"]:::unitOnly
    end

    subgraph RequestOpts["POST /Account/PasskeyRequestOptions"]
        RO_Auth["Requires antiforgery token"]:::noTest

        RO_Null["username null or whitespace\nMakePasskeyRequestOptionsAsync(null)"]:::unitOnly

        RO_Found["username provided\nFindByNameAsync\nMakePasskeyRequestOptionsAsync(user)"]:::unitOnly
    end
```

---

## 14. Services

```mermaid
flowchart TD
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04

    subgraph GravatarSvc["GravatarService (IAvatarService)"]
        GV_Hash["trim + lowercase, then SHA-256\nno outbound call, no API key"]:::unitOnly

        GV_Url["build https://gravatar.com/avatar/{hash}?s=2048&d=identicon"]:::unitOnly

        GV_NoAccount["address with no Gravatar account\nstill resolves — d=identicon"]:::unitOnly

        GV_Own["IsOwnComputedUrl\ngravatar.com and its subdomains only"]:::unitOnly

        GV_Cancel["Cancellation token\nhonoured"]:::unitOnly

        GV_Tag["Activity tagged with the normalized hash"]:::unitOnly
    end

    subgraph AvatarProfile["AvatarProfileService (Duende IProfileService)"]
        AP_Stored["stored external picture claim\nwins over the computed URL"]:::unitOnly

        AP_Computed["no stored claim\ncompute from the normalized email"]:::unitOnly

        AP_Legacy["legacy PictureClaimWorker-written Gravatar claim\nrecomputed, not preferred"]:::unitOnly

        AP_NotRequested["client did not request `picture`\nnothing added"]:::unitOnly
    end

    GV_Hash --> GV_Url
    GV_Url --> GV_NoAccount
    GV_Url --> GV_Own
    GV_Hash --> GV_Cancel
    GV_Hash --> GV_Tag
    AP_Stored --> AP_Computed
    AP_Computed --> AP_Legacy
    AP_Legacy --> AP_NotRequested
```

### Service Tests

| Scenario | File | Test Method |
|---|---|---|
| Gravatar — trim + lowercase before hashing | `GravatarServiceTests.cs` | `GetAvatarUrlAsync_NormalizesTheEmailBeforeHashing` |
| Gravatar — documented image URL | `GravatarServiceTests.cs` | `GetAvatarUrlAsync_BuildsTheDocumentedImageUrl` |
| Gravatar — address with no Gravatar account still resolves | `GravatarServiceTests.cs` | `GetAvatarUrlAsync_ResolvesAnImageForAnAddressWithNoGravatarAccount` |
| Gravatar: no outbound call | `GravatarServiceTests.cs` | `GetAvatarUrlAsync_BuildsTheUrlWithoutAnOutboundCall` |
| Gravatar — cancellation token | `GravatarServiceTests.cs` | `GetAvatarUrlAsync_HonoursCancellation` |
| Gravatar — activity tagged with the normalized hash | `GravatarServiceTests.cs` | `GetAvatarUrlAsync_TagsTheActivityWithTheNormalizedHash` |
| Gravatar: own-URL recognition, hosts | `GravatarServiceTests.cs` | `IsOwnComputedUrl_UrlOnTheGravatarHost_IsTrue`, `IsOwnComputedUrl_UrlOnASingleLetterSubdomainOfTheGravatarHost_IsTrue`, `IsOwnComputedUrl_UrlOnAHostLabelSubdomainOfTheGravatarHost_IsTrue`, `IsOwnComputedUrl_UrlOnTheUpperCaseGravatarHost_IsTrue` |
| Gravatar: own-URL recognition, non-hosts | `GravatarServiceTests.cs` | `IsOwnComputedUrl_UrlOnAnExternalHost_IsFalse`, `IsOwnComputedUrl_UrlOnAHostEndingInTheGravatarHostWithoutADot_IsFalse`, `IsOwnComputedUrl_NotAUrl_IsFalse` |
| Profile service — stored picture claim wins | `Avatar/AvatarProfileServiceTests.cs` | `GetProfileDataAsync_PrefersAStoredPictureClaimOverTheComputedGravatarUrl` |
| Profile service — falls back to the computed URL | `Avatar/AvatarProfileServiceTests.cs` | `GetProfileDataAsync_FallsBackToTheComputedGravatarUrlWhenNoPictureClaimIsStored` |
| Profile service — legacy worker-written claim is recomputed | `Avatar/AvatarProfileServiceTests.cs` | `GetProfileDataAsync_RecomputesOverALegacyGravatarClaimLeftByThePictureClaimWorker` |
| Profile service — `picture` not requested, nothing added | `Avatar/AvatarProfileServiceTests.cs` | `GetProfileDataAsync_AddsNoPictureWhenTheClientDidNotRequestIt` |
| Avatar endpoint — stored https claim is redirected to | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_RedirectsToAStoredHttpsPictureClaim` |
| Avatar endpoint — a non-https claim is ignored, not echoed | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_IgnoresAStoredClaimWhoseSchemeIsNotHttpsAndComputesInstead` |
| Avatar endpoint — no stored claim falls back to the computed URL | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_FallsBackToTheComputedUrlWhenNoClaimIsStored` |
| Avatar endpoint — a legacy worker-written Gravatar claim loses to a recompute | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_RecomputesOverALegacyGravatarClaimLeftByThePictureClaimWorker` |
| Avatar endpoint — a user with neither email nor username is 404 | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_ReturnsNotFoundForAUserWithNoEmailOrUserName` |
| Avatar endpoint — the service resolving no URL is 404 | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_ReturnsNotFoundWhenTheAvatarServiceResolvesNoUrl` |
| Avatar endpoint — unknown `sub` is 404 | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_ReturnsNotFoundForASubWithNoUser` |
| Avatar endpoint — a stored-claim redirect carries `public, max-age=300` | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_SetsCacheControlOnAStoredClaimRedirect` |
| Avatar endpoint — a computed-URL redirect carries `public, max-age=300` | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_SetsCacheControlOnTheComputedUrlRedirect` |
| Avatar endpoint: a 404 carries no `Cache-Control` | `Avatar/AvatarEndpointsTests.cs` | `GetAvatarAsync_ReturnsNotFoundWhenTheAvatarServiceResolvesNoUrl`, `GetAvatarAsync_ReturnsNotFoundForAUserWithNoEmailOrUserName`, `GetAvatarAsync_ReturnsNotFoundForASubWithNoUser` |
| Client store: `IClientStore` is the single-query store behind Duende's validation | `SingleQueryClientStoreTests.cs` (Integration) | `ClientStoreRegistration_ResolvesTheSingleQueryStoreBehindDuendesValidation` |
| Client store: same client model as Duende's split-query store | `SingleQueryClientStoreTests.cs` (Integration) | `FindClientByIdAsync_ReturnsTheSameClientAsDuendesStore`, guarded by `SeedClientAsync_FillsEveryCollectionNavigationTheModelDeclares_SoTheParityTestCannotPassVacuously` |
| Client store: an id differing only in case finds nothing, as in Duende's store | `SingleQueryClientStoreTests.cs` (Integration) | `FindClientByIdAsync_WhenTheIdDiffersOnlyInCase_ReturnsNullLikeDuendesStore` |
| Client store: one command per lookup | `SingleQueryClientStoreTests.cs` (Integration) | `FindClientByIdAsync_ReadsTheClientAndEveryCollectionInOneCommand`, against the control `DuendesClientStore_ReadsTheClientInOneCommandPerCollectionPlusOne_SoTheCommandCountDiscriminates` |

The client-store tests need the real database, so they sit in the E2E tier and read the commands EF executes
through `IdentityWebApplicationFactory.Commands`, a `DbCommandInterceptor` the test host adds with
`ConfigureDbContext`. A command is attributed to a lookup by carrying the lookup's generated client id as a
parameter, which keeps the background services' own commands out of the count.

`GetAvatarAsync_IgnoresAStoredClaimWhoseSchemeIsNotHttpsAndComputesInstead` is the scheme allowlist's
regression cover, and it discriminates: removing the `Uri.UriSchemeHttps` comparison from
`Avatar/AvatarEndpoints.cs` turns exactly this one test red, with the `javascript:` claim value visible
in the redirect target. The claim value originates from an external IdP rather than an anonymous caller,
so this is defence in depth rather than a closed exploit path.

Every branch of `GetAvatarAsync` is covered, and each of the three branch tests below was proved
against the reverted code, one red each:

- **`_RecomputesOverALegacyGravatarClaimLeftByThePictureClaimWorker`** covers the
  `!IsOwnComputedUrl(x.Value)` filter — the retired `PictureClaimWorker` wrote computed Gravatar URLs
  into the `picture` claim, and those must lose to a fresh computation rather than being served
  forever. It only discriminates because the stored URL and the computed one carry **different**
  hashes; with a shared hash the assertion passes while the stale claim wins. Deleting the filter turns
  it red with the two URLs printed side by side.
- **`_ReturnsNotFoundForAUserWithNoEmailOrUserName`** covers the guard before the recompute. Its
  `IAvatarService` mock is `MockBehavior.Strict` with **no** `GetAvatarUrlAsync` setup, deliberately:
  that is what proves the endpoint returns before computing rather than merely returning 404 by some
  other route. Removing the guard turns it red as a strict-mock violation, naming the call that should
  not have happened.
- **`_ReturnsNotFoundWhenTheAvatarServiceResolvesNoUrl`** covers the last arm — `GetAvatarUrlAsync`
  returning null. Nothing else in the file stubs it that way, so before this test the `NotFound` arm
  could be deleted with the suite still green.

The three `Cache-Control` tests cover both redirect sites and the deliberate absence on a 404. They
assert the header **literally** rather than through `AvatarEndpoints.RedirectCacheControl`: the constant
exists so the two redirect sites cannot drift apart from each other, but a test that compared the header
to that same constant would pass if the directive were changed to `no-store`, which is the one thing
these tests exist to prevent. `max-age=300` bounds how long a stale redirect can outlive a user changing
their email or gaining a `picture` claim; a 404 gets no header at all, because a cached 404 would outlive
a user *adding* an email and keep serving "no avatar" after one exists.

**These unit tests are the only detector — the E2E tier cannot reach the header.**
`IdentityWebApplicationFactory` does `RemoveAll<IAvatarService>()` and substitutes `NullAvatarService`,
whose `GetAvatarUrlAsync` returns `null`, so the only path through `GetAvatarAsync` reachable under E2E is
the `Results.NotFound()` arm — precisely the one deliberately left without a header. Do not read a green
E2E run as evidence about avatar caching.

### Configuration & Startup Extension Tests

`Identity.Extensions` holds exactly one member — `ConfigurationExtensions.GetRequired<T>` — and it is
covered:

| Behaviour | File | Test |
|---|---|---|
| A present key returns its value | `Extensions/ConfigurationExtensionsTests.cs` | `GetRequired_ReturnsTheValueForAPresentStringKey` |
| A present key converts to a non-`string` `T` (`Uri`) | `Extensions/ConfigurationExtensionsTests.cs` | `GetRequired_ConvertsAPresentKeyToTheRequestedNonStringType` |
| An absent key throws `InvalidOperationException` naming that key | `Extensions/ConfigurationExtensionsTests.cs` | `GetRequired_ThrowsNamingTheKeyWhenItIsAbsent` |

The third test asserts the message **contains the requested key and not some other configured key**.
Both halves matter: `Assert.Throws` alone cannot fail when the wrong key is reported, and the message is
the only thing that tells an operator which setting the deployment is missing. The `Uri` row exists
because `GetRequired<T>` delegates to `GetValue<T?>`, whose non-`string` conversions go through a
`TypeConverter` — a behaviour of the binder, not of this method, and therefore worth pinning here.

**Startup wiring lives inline in `Program.cs` and is not extracted into testable extension methods.**
`AddCors` and `AddDataProtection` there are ASP.NET Core built-ins, and avatar registration is
`.AddProfileService<AvatarProfileService>()` plus `.AddScoped<IAvatarService, GravatarService>()`, so
there is no Identity-authored startup extension to test. `Program.cs` needs `using Identity.Extensions;`
only for `GetRequired`.

**`Program.cs`'s configuration-failure paths have no tests**, by decision, because testing them would need a
fixture that boots the Production branch in the repo that owns authentication: a missing `CorsPolicy` section, Data
Protection blob URI or key identifier, `ElasticsearchNode` or `SqlConnectionStringBuilder` section each
throws at startup.

### Log Filter Tests

`Identity.Logging.DuendeLicenseNotice.IsNoLicenseConfiguredNotice` is the Serilog exclusion wired into
the Production sink chain as `.Filter.ByExcluding(...)` in `Program.cs`. **The line it draws is "no license is configured" versus
"a license exists and something is wrong with it".** Duende reports the first fact three ways — once as
an Error and twice as a Warning naming whichever feature or entitlement triggered the check — and all
three are the same single fact. Every other event from that logger requires a configured license to fire
at all, so none of them can be noise.

| Behaviour | File | Test |
|---|---|---|
| The unlicensed notice is dropped | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_DropsTheUnlicensedNotice` |
| The per-feature warning (PAR, key management) is dropped | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_DropsTheUnlicensedFeatureWarningThatNamesPar` |
| The per-entitlement count warning is dropped | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_DropsTheUnlicensedEntitlementCountWarning` |
| A malformed license key still reaches the sink | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_KeepsTheMalformedLicenseKeyEventFromTheSameSource` |
| An expired license still reaches the sink | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_KeepsTheExpiredLicenseEventFromTheSameSource` |
| A feature missing from a configured license is kept | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_KeepsAFeatureMissingFromAConfiguredLicense` |
| An entitlement past its licensed grace is kept | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_KeepsAnEntitlementBeyondItsLicensedGrace` |
| A dropped event name from another logger is kept | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_KeepsADroppedEventNameWhenItComesFromAnotherSource` |
| Another event carrying a dropped numeric id is kept | `Logging/DuendeLicenseNoticeTests.cs` | `IsNoLicenseConfiguredNotice_KeepsAnotherEventCarryingADroppedEventIdentifier` |

`FeatureNotLicensed` and `QuantizedExceedsGrace` are the two easiest to lose by accident: they read like
the events being dropped, but Duende only reaches them on the branch where `license.IsConfigured` is
true, so they mean "your licence does not cover this" rather than "you have no licence".

Each row writes through a real `LoggerFactory` → Serilog → sink pipeline rather than calling the
predicate directly, because the property shape the predicate reads (`SourceContext` as a `ScalarValue`,
`EventId` as a `StructureValue` with a `Name` member) is produced by `Serilog.Extensions.Logging`, not by
anything in this repo — a test that constructed a `LogEvent` by hand would pin an assumption instead of a
behaviour. A production Elasticsearch document corroborates both halves independently of these tests:
`log.logger` is the ECS mapping of `SourceContext` and `event.action` of `EventId.Name`, and they read
`Duende.Private.Licencing.V2.LicenseValidator` and `NoValidLicenseKey`.

**The three "drops" rows guard the misspelling.** Duende's namespace is `Licencing`, not `Licensing`.
Correcting that typo in `DuendeLicenseNotice` — or Duende correcting it in a future package — leaves a
predicate that matches nothing, and only those three rows go red while the six "keeps" rows stay green.
Do not delete them as tests that "cannot fail".

The suite was proved against a widened filter: replacing the event-name check with a source-context-only
match turns five of the nine red, including
`KeepsTheMalformedLicenseKeyEventFromTheSameSource`. That widened form is the obvious implementation and
it swallows `ErrorValidatingV2LicenseKey`, which is **Critical** and fires only when a license key *is*
configured and cannot be parsed — the one event that would explain a license key silently not taking
effect.

`KeepsAnotherEventCarryingADroppedEventIdentifier` reuses the real `NoValidLicenseKey` event id under a
generated name. It fails if the predicate is ever rewritten to match on the numeric id, which is a
generated hash that Duende can change between package versions without changing the event.

`Identity.Logging.DuendeAuthorizeNotice.IsRequestValidationNotice` is the second exclusion in that chain. Duende's
two authorize endpoints log the fixed text `Request validation failed` at Error for every refused request, a replayed
one-time sign-in request included, and the text names neither the client nor the reason. The reason is in Duende's
`tokenservice.token_issued` metric (`error`, `client`) and on the `identity.error.oidc` span, so the line is dropped.
Duende writes the text as the `Message` property of a `{Message}` template, so the filter reads that property, and the
tests log through Duende's own `EndpointError` method, so a change to how Duende writes the line fails them.

| Behavior | File | Test |
|---|---|---|
| The notice is dropped from each authorize endpoint | `Logging/DuendeAuthorizeNoticeTests.cs` | `IsRequestValidationNotice_DropsTheNoticeFromEachAuthorizeEndpoint` |
| Any other error from those endpoints is kept | `Logging/DuendeAuthorizeNoticeTests.cs` | `IsRequestValidationNotice_KeepsEveryOtherErrorFromTheSameEndpoint` |
| The same text from another logger is kept | `Logging/DuendeAuthorizeNoticeTests.cs` | `IsRequestValidationNotice_KeepsTheSameMessageFromAnotherSource` |
| The shipped Duende assembly still defines both endpoints | `Logging/DuendeAuthorizeNoticeTests.cs` | `TheShippedIdentityServerAssembly_StillDefinesEachFilteredEndpoint` |
| The shipped authorize endpoint still logs the dropped notice | `Logging/DuendeAuthorizeNoticeTests.cs` | `TheShippedAuthorizeEndpoint_LogsTheDroppedNoticeWhenItRefusesARequest` |

---

## 15. Root & Utility Pages

```mermaid
flowchart TD
    classDef unitOnly fill:#fef9c3,stroke:#ca8a04
    classDef partial fill:#fed7aa,stroke:#ea580c
    classDef noTest fill:#fee2e2,stroke:#dc2626

    IndexPage["GET / (Home page)"]:::partial

    PrivacyPage["GET /Privacy"]:::partial

    ErrorPage["GET /Error"]:::unitOnly

    HealthEndpoint["GET /Health (DbContext health check)"]:::noTest

    AccessDeniedPage["GET /Account/AccessDenied"]:::partial

    IndexPage -.-> ErrorPage
    PrivacyPage -.-> ErrorPage
```

### Root & Utility Tests

| Path | File | Test Method |
|---|---|---|
| GET / — anonymous CTAs and title | `Home/Home.feature` (E2E) | A visitor is invited to register or sign in |
| GET / — signed-in CTAs and title | `Home/Home.feature` (E2E) | A signed-in member is offered their account instead |
| GET / — signed-in body names the user | `Home/Home.feature` (E2E) | A signed-in member sees who is signed in |
| GET / — Admin shortcut, admin role | `Home/Home.feature` (E2E) | An administrator is offered the admin area |
| GET / — Admin shortcut, non-admin role | `Home/Home.feature` (E2E) | A member is not offered the admin area |
| GET /Error: null, empty or whitespace error ID skips the interaction service | `Pages/ErrorTests.cs` | `OnGetAsync_NullOrEmptyErrorIdWithCurrentActivity_UsesActivityIdAndSkipsInteractionService`, `OnGetAsync_NullOrEmptyErrorIdWithNoCurrentActivity_UsesTraceIdentifierAndSkipsInteractionService`, `OnGetAsync_WhitespaceErrorIdWithCurrentActivity_UsesActivityIdAndSkipsInteractionService`, `OnGetAsync_WhitespaceErrorIdWithNoCurrentActivity_UsesTraceIdentifierAndSkipsInteractionService` |
| GET /Error: with error ID calls the interaction service | `Pages/ErrorTests.cs` | `OnGetAsync_ErrorIdWithCurrentActivity_CallsInteractionServiceAndUsesActivityId`, `OnGetAsync_ErrorIdWithNoCurrentActivity_CallsInteractionServiceAndUsesTraceIdentifier`, `OnGetAsync_OverlongErrorId_CallsInteractionServiceAndUsesActivityId`, `OnGetAsync_ControlAndSymbolErrorId_CallsInteractionServiceAndUsesActivityId` |
| GET /Error: OIDC error activity | `Pages/ErrorTests.cs` | `OnGetAsync_ValidErrorId_StartsOidcActivity` |
| GET /Error: plain-words explanation chosen by error code | `Pages/ErrorTests.cs` | `OnGetAsync_ErrorMatchingAnExplanation_SetsThatExplanation`, `OnGetAsync_ErrorMatchingNoExplanation_LeavesExplanationNull` |
| GET /Error: reference is the failed request's trace | `Pages/ErrorTests.cs` | `OnGetAsync_ErrorMessageWithActivityId_ShowsTheFailingRequestsActivityId` |
| GET /Error: "Continue to {client}" link | `Pages/ErrorTests.cs` | `OnGetAsync_ErrorMessageWithoutClientId_NeverQueriesTheClientStore`, `OnGetAsync_EnabledClientWithClientUri_LinksToTheClientUri`, `OnGetAsync_EnabledClientWithoutClientUri_LinksToItsRedirectOrigin`, `OnGetAsync_ClientRedirectingToTwoOrigins_HasNoClientLink`, `OnGetAsync_DisabledClient_HasNoClientLink`, `OnGetAsync_UnknownClient_HasNoClientLink` |
| GET /connect/authorize/callback with an unknown sign-in request: the error page links back to the client | `Identity.Tests.Integration/ErrorPageTests.cs` | `AuthorizeCallback_UnknownSignInRequest_ErrorPageOffersToContinueToTheClient` |
| Google's callback path with no sign-in in progress: the handler leaves the request alone instead of throwing | `Identity.Tests.Integration/GoogleCallbackTests.cs` | `GoogleCallback_WithNoSignInInProgress_IsLeftToTheRestOfThePipeline` |
| GET /Error: ShowRequestId property | `Pages/ErrorTests.cs` | `ShowRequestId_NullEmptyOrLineBreaksOnly_IsFalse`, `ShowRequestId_SpacesOnly_IsFalse`, `ShowRequestId_NullCharacterOnly_IsTrue`, `ShowRequestId_RequestId_IsTrue`, `ShowRequestId_OverlongValue_IsTrue`, `ShowRequestId_PunctuatedValue_IsTrue` |

### Home page ids

The home page branches on the same predicate the navbar does — `SignInManager.IsSignedIn(User)` in `Pages/Index.cshtml`, matching `Pages/Shared/_LoginPartial.cshtml` — so the two regions cannot disagree. `Home.feature`'s steps select the branch-specific links by id:

| Element | `id` |
|---|---|
| "Create an account" (anonymous) | `create-account` |
| "Sign in" (anonymous) | `sign-in` |
| "Manage your account" (signed in) | `manage-account` |
| "Application access" (signed in) | `review-grants` |
| Lead paragraph naming the signed-in user | `signed-in-lead` |
| "Admin" shortcut (signed in, Admin role) | `home-admin` — distinct from the navbar's `admin-nav`, which the same role gates |

The anonymous branch's `ViewData["Title"]` and `ViewData["Description"]` are the crawler-facing pair and stay fixed; only the signed-in branch's title varies, which is what `Home_SignedIn_Shows_Account_Links_Instead_Of_Register_And_SignIn` pins.

---

## 16. IdentityServer UI Pages

These pages implement the IdentityServer interactive UI: consent, grants, device flow, CIBA, server-side sessions, redirect, and diagnostics. All C# page models have unit tests; Consent and Diagnostics also have E2E tests, and Grants and ServerSideSessions have Integration tests.

### IdentityServer Page Tests

| Path | Unit Test File | E2E or Integration Test File | Coverage |
|---|---|---|---|
| `/Account/Manage/Consent` | `Pages/Account/Manage/ConsentTests.cs` | `Identity.Tests.E2E/ApplicationConsent/ApplicationConsent.feature` | ✅ Unit + E2E |
| `/Account/Manage/Grants` | `Pages/Account/Manage/GrantsTests.cs` | `Identity.Tests.Integration/GrantsTests.cs` | ✅ Unit + Integration |
| `/Account/Manage/Device` | `Pages/Account/Manage/DeviceTests.cs` | — | 🟡 Unit only |
| `/Account/Manage/DeviceSuccess` | `Pages/Account/Manage/DeviceSuccessTests.cs` | — | 🟡 Unit only |
| `/Ciba` | `Pages/CibaTests.cs` | — | 🟡 Unit only |
| `/Account/Manage/ServerSideSessions` | `Pages/Account/Manage/ServerSideSessionsTests.cs` | `Identity.Tests.Integration/ServerSideSessionsTests.cs` | ✅ Unit + Integration |
| `/Redirect` | `Pages/RedirectTests.cs` | — | 🟡 Unit only |
| `/Account/Manage/Diagnostics` | `Pages/Account/Manage/DiagnosticsTests.cs` | `Identity.Tests.E2E/AccountManagement/AccountManagement.feature` | ✅ Unit + E2E |

### Security header middleware tests

`UseSecurityHeaders()` applies headers globally. Tests drive the real middleware through an `ApplicationBuilder` and fire the `OnStarting` callback via a capturing response feature, so they exercise the actual wiring rather than a helper method.

| Scenario | File | Test Method |
|---|---|---|
| HTML response sets `X-Content-Type-Options: nosniff` | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_HtmlResponse_SetsXContentTypeOptionsNosniff` |
| HTML response sets `X-Frame-Options: DENY`, matching `frame-ancestors 'none'` | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_HtmlResponse_SetsXFrameOptionsDenyMatchingFrameAncestorsNone` |
| HTML response sets `Referrer-Policy: no-referrer` | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_HtmlResponse_SetsReferrerPolicyNoReferrer` |
| HTML response sets the exact default Content-Security-Policy | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_HtmlResponse_SetsDefaultContentSecurityPolicy` |
| CSP allows each reCAPTCHA host per directive | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_CspAllowsRecaptchaHost` |
| CSP names only the allowed external hosts, so no CDN host can appear | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_CspNamesOnlyTheAllowedExternalHosts` |
| CSP allows external client logo images | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_CspAllowsExternalClientLogoImages` |
| Non-HTML response sets no headers, so protocol redirects are untouched | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_NonHtmlResponse_DoesNotSetAnyHeaders` |
| Pre-existing CSP is not overwritten, deferring to Duende | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_ExistingCspNotOverwritten` |
| Null application builder throws | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseSecurityHeaders_NullApplicationBuilder_Throws` |

`UseUserLogContext()` stamps the signed-in user's subject and email onto every log event written further down the pipeline. Tests log through a Serilog logger enriched from the log context and read the captured event.

| Scenario | File | Test Method |
|---|---|---|
| An authenticated user's subject and email reach events logged downstream | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseUserLogContext_AuthenticatedUser_AddsTheSubjectAndEmailToEveryEventLoggedDownstream` |
| An anonymous request adds neither property | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseUserLogContext_AnonymousRequest_AddsNoUserPropertiesToEventsLoggedDownstream` |
| Null application builder throws | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseUserLogContext_NullApplicationBuilder_Throws` |

`UseCallerTrace()` names the signed-in user on the request's trace.

| Scenario | File | Test Method |
|---|---|---|
| An authenticated user's id reaches the request's span | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseCallerTrace_AuthenticatedUser_NamesTheUserOnTheRequestTrace` |
| An anonymous request names no user | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseCallerTrace_AnonymousRequest_NamesNoUser` |
| Null application builder throws | `Extensions/ApplicationBuilderExtensionsTests.cs` | `UseCallerTrace_NullApplicationBuilder_Throws` |

### Telemetry Tests

Custom `Identity` meter counters (`Telemetry.cs`) are verified with `MeterListener`.

| Scenario | File | Test Method |
|---|---|---|
| `ConsentGranted` emits counter with value 1 | `TelemetryTests.cs` | `ConsentGranted_EmitsCounterWithValueOne` |
| `ConsentGranted` tags contain `client_id` | `TelemetryTests.cs` | `ConsentGranted_TagsContainClientId` |
| `ConsentGranted` tags contain `remember` | `TelemetryTests.cs` | `ConsentGranted_TagsContainRemember` |
| `ConsentGranted` tags contain `scope_count` | `TelemetryTests.cs` | `ConsentGranted_TagsContainScopeCount` |
| `ConsentGranted` empty scopes → `scope_count` = 0 | `TelemetryTests.cs` | `ConsentGranted_EmptyScopes_ScopeCountTagIsZero` |
| `ConsentGranted` does not emit denied counter | `TelemetryTests.cs` | `ConsentGranted_DoesNotEmitConsentDeniedCounter` |
| `ConsentDenied` emits counter with value 1 | `TelemetryTests.cs` | `ConsentDenied_EmitsCounterWithValueOne` |
| `ConsentDenied` tags contain `client_id` | `TelemetryTests.cs` | `ConsentDenied_TagsContainClientId` |
| `ConsentDenied` tags contain `scope_count` | `TelemetryTests.cs` | `ConsentDenied_TagsContainScopeCount` |
| `ConsentDenied` empty scopes → `scope_count` = 0 | `TelemetryTests.cs` | `ConsentDenied_EmptyScopes_ScopeCountTagIsZero` |
| `GrantsRevoked` emits counter with value 1 | `TelemetryTests.cs` | `GrantsRevoked_EmitsCounterWithValueOne` |
| `GrantsRevoked` tags contain `client_id` | `TelemetryTests.cs` | `GrantsRevoked_TagsContainClientId` |
| `GrantsRevoked` null `client_id` still emits | `TelemetryTests.cs` | `GrantsRevoked_NullClientId_EmitsCounterWithNullClientIdTag` |

**E2E and Integration test helpers:**
- `Infrastructure/TestClientHelper.cs` — seeds a minimal OIDC client (`RequireConsent=true`, `authorization_code` grant, `openid` scope) and identity resources into `ApplicationDbContext` for the consent and issued-grant scenarios
- `Infrastructure/IdentityHostFixture.cs` owns the `IdentityWebApplicationFactory` and provides `CreateConfirmedUserAsync()`, which creates a confirmed user **directly via `UserManager` (no browser flow)**. Use it in any test that needs a pre-existing authenticated user but does not test the registration UI; it is orders of magnitude faster than the browser-based registration flow. Always call `fixture.CreateConfirmedUserAsync()` rather than writing a local helper.
- `Infrastructure/PlaywrightFixture.cs` adds the Playwright browser and `NewPageAsync()`, which creates a new browser context + page configured with `BaseAddress`; it sets no timeout of its own
- `Identity.Tests.Integration/Infrastructure/AccountSession.cs` gives an Integration test an `HttpClient` against the host, signed in through the real login form when the test needs a session

---

## 17. Security Tests

The open-redirect scenarios in `Identity.Tests.E2E/SignIn/SignIn.feature` (`Category=E2E`): "A sign-in link that points at another site keeps the member on this site" and "A member who signs in from a protected page lands back on it".

These scenarios use Playwright to verify that all login paths reject attacker-controlled `returnUrl` values and never issue redirects to external hosts.

**Background:** Protocol-relative URLs such as `//evil.com` can bypass naïve external-URL checks because they start with `/` yet cause browsers to navigate to an external host. All login-path handlers in this app guard against this with an explicit `Url.IsLocalUrl(returnUrl)` check before calling `LocalRedirect` — falling back to `~/` for any URL that fails the check. `LocalRedirect` alone is not sufficient because its built-in `IsLocalUrl` guard may not reliably reject protocol-relative URLs in all .NET versions.

| Scenario | Test Method |
|---|---|
| Absolute external URL (`https://evil.com`) is blocked | `Login_WithAbsoluteReturnUrl_DoesNotRedirectExternally` |
| Protocol-relative URL (`//evil.com`) is blocked | `Login_WithProtocolRelativeReturnUrl_DoesNotRedirectExternally` |
| Valid local URL navigates to that page | `Login_WithValidLocalReturnUrl_Succeeds` |

**Limits, audit and machine tokens:**

| What is proved | File |
|---|---|
| Each caller has its own limit, credential requests have a lower one, and an IPv6 /64 counts as one caller | `Identity.Tests.Unit/RateLimiting/CallerRateLimitsTests.cs` |
| The running host answers `429` with a `Retry-After` over the limit, IdentityServer's endpoints included | `Identity.Tests.Integration/Security/CallerRateLimitTests.cs` |
| A caller at the limit is never refused, and a concurrent flood is held to it | `Identity.Tests.Integration/Security/CallerFloodTests.cs` |
| A client cannot carry claims under a user's claim names | `Identity.Tests.Unit/ClientImpersonationValidatorTests.cs` |
| Admin and account requests leave a span, a count and a security event | `Identity.Tests.Unit/Auditing/PrivilegedPageAuditTests.cs` |
| Every sign-in raises a security event naming the user and the method | `Identity.Tests.Unit/Auditing/SignInAuditTests.cs`, `Identity.Tests.Integration/AccessTests.cs` |
| Security events reach the log when the default level is `Warning`, and other information does not | `Identity.Tests.Unit/Logging/SecurityEventLogTests.cs` |
| Every token created leaves a span naming its id, client, user and lifetime, and never the token | `Identity.Tests.Unit/Auditing/AuditedTokenCreationTests.cs` |

**Pages covered by the fix (all use `Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : LocalRedirect("~/")`):**
- `Login.cshtml.cs` — password sign-in
- `LoginWith2fa.cshtml.cs` — TOTP sign-in
- `LoginWithRecoveryCode.cshtml.cs` — recovery code sign-in
- `ExternalLogin.cshtml.cs` — external provider callback + new-user confirmation

`Identity.Tests.Integration/Security/ConcurrentLockoutTests.cs` fires a generated multiple of the configured `MaxFailedAccessAttempts` as concurrent wrong-password posts and asserts that every response is either the login page re-rendered (`200`) or a redirect to `/Account/Lockout`: the server stays healthy and signs nobody in, which a `500` or a redirect anywhere else would fail. **It must not assert that the account ends up locked.** ASP.NET Core Identity saves the failure count under an optimistic-concurrency stamp, so concurrent posts collide and only some are counted. The CVE-2023-33170 fix in `SignInManager` ("Always return SignInResult.Failed if updating AccessFailedCount fails") makes every colliding attempt fail without revealing whether its password was right, so the attacker gains no guess from it; it does not make every collision count toward lockout.

---

## 18. Coverage Summary Matrix

```mermaid
quadrantChart
    title Test Coverage by Path Category
    x-axis Low Path Count --> High Path Count
    y-axis Unit Only --> Unit + E2E
    quadrant-1 Well Tested
    quadrant-2 Needs E2E
    quadrant-3 Needs More Tests
    quadrant-4 Has E2E Gap

    Login Flow: [0.75, 0.85]
    Registration Flow: [0.60, 0.80]
    Password Recovery: [0.55, 0.70]
    Two-Factor Auth: [0.70, 0.65]
    Passkeys WebAuthn: [0.65, 0.30]
    External Login: [0.65, 0.80]
    Account Management: [0.80, 0.60]
    Personal Data: [0.45, 0.55]
    Email Change: [0.55, 0.25]
    Services: [0.40, 0.35]
    Root Pages: [0.25, 0.15]
    Minimal APIs: [0.45, 0.40]
```

### Path → Test Coverage Table

| Route | GET Unit | POST Unit | E2E | Notes |
|---|---|---|---|---|
| `/Account/Register` | ✅ | ✅ | ✅ | |
| `/Account/RegisterConfirmation` | ✅ | — | ✅ | |
| `/Account/ConfirmEmail` | ✅ | — | ✅ | |
| `/Account/ConfirmEmailChange` | ✅ | — | ✅ | Via `AccountManagement.feature` |
| `/Account/ResendEmailConfirmation` | 🔵 | 🔵 | ✅ | Constructor only (unit); E2E via `ResendEmailConfirmation_NewLink_ConfirmsAccount` |
| `/Account/Login` | ✅ | ✅ | ✅ | |
| `/Account/LoginWith2fa` | ✅ | ✅ | ✅ | |
| `/Account/LoginWithRecoveryCode` | ✅ | ✅ | ✅ | |
| `/Account/Lockout` | 🔵 | — | ✅ | Constructor only |
| `/Account/Logout` | ✅ | ✅ | ✅ | GET shows prompt (authenticated) or signed-out page (unauthenticated); POST signs out and returns signed-out page; `[AllowAnonymous]` |
| `/Account/ForgotPassword` | 🔵 | ✅ | ✅ | |
| `/Account/ForgotPasswordConfirmation` | 🔵 | — | ✅ | Constructor only |
| `/Account/ResetPassword` | ✅ | ✅ | ✅ | |
| `/Account/ResetPasswordConfirmation` | 🔵 | — | ✅ | Constructor only |
| `/Account/ExternalLogin` | ✅ | ✅ | ✅ | `GoogleSignIn.feature` via `FakeGoogleSchemeProvider` (no live Google account needed) |
| `/Account/AccessDenied` | 🔵 | — | ❌ | Constructor only |
| `/Account/Manage/Index` | ✅ | ✅ | ✅ | Via `AccountManagement.feature` |
| `/Account/Manage/Email` | ✅ | ✅ | ✅ | Via `AccountManagement.feature` |
| `/Account/Manage/ChangePassword` | ✅ | ✅ | ✅ | |
| `/Account/Manage/SetPassword` | ✅ | ✅ | ❌ | |
| `/Account/Manage/TwoFactorAuthentication` | ✅ | — | ✅ | |
| `/Account/Manage/EnableAuthenticator` | ✅ | ✅ | ✅ | |
| `/Account/Manage/ShowRecoveryCodes` | ✅ | — | ✅ | |
| `/Account/Manage/GenerateRecoveryCodes` | ✅ | ✅ | ✅ | |
| `/Account/Manage/Disable2fa` | ✅ | ✅ | ✅ | Via `TwoFactor.feature` |
| `/Account/Manage/ResetAuthenticator` | ✅ | ✅ | ❌ | |
| `/Account/Manage/Passkeys` | ✅ | ⚠️ | ❌ | 3 tests Skipped |
| `/Account/Manage/RenamePasskey` | ✅ | ✅ | ❌ | |
| `/Account/Manage/ExternalLogins` | ✅ | ✅ | ✅ | `GoogleSignIn.feature` — link-to-existing-account flow |
| `/Account/Manage/PersonalData` | ✅ | — | ❌ | |
| `/Account/Manage/DownloadPersonalData` | ✅ | — | ❌ | |
| `/Account/Manage/DeletePersonalData` | ✅ | ✅ | ✅ | |
| `POST /Account/PasskeyCreationOptions` | — | ✅ | ❌ | Minimal API |
| `POST /Account/PasskeyRequestOptions` | — | ✅ | ❌ | Minimal API |
| `/Health` | ❌ | — | ❌ | Infrastructure endpoint |
| `/` | ❌ | — | ✅ | E2E only (`Home/Home.feature`). The anonymous/signed-in branch lives in the view, so `Index` has no seam a unit test can reach — the ❌ is a property of the design, not a gap someone forgot |
| `/Privacy` | 🔵 | — | ❌ | Constructor only |
| `/Error` | ✅ | — | ❌ | Integration: `ErrorPageTests` drives a dead sign-in request through the authorize callback |
| `/Account/Manage/Consent` | ✅ | ✅ | ✅ | Allow, Deny, no-scopes E2E flows |
| `/Account/Manage/Grants` | ✅ | ✅ | ✅ | Page loads for authenticated user |
| `/Account/Manage/Device` | ✅ | ✅ | ❌ | |
| `/Account/Manage/DeviceSuccess` | ✅ | — | ❌ | Constructor only |
| `/Ciba` | ✅ | — | ❌ | |
| `/Account/Manage/ServerSideSessions` | ✅ | ✅ | ✅ | Page loads after login |
| `/Redirect` | ✅ | — | ❌ | |
| `/Account/Manage/Diagnostics` | ✅ | — | ✅ | Claims table visible after login |

### Coverage Gaps

The following paths have no meaningful behavioral test coverage and are candidates for improvement:

| Gap | Impact | Suggested Test |
|---|---|---|
| WebAuthn browser ceremony (create + sign) | High — core passkey flow untestable | Skip-marked tests in `Pages/Account/Manage/PasskeysTests.cs` need completion |
| `POST /Account/PasskeyCreationOptions` — antiforgery rejection | Medium | Integration test with missing antiforgery header |
| `POST /Account/PasskeyRequestOptions` — antiforgery rejection | Medium | Integration test with missing antiforgery header |
| `GET /Health` | Low | Simple `WebApplicationFactory` integration test |
| `POST /Account/Manage/DownloadPersonalData` — download content | Low | Verify JSON shape and data presence |
| `GET /Account/ResendEmailConfirmation` + `POST` | Low | Unit tests for OnGet/OnPost page model handlers (E2E already covered) |

---

## 19. Load & Property-Based Tests

### Load Tests (`Identity.Tests.Load`)

```bash
# Debug is fine for local runs: no Angular build or other Release-only artifact involved.
ASPNETCORE_ENVIRONMENT=Development SqlConnectionStringBuilder__InitialCatalog=IdentityTest dotnet test --project Identity.Tests.Load --configuration Debug -- --filter-trait "Category=Load"
```

Load tests use `Parallel.ForEachAsync` + `HttpClient` (self-signed cert ignored) against the real Kestrel server started by `LoadFixture`, an `IdentityHostFixture` with no browser. They are excluded from normal CI runs and only execute on `workflow_dispatch`; the workflow has no `schedule`.

> **Test parallelism note:** the `xunit.runner.json` of every project that hosts the app sets `parallelizeTestCollections: false`. This is required because `IdentityHostFixture` initializes `WebApplicationFactory<Program>`, whose startup makes concurrent external calls. When many E2E tests run in parallel, thread pool saturation causes those async calls to time out and the factory throws "The entry point exited without ever building an IHost." Serializing collections eliminates the contention at the cost of a longer combined run. If you see this error, do not change the parallelism setting; diagnose the Azure credential or network path instead. `Identity.Tests.Unit` has no such constraint and runs with `parallelizeTestCollections: true` since Playwright/`WebApplicationFactory` left with the E2E split.

| Test | Endpoint | Requests × parallelism | Pass Criterion |
|---|---|---|---|
| `DiscoveryEndpoint_UnderConcurrentLoad_HasNegligibleFailures` | `/.well-known/openid-configuration` | `DiscoveryRequests` × `DiscoveryParallelism` | fail rate < `MaxFailRate` |
| `LoginPage_UnderConcurrentLoad_HasNegligibleFailures` | `/Account/Login` | `LoginRequests` × `LoginParallelism` | fail rate < `MaxLoginFailRate` |
| `JwksEndpoint_UnderConcurrentLoad_HasNegligibleFailures` | `/.well-known/openid-configuration/jwks` | `JwksRequests` × `JwksParallelism` | fail rate < `MaxFailRate` |
| `HealthEndpoint_UnderConcurrentLoad_AllSucceed` | `/health` | `HealthRequests` × `HealthParallelism` | 0 failures |

Every figure is a required key of the `LoadSettings` configuration section, read through the hosted app's `IConfiguration`: `Identity/appsettings.Development.json` locally, `LoadSettings__*` environment variables from repository variables in CI. `RequestScale` multiplies every profile's request count, capped at `MaxRequests`. The `workflow_dispatch` inputs override `RequestScale` and the two fail-rate ceilings for one run; left empty, the repository variable applies.

### Live limit check (`Identity.Tests.Load/limits.ts`)

[k6](https://grafana.com/docs/k6/latest/) checks the request limits on the deployed site after every deployment. It proves what the in-process tests cannot: that the limits in the App Service settings are the ones the running app applies. It reads both limits from those settings, so a changed setting needs no change here. The check's own settings (how many senders, when each scenario starts, the k6 thresholds) are in `limits.json` beside it, which the script opens from the full path in `SETTINGS_FILE`.

| Scenario | Request | Sent |
|---|---|---|
| `credentials` | `POST /connect/token` with an empty body | two windows' worth and one more |
| `requests` | `GET /.well-known/openid-configuration` | two windows' worth and one more, after the first scenario's window has closed |

A limit passes when at least one window's worth of requests is answered, at most two are (a fixed window can turn over once during the check), and every other request gets `429` with a `Retry-After`. The check signs in as nobody and sends no password. `record-limit-checks.sql` writes one row per limit to the `limit_checks` table, pass or fail, and the job then fails if either limit did.

A limit is counted per address, so anything else calling the site from the same address uses up places the check then misses. A GitHub runner has an address of its own. To run the check from a network where something else calls the site, such as an uptime monitor, set `OTHER_REQUESTS_PER_MINUTE` to how many requests a minute that is; unset, the check allows none.

### Property-Based Tests (`Identity.Tests.Unit/PropertyBased/`)

`[Trait("Category", "Unit")]` — run with the normal unit test suite.

| File | Focus |
|---|---|
| `PasswordHashingTests.cs` | Verifies `PasswordHasher<IdentityUser<Guid>>` round-trips any valid password (up to 72 bytes), rejects tampered hashes, and produces consistent results across instances |
| `InputSanitizationTests.cs` | Verifies Gravatar hash is lowercase hex for arbitrary email strings; verifies email sender passes through arbitrary subjects/bodies unchanged |

`PasswordHashingTests` builds its `PasswordHasher<IdentityUser<Guid>>` with `IterationCount = 1` instead of the ASP.NET Core Identity default (600,000): these tests verify the API contract (round-trip, uniqueness, wrong-password rejection), not the strength of the iteration count, and 600k iterations × ~100 CsCheck samples per test method would cost minutes of CPU time per run. `Identity.Tests.E2E`'s `IdentityWebApplicationFactory` makes the same iteration-count reduction for the same reason (avoiding a real per-login hashing cost across the whole E2E suite).

---

## 20. Mutation Testing (Stryker)

Stryker.NET is configured in `stryker-config.json` with `mutation-level: Advanced`. It mutates the whole `Identity` project, minus these exclusions:

| Excluded | Why |
|---|---|
| `obj/**/*.cs` | Build-generated sources; mutating generated code measures the generator, not this codebase |
| `Program.cs` | Top-level startup wiring, already excluded from coverage via `sonar.coverage.exclusions` |
| `SingleQueryClientStore.cs` | Its behavior is the SQL shape of one query (one command for a client and every collection), which only a real SQL Server shows; `SingleQueryClientStoreTests` (Integration) pins it, and a unit test over a fake provider could not fail |
**Nothing is excluded for being slow.** This is a shared authentication server that is deployed rarely, so a long mutation run costs far less than a defect reaching production. `Pages/Admin/` in particular is the configuration surface of the authorization server: redirect URI and post-logout redirect URI allow-lists, CORS origins, grant types, scopes, and client secrets. A mutant surviving there is the shape of an open redirect or a token-leak path, which makes it the highest-value code in the repo to mutate, not the most skippable.
**Pin the Stryker version: the score moves with it.** `dotnet-stryker` is pinned in the repo's `.config/dotnet-tools.json`, so the CI `mutation` job (`dotnet tool restore`) and the local gate run the same release. Two releases score identical code and config differently, so an unpinned install lets the gate's number move on someone else's release schedule, with no commit to blame. Bump the pin deliberately and re-derive the thresholds in the same change.

**Narrowing the scope trades away the highest-value mutants, so it stays whole.** Excluding `Pages/` cuts the run to a fraction of its time and lowers the score, because the page models are well covered by unit tests. Budget the CI `mutation` job from its own latest duration. Do **not** narrow it with a blanket `!Pages/**`: a mutant that fails to compile there (for example a Razor compiler analyzer the pinned Stryker cannot load) shows as a hang rather than an error, which is another reason the version is pinned.

**Leave `additional-timeout` unset.** Its unit is milliseconds and Stryker's default is 3000; each mutant's budget is `(initialTestRunTime + coveringTestsTime) * timeout-ratio + additional-timeout`. The MTP runner force-kills and restarts its test server after every timeout, and a cold server's first run needs that headroom, so a value written as if it were seconds (30) turns one slow start into a cascade in which unrelated mutants on both runners time out together and a failing mutant is scored `Timeout`, which counts as detected.

**`coverage-analysis` is `perTest`, never `all`.** Under `all` the MTP runner records every test as covering every covered mutant, so each mutant carries the whole unit suite in `coveredBy`, the JSON report outgrows the dashboard's 100 MB request limit, and the upload answers HTTP 413. `perTest` records only the tests that reach each mutant; the MTP runner supports it from dotnet-stryker 5.0.0.

**An upload failure fails the run.** The dashboard client logs `Failed to upload report to the dashboard` and still exits 0, so the CI step matches that line and fails on it; without the match, a report that never arrives looks like a green run.

**The dashboard accepts TLS 1.3 only.** .NET's `HttpClient` on Windows negotiates through Schannel, which has no TLS 1.3 on Windows Server 2019, so Stryker's dashboard reporter cannot upload from there. To run Stryker on such a machine, pass the config file's reporters minus `dashboard` on the command line (Stryker applies the command line after the config file, and a repeated `--reporter` replaces the file's list rather than adding to it) and upload `reports/mutation-report.json` yourself with a `PUT` to the dashboard's `/api/reports/<project>/<version>` carrying the `X-Api-Key` header, failing on any non-2xx answer. CI keeps the reporter, since its Ubuntu runner negotiates TLS 1.3.

Only the unit tests run under Stryker, because `test-projects` names `Identity.Tests.Unit` alone, so a mutant in code reachable solely through E2E will survive. That is a real signal about unit coverage, not a configuration flaw.

**Never add a `test-case-filter`.** Every test in that project is `Category=Unit`, so a filter selects nothing more, and under dotnet-stryker 5.0.0's MTP runner a filter is what strands a static-initializer mutant: its every-test run is aggregated against a filtered count that can never match the discovered total, the mutant stays `Pending`, and the dashboard refuses a report holding one (400, "Submitting pending reports to the completed reports endpoint is not allowed").

**Thresholds are 100 (high, low and break).** Every mutant is killed by a unit test or excluded in `mutate` with its reason in the table above; a `// Stryker disable` comment is a suppression the gate's comment catalog fails. A surviving or uncovered mutant fails the gate and CI.

**Do not reintroduce a filename allowlist in `mutate`; add an exclusion with a stated reason instead.** An allowlisted file that moves or is renamed drops out silently: Stryker mutates a smaller set, still reports a score, and the run stays green while covering less.

```bash
# Install the pinned version from the tool manifest
dotnet tool restore

# Run
dotnet stryker --config-file stryker-config.json
```

The CI `mutation` job runs on every push, on manual dispatch, and on pull requests raised from branches in this repository; fork PRs are skipped because they cannot read `STRYKER_DASHBOARD_API_KEY` and the `dashboard` reporter would fail. It runs in parallel with `build` and is not a deploy dependency, so a score dip turns the commit red without blocking the release. Reports are uploaded as the `stryker-report` artifact (HTML + JSON). The `Run Stryker mutation tests` step sets `working-directory: Identity`, so Stryker writes `StrykerOutput/` under `Identity/`, not the repo root, so the `Upload Stryker report` step's `path:` must read `Identity/StrykerOutput/**/*`. A repo-root-relative `StrykerOutput/**/*` matches nothing and uploads nothing without failing the job, the same working-directory mismatch as an E2E `--results-directory` that is relative to the wrong folder.

The `mutation` job does **not** depend on (`needs:`) the `build` job, and does not build first: Stryker builds `Identity.Tests.Unit.csproj` itself, in Debug, during its initial test run, so a prior Release build is discarded work and `needs: build` would buy nothing.

**Every job that restores Identity needs the `crgolden` GitHub Packages credential** (`NuGetPackageSourceCredentials_GitHub` from `PACKAGES_READ_TOKEN`), because `Identity` and every `Identity.Tests.*` project reference the `Shared` package from that feed. A job without it fails at restore with `NU1301 ... 401 (Unauthorized)`. `synthetic.yml` restores nothing and needs no such credential.

---

## 21. Admin UI Pages

All pages under `Identity/Pages/Admin/` are unit-tested. E2E journeys (`Category=E2E`) are the `Admin*` feature folders under `Identity.Tests.E2E/` and run as a signed-in administrator against the shared `PlaywrightFixture`.

`Identity.Tests.Integration/AccessTests.cs`'s unauthenticated-redirect assertions (`Admin_Unauthenticated_Redirects_To_Login`, `Manage_Unauthenticated_Redirects_To_Login`) compare the absolute path of the response's `Location` for exact equality against `PageRoutes.Login`, not with `Contains`: a substring check would also pass if the challenge ever landed on `/Identity/Account/Login` (the ASP.NET Core Identity scaffolded UI's own login route), silently masking a `.AddDefaultUI()` regression instead of catching it (see [ARCHITECTURE.md](ARCHITECTURE.md) for why `.AddDefaultUI()` must stay out of the `AddIdentity<...>()` chain).

The scenario "An administrator opens a client's settings for editing" exists because "A client's details offer editing and deleting" only checks that the Edit *button* is visible on the Details page and never renders Edit itself. Only rendering the page catches a binding that fails at request time, such as `asp-for` on a checkbox bound to a nullable `bool` (`Client.CoordinateLifetimeWithUserSession` is `bool?` on the Duende entity), which answers 500 on every request.

Secrets (on Clients and API Resources) are write-only once stored — the Edit form never redisplays a previously saved `Value`. The Secrets rows of the add-an-entry outlines assert the `Description`/`Type` that Details *does* echo back, never the raw `Value`.

### ID convention

Select by `id`, never by position or CSS class; an element rendered in a loop takes the loop index in its id. This is the admin-page id table:

| Element | `id` |
|---|---|
| Page `<h1>` | `page-heading` — carried by every page under `Identity/Pages/Admin/`, so no test reaches for `Locator("h1")` |
| The page's primary data table | `page-table` — one per page, including the two `Pages/Admin/Shared/_Details*Table.cshtml` partials |
| The page's primary list (`Users/Details/Roles`) | `page-list` |
| Nav link to Admin section | `admin-nav` |
| "New" / "Create" link on Index | `btn-create` |
| Submit button on Create | `create-submit` |
| Submit button on Delete | `delete-submit` |
| Submit button on Edit | `save-submit` |
| Per-row Details link | `details-{entityId}` |
| Per-row Edit link | `edit-{entityId}` |
| Per-row Delete link | `delete-{entityId}` |
| Details page Edit button | `btn-edit` |
| Details page Delete button | `btn-delete` |
| Collection sub-page nav links | `nav-{collection}` (e.g. `nav-claims`, `nav-scopes`) |
| Add row button (collection Edit) | `btn-add-row` (shared across all collections on a page — there is only ever one add button) |
| Collection row field (collection Edit) | `{field}-{index}` (e.g. `scope-0`, `claim-type-0`, `claim-value-0`, `secret-description-0`) — field name is collection-specific, not generic |
| Remove row button (collection Edit) | `{field}-remove-{index}` (e.g. `scope-remove-0`, `claim-remove-0`) — **not** a generic `btn-remove-{index}`; each collection's remove button is prefixed with that collection's own field id |

`page-heading`, `page-table` and `page-list` are page-scoped generic ids in the same family as `btn-edit` and `save-submit`: exactly one per page, so a test that has already navigated to a page names the element without naming its markup. A value that appears *inside* one of them is asserted with `ToContainTextAsync`/`ToHaveTextAsync` on the container — selection by id, text as the assertion — never with `GetByText`, which selects by copy. Where a single field is the subject rather than a collection, the field carries its own id (`user-phone-number`, `role-name`, `grant-client-id`, `idp-display-name`, `sp-display-name`) and the assertion is `ToHaveTextAsync`, which is stricter than a substring match over a whole table.

Reaching one specific row uses the **entity key**, resolved from the database first: `PlaywrightFixture.GetUserIdAsync`, `GetRoleIdAsync` and `GetPersistedGrantKeyAsync` exist for exactly that, and replace the `Locator("tr", new PageLocatorOptions { HasText = … }).Locator("[id^='details-']").First` shape. One case cannot use a `#id` selector: `PersistedGrant.Key` is Duende's Base64 SHA-256 handle and can contain `+`, `/` and `=`, which are not legal in a CSS `#` id selector — `AdminGrants/AdminGrantsSteps.cs` therefore selects `[id='details-{key}']`, the attribute form of the same id.

Collection row ids are index-based (`{index}` = the row's position in the bound list, 0-based) and come from a single server-rendered `@foreach` loop over `Enumerable.Range(0, count)`. Clicking "Add"/"Remove" posts to an `OnPostAddRowAsync`/`OnPostRemoveRowAsync` page handler that mutates the bound list and returns `Page()`, so the same loop renders both pre-existing and freshly added rows with no separate client-side templating step. The pattern uses no JavaScript, and none may be added: a client-side `<template>` clone depends on a script being served intact under load, which a server-only round trip does not. Every Add/Remove button carries an explicit `asp-route-id` rather than relying on the browser reusing the current URL, since after a round trip that URL still carries the previous `?handler=` query value.

### Unit test coverage

Every page under `Identity/Pages/Admin/` has unit tests. The 16 sections and their backing stores:

| Section | Interface |
|---|---|
| Clients | `IConfigurationDbContext` |
| API Resources | `IConfigurationDbContext` |
| API Scopes | `IConfigurationDbContext` |
| Identity Resources | `IConfigurationDbContext` |
| Identity Providers | `IConfigurationDbContext` |
| SAML Service Providers | `IConfigurationDbContext` |
| Persisted Grants | `IPersistedGrantDbContext` |
| Device Flow Codes | `IPersistedGrantDbContext` |
| Server-Side Sessions | `IPersistedGrantDbContext` |
| Keys | `IPersistedGrantDbContext` |
| Pushed Authorization Requests | `IPersistedGrantDbContext` |
| SAML Sign-In States | `IPersistedGrantDbContext` |
| SAML Logout Sessions | `IPersistedGrantDbContext` |
| SAML Logout Session Request Indices | `IPersistedGrantDbContext` |
| Users | `UserManager<IdentityUser<Guid>>` |
| Roles | `RoleManager<IdentityRole<Guid>>` |

### E2E test coverage

The admin area's E2E coverage is one feature per folder: `AdminArea/` (navigation, the landing page's cards, and a Scenario Outline following every section's card to its list), `AdminClients/` (client CRUD plus add/remove/change outlines over all 9 client collections), `AdminResources/` (API resources, API scopes and identity resources: CRUD plus their Scopes/Secrets/Properties/ClaimTypes outlines), `AdminProviders/` (identity and SAML service provider CRUD), `AdminGrants/` (Details/Delete for the one grant-store section with a realistic production path), and `AdminPeople/` (users and roles: details sub-pages, edit persistence, claim and role add/remove/change). The add/remove/change outlines share `AdminLists/`: one `ListEditor` per (owner, collection) and one set of steps. The unauthenticated and non-admin redirect checks assert only a URL, so they are Integration tests (`AccessTests.cs`), not journeys.

A handful of sections deliberately stay at an Index-loads-only assertion because no code path in this app can ever populate them, so fabricating rows would test something that can't happen in practice:
- **Server-Side Sessions** — `Program.cs`'s `.AddIdentityServer(...)` chain never calls `.AddServerSideSessions()`; the table has no writer.
- **SAML Sign-In States / SAML Logout Sessions / SAML Logout Session Request Indices** — this app's SAML endpoints are disabled (confirmed via the live Duende diagnostics dump).
- **Device Flow Codes / Pushed Authorization Requests** — no existing UI-driven flow produces a row, and building one is out of proportion to the value for a single test.

Current test infrastructure:
- `IdentityHostFixture.CreateAdminUserAsync()`: creates a confirmed user and assigns the `Admin` role
- `IdentityHostFixture.GetUserIdAsync(email)`, `GetRoleIdAsync(roleName)`, `GetPersistedGrantKeyAsync(clientId)`: entity-key lookups, so a test that means *this* row clicks `#details-{key}` instead of matching row text
- `IdentityHostFixture.SeedClientAsync(clientId)`, `SeedApiResourceAsync(name)`, `SeedApiScopeAsync(name)`, `SeedIdentityResourceAsync(name)`: find-or-create seed helpers via `IConfigurationDbContext`. `IdentityProvider`/`SamlServiceProvider` have no seed method since their scenarios are Create-driven (the UI Create flow itself produces the row).
- No per-test cleanup: none of the `Admin/*.cs` test classes have an `IAsyncLifetime`/`DisposeAsync`. Seeded config entities and test users are removed only by `IdentityHostFixture`'s database cleanup, which runs twice in every project that hosts the app, in `InitializeAsync` before the first test and in `DisposeAsync` after the last, locally and in CI alike, each time only after it confirms the connected catalog ends in the test suffix. The start-of-run pass is what keeps a crashed or killed run's rows, whose `DisposeAsync` never ran, out of the next run. Every test that mutates shared, by-name-looked-up state (the `Admin` role, the `Admin` user) creates its own uniquely `Guid`-suffixed row instead.

---

## 22. Playwright Reporting

`Identity.Tests.E2E` records Playwright diagnostics for every E2E browser context, then keeps them only when the xUnit test fails. Retained failure folders are written under:

```text
Identity.Tests.E2E/bin/<Configuration>/net11.0/TestResults/PlaywrightArtifacts/E2E/<test-name>/<context-id>/
```

Each retained folder contains:
- `screenshot.png`
- `trace.zip`
- Playwright `.webm` video files
- `browser-log.txt`
- `metadata.json`
- `failure.json`

CI uploads the retained failure artifacts as `identity-playwright-artifacts`, separately from the existing `test-results` TRX artifact.

GitHub Actions artifacts are the only reporting destination.

One workflow decision that is not obvious from reading the YAML:

- **`actions/checkout` sets `fetch-depth: 0` for SonarCloud, not for the build.** A shallow clone costs Sonar the history it uses to attribute issues to changesets and to compute new-code metrics.

### Downloading CI artifacts locally

Use `gh run download` from the repo root to pull failure artifacts for a specific run. Always download under a `<run-id>/<job-id>` subdirectory so successive runs don't collide:

```powershell
# Download Playwright failure artifacts
gh run download <run-id> --repo crgolden/Identity --name identity-playwright-artifacts --dir identity-playwright-artifacts/<run-id>/<job-id>

# Download TRX test results
gh run download <run-id> --repo crgolden/Identity --name test-results --dir test-results/<run-id>/<job-id>
```

The run ID and job ID appear in the GitHub Actions run URL and in `gh run view <run-id>` output.

`.gitignore` entries:
- `test-results/` — matches the `test-results` artifact download folder (and all subdirectories)
- `*-playwright-artifacts/` — matches any `<name>-playwright-artifacts` artifact download folder (and all subdirectories)

Do not add specific folder names to `.gitignore` for these artifacts; use the patterns above so they remain valid if the artifact name changes.

Do not run Git commands when implementing or verifying Playwright reporting changes.

---

## Local SonarCloud analysis

C# is analyzed only through the MSBuild scanner, `dotnet-sonarscanner` (`dotnet tool install --global dotnet-sonarscanner`): the standalone `sonar-scanner` CLI indexes C# files but publishes no issues, replacing the project's analysis with an empty one. Run from `Identity/`, in this order: `begin`, the build, the three coverage runs, `end`. `end` needs a Java 17 or later runtime in `JAVA_HOME`, process scope only; the `jre` folder of a SonarScanner CLI install is one. Unit coverage is OpenCover (branch-bearing, via `coverlet.console`, as the workflow's unit-test step runs it); E2E and Integration coverage stay VS Coverage XML, produced by the workflow's E2E and Integration steps run locally. SonarCloud unions every report.

```powershell
$env:SONAR_TOKEN = "<token>"
$env:JAVA_HOME = "<a Java 17+ runtime>"
dotnet-sonarscanner begin /k:"crgolden_Identity" /o:"crgolden" /d:sonar.token="$env:SONAR_TOKEN" `
  /d:sonar.host.url="https://sonarcloud.io" `
  /d:sonar.cs.opencover.reportsPaths="coverage.opencover.xml" `
  /d:sonar.cs.vscoveragexml.reportsPaths="coverage-e2e.xml,coverage-integration.xml" `
  /d:sonar.exclusions="**/bin/**,**/obj/**" `
  /d:sonar.coverage.exclusions="**/Program.cs,**/gate.ps1" `
  /d:sonar.qualitygate.wait=true /d:sonar.scanner.skipJreProvisioning=true
dotnet build --no-incremental --configuration Release
# the workflow's unit, E2E and Integration coverage steps: coverage.opencover.xml, coverage-e2e.xml, coverage-integration.xml
dotnet-sonarscanner end /d:sonar.token="$env:SONAR_TOKEN"
```

The `begin` arguments must stay byte-for-byte identical to the ones
`.github/workflows/main_crgolden-identity.yml` passes to `dotnet-sonarscanner begin`: they are the same
policy written twice, and a copy that drifts measures a different codebase from the one CI reports.

Required coverage files: `coverage.opencover.xml` (unit, OpenCover), `coverage-e2e.xml` (E2E, VS Coverage), `coverage-integration.xml` (Integration, VS Coverage). `gate.ps1` is excluded from coverage because it is the local gate script, not application code.

### When to build a truth table

The coverage **score is read from SonarCloud, never hand-maintained** here. Build a per-method truth table (one row per combination of the method's conditions, each mapped to the test that exercises it) only when SonarCloud flags a method with **cognitive complexity > 15 AND uncovered conditions > 0**: the table is escalation for the few complex methods, not a per-class deliverable.
