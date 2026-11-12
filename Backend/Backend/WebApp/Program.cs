using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Threading.RateLimiting;
using App.Application.Interfaces;
using App.Infrastructure;
using App.Infrastructure.Seeding;
using App.Infrastructure.Services;
using App.Domain.Identity;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Swashbuckle.AspNetCore.SwaggerGen;
using WebApp;
using WebApp.Middleware;

var builder = WebApplication.CreateBuilder(args);

// logging
// Outside Development, every log entry is written as one JSON object per line, with the
// message-template properties (UserId, CorrelationId, SourceIp, ...) as separate fields so
// logs can be filtered and alerted on by a log aggregator. Development keeps readable text.
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });
}

// Set default culture for LangStr support - must be done before any seeding
var defaultCulture = new System.Globalization.CultureInfo("en");
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = defaultCulture;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = defaultCulture;

// Add services to the container.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ??
                       throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

// used for older style [Column(TypeName = "jsonb")] for LangStr
#pragma warning disable CS0618 // Type or member is obsolete
//NpgsqlConnection.GlobalTypeMapper.EnableDynamicJson();
#pragma warning restore CS0618 // Type or member is obsolete


builder.Services.AddDbContext<AppDbContext>(options => options
        .UseNpgsql(
            connectionString,
            o =>
            {
                o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                o.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(10),
                    errorCodesToAdd: null);
            }
        )
        .ConfigureWarnings(w => w
            .Ignore(RelationalEventId.MultipleCollectionIncludeWarning)
            .Log(RelationalEventId.PendingModelChangesWarning)
        )
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTrackingWithIdentityResolution)
    );

// Migrations are handled in SetupAppData after the app is built,
// which gives Docker networking time to stabilize.

builder.Services.AddDatabaseDeveloperPageExceptionFilter();

// using Microsoft.AspNetCore.DataProtection;
// Configure Data Protection with proper key management
builder.Services
    .AddDataProtection()
    .PersistKeysToDbContext<AppDbContext>()
    .SetApplicationName("EncryptedFileManager");

// Identity core only: this is a pure JSON API, so the default Identity UI (Razor login and
// register pages with their own cookie scheme and no lockout) is deliberately not registered (A02).
builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        // password policy
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredLength = 8;
        options.Password.RequiredUniqueChars = 6;
        // Account-wide brute-force lockout (A07). AuthService throttles each (username, IP)
        // pair after 5 failures first, so one attacker IP cannot lock the victim out; this
        // higher, short lockout only triggers on attacks spread across many IPs.
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 20;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<AppRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

// Argon2id instead of Identity's default PBKDF2 (A04). Existing PBKDF2 hashes are upgraded on next login.
builder.Services.Replace(
    ServiceDescriptor.Scoped<IPasswordHasher<AppUser>, Argon2idPasswordHasher>());

// Holds the per-(username, IP) failed-login counters used by AuthService.
builder.Services.AddMemoryCache();

// Secrets are never read from appsettings.json (A02/A04): they come from environment variables
// (docker-compose .env) or appsettings.Development.json, and startup fails if one is missing.
var jwtKey = RequireSecret(builder.Configuration, builder.Environment, "JWT:Key");

JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear(); // => remove default claims

