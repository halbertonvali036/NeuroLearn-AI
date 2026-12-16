using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.OpenApi;
using NeuroLearn.API;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args.Where(arg => arg is not ("--migrate" or "--seed-development" or "--provision-superadmin" or "--set-admin-password" or "--seed-demo")).ToArray());
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
var connection = builder.Configuration.GetConnectionString("Main");
if (string.IsNullOrWhiteSpace(connection))
    throw new InvalidOperationException("Set ConnectionStrings__Main to a PostgreSQL connection string.");
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ??
    (builder.Environment.IsDevelopment() ? ["http://localhost:5173", "http://127.0.0.1:5173"] : []);
if (origins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var url) || url.GetLeftPart(UriPartial.Authority) != origin ||
    !string.IsNullOrEmpty(url.UserInfo) || (url.Scheme != "https" && !(builder.Environment.IsDevelopment() && url.IsLoopback && url.Scheme == "http"))))
    throw new InvalidOperationException("Configure exact HTTPS CORS origins, or loopback HTTP origins in development.");
var secureCookie = !builder.Environment.IsDevelopment() || !builder.Configuration.GetValue<bool>("Auth:AllowInsecureLoopbackCookie");
var crossSite = builder.Configuration.GetValue<bool>("Auth:CrossSiteCookies");
if (crossSite && !secureCookie) throw new InvalidOperationException("Cross-site cookies require HTTPS.");
builder.Services.AddSingleton(new SessionCookies(secureCookie, crossSite ? SameSiteMode.None : SameSiteMode.Strict, origins.ToHashSet(StringComparer.OrdinalIgnoreCase)));
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.WithOrigins(origins)
    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
    .WithHeaders("Authorization", "Content-Type", "X-NeuroLearn-Session", "X-SignalR-User-Agent", "X-Requested-With").AllowCredentials()));
builder.Services.AddSignalR();
builder.Services.AddSingleton<Microsoft.AspNetCore.SignalR.IUserIdProvider, InboxUserId>();
builder.Services.AddSingleton<IInboxSignal, InboxSignal>();
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 6 * 1024 * 1024);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = 5 * 1024 * 1024);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<LearningDb>(options => options.UseNpgsql(connection));
builder.Services.AddIdentityCore<User>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.User.AllowedUserNameCharacters = null!;
    options.Password.RequiredLength = 12;
    options.Password.RequireUppercase = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireDigit = false;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
})
    .AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<LearningDb>().AddSignInManager().AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromMinutes(30));
// Keys persist in Postgres (not the local filesystem) so they - and the cookies/tokens they protect - survive
// restarts and redeploys on hosts with no persistent disk (Render's free tier). Every replica shares the same
// LearningDb, so this also removes the old "every replica needs the same mounted key-ring volume" constraint.
builder.Services.AddDataProtection().SetApplicationName("NeuroLearn.API").PersistKeysToDbContext<LearningDb>();
builder.Services.AddAccessTokens(builder.Configuration);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("classroomTeacher", policy => policy.RequireRole("Teacher"))
    .AddPolicy("admin", policy => policy.RequireRole("Administrator", "SuperAdmin"))
    .AddPolicy("superAdmin", policy => policy.RequireRole("SuperAdmin"));
builder.Services.Configure<OcrOptions>(builder.Configuration.GetSection("Documents:Ocr"));
builder.Services.AddOptions<AuthOptions>().Bind(builder.Configuration.GetSection("Auth"))
    .PostConfigure<IConfiguration>((options, configuration) =>
    {
        // Development and Testing keep instant login unless an explicit switch says otherwise (WebApplicationFactory
        // tests add their configuration after the host is built, so the decision has to wait until options resolve).
        if (string.IsNullOrWhiteSpace(configuration["Auth:RequireEmailVerification"]))
            options.RequireEmailVerification = !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
    });
builder.Services.Configure<AuthCodeOptions>(builder.Configuration.GetSection("Auth:Codes"));
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));
builder.Services.Configure<GoogleOptions>(builder.Configuration.GetSection("Google"));
builder.Services.AddOptions<AiProviderOptions>().BindConfiguration("AI")
    .Validate(options => options.TimeoutSeconds is >= 5 and <= 120 && options.MaxRetries is >= 0 and <= 3,
        "AI timeout and retries must be bounded.")
    .Validate(options => options.DailyRequestLimitPerUser is >= 0 and <= 10_000, "AI daily request limit must be bounded.")
    .Validate(options => options.DailyRequestLimitGlobal is >= 1 and <= 100_000, "Global AI limit must be bounded.")
    .ValidateOnStart();
