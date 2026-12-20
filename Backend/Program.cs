using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SchoolElections.Common;
using SchoolElections.Hubs;
using SchoolElections.Models;
using SchoolElections.Services;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
        o.JsonSerializerOptions.Converters.Add(new NullableUtcDateTimeJsonConverter());
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        // Same { message } shape as every other API error; the field details stay available in "errors".
        o.InvalidModelStateResponseFactory = context => new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new
        {
            message = "One or more validation errors occurred.",
            errors = context.ModelState
                .Where(e => e.Value != null && e.Value.Errors.Count > 0)
                .ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x => x.ErrorMessage).ToArray())
        });
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "SUE (Student Union Election) API", Version = "v1" });
});
builder.Services.AddMemoryCache();

// Settings are read when the services are first resolved (not while registering them), so configuration added
// later - e.g. by WebApplicationFactory in the integration tests - is honored.
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseSqlServer(sp.GetRequiredService<IConfiguration>().GetConnectionString("SchoolElectionsDB")));

builder.Services.Configure<SueOptions>(builder.Configuration.GetSection(SueOptions.SectionName));

const string CorsPolicyName = "AllowReactApp";
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?
    .Where(o => !string.IsNullOrWhiteSpace(o))
    .Select(o => o.Trim().TrimEnd('/'))
    .ToArray();
if (corsOrigins == null || corsOrigins.Length == 0)
{
    corsOrigins = new[] { "http://localhost:5173" };
}
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy =>
    {
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedHeaders("X-Account-Inactive")
              .AllowCredentials(); // required for SignalR
    });
});

// Fail fast at startup (before serving any request) when the signing key is missing or too short.
builder.Services.AddOptions<JwtOptions>()
    .BindConfiguration(JwtOptions.SectionName)
    .Validate(o => JwtOptions.IsValidKey(o.Key), JwtOptions.InvalidKeyMessage)
    .Validate(JwtOptions.HasIssuerAndAudience, JwtOptions.MissingIssuerOrAudienceMessage)
    .ValidateOnStart();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;   // validated: throws OptionsValidationException with the message above
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key!))
        };
    });

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    // TokenValidationParameters come from JwtOptions (configured above).
    options.Events = new JwtBearerEvents
    {
        // A student who is marked absent today (dbo.AbsenceRecords) is logged out on their next request.
        OnTokenValidated = async context =>
        {
            if (context.Principal?.FindFirstValue(ClaimTypes.Role) != "Student") return;
            if (!long.TryParse(context.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var studentId)) return;

            var students = context.HttpContext.RequestServices.GetRequiredService<IStudentService>();
            if (await students.IsBlockedAsync(studentId))
            {
                context.HttpContext.Response.Headers["X-Account-Inactive"] = "1";
                context.Fail("This account is inactive.");
            }
        },

        // SignalR sends the token in the query string
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/voting"))
                context.Token = accessToken;
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddSignalR();

builder.Services.AddOptions<LoginRateLimitOptions>().BindConfiguration(LoginRateLimitOptions.SectionName);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                Math.Ceiling(retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many login attempts. Please try again later." },
            cancellationToken);
    };
    options.AddPolicy("login", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var limits = httpContext.RequestServices.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, limits.LoginPermitLimit),
            Window = TimeSpan.FromSeconds(Math.Max(1, limits.LoginWindowSeconds)),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

builder.Services.AddSingleton<ILoginThrottle, LoginThrottle>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IDbLockService, DbLockService>();
builder.Services.AddScoped<IActiveElectionService, ActiveElectionService>();
builder.Services.AddScoped<ILookupService, LookupService>();
builder.Services.AddScoped<IStudentService, StudentService>();
builder.Services.AddScoped<IClassElectionService, ClassElectionService>();
builder.Services.AddScoped<ISchoolElectionService, SchoolElectionService>();
builder.Services.AddScoped<IElectionLifecycleService, ElectionLifecycleService>();
builder.Services.AddHostedService<PhaseTimerBackgroundService>();

var app = builder.Build();

// One-off: dotnet run -- --migrate-sue-schema (applies idempotent SUE schema bootstrap then exits).
if (args.Contains("--migrate-sue-schema", StringComparer.OrdinalIgnoreCase))
{
    await SchemaBootstrapper.EnsureSueSchemaAsync(app.Services, app.Logger);
    Console.WriteLine("SUE schema migration/bootstrap completed.");
    return;
}

var migrateOnStartup = app.Configuration.GetValue<bool>("Sue:MigrateOnStartup");
if (migrateOnStartup)
{
    await SchemaBootstrapper.EnsureSueSchemaAsync(app.Services, app.Logger);
}

// Known domain configuration/lifecycle errors return a safe 409 JSON message; all other errors return a generic 500.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var ex = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();

    if (ex is ElectionBusyException)
    {
        // A lock wait timed out: safe to retry. Nothing was committed (the transaction was rolled back).
        logger.LogWarning(ex, "Lock timeout on {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "2";
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { message = ElectionBusyException.UserMessage });
        return;
    }

    if (ex is NoActiveElectionException or SueConfigException)
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { message = ex.Message });
        return;
    }

    if (ex != null)
    {
        logger.LogError(ex, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
    }

    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/json";
    await context.Response.WriteAsJsonAsync(new { message = "Something went wrong on the server." });
}));

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors(CorsPolicyName);
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<VotingHub>("/hubs/voting");

app.Run();

public partial class Program { }


