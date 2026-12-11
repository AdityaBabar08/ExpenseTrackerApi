using System.Text;
using ExpenseTracker.Data;
using ExpenseTracker.Endpoints;
using ExpenseTracker.Errors;
using ExpenseTracker.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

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

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));



builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]
                    ?? throw new InvalidOperationException("Jwt:Key is not configured. Set it with dotnet user-secrets or an environment variable.")))
        };
    });

builder.Services.AddAuthorization();

// Lets tests control the current date.
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddScoped<BudgetAlertService>();
builder.Services.AddScoped<BudgetAlertEmailService>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));

var emailOptions = builder.Configuration.GetSection("Email").Get<EmailOptions>() ?? new EmailOptions();
var emailEnabled = !string.IsNullOrEmpty(emailOptions.SmtpHost);
if (emailEnabled)
{
    if (string.IsNullOrEmpty(emailOptions.From))
        throw new InvalidOperationException("Email:From is required when Email:SmtpHost is configured.");

    builder.Services.AddHostedService<BudgetAlertEmailWorker>();
}

var app = builder.Build();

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


app.Run();
