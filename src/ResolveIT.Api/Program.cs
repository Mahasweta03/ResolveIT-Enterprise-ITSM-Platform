using System.Text;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ResolveIT.Domain.Entities;
using ResolveIT.Api;
using ResolveIT.Application;
using ResolveIT.Application.Services;
using ResolveIT.Api.Services;
using ResolveIT.Infrastructure.Data;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog((ctx, lc) => lc.ReadFrom.Configuration(ctx.Configuration).WriteTo.Console());

builder.Services.AddDbContext<ResolveItDbContext>(options =>
{
    var cs = builder.Configuration.GetConnectionString("ResolveIt");
    if (string.IsNullOrWhiteSpace(cs) || cs.Contains("InMemory", StringComparison.OrdinalIgnoreCase))
    {
        if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("Configure ConnectionStrings:ResolveIt for SQL Server outside Development.");
        options.UseInMemoryDatabase("ResolveIt");
    }
    else
        options.UseSqlServer(cs, sql => sql.MigrationsAssembly("ResolveIT.Infrastructure"));
});

builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequiredLength = 12;
    options.Password.RequiredUniqueChars = 4;
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedEmail = true;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
}).AddRoles<IdentityRole>().AddEntityFrameworkStores<ResolveItDbContext>().AddSignInManager().AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(2));
builder.Services.AddSingleton<ResolveIT.Api.Services.IAccountEmailSender, ResolveIT.Api.Services.AccountEmailSender>();
builder.Services.AddSingleton<ResolveIT.Api.Services.PasswordResetMailer>();

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Configure Jwt:Key with at least 32 bytes using User Secrets, environment variables, or a secret store.");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (string.IsNullOrEmpty(context.Token) && context.Request.Cookies.TryGetValue(AuthCookieDefaults.Name, out var cookieToken))
                context.Token = cookieToken;
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var tokenStamp = context.Principal?.FindFirstValue("security_stamp");
            var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
            var user = userId is null ? null : await userManager.FindByIdAsync(userId);
            if (user is null || !user.IsActive || string.IsNullOrEmpty(tokenStamp) ||
                !string.Equals(tokenStamp, await userManager.GetSecurityStampAsync(user), StringComparison.Ordinal))
                context.Fail("The account is inactive or this session is no longer valid.");
        }
    };
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "ResolveIT",
        ValidAudience = builder.Configuration["Jwt:Audience"] ?? "ResolveIT",
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ClockSkew = TimeSpan.FromSeconds(30)
    };
});
builder.Services.AddAuthorization(options => options.FallbackPolicy = options.DefaultPolicy);
builder.Services.AddSignalR();
builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter()));
builder.Services.AddScoped<ResolveIT.Api.Services.IReportsService, ResolveIT.Api.Services.ReportsService>();
builder.Services.AddScoped<ResolveIT.Api.Services.IncidentAccessService>();
builder.Services.AddScoped<IAuditLogService, ResolveIT.Infrastructure.Services.AuditLogService>();
builder.Services.AddScoped<IIncidentNotificationService, ResolveIT.Infrastructure.Services.IncidentNotificationService>();
builder.Services.AddScoped<IIncidentWorkflowService, ResolveIT.Infrastructure.Services.IncidentWorkflowService>();
builder.Services.AddScoped<IIncidentAssignmentService, ResolveIT.Infrastructure.Services.IncidentAssignmentService>();
builder.Services.AddAiService(builder.Configuration);
builder.Services.AddKnowledgeBase();
builder.Services.AddHealthEndpoints();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCors(o => o.AddPolicy("Client", p => p.WithOrigins("http://localhost:5173", "https://localhost:5173",
    "http://localhost", "capacitor://localhost") // The mobile app on Android and iPhone.
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddHostedService<ResolveIT.Api.Services.SlaMonitorService>();

var app = builder.Build();
app.UseSerilogRequestLogging(options => options.GetLevel = (context, _, exception) =>
    exception is not null || context.Response.StatusCode >= 500 ? LogEventLevel.Error
    : context.Request.Path.StartsWithSegments(HealthEndpoints.Path) ? LogEventLevel.Debug // Called every few seconds.
    : LogEventLevel.Information);
app.UseCors("Client");
app.Use(async (context, next) =>
{
    var unsafeMethod = !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
                       !HttpMethods.IsOptions(context.Request.Method) && !HttpMethods.IsTrace(context.Request.Method);
    if (unsafeMethod && context.Request.Cookies.ContainsKey(AuthCookieDefaults.Name) &&
                       !app.Environment.IsEnvironment("Testing") &&
        !context.Request.Headers.ContainsKey("X-Requested-With"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { message = "The request could not be verified." });
        return;
    }
    await next();
});
app.UseMiddleware<ResolveIT.Api.Services.AiAuditMiddleware>(); // Before authorization, so that it also sees rejected requests.
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapHealthEndpoints();
app.MapHub<ResolveIT.Api.Hubs.NotificationHub>("/hubs/notifications");
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

var demoData = DemoDataCommand.Parse(args, app); // Before any change to the database.
await Program.StartupInitializationLock.WaitAsync();
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ResolveItDbContext>();
    if (db.Database.IsRelational())
        await db.Database.MigrateAsync();
    else
        db.Database.EnsureCreated();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    foreach (var role in new[] { ApplicationRoles.Admin, ApplicationRoles.IncidentManager, ApplicationRoles.SupportEngineer, ApplicationRoles.Requester })
        if (!await roleManager.RoleExistsAsync(role)) await roleManager.CreateAsync(new IdentityRole(role));

    // Upgrade existing installations that used the old Administrator role name.
    if (await roleManager.FindByNameAsync(ApplicationRoles.LegacyAdmin) is { } legacyAdminRole)
    {
        foreach (var legacyAdmin in await userManager.GetUsersInRoleAsync(ApplicationRoles.LegacyAdmin))
        {
            if (!await userManager.IsInRoleAsync(legacyAdmin, ApplicationRoles.Admin))
                await userManager.AddToRoleAsync(legacyAdmin, ApplicationRoles.Admin);
            await userManager.RemoveFromRoleAsync(legacyAdmin, ApplicationRoles.LegacyAdmin);
        }
        await roleManager.DeleteAsync(legacyAdminRole);
    }

    var seedEmail = builder.Configuration["SeedAdmin:Email"];
    var seedPassword = builder.Configuration["SeedAdmin:Password"];
    if (!string.IsNullOrWhiteSpace(seedEmail) && !string.IsNullOrWhiteSpace(seedPassword))
    {
        var admin = await userManager.FindByEmailAsync(seedEmail);
        if (admin is null)
        {
            admin = new ApplicationUser { UserName = seedEmail, Email = seedEmail, DisplayName = "ResolveIT Admin", EmailConfirmed = true };
            var createResult = await userManager.CreateAsync(admin, seedPassword);
            if (!createResult.Succeeded)
                throw new InvalidOperationException($"Could not create configured seed admin: {string.Join(", ", createResult.Errors.Select(error => error.Description))}");
        }
        if (!await userManager.IsInRoleAsync(admin, ApplicationRoles.Admin))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, ApplicationRoles.Admin);
            if (!roleResult.Succeeded)
                throw new InvalidOperationException($"Could not assign the Admin role to the configured seed account: {string.Join(", ", roleResult.Errors.Select(error => error.Description))}");
        }
    }

    foreach (var seedUser in builder.Configuration.GetSection("SeedUsers").GetChildren())
    {
        var email = seedUser["Email"];
        var password = seedUser["Password"];
        var displayName = seedUser["DisplayName"];
        var role = seedUser["Role"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) ||
            string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(role))
            continue;

        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                DisplayName = displayName,
                EmailConfirmed = true,
                IsActive = true
            };
            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
                throw new InvalidOperationException($"Could not create configured seed user {email}: {string.Join(", ", createResult.Errors.Select(error => error.Description))}");
        }
        if (!await roleManager.RoleExistsAsync(role))
            throw new InvalidOperationException($"Configured seed user {email} has unknown role {role}.");
        if (!await userManager.IsInRoleAsync(user, role))
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
                throw new InvalidOperationException($"Could not assign role {role} to configured seed user {email}: {string.Join(", ", roleResult.Errors.Select(error => error.Description))}");
        }
    }
}
finally { Program.StartupInitializationLock.Release(); }

if (args.Contains(AdminPasswordCommand.Argument))
{
    await AdminPasswordCommand.RunAsync(app.Services, builder.Configuration["SeedAdmin:Email"], builder.Configuration["SeedAdmin:Password"]);
    Console.WriteLine("The admin password was reset.");
    return;
}
if (demoData is not null)
{
    await demoData.RunAsync(app);
    return;
}
app.Run();

public partial class Program
{
    internal static readonly SemaphoreSlim StartupInitializationLock = new(1, 1);
}
