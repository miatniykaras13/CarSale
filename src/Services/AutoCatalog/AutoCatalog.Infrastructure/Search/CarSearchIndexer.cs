using System.Diagnostics;
using AutoCatalog.Application.Cars.SearchCars;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AutoCatalog.Infrastructure.Search;

internal sealed class CarSearchIndexer(IServiceScopeFactory scopeFactory, ILogger<CarSearchIndexer> logger) : BackgroundService
{
    private const string CollectionA = "cars_a";
    private const string CollectionB = "cars_b";
    private const int ImportBatchSize = 500;
    private const long AdvisoryLockKey = 0x4341525345415243;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RefreshInterval);
        do
        {
            await RefreshAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var refreshId = Guid.NewGuid();
        var elapsed = Stopwatch.StartNew();
        var stage = "acquire the catalog index lock";
        string? activeCollection = null;
        string? targetCollection = null;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var typesense = scope.ServiceProvider.GetRequiredService<TypesenseClient>();

            // Hold the session lock until publication so replicas never reuse the same slot concurrently.
            await context.Database.OpenConnectionAsync(cancellationToken);
            var acquired = await context.Database
                .SqlQuery<bool>($"SELECT pg_try_advisory_lock({AdvisoryLockKey}) AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (!acquired)
                return;

            try
            {
                stage = "resolve the published Typesense alias";
                activeCollection = await typesense.GetAliasTargetAsync(cancellationToken);
                if (activeCollection is not null and not CollectionA and not CollectionB)
                    throw new InvalidOperationException($"The catalog alias points to an unexpected collection: {activeCollection}.");

                stage = "read the PostgreSQL catalog snapshot";
                var documents = await context.Cars
                    .AsNoTracking()
                    .OrderBy(car => car.Id)
                    .Select(car => new CarSearchDocument(new CarSearchResult(
                        car.Id,
                        car.Brand.Name,
                        car.Model.Name,
                        car.Generation.Name,
                        car.TransmissionType.Name,
                        car.DriveType.Name,
                        car.BodyType.Name,
                        new CarSearchEngine(car.Engine.Name, car.Engine.FuelType.Name, car.Engine.Volume, car.Engine.HorsePower))))
                    .ToListAsync(cancellationToken);
                var snapshotHash = TypesenseClient.ComputeSnapshotHash(documents);

                stage = "verify the published catalog snapshot";
                if (activeCollection is not null &&
                    await typesense.IsPublishedSnapshotAsync(activeCollection, snapshotHash, documents.Count, cancellationToken))
                    return;

                stage = "recreate the inactive Typesense collection";
                targetCollection = activeCollection == CollectionA ? CollectionB : CollectionA;
                await typesense.RecreateCollectionAsync(targetCollection, snapshotHash, cancellationToken);

                stage = "import catalog documents";
                foreach (var batch in documents.Chunk(ImportBatchSize))
                    await typesense.ImportAsync(targetCollection, batch, cancellationToken);

                stage = "publish the Typesense alias";
                await typesense.PublishAsync(targetCollection, cancellationToken);
                logger.LogInformation(
                    "Catalog search refresh {RefreshId} published {DocumentCount} documents in {Collection} after {DurationMs} ms",
                    refreshId,
                    documents.Count,
                    targetCollection,
                    elapsed.ElapsedMilliseconds);
            }
            finally
            {
                await ReleaseLockAsync(context, refreshId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception,
                "Catalog search refresh {RefreshId} failed while trying to {Stage}; previous collection {PreviousCollection}, target collection {TargetCollection}, duration {DurationMs} ms; will retry",
                refreshId,
                stage,
                activeCollection,
                targetCollection,
                elapsed.ElapsedMilliseconds);
        }
    }

    private async Task ReleaseLockAsync(AppDbContext context, Guid refreshId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await context.Database.SqlQuery<bool>($"SELECT pg_advisory_unlock({AdvisoryLockKey}) AS \"Value\"")
                .SingleAsync(timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Catalog search refresh {RefreshId} could not release the PostgreSQL session lock", refreshId);
        }
    }
}
