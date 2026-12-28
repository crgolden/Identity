using System.Diagnostics;
using Azure.Identity;
using Duende.IdentityServer;
using Duende.IdentityServer.Services;
using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using Google.Apis.Auth.AspNetCore3;
using Identity;
using Identity.Auditing;
using Identity.Avatar;
using Identity.CAPTCHA;
using Identity.Extensions;
using Identity.Logging;
using Identity.Pages;
using Identity.Pages.Account;
using Identity.Pages.Account.Manage;
using Identity.Pages.Admin;
using Identity.RateLimiting;
using Identity.SessionSecurity;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Options;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Filters;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    string googleClientId = builder.Configuration.GetRequired<string>(SettingKeys.GoogleClientId),
        googleClientSecret = builder.Configuration.GetRequired<string>(SettingKeys.GoogleClientSecret),
        reCAPTCHASiteKey = builder.Configuration.GetRequired<string>(SettingKeys.ReCAPTCHASiteKey),
        reCAPTCHASecretKey = builder.Configuration.GetRequired<string>(SettingKeys.ReCAPTCHASecretKey);
    var sqlConnectionStringBuilderSection = builder.Configuration.GetRequiredSection(nameof(SqlConnectionStringBuilder));
    var sqlConnectionStringBuilder = sqlConnectionStringBuilderSection.Get<SqlConnectionStringBuilder>() ?? throw new InvalidOperationException($"Invalid '{nameof(SqlConnectionStringBuilder)}' section.");
    var corsPolicySection = builder.Configuration.GetRequiredSection(nameof(CorsPolicy));
    var corsPolicy = corsPolicySection.Get<CorsPolicy>() ?? throw new InvalidOperationException($"Invalid '{nameof(CorsPolicy)}' section.");
    var recaptchaVerifyEndpoint = builder.Configuration.GetRequired<Uri>(SettingKeys.RecaptchaVerifyEndpoint);
    var recaptchaScriptEndpoint = builder.Configuration.GetRequired<Uri>(SettingKeys.RecaptchaScriptEndpoint);
    var accountEmailSettings = AccountEmailSettings.Read(builder.Configuration);
    var errorExplanations = builder.Configuration.GetRequiredSection(SettingKeys.ErrorExplanations).Get<ErrorExplanation[]>() ?? throw new InvalidOperationException("Invalid 'ErrorExplanations' section.");
    var adminSections = builder.Configuration.GetRequiredSection(SettingKeys.AdminSections).Get<AdminSection[]>() ?? throw new InvalidOperationException("Invalid 'AdminSections' section.");
    var manageSections = builder.Configuration.GetRequiredSection(SettingKeys.ManageSections).Get<ManageSection[]>() ?? throw new InvalidOperationException("Invalid 'ManageSections' section.");
    var authenticatorOptions = builder.Configuration.GetRequiredSection(nameof(AuthenticatorOptions)).Get<AuthenticatorOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(AuthenticatorOptions)}' section.");
    var consentOptions = builder.Configuration.GetRequiredSection(nameof(ConsentOptions)).Get<ConsentOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(ConsentOptions)}' section.");
    var telemetryOptions = builder.Configuration.GetRequiredSection(nameof(TelemetryOptions)).Get<TelemetryOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(TelemetryOptions)}' section.");

    var callerRateLimitOptionsSection = builder.Configuration.GetRequiredSection(nameof(CallerRateLimitOptions));
    var callerRateLimitOptions = new CallerRateLimitOptions(
        callerRateLimitOptionsSection.GetRequired<int>(nameof(CallerRateLimitOptions.RequestsPerMinute)),
        callerRateLimitOptionsSection.GetRequired<int>(nameof(CallerRateLimitOptions.CredentialRequestsPerMinute)));
    var sessionSecurityOptions = builder.Configuration.GetRequiredSection(nameof(SessionSecurityOptions)).Get<SessionSecurityOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(SessionSecurityOptions)}' section.");

    var passkeyOrigin = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.PasskeyOrigin));
    builder.Services.Configure<IdentityPasskeyOptions>(identityPasskeyOptions =>
        identityPasskeyOptions.ValidateOrigin = context =>
            ValueTask.FromResult(
                Uri.TryCreate(context.Origin, UriKind.Absolute, out var origin)
                && string.Equals(origin.Scheme, passkeyOrigin.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(origin.Host, passkeyOrigin.Host, StringComparison.OrdinalIgnoreCase)));

    if (builder.Environment.IsDevelopment())
    {
        builder.Services.AddDatabaseDeveloperPageExceptionFilter();
    }

    if (builder.Environment.IsProduction())
    {
        var defaultAzureCredentialOptionsSection = builder.Configuration.GetRequiredSection(nameof(DefaultAzureCredentialOptions));
        var defaultAzureCredentialOptions = defaultAzureCredentialOptionsSection.Get<DefaultAzureCredentialOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(DefaultAzureCredentialOptions)}' section.");
        var tokenCredential = new DefaultAzureCredential(defaultAzureCredentialOptions);
        Uri blobUri = builder.Configuration.GetRequired<Uri>(SettingKeys.BlobUri),
            dataProtectionKeyIdentifier = builder.Configuration.GetRequired<Uri>(SettingKeys.DataProtectionKeyIdentifier),
            elasticsearchNode = builder.Configuration.GetRequired<Uri>(SettingKeys.ElasticsearchNode);
        string applicationName = builder.Configuration.GetRequired<string>(SettingKeys.WebsiteSiteName),
            serviceBusNamespace = builder.Configuration.GetRequired<string>(SettingKeys.ServiceBusNamespace);
        var elasticsearchUsername = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchUsername);
        var elasticsearchPassword = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchPassword);
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options => options.Filter = context => !context.Request.Path.StartsWithSegments(PageRoutes.Health, StringComparison.OrdinalIgnoreCase));
        builder.Logging.AddOpenTelemetry(openTelemetryLoggerOptions =>
        {
            openTelemetryLoggerOptions.IncludeFormattedMessage = true;
            openTelemetryLoggerOptions.IncludeScopes = true;
        });
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider)
                .Enrich.WithProperty(nameof(IHostEnvironment.ApplicationName), applicationName)
                .Filter.ByExcluding(DuendeLicenseNotice.IsNoLicenseConfiguredNotice)
                .Filter.ByExcluding(DuendeAuthorizeNotice.IsRequestValidationNotice)
                .WriteTo.Elasticsearch(
                    [elasticsearchNode],
                    elasticsearchSinkOptions =>
                    {
                        elasticsearchSinkOptions.DataStream = new DataStreamName(HostingConstants.LogDataStreamType, HostingConstants.LogDataStreamDataset, nameof(Identity));
                        elasticsearchSinkOptions.BootstrapMethod = BootstrapMethod.Failure;
                        elasticsearchSinkOptions.TextFormatting.MapCustom = (ecsDocument, _) =>
                        {
                            ecsDocument.Service ??= new Elastic.CommonSchema.Service();
                            ecsDocument.Service.Name = applicationName;
                            return ecsDocument;
                        };
                    },
                    transportConfiguration =>
                    {
                        var header = new BasicAuthentication(elasticsearchUsername, elasticsearchPassword);
                        transportConfiguration.Authentication(header);
                    }))
            .AddOpenTelemetry()
            .ConfigureResource(resourceBuilder => resourceBuilder
                .AddService(applicationName, null, typeof(Program).Assembly.GetName().Version?.ToString() ?? HostingConstants.UnversionedAssembly)
                .AddAttributes(new Dictionary<string, object>
                {
                    [HostingConstants.DeploymentEnvironmentAttribute] = builder.Environment.EnvironmentName.ToLowerInvariant()
                }))
            .WithMetrics(meterProviderBuilder => meterProviderBuilder
                .AddMeter(Duende.IdentityServer.Telemetry.ServiceName)
                .AddMeter(Identity.Telemetry.SourceName)
                .AddMeter(HostingConstants.HostingMeterName)
                .AddMeter(HostingConstants.RateLimitingMeterName)
                .AddMeter(HostingConstants.AccountMeterName)
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .WithTracing(tracerProviderBuilder => tracerProviderBuilder
                .SetSampler(new AlwaysOnSampler())
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSource(Identity.Telemetry.SourceName)
                .AddSource(IdentityServerConstants.Tracing.Basic)
                .AddSource(IdentityServerConstants.Tracing.Cache)
                .AddSource(IdentityServerConstants.Tracing.Services)
                .AddSource(IdentityServerConstants.Tracing.Stores)
                .AddSource(IdentityServerConstants.Tracing.Validation)
                .AddEntityFrameworkCoreInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .Services
            .AddDataProtection()
            .SetApplicationName(applicationName)
            .PersistKeysToAzureBlobStorage(blobUri, tokenCredential)
            .ProtectKeysWithAzureKeyVault(dataProtectionKeyIdentifier, tokenCredential).Services
            .AddAzureClients(azureClientFactoryBuilder =>
            {
                azureClientFactoryBuilder.UseCredential(tokenCredential);
                azureClientFactoryBuilder.AddServiceBusClientWithNamespace(serviceBusNamespace).WithName(ServiceBusNames.ClientName);
            });
    }
    else
    {
        var serviceBusConnectionString = builder.Configuration.GetRequired<string>(ServiceBusNames.ConnectionStringSettingKey);
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider)
                .Filter.ByExcluding(Matching.FromSource(HostingConstants.DiagnosticsSummarySource)))
            .AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, HostingConstants.DataProtectionKeysFolder))).Services
            .AddAzureClients(azureClientFactoryBuilder =>
            {
                azureClientFactoryBuilder.AddServiceBusClient(serviceBusConnectionString).WithName(ServiceBusNames.ClientName);
            });
    }

    builder.Services
        .AddDbContextPool<ApplicationDbContext>(dbContextOptionsBuilder => dbContextOptionsBuilder
            .UseSqlServer(sqlConnectionStringBuilder.ConnectionString, sqlServerDbContextOptionsBuilder =>
            {
                var querySplittingBehavior = builder.Configuration.GetValue<QuerySplittingBehavior?>(nameof(QuerySplittingBehavior));
                if (querySplittingBehavior.HasValue)
                {
                    sqlServerDbContextOptionsBuilder.UseQuerySplittingBehavior(querySplittingBehavior.Value);
                }
            })
            .ConfigureWarnings(warningsConfigurationBuilder => warningsConfigurationBuilder.Throw(RelationalEventId.MultipleCollectionIncludeWarning)))
        .AddIdentity<IdentityUser<Guid>, IdentityRole<Guid>>(identityOptions =>
        {
            identityOptions.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            identityOptions.SignIn.RequireConfirmedAccount = true;
        })
        .AddDefaultTokenProviders()
        .AddEntityFrameworkStores<ApplicationDbContext>().Services
        .AddIdentityServer(identityServerOptions =>
        {
            identityServerOptions.Events.RaiseErrorEvents = true;
            identityServerOptions.Events.RaiseInformationEvents = true;
            identityServerOptions.Events.RaiseFailureEvents = true;
            identityServerOptions.Events.RaiseSuccessEvents = true;
            identityServerOptions.UserInteraction.ConsentUrl = PageRoutes.Consent;
            identityServerOptions.UserInteraction.ErrorUrl = PageRoutes.Error;
            identityServerOptions.UserInteraction.LoginUrl = PageRoutes.Login;
            identityServerOptions.UserInteraction.LogoutUrl = PageRoutes.Logout;
        })
        .AddAspNetIdentity<IdentityUser<Guid>>()
        .AddProfileService<AvatarProfileService>()
        .AddClientConfigurationValidator<ClientImpersonationValidator>()
        .AddLicenseSummary()
        .AddEntityFrameworkConfigurationStore<ApplicationDbContext>(configurationStoreOptions =>
        {
            configurationStoreOptions.EnablePooling = true;
        })
        .AddClientStore<SingleQueryClientStore>()
        .AddEntityFrameworkOperationalStore<ApplicationDbContext>(operationalStoreOptions =>
        {
            operationalStoreOptions.EnablePooling = true;
        }).Services
        .AddTransient<DefaultTokenCreationService>()
        .AddTransient<ITokenCreationService>(serviceProvider => new AuditedTokenCreation(
            serviceProvider.GetRequiredService<DefaultTokenCreationService>(),
            serviceProvider.GetRequiredService<Identity.Telemetry>()))
        .ConfigureApplicationCookie(cookieOptions => cookieOptions.Events.OnSignedIn = SignInAudit.RaiseSignedIn)
        .Configure<SecurityStampValidatorOptions>(securityStampOptions => securityStampOptions.ValidationInterval = sessionSecurityOptions.SecurityStampCheckInterval)
        .AddAuthentication()
        .AddGoogleOpenIdConnect(
            GoogleOpenIdConnectDefaults.AuthenticationScheme,
            nameof(Google),
            openIdConnectOptions =>
            {
                openIdConnectOptions.SignInScheme = IdentityConstants.ExternalScheme;
                openIdConnectOptions.ClientId = googleClientId;
                openIdConnectOptions.ClientSecret = googleClientSecret;
                openIdConnectOptions.SkipUnrecognizedRequests = true;
            }).Services
        .AddScoped<IAvatarService, GravatarService>()
        .Configure<ReCAPTCHAOptions>(recaptchaOptions =>
        {
            recaptchaOptions.SiteKey = reCAPTCHASiteKey;
            recaptchaOptions.SecretKey = reCAPTCHASecretKey;
            recaptchaOptions.VerifyEndpoint = recaptchaVerifyEndpoint;
            recaptchaOptions.ScriptEndpoint = recaptchaScriptEndpoint;
        })
        .AddSingleton(accountEmailSettings)
        .AddSingleton(Options.Create<IReadOnlyList<ErrorExplanation>>(errorExplanations))
        .AddSingleton(Options.Create<IReadOnlyList<AdminSection>>(adminSections))
        .AddSingleton(Options.Create<IReadOnlyList<ManageSection>>(manageSections))
        .AddSingleton(Options.Create(authenticatorOptions))
        .AddSingleton(Options.Create(consentOptions))
        .AddSingleton(Options.Create(telemetryOptions))
        .AddSingleton<Identity.Telemetry>()
        .AddHttpClient<ICAPTCHAService, ReCAPTCHAService>().Services
        .AddRateLimiter(rateLimiterOptions =>
        {
            rateLimiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiterOptions.OnRejected = CallerRateLimits.TellCallerWhenToRetry;
            rateLimiterOptions.GlobalLimiter = CallerRateLimits.CreateGlobalLimiter(callerRateLimitOptions);
            rateLimiterOptions.AddPolicy(AvatarEndpoints.RateLimiterPolicyName, context => CallerRateLimits.PerCaller(context, AvatarEndpoints.RateLimiterPermitLimit));
            rateLimiterOptions.AddPolicy(PasskeyEndpoints.RateLimiterPolicyName, context => CallerRateLimits.PerCaller(context, PasskeyEndpoints.RateLimiterPermitLimit));
        })
        .AddCors()
        .Configure<ForwardedHeadersOptions>(forwardedHeadersOptions =>
        {
            forwardedHeadersOptions.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            forwardedHeadersOptions.KnownIPNetworks.Clear();
            forwardedHeadersOptions.KnownProxies.Clear();
        })
        .AddAuthorization(authorizationOptions =>
        {
            authorizationOptions.AddPolicy(
                AuthorizationNames.AdminPolicy, policy => policy.RequireRole(AuthorizationNames.AdminRole));
        })
        .AddRazorPages(razorPagesOptions =>
        {
            razorPagesOptions.Conventions.AuthorizeFolder(
                AuthorizationNames.AdminFolder, AuthorizationNames.AdminPolicy);
            razorPagesOptions.Conventions.AuthorizeFolder(
                AuthorizationNames.ManageFolder);
            razorPagesOptions.Conventions.AddFolderApplicationModelConvention(
                AuthorizationNames.AdminFolder, page => page.Filters.Add(new ServiceFilterAttribute<PrivilegedPageAudit>()));
            razorPagesOptions.Conventions.AddFolderApplicationModelConvention(
                AuthorizationNames.ManageFolder, page => page.Filters.Add(new ServiceFilterAttribute<PrivilegedPageAudit>()));
        }).Services
        .AddTransient<PrivilegedPageAudit>()
        .AddProblemDetails()
        .AddHealthChecks()
        .AddDbContextCheck<ApplicationDbContext>();

    var webApplication = builder.Build();
    webApplication
        .UseForwardedHeaders()
        .UseSerilogRequestLogging(requestLoggingOptions =>
        {
            requestLoggingOptions.GetLevel = RequestLogLevel.Of;
            requestLoggingOptions.EnrichDiagnosticContext = (diagnosticContext, _) =>
            {
                if (Activity.Current is null)
                {
                    return;
                }

                diagnosticContext.Set(nameof(Activity.TraceId), Activity.Current.TraceId.ToString());
                diagnosticContext.Set(nameof(Activity.SpanId), Activity.Current.SpanId.ToString());
            };
        });

    webApplication.UseSecurityHeaders();

    if (webApplication.Environment.IsDevelopment())
    {
        webApplication.UseDeveloperExceptionPage();
    }
    else
    {
        webApplication
            .UseExceptionHandler(exceptionHandlerApp => exceptionHandlerApp.Run(context => context.HandleException()))
            .UseHsts();
    }

    webApplication
        .UseHttpsRedirection()
        .UseRouting()
        .UseRateLimiter()
        .UseIdentityServer()
        .UseCors(corsPolicyBuilder =>
        {
            corsPolicyBuilder.WithOrigins(corsPolicy.Origins.ToArray());
        })
        .UseCallerTrace()
        .UseAuthorization()
        .UseUserLogContext();
    webApplication.MapAdditionalIdentityEndpoints();
    webApplication.MapAvatarEndpoint();
    webApplication.MapHealthChecks(PageRoutes.Health).DisableHttpMetrics();
    webApplication.MapStaticAssets();
    webApplication.MapRazorPages().WithStaticAssets().RequireAuthorization();
    await webApplication.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, HostingConstants.TerminatedUnexpectedly);
}
finally
{
    await Log.CloseAndFlushAsync();
}