builder.Services.AddSingleton<IAiJsonSchemaRegistry, AiJsonSchemaRegistry>();
builder.Services.AddHttpClient<GroqProvider>(client => client.BaseAddress = new Uri("https://api.groq.com/openai/v1/"));
builder.Services.AddHttpClient<OpenRouterProvider>(client => client.BaseAddress = new Uri("https://openrouter.ai/api/v1/"));
builder.Services.AddHttpClient<GeminiProvider>(client => client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/"));
builder.Services.AddScoped<IAiProvider>(s => s.GetRequiredService<GroqProvider>());
builder.Services.AddScoped<IAiProvider>(s => s.GetRequiredService<OpenRouterProvider>());
builder.Services.AddScoped<IAiProvider>(s => s.GetRequiredService<GeminiProvider>());
builder.Services.AddSingleton<AiCircuitBreaker>();
builder.Services.AddScoped<IAiOrchestrator, AiOrchestrator>();
builder.Services.AddScoped<ProfileAvatars>();
builder.Services.AddScoped<PlanService>();
builder.Services.AddScoped<TeacherApplications>();
builder.Services.AddScoped<IDocumentContextProvider, HybridDocumentContextProvider>();
builder.Services.AddScoped<ITutorService, TutorService>();
builder.Services.AddScoped<IPrivateFiles, DatabasePrivateFiles>();
builder.Services.AddHttpClient("email")
    .RedactLoggedHeaders(["Authorization", "api-key", "Cookie"])
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IEmailSender, EmailDelivery>();
builder.Services.AddSingleton<PasswordRecovery>();
builder.Services.AddHostedService(services => services.GetRequiredService<PasswordRecovery>());
builder.Services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(_ =>
    new ConfigurationManager<OpenIdConnectConfiguration>(
        "https://accounts.google.com/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever { RequireHttps = true }));
builder.Services.AddSingleton<IGoogleIdentityValidator, GoogleIdentityValidator>();
builder.Services.AddScoped<AuthCodes>();
builder.Services.AddScoped<Sessions>();
builder.Services.AddScoped<CurriculumService>();
builder.Services.AddScoped<ILearningRecommendationService>(s => s.GetRequiredService<CurriculumService>());
builder.Services.AddScoped<AssessmentService>();
builder.Services.AddScoped<IQuizGenerationService, QuizGenerationService>();
builder.Services.AddScoped<IFlashcardGenerationService, FlashcardGenerationService>();
builder.Services.AddScoped<IKnowledgeGapExplanationService, KnowledgeGapExplanationService>();
builder.Services.AddScoped<PlannerService>();
builder.Services.AddScoped<IStudyPlanExplanationService, StudyPlanExplanationService>();
builder.Services.AddScoped<WorkspaceService>();
builder.Services.AddScoped<TemplateService>();
builder.Services.AddScoped<Documents>();
builder.Services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();
builder.Services.AddHostedService<DocumentWorker>();
builder.Services.AddScoped<IDocumentIntelligenceService, DocumentIntelligenceService>();
builder.Services.AddHostedService<DocumentIntelligenceWorker>();
builder.Services.AddHostedService<DocumentEmbeddingWorker>();
builder.Services.AddScoped<Productivity>();
builder.Services.AddScoped<Notifications>();
builder.Services.AddScoped<Classrooms>();
builder.Services.AddScoped<PlatformSettings>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<DevelopmentSeed>();
builder.Services.AddScoped<DemoSeed>();
builder.Services.AddExceptionHandler<ApiErrors>();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddValidation();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase, allowIntegerValues: false)));
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Components ??= new();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", Description = "Use the accessToken returned by login or registration."
        };
        return Task.CompletedTask;
    });
    options.AddOperationTransformer((operation, context, _) =>
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
            operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = [] }];
        return Task.CompletedTask;
    });
});
builder.Services.AddHealthChecks();
// Host-agnostic trusted-proxy client IP: enable only when untrusted traffic reaches the API through a known
// reverse proxy/load balancer (Railway's edge sets X-Real-IP; Render's sets X-Forwarded-For) that overwrites
// the configured header on every hop - set Auth:TrustProxyClientIpHeader to that exact header name for the
// host you're deployed on. Private services and direct TCP traffic do not have this guarantee and must leave
// this unset.
var trustedProxyHeader = builder.Configuration["Auth:TrustProxyClientIpHeader"];
string AuthClientIp(HttpContext http)
{
    var address = http.Connection.RemoteIpAddress;
    if (!string.IsNullOrEmpty(trustedProxyHeader) && http.Request.Headers.TryGetValue(trustedProxyHeader, out var value) && value.Count > 0)
    {
        // X-Forwarded-For is a comma-separated hop chain (client, proxy1, proxy2, ...); the first entry is the
        // original client as seen by the first trusted hop. X-Real-IP (Railway) is always a single address.
        var candidate = value[0]?.Split(',')[0].Trim();
        if (candidate is { Length: > 0 } && System.Net.IPAddress.TryParse(candidate, out var edgeAddress))
            address = edgeAddress;
    }
    return (address?.IsIPv4MappedToIPv6 == true ? address.MapToIPv4() : address)?.ToString() ?? "unknown";
}
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Results.Problem(statusCode: 429, title: "Too many requests").ExecuteAsync(context.HttpContext);
    };
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirstValue("sub") ??
            (http.Request.Path.StartsWithSegments("/api/v1/auth") ? AuthClientIp(http) : http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
            _ => new() { PermitLimit = 180, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(AuthClientIp(http),
        _ => new() { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("authEmail", http => RateLimitPartition.GetFixedWindowLimiter(AuthClientIp(http),
        _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("verification", http => RateLimitPartition.GetFixedWindowLimiter(AuthClientIp(http),
        _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("invitations", http => RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirstValue("sub") ?? "unknown",
        _ => new() { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("uploads", http => RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirstValue("sub") ?? "unknown",
        _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // AI generation calls (quiz/flashcard generation, concept confirmation) are far more expensive than an
    // ordinary CRUD request — this is HTTP-level burst protection, independent of AiOrchestrator's per-user
    // daily cost cap (that's a cost ceiling; this is a short-window abuse/accident guard). 15/min is generous
    // enough for a real study session (a student is not going to click "generate" more than a handful of times
    // a minute) while still bounding how fast one account can hammer the AI provider.
    options.AddPolicy("ai", http => RateLimitPartition.GetFixedWindowLimiter(http.User.FindFirstValue("sub") ?? "unknown",
        _ => new() { PermitLimit = 15, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();
if (args.Contains("--migrate"))
{
    // Operator-only idempotent migration. Supply the verified direct Neon connection via the environment.
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<LearningDb>().Database.MigrateAsync();
    Console.WriteLine("Migrations applied.");
    return;
}
if (args.Contains("--seed-development"))
{
    var database = new Npgsql.NpgsqlConnectionStringBuilder(connection);
    var email = builder.Configuration["Operations:SeedEmail"];
    if (!app.Environment.IsDevelopment() || database.Host is not ("localhost" or "127.0.0.1" or "::1") ||
        !(database.Database?.EndsWith("_dev", StringComparison.Ordinal) ?? false) ||
        !(email?.EndsWith("@example.test", StringComparison.OrdinalIgnoreCase) ?? false))
        throw new InvalidOperationException("Development seeding requires a loopback _dev database and an explicit fictional @example.test account.");
    await using var scope = app.Services.CreateAsyncScope();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
    var student = await users.FindByEmailAsync(email!) ?? throw new InvalidOperationException("Register the fictional account before seeding.");
    await scope.ServiceProvider.GetRequiredService<DevelopmentSeed>().Apply(student, CancellationToken.None);
    return;
}
if (args.Contains("--seed-demo"))
{
    // Explicit opt-in operator command (Operations__DemoSeed=true). It only creates rows for reserved
    // @example.test accounts keyed by email/natural keys; it never edits or deletes real accounts or data.
    if (!builder.Configuration.GetValue<bool>("Operations:DemoSeed"))
        throw new InvalidOperationException("Set Operations__DemoSeed=true to confirm seeding the fictional demo dataset.");
    await using var scope = app.Services.CreateAsyncScope();
    // Only the operator holding the matching private RSA key can recover newly issued credentials.
    using var key = System.Security.Cryptography.RSA.Create();
    key.ImportFromPem(builder.Configuration["Operations:DemoPublicKey"] ?? throw new InvalidOperationException("Demo public key required."));
    if (key.KeySize < 3072 || !Console.IsOutputRedirected) throw new InvalidOperationException("Use a 3072-bit or larger RSA key and redirect the encrypted result.");
    var result = await scope.ServiceProvider.GetRequiredService<DemoSeed>().ApplyAsync(CancellationToken.None);
    var encrypted = result.NewCredentials.Select(value => Convert.ToBase64String(key.Encrypt(
        System.Text.Encoding.UTF8.GetBytes(value), System.Security.Cryptography.RSAEncryptionPadding.OaepSHA256))).ToArray();
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result with { NewCredentials = encrypted }));
    return;
}

if (args.Contains("--provision-superadmin"))
{
    var email = builder.Configuration["Operations:SuperAdminEmail"];
    if (string.IsNullOrWhiteSpace(email))
        throw new InvalidOperationException("Set Operations__SuperAdminEmail to the email of an already-registered account.");
    await using var scope = app.Services.CreateAsyncScope();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
    var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
    if (!await roles.RoleExistsAsync("SuperAdmin"))
        throw new InvalidOperationException("Apply the database migrations before provisioning: the SuperAdmin role is seeded by the schema.");
    await using var guard = await db.BeginLockedTransaction("admin.superadmin-guard", CancellationToken.None);
    var existing = await (from assignment in db.UserRoles
                          join role in db.Roles on assignment.RoleId equals role.Id
                          where role.Name == "SuperAdmin"
                          select assignment.UserId).AnyAsync();
    if (existing)
        throw new InvalidOperationException("A SuperAdmin already exists. Provisioning is one-time; manage additional administrators in the admin panel.");
    var target = await users.FindByEmailAsync(email.Trim()) ??
        throw new InvalidOperationException("No registered account matches Operations__SuperAdminEmail.");
    if (!target.EmailConfirmed) throw new InvalidOperationException("Only verified accounts can be provisioned.");
    if (target.DisabledAt.HasValue)
        throw new InvalidOperationException("The account is suspended; activate it before provisioning.");
    var granted = await users.AddToRoleAsync(target, "SuperAdmin");
    if (!granted.Succeeded) throw new InvalidOperationException("The SuperAdmin role grant did not succeed.");
    await users.UpdateSecurityStampAsync(target);
    db.AdminAudit.Add(new AdminAuditLog
    {
        ActorEmail = "operator", Action = "superadmin.provisioned", TargetType = "user", TargetId = target.Id.ToString(),
        Details = System.Text.Json.JsonSerializer.Serialize(new { email = target.Email })
    });
    await db.SaveChangesAsync();
    await guard.CommitAsync();
    return;
}

if (args.Contains("--set-admin-password"))
{
    // Operator-only credential rotation. The password is never accepted from a
    // command-line argument, config file, source file or API request: it comes
    // from a hidden local prompt or a one-shot environment secret, and is only
    // ever stored through Identity's password hasher.
    var email = builder.Configuration["Operations:SuperAdminEmail"];
    if (string.IsNullOrWhiteSpace(email))
        throw new InvalidOperationException("Set Operations__SuperAdminEmail to the email of an existing administrator account.");
    var configured = builder.Configuration["Operations:SuperAdminPassword"];
    Environment.SetEnvironmentVariable("Operations__SuperAdminPassword", null);
    var password = string.IsNullOrEmpty(configured) ? PromptForPassword() : configured;
    if (password.Length < 12)
        throw new InvalidOperationException("The administrator password must contain at least 12 characters.");
    await using var scope = app.Services.CreateAsyncScope();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
    var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
    var target = await users.FindByEmailAsync(email.Trim()) ??
        throw new InvalidOperationException("No registered account matches Operations__SuperAdminEmail.");
    if (target.DisabledAt.HasValue)
        throw new InvalidOperationException("The account is suspended; activate it before rotating its password.");
    if (!await users.IsInRoleAsync(target, "Administrator") && !await users.IsInRoleAsync(target, "SuperAdmin"))
        throw new InvalidOperationException("The account must already hold the Administrator or SuperAdmin role.");
    var token = await users.GeneratePasswordResetTokenAsync(target);
    var reset = await users.ResetPasswordAsync(target, token, password);
    if (!reset.Succeeded)
        throw new InvalidOperationException("The password was not accepted: " +
            string.Join(", ", reset.Errors.Select(error => error.Code)));
    db.AdminAudit.Add(new AdminAuditLog
    {
        ActorEmail = "operator", Action = "admin.passwordReset", TargetType = "user", TargetId = target.Id.ToString(),
        Details = System.Text.Json.JsonSerializer.Serialize(new { email = target.Email })
    });
    await db.SaveChangesAsync();
    Console.WriteLine("Administrator password updated. Existing sessions were revoked; use the unified sign-in page.");
    return;
}

static string PromptForPassword()
{
    if (Console.IsInputRedirected)
        throw new InvalidOperationException("Set Operations__SuperAdminPassword for non-interactive use; passwords are never accepted from command-line arguments.");
    var password = ReadSecret("New administrator password: ");
    var confirmation = ReadSecret("Confirm administrator password: ");
    if (!string.Equals(password, confirmation, StringComparison.Ordinal))
        throw new InvalidOperationException("The passwords do not match.");
    return password;
}

static string ReadSecret(string prompt)
{
    Console.Write(prompt);
    var value = new System.Text.StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); break; }
        if (key.Key == ConsoleKey.Backspace)
        {
            if (value.Length > 0) value.Length--;
            continue;
        }
        if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
    }
    return value.ToString();
}

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    if (!builder.Configuration.GetValue<bool>("Hosting:TlsTerminatedAtProxy")) app.UseHttpsRedirection();
}
app.UseExceptionHandler();
app.UseStatusCodePages(async code => await Results.Problem(statusCode: code.HttpContext.Response.StatusCode).ExecuteAsync(code.HttpContext));
app.Use(async (http, next) =>
{
    http.Response.Headers["X-Request-Id"] = http.TraceIdentifier;
    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    http.Response.Headers["Referrer-Policy"] = "no-referrer";
    // Pure JSON API, never meant to be framed or granted browser feature access of its own.
    http.Response.Headers["X-Frame-Options"] = "DENY";
    http.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    if (http.Request.Path.StartsWithSegments("/api")) http.Response.Headers.CacheControl = "no-store";
    if (!http.Request.HasFormContentType && http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } max)
        max.MaxRequestBodySize = 256 * 1024;
    await next();
});
app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapHealthChecks("/health/live");
app.MapGet("/health/ready", async (LearningDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any()
        ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503));
// Operator-only migration trigger for hosts with no shell/exec access (Render's free tier, unlike Railway's
// `railway ssh`, offers neither). Gated by a shared secret the operator sets once (Operations__MigrationToken,
// a random value never checked into source) and sends back in a header - never a query string, never logged -
// so this stays an explicit, authenticated action rather than a silent automatic migration on every boot.
// Disabled entirely (404, not 401/403, so an unconfigured deployment reveals nothing) unless that secret is set.
// MigrateAsync() is idempotent, matching the --migrate CLI flag's own safety guarantee.
var migrationToken = builder.Configuration["Operations:MigrationToken"];
app.MapPost("/ops/migrate", async (HttpContext http, LearningDb db, ILogger<Program> logger, CancellationToken ct) =>
{
    if (string.IsNullOrEmpty(migrationToken) ||
        !http.Request.Headers.TryGetValue("X-Migration-Token", out var provided) || provided.Count != 1 ||
        provided[0] is not { Length: > 0 } candidate ||
        candidate.Length != migrationToken.Length ||
        !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(candidate), System.Text.Encoding.UTF8.GetBytes(migrationToken)))
        return Results.NotFound();
    var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToArray();
    await db.Database.MigrateAsync(ct);
    logger.LogInformation("Operator-triggered migration applied {Count} pending migration(s).", pending.Length);
    return Results.Ok(new { applied = pending });
});
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference("/swagger", options => options.WithTitle("NeuroLearn API"));
}
app.MapAuth();
app.MapAdmin();
app.MapHub<InboxHub>("/api/v1/inbox-hub", options =>
{
    // Long polling keeps bearer tokens in headers and revalidates sessions on every poll.
    options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
    options.LongPolling.PollTimeout = TimeSpan.FromSeconds(25);
    options.CloseOnAuthenticationExpiration = true;
}).RequireAuthorization();
app.MapGet("/api/v1/admin/ai/providers", async (LearningDb db, AiCircuitBreaker breaker, IEnumerable<IAiProvider> providers,
    Microsoft.Extensions.Options.IOptions<AiProviderOptions> options, int days, CancellationToken ct) =>
{
    var since = DateTimeOffset.UtcNow.AddDays(-Math.Clamp(days, 1, 90));
    var stats = await db.AiRequests.Where(r => r.CreatedAt >= since).GroupBy(r => r.Provider)
        .Select(g => new { Name = g.Key, MeanMs = g.Average(r => (double?)r.ElapsedMs),
            RateLimited = g.Count(r => r.Status == "failed:RateLimited") }).ToDictionaryAsync(r => r.Name, ct);
    return providers.Select(p => new
    {
        p.Name, Enabled = p.Name != "gemini" || options.Value.EnableGemini,
        Circuit = breaker.GetStatus(p.Name).State,
        stats.GetValueOrDefault(p.Name)?.MeanMs,
        RateLimited = stats.GetValueOrDefault(p.Name)?.RateLimited ?? 0
    }).ToArray();
}).RequireAuthorization("admin");
var workspace = app.MapGroup("/api/v1").RequireAuthorization();
workspace.MapCore();
workspace.MapExtras();
workspace.MapClassrooms();
workspace.MapTeaching();
app.Run();

public partial class Program;
