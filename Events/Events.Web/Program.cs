using Azure.Identity;
using Azure.Storage.Blobs;
using Events.Data.Context;
using Events.Web.Infrastructure;
using Events.Web.Localization;
using Events.Web.Services;
using Events.Data.Repositories.Implementations;
using Events.Data.Repositories.Interfaces;
using Events.Data.Services;
using Events.Models.Entities;
using Events.Services.Caching;
using Events.Services.Implementations;
using Events.Services.Import;
using Events.Services.Import.Parsers;
using Events.Services.Interfaces;
using Events.Services.Media;
using Events.Services.Time;
using Events.Web.Options;
using Events.Web.Services.Email;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Guarded, not called unconditionally: AddApplicationInsightsTelemetry() throws at startup
// ("A connection string was not found") when APPLICATIONINSIGHTS_CONNECTION_STRING is entirely
// absent from configuration, rather than no-op'ing - so it must only be registered when the
// value (set by Terraform in production) is actually present. Gives request telemetry,
// exceptions, and SQL dependency tracking (which endpoint/query is slow) with no other wiring.
var appInsightsConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
if (!string.IsNullOrWhiteSpace(appInsightsConnectionString))
{
    builder.Services.AddApplicationInsightsTelemetry();
}

ConfigureDatabase(builder);
ConfigureIdentity(builder);
ConfigureSiteCookies(builder);
ConfigureAuthorization(builder);
ConfigureAzureStorage(builder);
ConfigureEmail(builder);
RegisterServices(builder);

ConfigureLocalization(builder);
ConfigureRateLimiting(builder);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Razor output keeps Cyrillic (and all other) letters as they are instead of "&#x422;" entities, which made
// every Bulgarian text 3-4 times larger (GS-REQ-007, 7.11.4: homepage HTML under 200 KB). HTML-sensitive
// characters (<, >, &, quotes) are still encoded, so this does not weaken XSS protection.
builder.Services.Configure<WebEncoderOptions>(options =>
    options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.AddRazorPages()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(options =>
    {
        options.DataAnnotationLocalizerProvider = (_, factory) =>
            factory.Create(typeof(Events.Web.Resources.SharedResources));
    });
builder.Services.AddControllersWithViews()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(options =>
    {
        options.DataAnnotationLocalizerProvider = (_, factory) =>
            factory.Create(typeof(Events.Web.Resources.SharedResources));
    })
    .AddMvcOptions(options =>
    {
        // Insert before the default decimal binder so dot-separated decimals (e.g. coordinates)
        // are parsed correctly regardless of the active request culture (bg uses comma by default).
        options.ModelBinderProviders.Insert(0, new InvariantDecimalModelBinderProvider());
    });
builder.Services.AddScoped<Events.Web.Localization.IdentityMessages>();

var app = builder.Build();

// Production-safe database initialization (no auto-migrations)
await InitializeDatabaseAsync(app);

ConfigureHttpPipeline(app);

app.Run();

static void ConfigureDatabase(WebApplicationBuilder builder)
{
    // Support for design-time operations with environment variable fallback
    var connectionString = builder.Configuration.GetConnectionString("EventsConnection")
        ?? Environment.GetEnvironmentVariable("DESIGN_TIME_CONNECTION_STRING")
        ?? throw new InvalidOperationException("Connection string 'EventsConnection' not found.");

    builder.Services.AddDbContext<EventsDbContext>(options =>
    {
        options.UseSqlServer(connectionString, dbOptions =>
        {
            dbOptions.MigrationsAssembly("Events.Data");
            dbOptions.EnableRetryOnFailure(
                maxRetryCount: 3,
                maxRetryDelay: TimeSpan.FromSeconds(30),
                errorNumbersToAdd: null);
            dbOptions.CommandTimeout(120);
        });
    });

    if (builder.Environment.IsDevelopment())
    {
        builder.Services.AddDatabaseDeveloperPageExceptionFilter();
    }
}

static void ConfigureIdentity(WebApplicationBuilder builder)
{
    builder.Services.AddIdentity<User, IdentityRole>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;

        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(30);
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;

        options.SignIn.RequireConfirmedAccount = !builder.Environment.IsDevelopment();
    })
    .AddEntityFrameworkStores<EventsDbContext>()
    .AddDefaultTokenProviders()
    .AddDefaultUI();
}

