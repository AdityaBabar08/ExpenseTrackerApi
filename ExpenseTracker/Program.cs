using ExpenseTracker.Configuration;
using ExpenseTracker.Data;
using ExpenseTracker.Endpoints;
using ExpenseTracker.Errors;
using ExpenseTracker.Health;
using ExpenseTracker.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Stops the app at startup when a required setting is missing or invalid.
builder.Services.AddValidatedOptions();

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// Enforces the data annotations on request DTOs for minimal API endpoints.
builder.Services.AddValidation();

// Every error response uses the same ProblemDetails JSON shape.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Send bad request details through GlobalExceptionHandler in every environment, not only Development.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<IOptions<ConnectionStringOptions>>().Value.DefaultConnection));



builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.CreateSecurityKey()
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

// Lets tests control the current date.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddScoped<BudgetAlertService>();
builder.Services.AddScoped<BudgetAlertEmailService>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();

var emailEnabled = builder.Configuration.GetSection("Email").Get<EmailOptions>()?.IsEnabled ?? false;
if (emailEnabled)
    builder.Services.AddHostedService<BudgetAlertEmailWorker>();

var app = builder.Build();

// "dotnet ExpenseTracker.dll migrate" updates the database and exits. Deployments run it before they start the new version.
if (args is ["migrate"])
{
    Environment.ExitCode = await DatabaseMigrator.MigrateAsync(app.Services);

    // Writes the last log messages before the process exits.
    await app.DisposeAsync();
    return;
}

if (!emailEnabled)
    app.Logger.LogWarning("Email:SmtpHost is not configured, so budget alerts are saved but not emailed.");

// Configure the HTTP request pipeline.
app.UseExceptionHandler();

// Adds a ProblemDetails body to responses that have none, such as 401 and 404.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();



//-----------------Auth Endpoints---------------------//
app.MapAuthEndpoints();

//-----------------Category Endpoints----------------//
app.MapCategoryEndpoints();

//-----------------Expense Endpoints----------------//
app.MapExpenseEndpoints();

//-----------------Budget Endpoints-----------------//
app.MapBudgetEndpoints();

//-----------------Health Endpoints-----------------//
app.MapHealthEndpoints();


app.Run();