// read header, extract claims, validate
builder.Services
    .AddAuthentication(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(cfg =>
    {
        cfg.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        cfg.SaveToken = true;
        cfg.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["JWT:Issuer"],
            ValidAudience = builder.Configuration["JWT:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            ClockSkew = TimeSpan.Zero // remove delay of token when expire
        };
    });

// Rate limiting (A07: Authentication Failures) 
// Limit login attempts to 10 per minute per IP to mitigate brute-force attacks.
// A global ApiPolicy of 200 req/min per IP covers all other endpoints.
builder.Services.AddRateLimiter(options =>
{
    // Partitioned by client IP so one attacker cannot exhaust the login budget for everyone.
    options.AddPolicy("LoginPolicy", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            }));

    // Registration: 20 per 15 minutes per IP. Limits account-existence probing and mass sign-up.
    options.AddPolicy("RegisterPolicy", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(15),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            }));

    // Generic API rate limit — 200 requests per minute per IP
    options.AddFixedWindowLimiter("ApiPolicy", limiterOptions =>
    {
        limiterOptions.PermitLimit = 200;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        limiterOptions.QueueLimit = 0;
    });

    // Apply ApiPolicy globally so every endpoint is covered by default.
    // Endpoints that need stricter limits (e.g. login) override this with [EnableRateLimiting].
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 200,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            }));

    // Return 429 Too Many Requests with a generic message (A02: Security Misconfiguration)
    options.OnRejected = async (context, cancellationToken) =>
    {
        // Log every rejection (A09): a burst of 429s on login is what a brute-force attempt looks like.
        var httpContext = context.HttpContext;
        var securityLogger = httpContext.RequestServices.GetRequiredService<ISecurityEventLogger>();
        var sourceIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var policyName = httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;

        if (policyName == "LoginPolicy")
        {
            securityLogger.LogAuthEvent(
                "LoginFailure",
                userId: null,
                correlationId: httpContext.GetCorrelationId(),
                sourceIp: sourceIp,
                outcome: "Failure",
                detail: "RateLimited");
        }
        else
        {
            securityLogger.LogAccessControlFailure(
                resource: $"{httpContext.Request.Method} {httpContext.Request.Path}",
                userId: null,
                correlationId: httpContext.GetCorrelationId(),
                sourceIp: sourceIp,
                statusCode: StatusCodes.Status429TooManyRequests,
                reason: policyName != null ? $"RateLimited: {policyName}" : "RateLimited");
        }

        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many requests. Please try again later." },
            cancellationToken);
    };
});

var supportedCultures = builder.Configuration
    .GetSection("SupportedCultures")
    .GetChildren()
    .Select(x => new CultureInfo(x.Value!))
    .ToArray();

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    // datetime and currency support
    options.SupportedCultures = supportedCultures;
    // UI translated strings
    options.SupportedUICultures = supportedCultures;
    // if nothing is found, use this
    options.DefaultRequestCulture = new RequestCulture("en", "en");
    options.SetDefaultCulture("en");

    options.RequestCultureProviders = new List<IRequestCultureProvider>
    {
        // Order is important, it's in which order they will be evaluated
        new QueryStringRequestCultureProvider(),
        new CookieRequestCultureProvider()
    };
});

// Shared by CORS and the CSRF Origin check so both trust exactly the same origins.
var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>()
    ?? (builder.Environment.IsDevelopment()
        ? new[] { "https://localhost:5173", "http://localhost:5173" }
        : Array.Empty<string>());

builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsAllowAll", policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders("X-Version", "X-Version-Created-At");
    });
});


var apiVersioningBuilder = builder.Services.AddApiVersioning(options =>
{
    options.ReportApiVersions = true;
    // in case of no explicit version
    options.DefaultApiVersion = new ApiVersion(1, 0);
});