// The site cookies are shared by the Bulgarian pages and the English ones under /en/ (GS-REQ-010, 10.1). Without an
// explicit path ASP.NET Core uses the request PathBase, so a login under /en/ would set Path=/en and the cookie would
// not reach the Bulgarian pages, /api and /Admin (and a logout under /en/ would not remove a cookie set with Path=/).
// Covers all Identity cookie schemes (application, external, two-factor), the antiforgery cookie and the TempData cookie.
static void ConfigureSiteCookies(WebApplicationBuilder builder)
{
    builder.Services.PostConfigureAll<CookieAuthenticationOptions>(options => options.Cookie.Path = "/");
    builder.Services.AddAntiforgery(options => options.Cookie.Path = "/");
    builder.Services.Configure<CookieTempDataProviderOptions>(options => options.Cookie.Path = "/");
}

static void ConfigureAuthorization(WebApplicationBuilder builder)
{
    builder.Services.AddAuthorization(options =>
    {
        options.AddPolicy("RequireAdminRole", policy => policy.RequireRole("Administrator", "EventManager"));
    });
}

static bool IsDesignTime(WebApplicationBuilder builder)
{
    return builder.Configuration["__DesignTime"] == "true" || string.IsNullOrEmpty(builder.Configuration.GetConnectionString("EventsConnection"));
}

static void ConfigureAzureStorage(WebApplicationBuilder builder)
{
    var blobStorageUri = builder.Configuration["BlobStorage:Uri"];

    // Allow null during design-time (EF migrations in CI/CD)
    // In production, App Service environment variables will provide the value
    if (!string.IsNullOrEmpty(blobStorageUri))
    {
        var containerUri = new Uri($"{blobStorageUri.TrimEnd('/')}/event-images");
        var blobContainerClient = new BlobContainerClient(containerUri, new DefaultAzureCredential());

        builder.Services.AddSingleton(blobContainerClient);
        builder.Services.AddScoped<IImageUploadService, AzureBlobImageService>();
        // WebP variants of event images stored by content (GS-REQ-009, 9.4); used by AzureBlobImageService.
        builder.Services.AddSingleton<ImageVariantGenerator>();
        // Copies Excel import images into our storage, one row at a time (GS-REQ-009, 9.1, 9.2).
        builder.Services.AddScoped<IEventImportImageProcessor, EventImportImageProcessor>();
    }
    else if (!builder.Environment.IsDevelopment() && !IsDesignTime(builder))
    {
        // Only throw in production, not during design-time migrations
        throw new InvalidOperationException("BlobStorage:Uri configuration is missing. Please configure it in App Service environment variables or appsettings.json");
    }
    // In development/design-time without BlobStorage: skip registration (won't be used for migrations)
}

static void ConfigureEmail(WebApplicationBuilder builder)
{
    const string sectionName = "Smtp";
    var smtpSection = builder.Configuration.GetSection(sectionName);

    builder.Services.AddOptions<SmtpOptions>()
        .Bind(smtpSection)
        .ValidateDataAnnotations()
        .Validate(o => !string.IsNullOrWhiteSpace(o.From), "Smtp:From is required.")
        .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "Smtp:Host is required.")
        .Validate(o => o.Port > 0, "Smtp:Port must be greater than zero.")
        .ValidateOnStart();

    builder.Services.AddTransient<IEmailSender, SmtpEmailSender>();
    // Localized account confirmation e-mail that keeps the return URL (GS-REQ-011, 11.1).
    builder.Services.AddScoped<IAccountConfirmationEmailSender, AccountConfirmationEmailSender>();

    // E-mails about organizer "Add event" submissions; the admin address is "EventSubmissions:AdminEmail" (GS-REQ-011, 11.5).
    builder.Services.Configure<EventSubmissionOptions>(builder.Configuration.GetSection(EventSubmissionOptions.SectionName));
    builder.Services.AddScoped<IEventSubmissionNotifier, EventSubmissionNotifier>();
}

static void ConfigureLocalization(WebApplicationBuilder builder)
{
    builder.Services.AddLocalization(options => options.ResourcesPath = string.Empty);

    builder.Services.Configure<RequestLocalizationOptions>(options =>
    {
        options.SetDefaultCulture(SiteCultures.Bulgarian)
               .AddSupportedCultures(SiteCultures.Supported)
               .AddSupportedUICultures(SiteCultures.Supported);

        // The language comes only from the URL (GS-REQ-010, 10.2.1-2): no cookie, query string or Accept-Language.
        options.RequestCultureProviders.Clear();
        options.RequestCultureProviders.Add(new UrlPathRequestCultureProvider());
    });
}

