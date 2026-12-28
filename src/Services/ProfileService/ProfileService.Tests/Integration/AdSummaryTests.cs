using AdService.Application.Abstractions.FileStorage;
using AdService.Application.Queries;
using AdService.Application.Queries.GetAdById;
using AdService.Application.Queries.GetAds;
using AdService.Domain.Aggregates;
using AdService.Domain.ValueObjects;
using AdService.Infrastructure.MessageBus;
using AdService.Infrastructure.Postgres.Data;
using AdService.Infrastructure.Postgres.Data.Interceptors;
using BuildingBlocks.Application.Paging;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Npgsql;
using ProfileService.Application.Queries.GetMyAds;
using ProfileService.Tests.Support;
using Xunit;
using ZiggyCreatures.Caching.Fusion;
using AdDb = AdService.Infrastructure.Postgres.Data.AppDbContext;

namespace ProfileService.Tests.Integration;

public sealed class AdSummaryTests : IAsyncLifetime
{
    private readonly RegistrationEnvironment _system = new();

    public Task InitializeAsync() => _system.InitializeAsync();

    public Task DisposeAsync() => _system.DisposeAsync().AsTask();

    [RegistrationTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReorderedSummariesReplaceLegacyOrPendingValuesWithoutEditingProfile(bool legacy)
    {
        await using var db = _system.Context();
        var profile = TestProfiles.Create();
        var adId = Guid.NewGuid().ToString();
        if (legacy)
        {
            db.UserProfiles.Add(profile);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await db.GetService<IMigrator>().MigrateAsync("20261008171118_PictureAsGuid");
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO "AdSnapshots" ("UserProfileId", "AdId", "Status")
                VALUES ({profile.Id}, {adId}, 'DRAFT')
                """);
            await db.Database.MigrateAsync();
            var old = (await db.UserProfiles.AsNoTracking().SingleAsync()).Ads.Single();
            old.Revision.Should().Be(0);
            old.DisplayName.Should().BeNull();
            old.PhoneNumber.Should().BeNull();
        }

        foreach (var revision in new[] { 1, 3, 2, 3 })
        {
            await using var delivery = _system.Context();
            var snapshot = ProfileService.Domain.ValueObjects.AdSnapshot.Of(adId, "DRAFT", null, null, null,
                $"contact {revision}", revision == 3 ? null : "+123456", revision).Value;
            await new ProfileService.Infrastructure.Postgres.Data.AdSnapshotProjection(delivery)
                .ApplyAsync(profile.KeycloakId, snapshot, default);
        }

        if (!legacy)
        {
            db.UserProfiles.Add(profile);
            await db.SaveChangesAsync();
        }

        var after = await db.UserProfiles.AsNoTracking().SingleAsync();
        after.PhoneNumber.Should().Be(profile.PhoneNumber);
        after.Ads.Single().DisplayName.Should().Be("contact 3");
        after.Ads.Single().PhoneNumber.Should().BeNull();
    }

    [RegistrationTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommittedChangesConvergeAcrossRegistrationRestartAndReplay(bool delayedRegistration)
    {
        await using var profiles = _system.Context();
        await profiles.Database.ExecuteSqlRawAsync("CREATE SCHEMA ads");
        var connection = new NpgsqlConnectionStringBuilder(_system.ConnectionString) { SearchPath = "ads" };
        var services = new ServiceCollection();
        services.AddDbContext<AdDb>(o => o.UseNpgsql(connection.ConnectionString)
            .AddInterceptors(new AuditableEntityInterceptor()));
        services.AddScoped<AdSummaryOutbox>();
        services.AddFusionCache().AsHybridCache();
        services.AddLogging();
        var broker = new RabbitMQ.Client.ConnectionFactory
        {
            Uri = new Uri(Environment.GetEnvironmentVariable("PROFILE_SERVICE_TEST_RABBITMQ")!),
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMQ:Host"] = $"amqp://{broker.HostName}:{broker.Endpoint.Port}",
            ["RabbitMQ:Username"] = broker.UserName,
            ["RabbitMQ:Password"] = broker.Password,
            ["RabbitMQ:AdSummaryQueue"] = _system.SummaryQueue,
        }).Build();
        services.AddMessageBus(config);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var ads = scope.ServiceProvider.GetRequiredService<AdDb>();
        await ads.Database.ExecuteSqlRawAsync(ads.Database.GenerateCreateScript());

        var owner = Guid.NewGuid();
        var ad = Ad.Create(SellerContact.Of(owner, null, null).Value).Value;
        ads.Ads.Add(ad);
        await ads.SaveChangesAsync();
        await AdSummaryOutbox.InstallAsync(ads);
        await AdSummaryOutbox.InstallAsync(ads);
        var outbox = new AdSummaryOutbox(ads);
        var draft = (await outbox.ReadBatchAsync(default)).Single();
        draft.PhoneNumber.Should().BeNull();
        draft.DisplayName.Should().BeNull();

        await using (var tx = await ads.Database.BeginTransactionAsync())
        {
            ad.Delete().IsSuccess.Should().BeTrue();
            await ads.SaveChangesAsync();
            await tx.RollbackAsync();
        }

        ads.ChangeTracker.Clear();
        ad = await ads.Ads.SingleAsync();
        (await outbox.ReadBatchAsync(default)).Should().Equal(draft);

        if (!delayedRegistration)
        {
            await _system.StartConsumerAsync();
            await _system.PublishAsync(owner);
            await UntilAsync(() => profiles.UserProfiles.AnyAsync());
            await _system.StopConsumersAsync();
        }

        var workers = provider.GetServices<IHostedService>().ToArray();
        foreach (var worker in workers)
            await worker.StartAsync(default);

        try
        {
            await UntilAsync(async () => (await outbox.ReadBatchAsync(default)).Count == 0);
            await _system.StartConsumerAsync();
            if (delayedRegistration)
            {
                await UntilAsync(async () => await PendingCountAsync() == 1);
                (await profiles.UserProfiles.AnyAsync()).Should().BeFalse();
                await _system.PublishAsync(owner);
            }

            await UntilAsync(() => profiles.UserProfiles.AnyAsync(x => x.Ads.Any()));
            var original = await profiles.UserProfiles.AsNoTracking().SingleAsync();
            original.Ads.Single().PhoneNumber.Should().BeNull();
            original.Ads.Single().DisplayName.Should().BeNull();
            (await PendingCountAsync()).Should().Be(0);
            await _system.StopConsumersAsync();

            var files = Mock.Of<IFileStorage>();
            var detail = new GetAdByIdQueryHandler(ads, files, provider.GetRequiredService<HybridCache>());
            var request = new GetAdByIdQuery(ad.Id, owner);
            var cached = (await detail.Handle(request, default)).Value;
            cached.Seller.DisplayName.Should().BeNull();
            (await detail.Handle(request, default)).Value.Should().BeSameAs(cached);

            var seller = SellerContact.Of(owner, "Ad contact", PhoneNumber.Of("+123456").Value).Value;
            var car = CarSnapshot.Of(null, BrandSnapshot.Of(1, "BMW").Value, null, null, null, null,
                null, null, 2019, null, null, null, null).Value;
            ad.UpdateCar(car).IsSuccess.Should().BeTrue();
            ad.Update("Updated title", price: Money.Of(Currency.Of("USD").Value, 5000).Value,
                seller: seller).IsSuccess.Should().BeTrue();
            var other = Ad.Create(SellerContact.Of(owner, null, null).Value).Value;
            ads.Ads.Add(other);
            await ads.SaveChangesAsync();
            (await outbox.AcknowledgeAsync(draft, default)).Should().Be(0);
            await UntilAsync(async () => (await outbox.ReadBatchAsync(default)).Count == 0);
            await _system.StartConsumerAsync();
            await UntilAsync(() => profiles.UserProfiles.AnyAsync(x =>
                x.Ads.Count == 2 && x.Ads.Any(y => y.DisplayName == "Ad contact")));
            var edited = await profiles.UserProfiles.AsNoTracking().SingleAsync();
            edited.Should().BeEquivalentTo(original, o => o.Excluding(x => x.Ads));
            var query = new GetMyAdsQueryHandler(profiles);
            var results = (await query.Handle(new GetMyAdsQuery(owner), default)).Value;
            var match = results.Single(x => x.AdId == ad.Id.ToString());
            match.Title.Should().Be(ad.Title);
            match.DisplayName.Should().Be(seller.DisplayName);
            match.PhoneNumber.Should().Be(seller.PhoneNumber!.E164);
            match.Car!.Brand.Should().Be(car.Brand!.Name);
            match.Car.Year.Should().Be(car.Year);
            match.Price!.Amount.Should().Be(ad.Price!.Amount);
            results.Single(x => x.AdId == other.Id.ToString()).PhoneNumber.Should().BeNull();

            var listing = new GetAdsHandler(ads, files);
            await AssertContactsAsync();
            await using (var edit = _system.Context())
            {
                var profile = await edit.UserProfiles.SingleAsync();
                profile.ReplaceProfile(profile.Username, profile.Email, "Updated", profile.Surname,
                    ProfileService.Domain.ValueObjects.PhoneNumber.Of("+987654").Value).IsSuccess.Should().BeTrue();
                await edit.SaveChangesAsync();
            }

            await AssertContactsAsync();

            async Task AssertContactsAsync()
            {
                var filter = new AdFilter(owner, null, null, null, null, null, null, null, null, null, null,
                    null, null, null, null, null, null, null, null, null, null);
                var page = await listing.Handle(
                    new GetAdsQuery(owner, filter, new PageParameters(), false, GetAdsQuery.Newest), default);
                var summaries = (await query.Handle(new GetMyAdsQuery(owner), default)).Value;
                foreach (var source in new[] { ad, other })
                {
                    var current = (await detail.Handle(new GetAdByIdQuery(source.Id, owner), default)).Value;
                    var item = page.Value.Items.Single(x => x.AdId == source.Id);
                    var summary = summaries.Single(x => x.AdId == source.Id.ToString());
                    current.Seller.DisplayName.Should().Be(source.Seller.DisplayName);
                    (current.Seller.PhoneNumber?.Number).Should().Be(source.Seller.PhoneNumber?.E164);
                    item.Seller.Should().Be(current.Seller);
                    summary.DisplayName.Should().Be(current.Seller.DisplayName);
                    summary.PhoneNumber.Should().Be(current.Seller.PhoneNumber?.Number);
                }
            }

            ad.Delete().IsSuccess.Should().BeTrue();
            await ads.SaveChangesAsync();
            await UntilAsync(() => profiles.UserProfiles.AnyAsync(x => x.Ads.Any(y => y.Status == "DELETED")));
            ad.Restore().IsSuccess.Should().BeTrue();
            await ads.SaveChangesAsync();
            await UntilAsync(() => profiles.UserProfiles.AnyAsync(x => x.Ads.All(y => y.Status == "DRAFT")));

            var endpoint = await provider.GetRequiredService<IBus>()
                .GetSendEndpoint(new Uri($"queue:{_system.SummaryQueue}"));
            await endpoint.Send(draft);
            await endpoint.Send(draft);
            var marker = draft with { AdId = other.Id, Revision = 100, Title = "Marker" };
            await endpoint.Send(marker);
            await UntilAsync(() => profiles.UserProfiles.AnyAsync(x => x.Ads.Any(y => y.Title == "Marker")));
            var restored = await profiles.UserProfiles.SingleAsync();
            restored.Ads.Single(y => y.AdId == ad.Id.ToString()).DisplayName.Should().Be(seller.DisplayName);

            profiles.UserProfiles.Remove(restored);
            await profiles.SaveChangesAsync();
            await endpoint.Send(draft with { Revision = 999 });
            await endpoint.Send(draft with { OwnerId = Guid.NewGuid() });
            await UntilAsync(async () => await PendingCountAsync() >= 1);
            (await profiles.UserProfiles.AnyAsync()).Should().BeFalse();
            (await PendingCountAsync()).Should().Be(1);
        }
        finally
        {
            foreach (var worker in workers.Reverse())
                await worker.StopAsync(default);
        }

        Task<int> PendingCountAsync() => profiles.Database
            .SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM "PendingAdSnapshots" """)
            .SingleAsync();
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await condition())
            await Task.Delay(100, timeout.Token);
    }
}