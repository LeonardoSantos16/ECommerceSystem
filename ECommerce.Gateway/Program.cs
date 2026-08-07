using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using Microsoft.AspNetCore.RateLimiting;
using Serilog;
using System.Threading.RateLimiting;

SerilogExtensions.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddSerilogLogging("gateway");

    builder.AddGlobalExceptionHandling();

    // Add services to the container.

    builder.Services.AddControllers();
    // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
    builder.Services.AddOpenApi();
    builder.Services.AddHealthChecks();
    builder.Services.AddRateLimiter(options =>
    {
        options.AddFixedWindowLimiter("customPolicy", opt =>
        {
            opt.PermitLimit = 4;
            opt.Window = TimeSpan.FromSeconds(12);
            opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
            opt.QueueLimit = 2;
        });
    });

    builder.Services.AddReverseProxy()
        .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

    var app = builder.Build();

    app.UseGlobalExceptionHandling();

    app.UseRequestLogging();

    app.MapReverseProxy();

    // Configure the HTTP request pipeline.
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.UseRateLimiter();
    app.UseHttpsRedirection();

    app.UseAuthorization();

    app.MapControllers();

    app.MapDefaultHealthChecks();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Falha fatal no startup do Gateway");
}
finally
{
    Log.CloseAndFlush();
}
