using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using SchoolElections.Common;
using SchoolElections.Hubs;
using SchoolElections.Models;
using SchoolElections.Services;
using System.Security.Claims;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
    o.JsonSerializerOptions.Converters.Add(new NullableUtcDateTimeJsonConverter());
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "SUE (Student Union Election) API", Version = "v1" });
});
builder.Services.AddMemoryCache();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("SchoolElectionsDB")));

builder.Services.Configure<SueOptions>(builder.Configuration.GetSection(SueOptions.SectionName));

const string CorsPolicyName = "AllowReactApp";
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy =>
    {
        policy.WithOrigins("http://localhost:5173") // Vite's default dev port
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedHeaders("X-Account-Inactive")
              .AllowCredentials(); // required for SignalR
    });
});

var jwtSettings = builder.Configuration.GetSection("Jwt");
var jwtKey = jwtSettings["Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException(
        "Jwt:Key is missing or shorter than 32 bytes. Set Jwt__Key in the environment or configure it with dotnet user-secrets.");
}

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings["Issuer"],
        ValidAudience = jwtSettings["Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };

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

builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IActiveElectionService, ActiveElectionService>();
builder.Services.AddScoped<ILookupService, LookupService>();
builder.Services.AddScoped<IStudentService, StudentService>();
builder.Services.AddScoped<IClassElectionService, ClassElectionService>();
builder.Services.AddScoped<ISchoolElectionService, SchoolElectionService>();
builder.Services.AddScoped<IElectionLifecycleService, ElectionLifecycleService>();
builder.Services.AddHostedService<PhaseTimerBackgroundService>();

var app = builder.Build();

// "No active election", "committee X not found in dbo.Status" ... come back as a readable message, not a 500 page.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var ex = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (ex is InvalidOperationException or SueConfigException)
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { message = ex.Message });
        return;
    }

    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/json";
    await context.Response.WriteAsJsonAsync(new { message = "Something went wrong on the server." });
}));

app.UseSwagger();
app.UseSwaggerUI();

app.UseCors(CorsPolicyName);
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<VotingHub>("/hubs/voting");

app.Run();
