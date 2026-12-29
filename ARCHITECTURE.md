# Architecture

## Bird's-eye view

This application is a standalone **OpenID Connect Identity Provider** (IdP). Client applications redirect users here to authenticate, and this app issues tokens that clients use to verify identity. It does not host any application logic beyond authentication and account management.

Built on:
- **Duende IdentityServer 8** — authorization server (OIDC/OAuth2 token issuance)
- **ASP.NET Core Identity** — user store, password hashing, 2FA, passkeys
- **SQL Server** — persistence via EF Core (`ApplicationDbContext`)

---

## Codemap

| Path | What it does |
|---|---|
| `Identity/` | The ASP.NET Core 10 web app: `Program.cs` (composition and the middleware pipeline), `ApplicationDbContext`, `SingleQueryClientStore`, `Telemetry` |
| `Identity/Pages/Account/` | Sign-in, registration, password recovery, two-factor, passkeys, external login, and account management under `Manage/` |
| `Identity/Pages/Admin/` | The admin UI over the IdentityServer configuration and operational stores, users and roles |
| `Identity/Pages/` (root) | Home, error, privacy, redirect and CIBA pages, and the shared collection-page base classes |
| `Identity/Avatar/`, `Identity/CAPTCHA/` | The `/avatar/{sub}` endpoint and Gravatar URL construction; reCAPTCHA verification |
| `Identity/Extensions/`, `Identity/Logging/` | Configuration, middleware and endpoint extensions; the Duende license-notice log filter |
| `Identity/wwwroot/` | Static assets: the vendored client libraries and this app's scripts |
| `Identity.Data/` | SQL Server Database Project (SSDT): the authoritative schema, built to a `.dacpac` |
| `Identity.Tests.Unit/` | Unit and property-based tests |
| `Identity.Tests.E2E/` | Browser journeys as Gherkin features, the shared host fixture, and the synthetic walker |
| `Identity.Tests.Integration/` | Endpoint and service tests over `HttpClient`, no browser |
| `Identity.Tests.Load/` | Throughput and failure-rate tests, run on demand |

## Invariants

- **Every Razor Page requires authentication** unless it opts out with `[AllowAnonymous]`, and `.AddDefaultUI()` is never
  called (see URL & Routing Conventions).
- **`Program.cs` branches once, on `IsProduction()`**, and everything Azure- and telemetry-shaped lives inside it;
  passkey origin validation and the `Events.Raise*` flags are registered outside it, in every environment.
- **The schema comes from `Identity.Data/`, never from EF Core migrations**, and the database deploys before the app.
- **A configuration-store row is addressed by name, never by `Id`**, because ids differ between environments.
- **No view carries an inline script or style**, which is what keeps the Content Security Policy strict.
- **reCAPTCHA fails closed and has no test-only branch**; scheduled walkers sign in by passkey instead.

---

## URL & Routing Conventions

All Razor Pages require authentication by default (`MapRazorPages().RequireAuthorization()`). Pages that must be reachable before login explicitly opt out with `[AllowAnonymous]`.

`.AddDefaultUI()` is deliberately **not** called on the `AddIdentity<...>()` chain in `Program.cs` — this app has its own complete, branded replacement for the entire scaffolded Identity UI page set (everything under `Pages/Account/*` below, including `Manage/*`). Calling `.AddDefaultUI()` would register a second, unstyled `/Identity/Account/*` route tree and — because it also unconditionally repoints the `ApplicationScheme` cookie's `LoginPath`/`LogoutPath`/`AccessDeniedPath` to those scaffolded pages — silently hijack every framework-driven auth challenge and access-denied redirect away from the branded pages below. Framework-driven redirects (an unauthenticated hit on a protected page, or an authenticated-but-unauthorized hit on `/Admin/**`) land on this app's own `/Account/Login` and `/Account/AccessDenied` precisely because `CookieAuthenticationOptions`'s built-in defaults already match this app's page routes — no `ConfigureApplicationCookie()` override needed, as long as `.AddDefaultUI()` stays out of the chain.

### Tier 1 — Root: public, non-account pages

Pages here are informational or handle system-level errors. They carry no user context and are always `[AllowAnonymous]`.

| URL | Purpose |
|---|---|
| `/` | Home / landing page |
| `/Privacy` | Privacy policy |
| `/Error` | Error display (also the IdentityServer `ErrorUrl`). For a protocol error it explains the error code in plain words from the `ErrorExplanations` list in `appsettings.json` and offers "Continue to {client}" when the failed request names an enabled client: the client's `ClientUri`, else the origin of its redirect URIs when they all share one origin. A user who signed in on a stale tab therefore lands on "Your sign-in request expired" with one click back into the application, already signed in. The reference shown is the failed request's trace (`ErrorMessage.ActivityId`), not the error page's own. |

### Tier 2 — `/Account`: unauthenticated account flows

Everything a user does before they are logged in. All pages are `[AllowAnonymous]`.

**Registration & email confirmation**

| URL | Purpose |
|---|---|
| `/Account/Register` | Email + password registration |
| `/Account/RegisterConfirmation` | Post-registration instructions page |
| `/Account/ConfirmEmail` | Processes the email confirmation token |
| `/Account/ResendEmailConfirmation` | Resend confirmation link |
| `/Account/ConfirmEmailChange` | Processes an email-change confirmation token |

**Login**

| URL | Purpose |
|---|---|
| `/Account/Login` | Primary login: local credentials, Google OIDC button, passkey button |
| `/Account/LoginWith2fa` | TOTP second-factor step |
| `/Account/LoginWithRecoveryCode` | Recovery-code fallback for locked-out 2FA |
| `/Account/ExternalLogin` | Callback handler for external providers (Google) |
| `/Account/Lockout` | Displayed when the account is locked |
| `/Account/AccessDenied` | Displayed when an authenticated user lacks permission |
| `/Account/Logout` | Signs the user out (also the IdentityServer `LogoutUrl`) |