apiVersioningBuilder.AddApiExplorer(options =>
{
    // add the versioned api explorer, which also adds IApiVersionDescriptionProvider service
    // note: the specified format code will format the version as "'v'major[.minor][-status]"
    options.GroupNameFormat = "'v'VVV";

    // note: this option is only necessary when versioning by url segment. the SubstitutionFormat
    // can also be used to control the format of the API version in route templates
    options.SubstituteApiVersionInUrl = true;
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
builder.Services.AddSwaggerGen();

builder.Services.AddLocalization();

//register all classes inheriting controller or controllerbase
builder.Services.AddControllers(options =>
    {
        options.ModelBinderProviders.Insert(0, new WebApp.ModelBinders.InvariantDateTimeModelBinderProvider());
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter());
        // Malformed JSON returns a generic "input was not valid" message instead of
        // exposing internal DTO type names and namespaces (A10: error handling).
        options.AllowInputFormatterExceptionMessages = false;
    })
    .AddDataAnnotationsLocalization();

//dependency injection == When a request needs IInterface, create/use Implementation.
// Register HTTP context accessor and UOW
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<App.Application.Interfaces.ICurrentUserProvider, WebApp.Providers.HttpContextCurrentUserProvider>();
builder.Services.AddScoped<App.Application.Interfaces.IRequestContextProvider, WebApp.Providers.HttpContextRequestContextProvider>();
builder.Services.AddScoped<App.Domain.Contracts.IRefreshTokenRepository, App.Infrastructure.Repositories.RefreshTokenRepository>();
builder.Services.AddScoped<App.Domain.Contracts.ILoginAttemptRepository, App.Infrastructure.Repositories.LoginAttemptRepository>();

// Register application services
builder.Services.AddScoped<App.Application.Interfaces.IFileService, App.Application.Services.FileService>();
builder.Services.AddScoped<App.Application.Interfaces.IAuthService, App.Infrastructure.Services.AuthService>();

// Register infrastructure repositories
builder.Services.AddScoped<App.Domain.Contracts.IFileRepository, App.Infrastructure.Repositories.FileRepository>();

// Register mapper for FileEntity (identity mapping)
builder.Services.AddScoped<Base.Infrastructure.Contracts.IBaseMapper<App.Domain.Entities.FileEntity, App.Domain.Entities.FileEntity>, App.Infrastructure.Mappers.FileEntityMapper>();

// Register audit service
builder.Services.AddScoped<App.Application.Interfaces.IAuditService, App.Infrastructure.Services.AuditService>();

// Register structured security event logger
builder.Services.AddScoped<App.Application.Interfaces.ISecurityEventLogger, SecurityEventLogger>();

// Register encryption service with key from configuration
var encryptionKey = RequireAesKey(builder.Configuration, builder.Environment, "Encryption:Key");
builder.Services.AddScoped<App.Application.Interfaces.IEncryptionService>(
    _ => new App.Application.Services.EncryptionService(encryptionKey));

// Register column-level encryption service (Always Encrypted pattern).
// Singleton because it is stateless — it only holds the Column Master Key.
// The CMK lives outside the database (environment / key vault), so the database server never has access to it.
// It has no fallback: it must be its own secret, never the file key or a committed default.
var columnMasterKey = RequireAesKey(builder.Configuration, builder.Environment, "Encryption:ColumnMasterKey");
builder.Services.AddSingleton<App.Application.Interfaces.IColumnEncryptionService>(
    _ => new App.Application.Services.ColumnEncryptionService(columnMasterKey));

// Register file storage service (stores encrypted bytes on local disk)
builder.Services.AddScoped<App.Application.Interfaces.IFileStorageService, LocalFileStorageService>();

// ==============================================
var app = builder.Build();
// ============================================== PIPELINE ===============================
SetupAppData(app, app.Environment, app.Configuration);

// ── Forwarded headers — restore the real client IP/scheme behind the Nginx proxy ──
// Without this, RemoteIpAddress is the Nginx container for every request, which makes
// per-IP rate limiting global and records the proxy's IP in security logs.
// Only private (Docker network) proxies are trusted, so a client calling the API directly
// cannot spoof its IP with a forged X-Forwarded-For header.
var forwardedOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1
};
forwardedOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
forwardedOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
forwardedOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
app.UseForwardedHeaders(forwardedOptions);

// ── Correlation ID — must be first so all subsequent middleware can read it ──
app.UseCorrelationId();

// ── Global exception handler (A10: Mishandling of Exceptional Conditions) ────
// Returns a generic error message to the client; full details are logged server-side.
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";

        var exceptionHandlerFeature = context.Features
            .Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();

        if (exceptionHandlerFeature?.Error != null)
        {
            var logger = context.RequestServices
                .GetRequiredService<ILogger<Program>>();

            logger.LogError(
                exceptionHandlerFeature.Error,
                "Unhandled exception on {Method} {Path}",
                context.Request.Method,
                context.Request.Path);
        }

        await context.Response.WriteAsJsonAsync(new
        {
            message = "An unexpected error occurred. Please try again later."
        });
    });
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseRequestLocalization(options: app.Services
    .GetService<IOptions<RequestLocalizationOptions>>()!.Value);

app.UseCors("CorsAllowAll");

// Reject state-changing /api requests from origins outside the CORS allowlist (CSRF)
app.UseCsrfOriginCheck(allowedOrigins);

app.UseRouting();

// Apply rate limiting before authentication so unauthenticated requests are also limited
app.UseRateLimiter();

app.UseAuthentication();

app.UseAuditLogging();

app.UseAuthorization();

// API documentation is a development aid only; it is not exposed in Production (A02).
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        var provider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
        foreach (var description in provider.ApiVersionDescriptions)
        {
            options.SwaggerEndpoint(
                $"/swagger/{description.GroupName}/swagger.json",
                description.GroupName.ToUpperInvariant()
            );
        }
        // serve from root
        // options.RoutePrefix = string.Empty;
    });
}

app.MapControllers();

app.Run();

