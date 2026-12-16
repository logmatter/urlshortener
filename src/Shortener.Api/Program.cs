using Shortener.Api.Configuration;
using Shortener.Api.Endpoints;
using Shortener.Api.Http;
using Shortener.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.Services.AddShortener(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddShortenerRateLimiting();
builder.Services.AddShortenerOpenApi();
builder.Services.AddShortenerHealthChecks();

var app = builder.Build();

await app.Services.InitializeDatabaseAsync(app.Configuration, CancellationToken.None);

app.UseMiddleware<CorrelationMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseRateLimiter();

app.MapShortenerOpenApi();
app.MapHealthEndpoints();
app.MapLinkEndpoints();
app.MapStatsEndpoints();
app.MapResolveEndpoints();

await app.RunAsync();

public partial class Program;
