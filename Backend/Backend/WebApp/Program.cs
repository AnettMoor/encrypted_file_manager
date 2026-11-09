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

builder.Services.AddIdentity<AppUser, AppRole>(options => 
    {
        options.SignIn.RequireConfirmedAccount = false;
        // password policy
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredLength = 8;
        options.Password.RequiredUniqueChars = 6;
        // Brute-force lockout: lock account for 24 hours after 5 consecutive failures (A07)
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromDays(1);
    })
    .AddDefaultUI()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear(); // => remove default claims
// Do NOT override default auth scheme — let AddIdentity's cookie scheme remain the default
// for MVC/Razor pages. API controllers explicitly specify JwtBearerDefaults.AuthenticationScheme.

// read header, extract claims, validate
builder.Services
    .AddAuthentication()
    .AddJwtBearer(cfg =>
    {
        cfg.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        cfg.SaveToken = true;
        cfg.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["JWT:Issuer"],
            ValidAudience = builder.Configuration["JWT:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["JWT:Key"]!)),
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
builder.Services.AddControllersWithViews(options =>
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
    .AddViewLocalization()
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
builder.Services.AddScoped<App.Application.Interfaces.ITenantService, App.Application.Services.TenantService>();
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
var encryptionKey = builder.Configuration.GetValue<string>("Encryption:Key")
    ?? throw new InvalidOperationException("Encryption:Key not found in configuration.");
builder.Services.AddScoped<App.Application.Interfaces.IEncryptionService>(
    _ => new App.Application.Services.EncryptionService(
        System.Text.Encoding.UTF8.GetBytes(encryptionKey)));

// Register column-level encryption service (Always Encrypted pattern).
// Singleton because it is stateless — it only holds the Column Master Key.
// The CMK lives outside the database (configuration / environment / key vault), so the database server never has access to it.
var columnMasterKey = builder.Configuration.GetValue<string>("Encryption:ColumnMasterKey")
    ?? encryptionKey; // fall back to the file-encryption key in development
builder.Services.AddSingleton<App.Application.Interfaces.IColumnEncryptionService>(
    _ => new App.Application.Services.ColumnEncryptionService(
        System.Text.Encoding.UTF8.GetBytes(columnMasterKey)));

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

// Static files must be served BEFORE authentication/authorization so that
// uploaded photos (wwwroot/uploads) and other assets are accessible without tokens.
app.UseStaticFiles();
app.MapStaticAssets();

app.UseRouting();

// Apply rate limiting before authentication so unauthenticated requests are also limited
app.UseRateLimiter();

app.UseAuthentication();

// Tenant resolution must run AFTER authentication so context.User is populated for cookie-based auth
app.UseTenantResolution();

app.UseAuditLogging();

app.UseAuthorization();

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

// Ensure uploads directory exists for aircraft photos
var uploadsPath = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "aircraft");
Directory.CreateDirectory(uploadsPath);

app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=SystemAdmin}/{action=Dashboard}/{id?}")
    .WithStaticAssets();

app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapRazorPages()
    .WithStaticAssets();

app.Run();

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
