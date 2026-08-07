using Ecommerce.Contracts.Events;
using ECommerce.Inventory.API.Consumers;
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

    builder.AddSerilogLogging("inventory");

    builder.AddGlobalExceptionHandling(map =>
    {
        map.Map<Confluent.Kafka.KafkaException>(StatusCodes.Status503ServiceUnavailable, "Service Unavailable");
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

    // Com o Kafka em "dependencies", o /health/ready hoje nao tem nenhum check.
    // Todo: Quando adicionar um banco de dados de estoque, lembrar de alterar para a tag "ready".
    app.MapDefaultHealthChecks();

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
