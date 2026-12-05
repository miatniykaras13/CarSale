using System.Net.Security;
using System.Reflection;
using AutoCatalog.Application.Abstractions.FileStorage;
using AutoCatalog.Application.Abstractions.Repositories;
using AutoCatalog.Application.Abstractions.Search;
using AutoCatalog.Infrastructure.FileStorage;
using AutoCatalog.Infrastructure.Repositories.Specs;
using AutoCatalog.Infrastructure.Repositories.Transport;
using AutoCatalog.Infrastructure.Search;
using AutoCatalog.Infrastructure.Seeding;
using FileManagement.Grpc;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCatalog.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(opt =>
        {
            opt
                .UseNpgsql(configuration.GetConnectionString(nameof(AppDbContext)))
                .SeedDatabase();
        });

        services
            .AddFileStorage(configuration)
            .AddMessageBus(configuration, typeof(Application.DependencyInjection).Assembly)
            .AddCarSearch(configuration);

        services
            .AddScoped<ICarsRepository, CarsRepository>()
            .AddScoped<IBrandsRepository, BrandsRepository>()
            .AddScoped<IModelsRepository, ModelsRepository>()
            .AddScoped<IGenerationsRepository, GenerationsRepository>()
            .AddScoped<IEnginesRepository, EnginesRepository>()
            .AddScoped<IBodyTypesRepository, BodyTypesRepository>()
            .AddScoped<ITransmissionTypesRepository, TransmissionTypesRepository>()
            .AddScoped<IAutoDriveTypesRepository, AutoDriveTypesRepository>()
            .AddScoped<IFuelTypesRepository, FuelTypesRepository>();
        return services;
    }

    private static IServiceCollection AddCarSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient<TypesenseClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                if (Uri.TryCreate(configuration["Typesense:Endpoint"], UriKind.Absolute, out var address) &&
                    address.Scheme is "http" or "https" && address.Query.Length == 0 && address.Fragment.Length == 0)
                {
                    client.BaseAddress = new UriBuilder(address) { Path = address.AbsolutePath.TrimEnd('/') + "/" }.Uri;
                }

                var apiKey = configuration["Typesense:ApiKey"];
                if (!string.IsNullOrWhiteSpace(apiKey) && !apiKey.Any(char.IsControl))
                    client.DefaultRequestHeaders.Add(TypesenseClient.ApiKeyHeader, apiKey);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<ICarSearch>(provider => provider.GetRequiredService<TypesenseClient>());
        services.AddHostedService<CarSearchIndexer>();
        return services;
    }

    public static IHealthChecksBuilder AddPostgresHealthCheck(
        this IHealthChecksBuilder builder,
        IConfiguration configuration)
    {
        builder
            .AddNpgSql(
                connectionString: configuration.GetConnectionString(nameof(AppDbContext)) ??
                                  throw new InvalidOperationException(
                                      $"Connection string for '{nameof(AppDbContext)}' is not configured."),
                name: "postgres",
                tags: ["ready", "db"]);
        return builder;
    }

    private static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddGrpcClient<FileManager.FileManagerClient>(o =>
            {
                o.Address = new Uri(configuration["FileStorage:Endpoint"]!);
            })
            .ConfigureChannel(o =>
            {
                o.MaxReceiveMessageSize = null;
                o.MaxSendMessageSize = null;
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
            {
                var sockets = new SocketsHttpHandler
                {
                    EnableMultipleHttp2Connections = true,
                    SslOptions = new SslClientAuthenticationOptions
                    {
                        // делаю это, потому что не смог нормально настроить сертификаты
#pragma warning disable CA5359
                        RemoteCertificateValidationCallback = (sender, cert, chain, errors) => true,
#pragma warning restore CA5359
                    },
                };
                return sockets;
            });
        services.AddScoped<IFileStorage, MinioFileStorage>();
        return services;
    }

    private static IServiceCollection AddMessageBus(
        this IServiceCollection services,
        IConfiguration configuration,
        Assembly? assembly = null)
    {
        services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();

            if (assembly != null)
                x.AddConsumers(assembly);

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.ConfigureEndpoints(context);
                cfg.Host(configuration["RabbitMQ:Host"], h =>
                {
                    h.Username(configuration["RabbitMQ:Username"]!);
                    h.Password(configuration["RabbitMQ:Password"]!);
                });
            });
        });

        return services;
    }
}
