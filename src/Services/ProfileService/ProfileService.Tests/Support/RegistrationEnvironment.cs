using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using ProfileService.Application;
using ProfileService.Infrastructure.Keycloak;
using ProfileService.Infrastructure.MessageBus;
using ProfileService.Infrastructure.Postgres;
using ProfileService.Infrastructure.Postgres.Data;
using RabbitMQ.Client;
using Xunit;

namespace ProfileService.Tests.Support;

internal sealed class RegistrationTheoryAttribute : TheoryAttribute
{
    public RegistrationTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROFILE_SERVICE_TEST_POSTGRES")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROFILE_SERVICE_TEST_RABBITMQ")))
        {
            Skip = "Set PROFILE_SERVICE_TEST_POSTGRES and PROFILE_SERVICE_TEST_RABBITMQ to run integration tests.";
        }
    }
}

internal sealed class RegistrationEnvironment : IAsyncDisposable
{
    private readonly string _database = $"registration_{Guid.NewGuid():N}";
    private readonly NpgsqlConnection _admin = new(Environment.GetEnvironmentVariable("PROFILE_SERVICE_TEST_POSTGRES"));

    private readonly ConnectionFactory _factory = new()
    {
        Uri = new Uri(Environment.GetEnvironmentVariable("PROFILE_SERVICE_TEST_RABBITMQ")!),
    };

    private readonly List<ServiceProvider> _consumers = [];
    private readonly ConnectionFailures _failures = new();
    private IConnection _connection = null!;
    private IChannel _channel = null!;

    public RegistrationKeycloak Keycloak { get; } = new();

    public ConcurrentQueue<string> Logs { get; } = new();

    public int FailedConnections => _failures.Count;

    public string SummaryQueue => _database + "_ads";

    public string ConnectionString => new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("PROFILE_SERVICE_TEST_POSTGRES"))
    {
        Database = _database,
        Pooling = false,
    }.ConnectionString;

    public AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        _connection = await _factory.CreateConnectionAsync();
        _channel = await _connection.CreateChannelAsync();
        await _channel.QueueDeclareAsync(_database, durable: true, exclusive: false, autoDelete: false);
        await _channel.QueueDeclareAsync(_database + "_error", durable: true, exclusive: false, autoDelete: false);

        await _channel.QueueDeclareAsync(_database + "_skipped", durable: true, exclusive: false, autoDelete: false);
        await _admin.OpenAsync();
        await ExecuteAsync($"CREATE DATABASE {_database}");
        await using var db = Context();
        await db.Database.MigrateAsync();
    }

    public Task AllowConnectionsAsync(bool allowed) =>
        ExecuteAsync($"ALTER DATABASE {_database} ALLOW_CONNECTIONS {allowed}");

    public async Task StartConsumerAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AppDbContext"] = ConnectionString,
            ["RabbitMQ:Host"] = _factory.HostName,
            ["RabbitMQ:Port"] = _factory.Endpoint.Port.ToString(),
            ["RabbitMQ:Username"] = _factory.UserName,
            ["RabbitMQ:Password"] = _factory.Password,
            ["RabbitMQ:RegistrationQueue"] = _database,
            ["RabbitMQ:AdSummaryQueue"] = SummaryQueue,
            ["Keycloak:Realm"] = "carsale",
            ["Keycloak:Endpoint"] = "http://keycloak.test",
            ["Keycloak:AdminClientId"] = "client",
            ["Keycloak:AdminClientSecret"] = "test-client-secret",
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(new CaptureLogs(Logs)));
        services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => Keycloak));
        services.Configure<MassTransit.MassTransitHostOptions>(options => options.WaitUntilStarted = true);
        services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(_failures));
        services.AddPostgresInfrastructure(config)
            .AddKeycloakInfrastructure(config)
            .AddApplication()
            .AddMessageBus(config);

        var provider = services.BuildServiceProvider();
        _consumers.Add(provider);
        await provider.GetRequiredService<IHostedService>().StartAsync(CancellationToken.None);
    }

    public async Task StopConsumersAsync()
    {
        foreach (var provider in _consumers)
        {
            await provider.GetRequiredService<IHostedService>().StopAsync(CancellationToken.None);
            await provider.DisposeAsync();
        }

        _consumers.Clear();
    }

    public Task PublishAsync(
        Guid keycloakUserId,
        Guid? id = null,
        int schemaVersion = 1,
        string realm = "carsale",
        string type = "REGISTER") =>
        PublishRawAsync(JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId = id ?? Guid.NewGuid(),
            schemaVersion,
            occurredAt = DateTime.UtcNow,
            realm,
            type,
            keycloakUserId,
        }));

    public Task PublishRawAsync(byte[] body) =>
        _channel.BasicPublishAsync(string.Empty, _database, true, new BasicProperties { Persistent = true, ContentType = "application/json" }, body).AsTask();

    public Task<uint> SkippedAsync() => _channel.MessageCountAsync(_database + "_skipped");

    public Task<uint> PendingAsync() => _channel.MessageCountAsync(_database);

    public async Task<List<string>> ErrorsAsync()
    {
        var errors = new List<string>();
        while (await _channel.BasicGetAsync(_database + "_error", autoAck: true) is { } message)
            errors.Add(Encoding.UTF8.GetString(message.Body.Span));
        return errors;
    }

    public async ValueTask DisposeAsync()
    {
        await StopConsumersAsync();
        if (_admin.State == System.Data.ConnectionState.Open)
            await ExecuteAsync($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)");
        await _admin.DisposeAsync();
        if (_channel is not null)
        {
            await _channel.QueueDeleteAsync(SummaryQueue, false, false);
            await _channel.QueueDeleteAsync(_database, false, false);
            await _channel.QueueDeleteAsync(_database + "_error", false, false);
            await _channel.QueueDeleteAsync(_database + "_skipped", false, false);
            await _channel.DisposeAsync();
        }

        if (_connection is not null)
            await _connection.DisposeAsync();
        Keycloak.Dispose();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _admin);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class ConnectionFailures : DbConnectionInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public override Task ConnectionFailedAsync(
            DbConnection connection,
            ConnectionErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }
    }

    private sealed class CaptureLogs(ConcurrentQueue<string> logs) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => logs.Enqueue(formatter(state, exception) + exception);

        public void Dispose()
        {
        }
    }
}