// Reads a secret that must be at least 32 bytes. Outside Development, values that are known
// placeholders (the dev defaults and the examples in run.md) are rejected as well.
static string RequireSecret(IConfiguration configuration, IHostEnvironment environment, string key)
{
    var value = configuration[key];

    if (string.IsNullOrWhiteSpace(value) || Encoding.UTF8.GetByteCount(value) < 32)
        throw new InvalidOperationException(
            $"Configuration value '{key}' must be set to a secret of at least 32 bytes.");

    if (!environment.IsDevelopment() && IsPlaceholder(value))
        throw new InvalidOperationException(
            $"Configuration value '{key}' is a development or example placeholder. Set a real secret.");

    return value;
}

// Reads an AES-256 key given as Base64 (openssl rand -base64 32). It must decode to exactly
// 32 random bytes, so the key carries the full 256 bits instead of the 128 bits of entropy a
// 32-character hex or text string would. Outside Development, keys that decode to a known
// placeholder (the dev defaults) are rejected as well.
static byte[] RequireAesKey(IConfiguration configuration, IHostEnvironment environment, string key)
{
    byte[] bytes;
    try
    {
        bytes = Convert.FromBase64String(configuration[key] ?? string.Empty);
    }
    catch (FormatException)
    {
        bytes = [];
    }

    if (bytes.Length != 32)
        throw new InvalidOperationException(
            $"Configuration value '{key}' must be a Base64-encoded key of exactly 32 bytes (openssl rand -base64 32).");

    if (!environment.IsDevelopment() && IsPlaceholder(Encoding.UTF8.GetString(bytes)))
        throw new InvalidOperationException(
            $"Configuration value '{key}' is a development or example placeholder. Set a real secret.");

    return bytes;
}

static bool IsPlaceholder(string value)
{
    string[] placeholderMarkers = ["dev-only", "changeme"];
    return placeholderMarkers.Any(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase));
}

static void SetupAppData(IApplicationBuilder app, IWebHostEnvironment env, IConfiguration configuration)
{
    using var serviceScope = app.ApplicationServices
        .GetRequiredService<IServiceScopeFactory>()
        .CreateScope();
    var logger = serviceScope.ServiceProvider.GetRequiredService<ILogger<IApplicationBuilder>>();

    using var context = serviceScope.ServiceProvider.GetRequiredService<AppDbContext>();

    WaitDbConnection(context, logger);

    using var userManager = serviceScope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    using var roleManager = serviceScope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();

    if (configuration.GetValue<bool>("DataInitialization:DropDatabase"))
    {
        logger.LogWarning("DropDatabase");
        AppDataInit.DeleteDatabase(context);
    }

    if (configuration.GetValue<bool>("DataInitialization:MigrateDatabase"))
    {
        logger.LogInformation("MigrateDatabase");
        AppDataInit.MigrateDatabase(context);
    }

    // Always seed required roles — the app cannot function without them.
    logger.LogInformation("SeedIdentity (required roles)");
    AppDataInit.SeedIdentity(roleManager);

    if (configuration.GetValue<bool>("DataInitialization:SeedData"))
    {
        logger.LogInformation("SeedData");
        AppDataInit.SeedAppData(context);
    }
}

static void WaitDbConnection(AppDbContext ctx, ILogger<IApplicationBuilder> logger)
{
    var retryCount = 0;
    const int maxRetries = 60;

    while (true)
    {
        try
        {
            ctx.Database.OpenConnection();
            ctx.Database.CloseConnection();
            return;
        }
        catch (Exception e)
        {
            retryCount++;
            // Unwrap to find the inner PostgresException if present
            var pgEx = e as Npgsql.PostgresException ?? e.InnerException as Npgsql.PostgresException;
            var message = pgEx?.Message ?? e.InnerException?.Message ?? e.Message;

            logger.LogWarning("Checked postgres db connection (attempt {Attempt}/{MaxRetries}). Got: {Message}",
                retryCount, maxRetries, message);

            if (message.Contains("does not exist"))
            {
                logger.LogWarning("Applying migration, probably db is not there (but server is)");
                return;
            }

            if (retryCount >= maxRetries)
            {
                logger.LogError("Exceeded max retries ({MaxRetries}). Giving up waiting for db connection.", maxRetries);
                throw;
            }

            // Transient errors: db in recovery mode (57P03), SocketException, DNS not ready, etc.
            logger.LogWarning("Waiting for db connection. Sleep 1 sec");
            System.Threading.Thread.Sleep(1000);
        }
    }
}
