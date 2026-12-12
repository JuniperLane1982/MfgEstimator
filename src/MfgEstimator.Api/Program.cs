using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Ai;
using MfgEstimator.Api.Auth;
using MfgEstimator.Api.Data;
using MfgEstimator.Api.Endpoints;
using MfgEstimator.Api.Import;
using MfgEstimator.Api.Quotes;
using MfgEstimator.Core.Tooling;

var builder = WebApplication.CreateBuilder(args);

// Database is a config choice: on-prem SQL Server 2025, RDS or Azure SQL ("SqlServer"), or SQLite for local dev.
var dbProvider = builder.Configuration["Database:Provider"] ?? "SqlServer";
var connectionString = builder.Configuration["Database:ConnectionString"];
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Database:ConnectionString is not configured.");
if (dbProvider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddDbContext<AppDbContext, SqliteDbContext>(o => o.UseSqlite(connectionString));
else if (dbProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddDbContext<AppDbContext, SqlServerDbContext>(o => o.UseSqlServer(connectionString));
else throw new InvalidOperationException($"Database:Provider '{dbProvider}' is not supported.");

builder.AddAppAuth();
builder.Services.AddSingleton<IChatClientFactory, ChatClientFactory>();
builder.Services.AddScoped<PlanDrafterFactory>();
builder.Services.AddScoped<IToolLibrarySource, DatabaseToolLibrarySource>();
builder.Services.AddScoped<ShopDataImporter>();
builder.Services.AddSingleton<IFileStore, FolderFileStore>();
builder.Services.AddSingleton<MfgEstimator.Api.Cad.OpenCascadeEngine>();
builder.Services.AddSingleton<MfgEstimator.Api.Cad.StepGeometryService>();
builder.Services.AddScoped<QuoteBuilder>();
builder.Services.AddScoped<MfgEstimator.Api.Similarity.SimilarJobSearch>();
builder.Services.AddSingleton<IQuoteExporter, PdfQuoteExporter>();
builder.Services.AddSingleton<IQuoteExporter, ExcelQuoteExporter>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 210 * 1024 * 1024);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(f => f.MultipartBodyLengthLimit = 210 * 1024 * 1024);
builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"])
        .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    await DbSeeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<CustomerAccessMiddleware>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapApi();
app.MapJobs();
app.MapPartChat();
app.MapLearning();
app.MapSimilar();

app.Run();

public partial class Program;
