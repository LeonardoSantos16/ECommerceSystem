using Ecommerce.Contracts.Events;
using ECommerce.Payment.API.Consumers;
using HealthChecks.UI.Client;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Polly;
using Polly.CircuitBreaker;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"]!;
var redisConnectionString = builder.Configuration.GetConnectionString("Redis")!;

var circuitBreakerPolicy = Policy.Handle<HttpRequestException>()
    .Or<TimeoutException>()
    .CircuitBreakerAsync(
        exceptionsAllowedBeforeBreaking: 2,
        durationOfBreak: TimeSpan.FromSeconds(30),
        onBreak: (exception, timespan) =>
        {
            Console.WriteLine($"[Polly: Circuit Breaker] CIRCUITO ABERTO por {timespan.TotalSeconds}s devido a: {exception.Message}");
        },
        onReset: () =>
        {
            Console.WriteLine("[Polly: Circuit Breaker] CIRCUITO FECHADO. Operando normalmente.");
        },
        onHalfOpen: () =>
        {
            Console.WriteLine("[Polly: Circuit Breaker] CIRCUITO MEIO-ABERTO. Testando proxima requisicao...");
        }
     );

builder.Services.AddSingleton<AsyncCircuitBreakerPolicy>(circuitBreakerPolicy);
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var options = ConfigurationOptions.Parse(redisConnectionString);
    options.AbortOnConnectFail = false;
    options.ConnectTimeout = 3000;
    return ConnectionMultiplexer.Connect(options);
});

builder.Services.AddMassTransit(x =>
{
    x.ConfigureHealthCheckOptions(options =>
    {
        options.Name = "masstransit";
        options.Tags.Clear();
        options.Tags.Add("dependencies");
    });

    x.UsingInMemory((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });

    x.AddRider(rider =>
    {
        rider.AddConsumer<OrderCreatedConsumer>();
        rider.AddProducer<PaymentApprovedEvent>("payment-approved-topic");
        // TODO: o consumido pode processar o mesmo OrderCreatedEvent mais de uma vez no momento, gerando cobranca duplicada.
        // depois aplicar redis com uma chave de idempotencia: SET payment:{OrderId} NX EX 86400. Se retornar false, ja foi processado
        rider.UsingKafka((context, k) =>
        {
            k.Host(kafkaBootstrap);
            k.TopicEndpoint<OrderCreatedEvent>("order-created-topic", "payment-service-group", e =>
            {
                e.CreateIfMissing(t =>
                {
                    t.NumPartitions = 1;
                    t.ReplicationFactor = 1;
                });
                e.UseMessageRetry(r =>
                {
                    r.Exponential(3, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2));
                });
                e.ConfigureConsumer<OrderCreatedConsumer>(context);

                e.AutoOffsetReset = Confluent.Kafka.AutoOffsetReset.Earliest;
            });
        });
    });
});

builder.Services.AddHealthChecks()
    // Redis fica fora da readiness: nenhum endpoint HTTP daqui o usa.
    // Com o AbortOnConnectFail = false acima: Redis fora nao impede atender.
    .AddRedis(
        sp => sp.GetRequiredService<IConnectionMultiplexer>(),
        name: "redis",
        failureStatus: HealthStatus.Unhealthy,
        tags: ["dependencies", "cache"],
        timeout: TimeSpan.FromSeconds(2))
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
        tags: ["ready", "messaging"],
        timeout: TimeSpan.FromSeconds(3));

var app = builder.Build();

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