static void ConfigureRateLimiting(WebApplicationBuilder builder)
{
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        // Logged + Retry-After header on any rejection, from any policy below - lets us see in logs who's actually
        // hitting these limits (IP, path), which is also the raw data a future bot/scraping-defense decision
        // would want before choosing a bigger tool (WAF, bot detection, etc.).
        // This app-level limiter is one layer, not the final anti-scraping answer - it only caps request frequency per IP,
        // and doesn't conflict with adding an edge-level defense (e.g. Azure Front Door + WAF)
        // in front of it later; that would simply filter traffic before it reaches here.
        options.OnRejected = (context, cancellationToken) =>
        {
            context.HttpContext.Response.Headers.RetryAfter = "60";

            var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
            logger.LogWarning("Rate limit exceeded: {Ip} on {Path}",
                context.HttpContext.Connection.RemoteIpAddress, context.HttpContext.Request.Path);

            return ValueTask.CompletedTask;
        };

        options.AddPolicy("contact", httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));

        // Token bucket, not fixed window: a fixed window can be gamed for ~2x its nominal rate
        // by timing requests around the window boundary (e.g. 30 requests at 0:59, another 30 at
        // 1:01). Token bucket avoids that - the bucket starts full (allows an initial burst), then
        // refills steadily, so the achievable rate stays close to the intended limit no matter how
        // requests are timed. Numbers are a starting point (no real traffic baseline yet - see
        // Phase 2 observability) and should be recalibrated once Application Insights data exists.
        options.AddPolicy("events", httpContext =>
            RateLimitPartition.GetTokenBucketLimiter(
                partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                factory: _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 40,
                    TokensPerPeriod = 30,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    AutoReplenishment = true,
                    QueueLimit = 0
                }));
    });
}

static void RegisterServices(WebApplicationBuilder builder)
{
    // Infrastructure
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ISiteUrlProvider, SiteUrlProvider>();
    builder.Services.AddSingleton<ContactFormTimingProtector>();
    builder.Services.AddSingleton<IDeviceClassResolver, DeviceClassResolver>();
    // /health, checked by the App Service platform (health_check_path in Terraform) and available
    // for manual/external monitoring - verifies the app can actually reach the database.
    builder.Services.AddHealthChecks().AddDbContextCheck<EventsDbContext>();
    // Google AdSense ad units (publisher id, slots, test mode).
    builder.Services.Configure<AdSenseOptions>(builder.Configuration.GetSection(AdSenseOptions.SectionName));

    // Repositories
    builder.Services.AddScoped<IEventRepository, EventRepository>();
    builder.Services.AddScoped<ITagRepository, TagRepository>();
    builder.Services.AddScoped<IEventTagRepository, EventTagRepository>();
    builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
    builder.Services.AddScoped<ISubCategoryRepository, SubCategoryRepository>();
    builder.Services.AddScoped<IUserFavoriteEventRepository, UserFavoriteEventRepository>();
    builder.Services.AddScoped<IVenueRepository, VenueRepository>();
    builder.Services.AddScoped<ISiteContentRepository, SiteContentRepository>();
    builder.Services.AddScoped<IPageSeoMetaRepository, PageSeoMetaRepository>();
    builder.Services.AddScoped<IHomeQuickFilterRepository, HomeQuickFilterRepository>();
    builder.Services.AddScoped<IEventImportJobRepository, EventImportJobRepository>();
    builder.Services.AddScoped<IEventSubmissionRepository, EventSubmissionRepository>();

    // Services
    // This IMemoryCache is shared - also used below by EventImportBatchCache for the bulk create from .xlsx/.csv admin feature.
    builder.Services.AddMemoryCache();
    builder.Services.AddSingleton<IEventCacheInvalidator, EventCacheInvalidator>();
    builder.Services.AddSofiaClock();
    // SSRF-safe downloads of Excel import images and pages (GS-REQ-009, 9.1, 9.2).
    builder.Services.AddSafeHttpFetcher();
    builder.Services.AddScoped<IEventService, EventService>();
    builder.Services.AddScoped<ITagService, TagService>();
    builder.Services.AddScoped<ISubCategoryService, SubCategoryService>();
    builder.Services.AddScoped<IUserFavoriteEventService, UserFavoriteEventService>();
    builder.Services.AddScoped<IAdminUserService, AdminUserService>();
    builder.Services.AddScoped<IEventFilterOptionsBuilder, EventFilterOptionsBuilder>();
    builder.Services.AddSingleton<IHomePageCache, HomePageCache>();
    builder.Services.AddScoped<IHomePageSectionsBuilder, HomePageSectionsBuilder>();
    builder.Services.AddScoped<IEventsPeriodViewBuilder, EventsPeriodViewBuilder>();
    builder.Services.AddScoped<IVenueService, VenueService>();
    builder.Services.AddScoped<ISiteContentService, SiteContentService>();
    builder.Services.AddScoped<IEventSubmissionService, EventSubmissionService>();
    builder.Services.AddScoped<ISeoMetaService, SeoMetaService>();
    builder.Services.AddScoped<IHomeQuickFilterService, HomeQuickFilterService>();

    // Event import (bulk create from .xlsx/.csv)
    builder.Services.AddScoped<IEventImportFileParser, XlsxEventImportParser>();
    builder.Services.AddScoped<IEventImportFileParser, CsvEventImportParser>();
    builder.Services.AddScoped<IEventImportFileParserFactory, EventImportFileParserFactory>();
    builder.Services.AddScoped<IEventImportRowMapper, EventImportRowMapper>();
    builder.Services.AddScoped<IEventImportDuplicateDetector, EventImportDuplicateDetector>();
    builder.Services.AddScoped<IEventImportService, EventImportService>();
    builder.Services.AddSingleton<Events.Web.Areas.Admin.Services.EventImportBatchCache>();
    // Copies the import images inside the Confirm request, four rows at a time (GS-REQ-009, 9.1, 9.3).
    builder.Services.AddSingleton<EventImportImageJobRunner>();
}

