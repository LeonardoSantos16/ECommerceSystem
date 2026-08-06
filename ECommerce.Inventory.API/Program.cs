using Ecommerce.Contracts.Events;
using ECommerce.Inventory.API.Consumers;
using HealthChecks.UI.Client;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog;
using Serilog.Events;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) =>
    {
        configuration.ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("ServiceName", "inventory");
    });

    var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"]!;

    builder.Services.AddControllers();
    builder.Services.AddOpenApi();
    builder.Services.AddHealthChecks()
        .AddKafka(
            setup =>
            {
                setup.BootstrapServers = kafkaBootstrap;
                setup.MessageTimeoutMs = 1500;
                setup.SocketTimeoutMs = 1500;
                setup.MessageSendMaxRetries = 0;
            },
            topic: "healthchecks-topic",
            name: "kafka",
            failureStatus: HealthStatus.Unhealthy,
            tags: ["dependencies", "messaging"],
            timeout: TimeSpan.FromSeconds(3));

    builder.Services.AddMassTransit(x =>
    {
        // A tag "dependencies" tira o bus do /health/ready, que e o que evita derrubar a
        // readiness quando o Kafka piscar.
        x.ConfigureHealthCheckOptions(options =>
        {
            options.Name = "masstransit";
            options.Tags.Clear();
            options.Tags.Add("dependencies");
        });

        x.UsingInMemory((context, cfg) => { cfg.ConfigureEndpoints(context); });

        x.AddRider(rider =>
        {
            rider.AddConsumer<PaymentApprovedInventoryConsumer>();

            rider.UsingKafka((context, k) =>
            {
                k.Host(kafkaBootstrap);

                k.TopicEndpoint<PaymentApprovedEvent>("payment-approved-topic", "inventory-service-group", e =>
                {
                    e.CreateIfMissing(t =>
                    {
                        t.NumPartitions = 1;
                        t.ReplicationFactor = 1;
                    });
                    e.ConfigureConsumer<PaymentApprovedInventoryConsumer>(context);
                    e.AutoOffsetReset = Confluent.Kafka.AutoOffsetReset.Earliest;
                });
            });
        });
    });

    var app = builder.Build();

    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = (httpContext, elapsed, ex) =>
        {
            if (ex is not null || httpContext.Response.StatusCode > 499)
                return LogEventLevel.Error;

            if (httpContext.Request.Path.StartsWithSegments("/health"))
                return LogEventLevel.Verbose;

            return LogEventLevel.Information;
        };
    });

    // Configure the HTTP request pipeline.
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.UseHttpsRedirection();

    app.UseAuthorization();

    app.MapControllers();

    app.MapHealthChecks("/health/live", new HealthCheckOptions
    {
        Predicate = _ => false,
        ResponseWriter = (ctx, _) => ctx.Response.WriteAsync("OK")
    }).AllowAnonymous();

    // Com o Kafka em "dependencies", este endpoint hoje nao tem nenhum check.
    // Todo: Quando adicionar um banco de dados de estoque, lembrar de alterar para a tag "ready".
    app.MapHealthChecks("/health/ready", new HealthCheckOptions
    {
        Predicate = c => c.Tags.Contains("ready"),
        ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse,
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
        }
    }).AllowAnonymous();

    app.MapHealthChecks("/health/dependencies", new HealthCheckOptions
    {
        Predicate = c => c.Tags.Contains("dependencies"),
        ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse,
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
        }
    }).AllowAnonymous();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Falha fatal no startup do Inventory");
}
finally
{
    Log.CloseAndFlush();
}