**Password recovery**

| URL | Purpose |
|---|---|
| `/Account/ForgotPassword` | Initiates the password-reset email |
| `/Account/ForgotPasswordConfirmation` | Confirms the reset email was sent |
| `/Account/ResetPassword` | Accepts the reset token and new password |
| `/Account/ResetPasswordConfirmation` | Confirms reset success |

**Minimal API endpoints (passkey WebAuthn, also under `/Account`)**

| Method + URL | Purpose |
|---|---|
| `POST /Account/PasskeyCreationOptions` | Returns WebAuthn credential-creation options JSON (antiforgery required; authenticated) |
| `POST /Account/PasskeyRequestOptions` | Returns WebAuthn assertion-request options JSON (antiforgery required; `?username=` optional) |

These are registered as minimal API endpoints in `EndpointRouteBuilderExtensions.cs`, not as Razor Pages.

### Tier 3 — `/Account/Manage`: authenticated account management

All pages here require an active session. There is no `[Authorize]` attribute on each page individually — global `RequireAuthorization()` applies, and none of these pages opt out.

**Profile & credentials**

| URL | Purpose |
|---|---|
| `/Account/Manage` | Dashboard: avatar, username, phone number |
| `/Account/Manage/Email` | Change or confirm a new email address |
| `/Account/Manage/ChangePassword` | Change password (when one exists) |
| `/Account/Manage/SetPassword` | Set a password for the first time (external-login users) |
| `/Account/Manage/ExternalLogins` | Link or unlink Google (or other) external login providers |

**Two-factor authentication (TOTP)**

| URL | Purpose |
|---|---|
| `/Account/Manage/TwoFactorAuthentication` | 2FA overview and status |
| `/Account/Manage/EnableAuthenticator` | QR-code setup for an authenticator app |
| `/Account/Manage/Disable2fa` | Remove TOTP 2FA |
| `/Account/Manage/ResetAuthenticator` | Invalidate the current TOTP secret and start over |
| `/Account/Manage/GenerateRecoveryCodes` | Generate a fresh set of one-time recovery codes |
| `/Account/Manage/ShowRecoveryCodes` | Display newly generated recovery codes |

**Passkeys (WebAuthn)**

| URL | Purpose |
|---|---|
| `/Account/Manage/Passkeys` | List, add, and delete passkeys |
| `/Account/Manage/RenamePasskey` | Rename an existing passkey |

**Personal data (GDPR)**

| URL | Purpose |
|---|---|
| `/Account/Manage/PersonalData` | Overview page linking to download and delete |
| `/Account/Manage/DownloadPersonalData` | Export all stored personal data as JSON |
| `/Account/Manage/DeletePersonalData` | Irreversibly delete the account and all its data |

### Tier 4 — `/Admin`: role-gated admin UI

All pages under `/Admin` require the `"Admin"` role. Authorization is applied at the folder level via `AuthorizeFolder("/Admin", "Admin")` — no per-page `[Authorize]` attribute. Non-admin users receive 403.

| Section | URL prefix | Backing interface | Notes |
|---|---|---|---|
| Landing | `/Admin` | — | Card grid linking to all sections |
| Clients | `/Admin/Clients` | `IConfigurationDbContext` | 9 collection sub-properties |
| API Resources | `/Admin/ApiResources` | `IConfigurationDbContext` | 4 collection sub-properties |
| API Scopes | `/Admin/ApiScopes` | `IConfigurationDbContext` | 2 collection sub-properties |
| Identity Resources | `/Admin/IdentityResources` | `IConfigurationDbContext` | 2 collection sub-properties |
| Identity Providers | `/Admin/IdentityProviders` | `IConfigurationDbContext` | Flat edit (dynamic OIDC providers) |
| SAML Service Providers | `/Admin/SamlServiceProviders` | `IConfigurationDbContext` | Flat edit — see SAML note below |
| Persisted Grants | `/Admin/PersistedGrants` | `IPersistedGrantDbContext` | View + delete only |
| Device Flow Codes | `/Admin/DeviceFlowCodes` | `IPersistedGrantDbContext` | View + delete only |
| Server-Side Sessions | `/Admin/ServerSideSessions` | `IPersistedGrantDbContext` | View + delete only |
| Keys | `/Admin/Keys` | `IPersistedGrantDbContext` | Read-only |
| Pushed Authorization Requests | `/Admin/PushedAuthorizationRequests` | `IPersistedGrantDbContext` | View + delete only |
| SAML Sign-In States | `/Admin/SamlSigninStates` | `IPersistedGrantDbContext` | View + delete only |
| SAML Logout Sessions | `/Admin/SamlLogoutSessions` | `IPersistedGrantDbContext` | View + delete only |
| SAML Logout Request Indices | `/Admin/SamlLogoutSessionRequestIndices` | `IPersistedGrantDbContext` | Read-only |
| Users | `/Admin/Users` | `UserManager<IdentityUser<Guid>>` | Claims, Roles, Logins, Passkeys sub-pages |
| Roles | `/Admin/Roles` | `RoleManager<IdentityRole<Guid>>` | Claims, Users sub-pages |

#### SAML is storage and administration only

**Identity does not serve the SAML protocol.** It is not a SAML identity provider, and no application signs in through it that way.

The four SAML entity types ship with `Duende.IdentityServer.EntityFramework`, so their tables exist in the schema and the admin UI can read and write them. The protocol handler is a separate licensed Duende plugin that is not referenced by `Identity.csproj` and not registered in `Program.cs`. Nothing consumes these rows at runtime.

The admin pages are therefore inert configuration editors. Records created there have no effect. Standing up SAML would mean adding the plugin package, registering it, and exposing its endpoints — none of which is in place.