internal sealed class RegistrationKeycloak : HttpMessageHandler
{
    private int _probes;
    private int _tokenRequests;

    public int FailedTokenRequests { get; set; }

    public int TokenRequests => Volatile.Read(ref _tokenRequests);

    public ConcurrentQueue<Guid> Lookups { get; } = new();

    public Func<Guid, CancellationToken, Task> BeforeRead { get; set; } = (_, _) => Task.CompletedTask;

    public Dictionary<Guid, HttpStatusCode> Failures { get; } = [];

    public ConcurrentDictionary<Guid, string[]> Phones { get; } = new();

    public Dictionary<Guid, string> Usernames { get; } = [];

    public bool Offline { get; set; }

    public int Probes => Volatile.Read(ref _probes);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/realms/carsale/protocol/openid-connect/token")
        {
            if (Interlocked.Increment(ref _tokenRequests) <= FailedTokenRequests)
                return Unavailable();
            return new HttpResponseMessage { Content = JsonContent.Create(new { access_token = "test-access-token" }) };
        }

        if (request.Headers.Authorization?.Parameter != "test-access-token")
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);

        const string users = "/admin/realms/carsale/users";
        if (path == users)
        {
            Interlocked.Increment(ref _probes);
            return Offline ? Unavailable() : new HttpResponseMessage { Content = new StringContent("[]") };
        }

        Assert.StartsWith(users + "/", path);
        var id = Guid.Parse(request.RequestUri.Segments.Last());
        Lookups.Enqueue(id);
        await BeforeRead(id, ct);

        if (Offline)
            return Unavailable();
        if (Failures.TryGetValue(id, out var failure))
            return new HttpResponseMessage(failure) { Content = new StringContent("sensitive-response") };

        return new HttpResponseMessage
        {
            Content = JsonContent.Create(new
            {
                id,
                username = Usernames.GetValueOrDefault(id, id.ToString("N")),
                email = $"{id:N}@example.com",
                firstName = "Ivan",
                lastName = "Ivanov",
                attributes = new { phoneNumber = Phones.GetValueOrDefault(id, ["+375291234567"]) },
            }),
        };
    }

    private static HttpResponseMessage Unavailable() => new(HttpStatusCode.ServiceUnavailable);
}