static async Task InitializeDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        // Development: Full initialization with migrations
        if (app.Environment.IsDevelopment())
        {
            var context = scope.ServiceProvider.GetRequiredService<EventsDbContext>();

            logger.LogInformation("Development environment - applying migrations...");
            await context.Database.MigrateAsync();
            logger.LogInformation("Database migrations completed successfully");

            logger.LogInformation("Seeding roles and users...");
            await DbSeederService.SeedDatabaseAsync(app.Services, logger);
        }
        else
        {
            // Production: Only seed roles (schema should be ready from pipeline)
            logger.LogInformation("Production environment - seeding roles only (no migrations)");
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            await DbSeederService.SeedRolesAsync(roleManager, logger);
            logger.LogInformation("Production roles seeded - manual user creation required");
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "An error occurred while initializing database");
        throw;
    }
}

static void ConfigureHttpPipeline(WebApplication app)
{
    // Permanent redirect from the apex domain to www: keeps canonical URLs consistent
    // (SiteUrlProvider.BaseUrl derives the host from the current request) and collapses what
    // would otherwise be two redirects (http -> https, then apex -> www) into one. Placed before
    // UseHttpsRedirection so it also fires for a plain http request to the apex domain.
    // 308 (permanent, preserveMethod) rather than 301, so a POST (e.g. the contact form) isn't
    // silently turned into a GET by the redirect.
    app.Use(async (context, next) =>
    {
        if (string.Equals(context.Request.Host.Host, "go-sofia.com", StringComparison.OrdinalIgnoreCase))
        {
            var target = $"https://www.go-sofia.com{context.Request.Path}{context.Request.QueryString}";
            context.Response.Redirect(target, permanent: true, preserveMethod: true);
            return;
        }

        await next();
    });

    // English under "/en/" (GS-REQ-010, 10.1): moves the prefix into PathBase. Placed before the exception handler,
    // so an error on an English page re-executes /Home/Error in English, and before UseStaticFiles, so files
    // referenced with "~/" from English pages ("/en/css/...") are served too.
    app.UseMiddleware<CulturePathMiddleware>();

    if (app.Environment.IsDevelopment())
    {
        app.UseMigrationsEndPoint();
    }
    else
    {
        app.UseExceptionHandler("/Home/Error");
        app.UseHsts();
    }

    // Security headers for all environments
    app.Use(async (context, next) =>
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers["X-XSS-Protection"] = "1; mode=block";
        context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

        if (!app.Environment.IsDevelopment())
        {
            context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        }

        await next();
    });

    app.UseHttpsRedirection();

    // Browser caching of static files (GS-REQ-007, 7.11; Lighthouse "efficient cache lifetimes"): files linked with
    // asp-append-version ("?v=hash") get a new URL on every change, so they can be cached for a year; the others
    // (libraries, icons, images) for a week, so an update reaches visitors within days.
    app.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = context =>
        {
            var isVersioned = context.Context.Request.Query.ContainsKey("v");
            context.Context.Response.Headers.CacheControl = isVersioned
                ? "public, max-age=31536000, immutable"
                : "public, max-age=604800";
        }
    });
    app.UseRequestLocalization();
    app.UseRouting();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapHealthChecks("/health");

    app.MapControllerRoute(
        name: "sitemap",
        pattern: "sitemap.xml",
        defaults: new { controller = "Seo", action = "Sitemap" });

    app.MapControllerRoute(
        name: "robots",
        pattern: "robots.txt",
        defaults: new { controller = "Seo", action = "Robots" });

    app.MapControllerRoute(
        name: "venue-details",
        pattern: "venues/{slug}",
        defaults: new { controller = "Venues", action = "Details" });

    app.MapControllerRoute(
        name: "admin",
        pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

    app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}");

    app.MapRazorPages();
}