### IdentityServer flow pages

These pages participate in the OAuth2/OIDC protocol flows. They use `[Authorize]` or `[AllowAnonymous]` explicitly. Security headers are applied globally by middleware, not per page — see [Security headers](#security-headers).

| URL | Auth | Purpose |
|---|---|---|
| `/Account/Manage/Consent` | `[Authorize]` | OAuth2 scope approval — allow/deny, optional remember |
| `/Account/Manage/Grants` | `[Authorize]` | View and revoke previously granted client permissions |
| `/Account/Manage/Device` | `[Authorize]` | Device authorization flow — user code entry + scope consent |
| `/Account/Manage/DeviceSuccess` | `[AllowAnonymous]` | Device flow success confirmation |
| `/Ciba` | `[AllowAnonymous]` | CIBA backchannel login request display |
| `/Account/Manage/ServerSideSessions` | `[Authorize]` | View and revoke active server-side sessions |
| `/Account/Manage/Diagnostics` | `[Authorize]` | Current user claims/tokens (loopback only, development nav link) |
| `/Redirect` | `[AllowAnonymous]` | Intermediate loading page for native-client protocol redirects |

### Infrastructure endpoints

| URL | Mechanism | Purpose |
|---|---|---|
| `/health` | `MapHealthChecks` | `ApplicationDbContext` connectivity check; HTTP metrics disabled |
| Static files | `MapStaticAssets` | CSS, JS, images |

---

## Authentication Flows

### Local username/password

1. User visits `/Account/Login`, submits email and password.
2. `SignInManager.PasswordSignInAsync` validates credentials.
3. If 2FA is enabled, redirect to `/Account/LoginWith2fa` (TOTP) or `/Account/LoginWithRecoveryCode`.
4. On success, IdentityServer issues the appropriate token and redirects back to the client.

Email confirmation is required (`RequireConfirmedAccount = true`). Unconfirmed users are redirected to `/Account/RegisterConfirmation`.

### Google OpenID Connect

1. User clicks the Google button on `/Account/Login`.
2. ASP.NET Core redirects to Google, using `GoogleOpenIdConnectDefaults.AuthenticationScheme` with `SignInScheme = IdentityConstants.ExternalScheme`. `AddGoogleOpenIdConnect` (`Google.Apis.Auth.AspNetCore3`) requests scopes `openid email profile` by default.
3. Google redirects back to `/Account/ExternalLogin`. The returned `ClaimsPrincipal` carries these claims (verified live against a real Google account):

   | Claim type | Example value |
   |---|---|
   | `ClaimTypes.NameIdentifier` (`.../identity/claims/nameidentifier`) | Google's numeric `sub` |
   | `ClaimTypes.Email` (`.../identity/claims/emailaddress`) | the account's primary email |
   | `email_verified` | `true` |
   | `name` | full display name |
   | `picture` | avatar URL |
   | `ClaimTypes.GivenName` (`.../identity/claims/givenname`) | first name |
   | `ClaimTypes.Surname` (`.../identity/claims/surname`) | last name |

4. Because the email claim is always present and verified for Google, `ExternalLogin.OnGetCallbackAsync` never shows an editable email field for this provider — it acts immediately:
   - **An Identity account already exists with that email** — registration is refused. `ErrorMessage` tells the user to log in to the existing account and link the provider from `/Account/Manage/ExternalLogins` instead. This prevents a second, disconnected account from being created for someone who forgot they already registered, and prevents a client-editable form field from being used to claim an email that isn't the caller's.
   - **No account exists** — a new `IdentityUser<Guid>` is created with the Google email as both username and email; no user interaction beyond the initial Google consent screen is required. If the `email_verified` claim is `true`, `EmailConfirmed` is set on the new user at creation time — Google already verified the address, so the app does not also send its own confirmation-token email or gate sign-in behind `/Account/RegisterConfirmation` (`RequireConfirmedAccount`) for that user.
   - The editable-email confirmation page (`Input.Email` + `OnPostConfirmationAsync`) is retained only as a fallback for a hypothetical external provider that doesn't supply an email claim at all; it applies the same existing-account check before creating a user.
5. On both the new-account path and the existing-account link path (`ExternalLoginsModel.OnGetLinkLoginCallbackAsync`), the provider's claims are added to the Identity user via `UserManagerExtensions.AddMissingClaimsAsync` — but only for claim types the user doesn't already have (existing claim values, e.g. ones an admin edited via `/Admin/Users/Edit/Claims`, are never overwritten), and **excluding `ClaimTypes.NameIdentifier`**. That claim type is what `UserClaimsPrincipalFactory` uses for the user's own ID on every principal it builds (added before, and never deduplicated against, stored `AspNetUserClaims` rows) — persisting Google's `sub` under the same type would give the user two colliding claims of that type. The provider's subject identifier already has a correct home: `AspNetUserLogins.ProviderKey`, populated by `AddLoginAsync`.

### Passkeys / WebAuthn

Registration (during account management):
1. The Passkeys page (`/Account/Manage/Passkeys`) calls `POST /Account/PasskeyCreationOptions` to retrieve WebAuthn creation options.
2. The browser prompts the user for a hardware authenticator or platform authenticator.
3. The credential is stored via `UserManager`.

Login:
1. The login page calls `POST /Account/PasskeyRequestOptions` (with optional `?username=` hint) to retrieve assertion options.
2. The browser performs the WebAuthn assertion.
3. `SignInManager` verifies and signs in the user.

Both endpoints validate antiforgery tokens.

**Origin validation is configured in every environment, and Production is the one that most needs it.**
`ValidateOrigin` compares the authenticator's reported origin against the required `PasskeyOrigin`
setting, matching scheme and host and ignoring port. While that registration sat in the non-Production
branch, Production fell back to the framework's request-relative default, which behind App Service's TLS
termination rejected the site's own origin — every registration failed with *"The authenticator response
had an invalid origin"*, and the deployed `PasskeyOrigin` app setting was never read at all. No test
caught it because the E2E suite never runs as Production, so the environment that was broken was the only
one never exercised. Treat any environment-conditional registration in `Program.cs` as suspect for the
same reason.

#### Four browser quirks `wwwroot/js/passkey-submit.js` exists to absorb

The `<passkey-submit>` custom element does more than call `navigator.credentials`; each of the following is a
workaround for a real browser or password-manager defect, and none of them is obvious from the code alone.

- **Chrome's `PublicKeyCredential.toJSON()` emits standard base64 (`+`, `/`) for binary fields** — `rawId`,
  `attestationObject` and friends — where the WebAuthn JSON mapping specifies base64url (`-`, `_`). The
  serialized credential is therefore re-alphabetized before it is posted, or ASP.NET Core Identity rejects it.
- **Chrome's `toJSON()` omits `clientExtensionResults` when the object is empty**, while ASP.NET Core Identity
  requires the property to be present. The element re-adds it as `{}`.
- **Some password managers do not implement `PublicKeyCredential.prototype.toJSON` correctly**, so
  `JSON.stringify(credential)` throws a `TypeError`
  ([1Password report](https://www.1password.community/discussions/1password/typeerror-illegal-invocation-in-chrome-browser/47399)).
  Only `TypeError` is caught; the element then builds the JSON field by field. Any other error still propagates.
- **A failure during conditional mediation is not user-initiated**, so it is logged to the console and swallowed
  rather than surfaced as a form error — the user never asked for that prompt and has nothing to act on. A
  user-initiated attempt reports its error through the form's `Error` field. `AbortError` is a deliberate
  cancellation on either path and returns silently.

### TOTP two-factor authentication

- Users enable TOTP via `/Account/Manage/EnableAuthenticator`, which displays a QR code (rendered client-side via `davidshimjs-qrcodejs`).
- At login, if 2FA is active, the user is redirected to `/Account/LoginWith2fa`. `LoginWith2fa.OnGetAsync` calls `GetTwoFactorAuthenticationUserAsync()` to confirm the caller already passed the username/password step; a null result means the page was reached directly rather than via that redirect, and throws.
- Recovery codes (generated at `/Account/Manage/GenerateRecoveryCodes`) are the fallback path.

---

## Data Layer

### Single DbContext, three interfaces

`ApplicationDbContext` implements:

| Interface | Tables managed |
|---|---|
| `IdentityDbContext<IdentityUser<Guid>, IdentityRole<Guid>, Guid, …>` | `AspNetUsers`, `AspNetRoles`, `AspNetUserRoles`, `AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserTokens`, `AspNetRoleClaims`, `AspNetUserPasskeys` |
| `IConfigurationDbContext` | `Clients` (+ child tables), `IdentityResources`, `ApiResources`, `ApiScopes`, `IdentityProviders`, `ClientCorsOrigins` |
| `IPersistedGrantDbContext` | `PersistedGrants`, `DeviceFlowCodes`, `Keys`, `ServerSideSessions`, `PushedAuthorizationRequests` |

The identity key type is `Guid` throughout. `IdentitySchemaVersions.Version3` enables the passkey table (`AspNetUserPasskeys`).

### Schema management

EF Core migrations are not used. The `Identity.Data/` SQL Server Database Project is the authoritative schema source. Changes are applied by building to a `.dacpac` and publishing with `SqlPackage`.

- **Development:** apply changes directly to the local SQL Server instance.
- **Production/CI:** the CI pipeline deploys the `.dacpac` before deploying the application.

### Client/resource *rows* are configuration data, not schema — and they drift

Clients, API scopes and identity resources live in `Clients`, `ApiScopes` and `IdentityResources`, added by
SQL or through the admin UI. Their ids are identity columns, so the same row carries a different id in each
environment: **write a configuration-store edit as a join on `Name`/`Type`, never on an `Id`**, and read an
inserted id back rather than assuming it. `Program.cs` calls `AddEntityFrameworkConfigurationStore` with no
`AddConfigurationStoreCache`, so such a change is live on the next request with no restart.

### A claim only reaches a browser if it is on an *identity* resource

`ApiScopeClaims` put a claim in the **access token**; `IdentityResourceClaims` put it in the **ID token
and userinfo**. A BFF builds its client-visible session from the latter two, so an access-token-only claim
is invisible to the browser no matter how correct the authorization is.

**Prefer the access token over a new identity resource.** Adding a scope to a client's authorize request is a
one-way door: if a client deploys requesting a scope the provider has not granted it, **sign-in fails for every
user**, so the grant has to land in every environment first. A BFF that needs an API-scope claim in the browser
can instead decode the access token it already holds at its callback and copy an allowlist of claims into its
session, with no change here and no new scope.

Reach for a dedicated identity resource only when a claim genuinely must ride the ID token, and even then
**never hang it off `profile`**, which every client requests, so a claim placed there is handed to all of them.
`profile` carries only its fourteen standard OIDC claims. Server-side enforcement does not depend
on any of this: a resource server authorizes from the access token, and anything a browser reads is a UI
affordance.

---

## Boundaries

| Service | Purpose | Registration |
|---|---|---|
| **Azure Service Bus** | Transactional email (confirmation, password reset) | Pages inject `IAzureClientFactory<ServiceBusClient>`; call `CreateClient("crgolden")` then `CreateSender("email")` per send; namespace from the `ServiceBusNamespace` configuration value (production) or a connection string (non-production) — not a Key Vault secret |
| **Gravatar** | User avatar images via SHA-256 email hash | `IAvatarService` → `GravatarService` (scoped). **No outbound call and no credential** — see below |
| **Google APIs** | External OpenID Connect login | `AddGoogleOpenIdConnect`; Client ID/Secret from Key Vault |
| **Google reCAPTCHA v3** | Bot scoring on sign-in and registration | `ICAPTCHAService` → `ReCAPTCHAService` (typed `HttpClient`); site/secret keys from Key Vault, verification endpoint from `ReCAPTCHAVerifyEndpoint` config |
| **Azure Key Vault** | Runtime secrets (DB credentials, API keys, OAuth secrets) | No SDK calls at app startup — `crgolden-identity`'s App Service settings hold `@Microsoft.KeyVault(SecretUri=...)` references that the platform resolves into `IConfiguration` before the app starts; `Program.cs` reads them via `IConfiguration.GetRequired<T>` (`Identity.Extensions`) like any other config value |
| **Azure Blob Storage** | Data Protection key persistence | `PersistKeysToAzureBlobStorage` |
| **Azure Key Vault** | Data Protection key encryption | `ProtectKeysWithAzureKeyVault` |

### Gravatar is resolved by construction, not by a call

`GravatarService` builds `https://gravatar.com/avatar/{sha256}?s=2048&d=identicon` and returns it. The
avatar *image* endpoint is public and unauthenticated — Gravatar documents it as usable straight from an
`img` tag — so the URL is a pure function of the email address and there is nothing to look up.

Two consequences worth knowing before changing this:

- **`d=identicon` means every user has an avatar.** Gravatar decides at image-fetch time: the real avatar
  when the address has one, a deterministic generated image when it does not. There is no
  "this address has no Gravatar" case for a caller to branch on and no 404 path to handle.
- **The hash input must be trimmed and lower-cased *before* hashing**, per Gravatar's documented
  algorithm. Registration stores `UserName` as the raw typed string, so without normalization a
  mixed-case or space-padded address hashes to a digest Gravatar has never seen and the user silently
  has no avatar. (The lower-casing applied to the resulting hex is a separate, unrelated step:
  `Convert.ToHexString` emits upper-case.)

Gravatar publishes no stability, versioning or deprecation statement for this scheme. The derivation is
therefore confined to `GravatarService.HashIdentifier` and one URL template, so a change moves one method.

### A stored `picture` claim only outranks the computed URL when it is *not* ours

Precedence is "a stored `picture` claim wins", because that claim is how an external photo (Google's,
via `AddMissingClaimsAsync`) reaches a token. A stored claim can also hold a Gravatar URL in an older shape
(`https://0.gravatar.com/avatar/{hash}`, with no `?s=2048` and no `?d=identicon`), and honoring it would
deny that user the generated-identicon fallback, the 2048px size and the normalized hash.

`IAvatarService.IsOwnComputedUrl` handles it: the provider recognizes its own URLs, and a stored claim
matching them is ignored and recomputed. It lives on the interface rather than in the two call sites
because the shape of a computed URL is the provider's own knowledge, and both `AvatarProfileService` and
`AvatarEndpoints` must apply the identical rule. `AvatarProfileService` additionally *removes* the stale
claim before adding the fresh one — otherwise the token carries two `picture` claims rather than a
replaced one.

This is self-healing and needs no data migration. Host matching is exact-or-subdomain (`gravatar.com`, `*.gravatar.com`), never
`Contains` — `notgravatar.com` is a covered negative case, since a substring test would hand an attacker
a way to have their URL silently discarded.

Duende's automatic key management persists rotated IdentityServer signing keys to the `Keys` table via
`AddEntityFrameworkOperationalStore`, protected through the same Data Protection key ring configured above. The two
lifetimes must match: a signing key written under one key ring is permanently undecryptable once that
ring is gone. In production this holds by construction (both are durable — Azure Blob Storage + Key
Vault). Non-production persists the key ring to a local, gitignored `.dataprotection-keys/` folder next
to the app for the same reason: an ephemeral key ring would orphan every signing key across a restart, which
shows as one `CryptographicException` per orphaned row at startup.

### Azure credential strategy

No Azure credential is constructed outside Production. `DefaultAzureCredential` and the `DefaultAzureCredentialOptions` section it binds are read only inside `Program.cs`'s `IsProduction()` branch, which is also the only branch that needs one — Data Protection's blob and Key Vault clients and the Service Bus client. Development and CI reach Service Bus by connection string and keep Data Protection keys on disk, so neither has an Azure dependency to authenticate.

`appsettings.Production.json` excludes every interactive and developer-tool credential in the chain, leaving Managed Identity (`ExcludeManagedIdentityCredential` is overridden to `false` as an App Service setting).

---

## Cross-cutting concerns

### Observability

#### Structured logging — Serilog

- Bootstrap logger writes to console before the host is built.
- After build, a full Serilog pipeline is configured:
  - **Production:** Elasticsearch sink to data stream `logs-app-Identity` (ECS format, basic auth, `BootstrapMethod.Failure` so a missing node does not crash startup) + OpenTelemetry sink.
  - **Non-production:** console sink only; Duende's `IdentityServer.Diagnostics.Summary` source filtered out.

#### Distributed tracing and metrics — OpenTelemetry → Grafana Alloy

`AddOtlpExporter()` (pointed at `AlloyEndpoint`) exports all signals. Additional sources subscribed:

**Meters:**
- `Duende.IdentityServer` — built-in token issuance, introspection, secret validation
- `Identity` — custom UI counters (see below)
- `Microsoft.AspNetCore.Identity` — every account created, changed or deleted and every sign-in, whichever page did it, external sign-in included
- ASP.NET Core, HTTP client, .NET runtime instrumentation

**Trace sources:**
- `IdentityServerConstants.Tracing.Basic/.Cache/.Services/.Stores/.Validation`
- ASP.NET Core instrumentation (health-check requests filtered out via `/health` path check)
- HTTP client instrumentation
- Console exporter in Development

#### Custom `Identity` meter

Defined in `Telemetry.cs`, meter name `"Identity"`:

| Counter | Tags | Emitted from |
|---|---|---|
| `identity.consent.granted` | `client_id`, `remember` (bool), `scope_count` | `/Account/Manage/Consent` on allow |
| `identity.consent.denied` | `client_id`, `scope_count` | `/Account/Manage/Consent` on deny |
| `identity.grants.revoked` | `client_id` | `/Account/Manage/Grants` on revoke |
| `identity.exceptions` | `exception.type` | Global exception handler (`HttpContextExtensions.HandleException`) |
| `identity.login.password_signins` | `succeeded`, `locked_out` | `/Account/Login` on a password attempt |
| `identity.admin.requests` | `page`, `method`, `client_address`, `succeeded`, `synthetic` | `PrivilegedPageAudit` on every authorized `/Admin` request |
| `identity.account.requests` | `page`, `method`, `succeeded` | `PrivilegedPageAudit` on every authorized `/Account/Manage` request |

#### Caller and token traces

`UseCallerTrace()` puts the signed-in user's id on each request's span as `enduser.id`. It runs before authorization, so a refused request names its user too.

`AuditedTokenCreation` wraps Duende's token creation and leaves an `identity.token_created` span for every token: `enduser.id`, `oauth.client.id`, `oauth.token.id` (the `jti`), `oauth.token.type`, `oauth.scopes` and `oauth.token.lifetime_seconds`. The token itself is never recorded. An API that puts `oauth.token.id` on its own spans lets one search follow a token from its creation to each use.

#### Privileged page audit

`Auditing/PrivilegedPageAudit.cs` is a page filter on the `/Admin` and `/Account/Manage` folders. Each request it sees writes one `identity.privileged_page` span naming the user, the caller's address, the page, the method, the handler, the route values and the outcome, and adds one to the matching counter. The filter runs after authorization, so a refused request is not counted. `synthetic` comes from the User-Agent, which any caller can send: it labels traffic and proves nothing about who sent it.

#### Security event log

Duende raises an event for each token issued or refused and each client refused, with the client, the caller's address and, for a token, the user, and shows only the last four characters of a token. The consent, device and grants pages raise its events for what a user allows, denies or revokes. `SignInAudit` raises one for every sign-in, whichever page did it, from the application cookie's `OnSignedIn`. It also fires when a page refreshes the cookie after an account change. It records the user's id and never the email. `PrivilegedPageAudit` raises a `PrivilegedPageEvent` through the same service for every request it sees. Duende writes them all to the log at `Information`, under the category `Duende.IdentityServer.Events.DefaultEventService`. `appsettings.json` keeps `Duende.IdentityServer.Events` at `Information`, so they reach Elasticsearch even where the default level is `Warning`. Traces expire within days; this log is the long-lived record of who did what.

### Security

#### Request limits

`RateLimiting/CallerRateLimits.cs` limits every caller on every path, by IPv4 address or IPv6 /64. `CallerRateLimitOptions` holds two per-minute limits: one for all requests, and a lower one for credential requests, which are anything under `/connect/` and any POST under `/Account/`. Both are required: production reads them from App Service settings, a local run from `appsettings.Development.json`, and the app does not start without them. A caller over a limit gets `429` with a `Retry-After` in seconds. `UseRateLimiter()` runs before `UseIdentityServer()`, because IdentityServer answers its own endpoints and a later limiter would never see them.

The limits contain one caller. They do not stop a flood spread over many addresses, which has to be stopped in front of the app.

#### Ending other sessions

`SessionSecurityOptions.SecurityStampCheckInterval` sets how soon a changed password or security stamp ends every other session of that account.

#### Client claims

`ClientImpersonationValidator` refuses any client that carries claims whose prefix is not IdentityServer's default `client_`. Without the prefix, a client's own claims reach an API under the same names as a user's, so a machine token could carry `churches.mod` or `curator.admin`.

#### Security headers

`UseSecurityHeaders()` (`Extensions/ApplicationBuilderExtensions.cs`) is registered as the first middleware in `Program.cs`, so it covers every page. Headers are written from a `Response.OnStarting` callback and only when the response content type is `text/html`.

| Header | Value |
|---|---|
| `X-Content-Type-Options` | `nosniff` |
| `X-Frame-Options` | `DENY` |
| `Referrer-Policy` | `no-referrer` |
| `Content-Security-Policy` | `default-src 'self'; script-src 'self' https://www.google.com https://www.gstatic.com; style-src 'self'; img-src 'self' data: https:; connect-src 'self' https://www.google.com; frame-src https://www.google.com; object-src 'none'; frame-ancestors 'none'; base-uri 'self';` (only if not already set) |

`X-Frame-Options` is `DENY` rather than `SAMEORIGIN` so it agrees with `frame-ancestors 'none'` instead of contradicting it.

The headers are global rather than a per-page filter because any page left without them is framable, and on the credential-entry page of an identity provider that is a clickjacking exposure.

**The `text/html` gate is load-bearing.** `X-Frame-Options: DENY` on `/connect/authorize` would break any client that renews tokens through a hidden iframe. Those responses are redirects rather than HTML, so they never receive the header. The `ContainsKey` guard on CSP serves the same purpose for Duende, which sets its own policy on some of its responses.

Every library is served from `wwwroot`, so no CDN hosts appear in `script-src` or `style-src`. The remaining allowances exist for reCAPTCHA on `Login` and `Register`, which loads from `www.google.com` and `www.gstatic.com` and renders its badge in a `www.google.com` frame. `img-src` permits arbitrary HTTPS origins because the consent and device pages render client logos from URLs supplied by client configuration.

**No inline scripts or inline styles remain in any view.** That is what allows the policy to stay strict without a nonce or `'unsafe-inline'`. Where a page needs server data in JavaScript it passes it through `data-` attributes — `Login` and `Register` carry the reCAPTCHA site key and action on the hidden token input, consumed by `wwwroot/js/recaptcha.js`; `Redirect` carries its target on `<body data-redirect-uri>`, consumed by `wwwroot/js/redirect.js`. Sizing that would otherwise want an inline `style` uses an HTML attribute instead (`height="32"` on client logos), since `style-src 'self'` blocks style attributes.

#### No import map

`_Layout.cshtml` deliberately does not carry a `<script type="importmap">` element. When present, the MVC tag helper fills it at render time with a fingerprint and integrity map covering every static asset — roughly half the HTML of a page like `/Account/Login`, inline and therefore never cached. Nothing consumes it: the app has no ES modules and no `type="module"` scripts.

Fingerprinted URLs for ordinary `<script src>` and `<link href>` come from the static asset manifest server-side and do not depend on the import map.

Restore the element if ES modules are ever introduced — bare and relative module specifiers will not resolve to fingerprinted files without it.

#### Bot protection — reCAPTCHA v3

`Login` and `Register` are the only pages that score requests. Both render the site key into the page, collect a token client-side, and pass it to `ICAPTCHAService.VerifyAsync` on POST, which returns a `CAPTCHAVerdict`. Scoring is unconditional — no email address skips verification. A score below `ScoreThreshold` (`0.5`, compile-time — deliberately not configuration-bound) fails the request with the generic message "Request could not be verified." — deliberately non-specific, so a bot cannot tell a low score apart from a bad password. The passkey login path never scores; it carries no password to stuff.

The internal score lookup returns `0` — a guaranteed failure — whenever the token is blank, the secret key is unset, the verification call returns a non-success status, or Google reports `success: false`. Verification therefore fails closed: a misconfigured or unreachable reCAPTCHA blocks sign-in and registration rather than silently allowing everything through.

**There is no test-only branch in this service, and that is the point.** `VerifyAsync(token, ct)` fetches a score and compares it to the threshold; that is the whole method. An email-based exemption would be a captcha-free credential-stuffing surface, and a marker header or test allowlist would be production code existing to make tests pass, in the one service that owns authentication.

Scheduled synthetic traffic signs in with a **passkey** instead. `Login.cshtml.cs` evaluates the passkey branch *before* the CAPTCHA call, so the walkers use a real production authentication path rather than an exemption — nothing is bypassed, and no configuration distinguishes them. The only trace they leave here is observational: `identity.login.passkey_signins` carries a `synthetic` tag derived from the `crgolden-synthetic/1.0` User-Agent suffix, which no authorization decision reads.

One consequence worth stating: a Google outage or a bad site key blocks password sign-in for everyone. The passkey path is the escape hatch, which is why the admin account keeps a registered passkey.

The CSP's `script-src` includes `https://www.google.com https://www.gstatic.com` specifically so `Login` and `Register` can load reCAPTCHA; the frame it renders comes from `www.google.com` too, matched by `frame-src`.

Both pages load `https://www.google.com/recaptcha/api.js?render=<site key>` eagerly (not deferred to form interaction) with the `async` attribute, so it never blocks HTML parsing. That script auto-renders Google's invisible-widget `<iframe>` as soon as it runs — `render=<site key>` requires this, there is no way to get the v3-style `execute(siteKey, { action })` call to work without it. That iframe is what `window.onload` waits on, and per MDN, `load` waits for iframes and for async scripts alike — the `async` attribute changes when/how the browser fetches and executes the script, not whether `load` waits for it. The anchor iframe takes as long as the `anchor-ms=20000&execute-ms=30000` budget Google's own script requests, so `window.onload` (and anything gated on it, e.g. a favicon fetch) can fire tens of seconds after the page is styled and interactive; that is Google-side latency inherent to eager invisible-widget initialization, not a defect in this app. Loading the script on first interaction instead would move the same cost to the moment a user starts filling the form, which is worse.

#### Antiforgery

Both passkey minimal API endpoints call `IAntiforgery.ValidateRequestAsync` before processing. The Razor Pages framework handles antiforgery validation for all form submissions automatically.

#### CORS

Allowed origins are read from the `CorsPolicy:Origins` configuration array (supplied via User Secrets or environment variables). Applied via `UseCors` in the middleware pipeline.

### Dependency Injection & Middleware

#### Service registration order (`Program.cs`)

1. User Secrets (Development only); in production, Key Vault-referenced App Service settings are already resolved into
   configuration before the app starts, so `Program.cs` makes no Key Vault secrets call
2. OpenTelemetry (metrics + tracing) → Grafana Alloy (OTLP)
3. Serilog
4. SQL connection string configuration → `DbContextPool<ApplicationDbContext>`
5. ASP.NET Identity (`IdentityUser<Guid>`, `IdentityRole<Guid>`) + EF stores
6. IdentityServer (configuration store + operational store + ASP.NET Identity integration)
7. Google OpenID Connect external authentication
8. Azure Service Bus (`ServiceBusClient` + named `ServiceBusSender` "email")
9. Avatar URL construction (`IAvatarService` → `GravatarService`) and the Duende `IProfileService` (`AvatarProfileService`) that issues the `picture` claim — no HTTP client, no API key
10. Razor Pages
11. CORS
12. Health checks (DbContext check)
13. Data Protection (Azure Blob + Key Vault)
14. Problem Details (`AddProblemDetails`) — enables `IProblemDetailsService` used by the global exception handler
15. Database developer page exception filter (Development only)
16. Passkey origin validator — registered in **every** environment, from the required `PasskeyOrigin` setting

#### Middleware pipeline order

```
UseSerilogRequestLogging
→ UseExceptionHandler(lambda: HandleException) / UseDeveloperExceptionPage
→ UseHsts (production)
→ UseHttpsRedirection
→ UseRouting
→ UseIdentityServer          ← registers the OIDC/OAuth2 protocol middleware
→ UseCors
→ UseAuthorization
→ MapAdditionalIdentityEndpoints   (passkey minimal API)
→ MapHealthChecks("/health")
→ MapStaticAssets
→ MapRazorPages.RequireAuthorization
```

`UseIdentityServer` must come after `UseRouting` and before `UseAuthorization`. It encompasses `UseAuthentication`.

---

## CI/CD Pipeline

Defined in `.github/workflows/main_crgolden-identity.yml`. Triggers: push to `main`, pull request events, and manual dispatch. There is no schedule; the only scheduled workflow is the synthetic walker below.

Every job runs on `ubuntu-latest` with `pwsh` as the default shell. A browser on a Windows Server runner pays for `playwright install --with-deps` adding the Server-Media-Foundation feature on every run, which Ubuntu does not need.

### Build job (`ubuntu-latest`)

1. Set up Java 21 (SonarCloud scanner), .NET 11, Node.js (for `@crgolden/modules`'s `publish-bdd-results`); restore the NuGet cache and the local tools.
2. Begin SonarCloud scan.
3. `dotnet build --no-incremental --configuration Release -warnaserror`: builds all projects including the `.dacpac`. Except on a pull request, package the walker from that build.
4. ReSharper `jb inspectcode`; any result fails the job.
5. Run unit tests under `coverlet` (OpenCover); write `coverage.opencover.xml`.
6. Deploy the `.dacpac` to the E2E test database with `SqlPackage`, using the SQL login in the workflow's secrets. The build job performs no Azure login.
7. Run E2E tests (`ASPNETCORE_ENVIRONMENT=CI`) under `dotnet-coverage`; write `coverage-e2e.xml`; assert the run executed at least its floor; publish the scenario results.
8. Run integration tests under `dotnet-coverage`; write `coverage-integration.xml`.
9. On `workflow_dispatch` only, run the load tests.
10. Publish web app (`-r win-x86 --self-contained false`) and upload it with the `.dacpac` and the test results.
11. End SonarCloud scan (reads the three coverage files), then fail on any open Sonar issue.

The database, E2E, integration and SonarCloud steps are skipped for Dependabot (`if: github.actor != 'dependabot[bot]'`), so a dependency bump is verified by unit tests alone. The publish and artifact-upload steps carry no such condition, but they follow the test steps, so a failing test skips them and the whole deploy job with them.

### Deploy job (`ubuntu-latest`, after build, on every event except a pull request)

1. Azure OIDC login.
2. Deploy `.dacpac` to production SQL Server via `SqlPackage`.
3. Deploy web app to Azure App Service (`crgolden-identity`, Production slot).

The database is always deployed before the application to ensure schema readiness on startup.

### Synthetic walker (`ubuntu-latest`, scheduled, separate workflow)

`synthetic.yml` downloads the walker the deploy workflow published (`walker.tar.gz` on the `walker` release) and runs its `Category=Walker` suite against the deployed site (`WALKER_BASE_URL` → `WalkerBaseUrl`), signing in by passkey as a member account and then as an admin, then uploads the TRX and Playwright artifacts. It is never a merge gate. It runs twice daily on `schedule`, plus `workflow_dispatch` with optional seed and step-budget inputs, under `concurrency: synthetic-walker`.

**A walk never restores, builds or audits a package.** It answers one question, whether the deployed app works, so a new package advisory or a feed outage cannot fail it. The build job packages the walker straight after compiling it, before any test writes a result beside it, and `publish-walker` puts that package on the release once the deploy has succeeded, so the walker always comes from the commit that is running. The publish job shares the walk's concurrency group, so a walk never downloads a half-replaced file. The release and its asset are public, like the source.

### Publish walker job (`ubuntu-latest`, after deploy)

Uploads the build job's `walker.tar.gz` to the `walker` release, replacing the previous one, and records the deployed commit in the release notes. It creates the release when there is none.

### Live limit job (`ubuntu-latest`, after deploy)

Waits for `/health`, reads both caller limits from the App Service settings and runs k6 over each one, then records the result. It fails when the deployed app does not hold a caller to its limit. How the check judges a limit: [TESTING.md § Live limit check](TESTING.md#live-limit-check-identitytestsloadlimitsts).

### Mutation job (`ubuntu-latest`)

Builds the solution and runs Stryker.NET (`stryker-config.json`), uploading the report as the `stryker-report` artifact. It runs on every push and on pull requests from this repository; a fork's pull request and a Dependabot run skip it.

### Environment differences

`Program.cs` branches once, on `IsProduction()`. Everything Azure- and telemetry-shaped sits inside that branch, so Development and CI differ from each other only in where configuration comes from and which database they reach.

| Setting | Development | CI | Production |
|---|---|---|---|
| Azure credentials | none constructed | none constructed | `DefaultAzureCredential`, with every interactive and developer-tool credential excluded |
| Config source | User Secrets + `appsettings.Development.json` | Environment variables (no `appsettings.CI.json`) | App Service settings, several of them Key Vault references |
| Serilog | Console (`Information`) | Console, from configuration | Elasticsearch data stream (`BootstrapMethod.Failure`) + OpenTelemetry |
| Data Protection | local `.dataprotection-keys` directory | local directory | Azure Blob key ring, keys wrapped by Key Vault |
| Service Bus | connection string | connection string | namespace + Managed Identity |
| Passkey origin | `https://localhost:7261` | the Kestrel origin | the deployed site |
| DB | `(localdb)\MSSQLLocalDB`, integrated security | `DB_SERVER` / `DB_NAME_E2E`, SQL login | SQL login from Key Vault |

`IdentityPasskeyOptions.ValidateOrigin` and all four `Events.Raise*` flags are registered unconditionally, so they behave identically in every environment.
