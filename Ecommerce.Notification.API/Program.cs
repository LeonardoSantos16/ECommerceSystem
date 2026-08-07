using Ecommerce.Contracts.Events;
using Ecommerce.Notification.API.Consumers;
using Ecommerce.SharedKernel.Errors;
using Ecommerce.SharedKernel.HealthChecks;
using Ecommerce.SharedKernel.Observability;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog;

SerilogExtensions.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddSerilogLogging("notification");

    builder.AddGlobalExceptionHandling(map =>
    {
        map.Map<Confluent.Kafka.KafkaException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
    });

    var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"]!;
    // Add services to the container.

    builder.Services.AddControllers();
    // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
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
        x.ConfigureHealthCheckOptions(options =>
        {
            options.Name = "masstransit";
            options.Tags.Clear();
            options.Tags.Add("dependencies");
        });

        x.UsingInMemory((context, cfg) => { cfg.ConfigureEndpoints(context); });

        x.AddRider(rider =>
        {
            rider.AddConsumer<PaymentApprovedNotificationConsumer>();

            rider.UsingKafka((context, k) =>
            {
                k.Host(kafkaBootstrap);

                k.TopicEndpoint<PaymentApprovedEvent>("payment-approved-topic", "notification-service-group", e =>
                {
                    // Sem isto o consumer sobe antes do topico existir e o bus inteiro falha
                    // com "Unknown topic or partition" se o Payment ainda nao produziu nada.
                    e.CreateIfMissing(t =>
                    {
                        t.NumPartitions = 1;
                        t.ReplicationFactor = 1;
                    });
                    e.ConfigureConsumer<PaymentApprovedNotificationConsumer>(context);
                    e.AutoOffsetReset = Confluent.Kafka.AutoOffsetReset.Earliest;
                });
            });
        });
    });

    var app = builder.Build();

    app.UseGlobalExceptionHandling();

    app.UseRequestLogging();

    // Configure the HTTP request pipeline.
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
    }

    app.UseHttpsRedirection();

    app.UseAuthorization();

    app.MapControllers();

    app.MapDefaultHealthChecks();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Falha fatal no startup do Notification");
}
finally
{
    // O sink do Seq envia em lotes: sem o flush o ultimo lote se perde no shutdown.
    Log.CloseAndFlush();
}
