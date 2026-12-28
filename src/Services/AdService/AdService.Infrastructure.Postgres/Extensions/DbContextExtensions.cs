using AdService.Domain.Aggregates;
using AdService.Domain.Entities;
using AdService.Domain.Enums;
using AdService.Domain.ValueObjects;
using AdService.Infrastructure.Postgres.Data.Seeding.Fakers;
using BuildingBlocks.Seeding;
using Microsoft.EntityFrameworkCore;

namespace AdService.Infrastructure.Postgres.Extensions;

public static class DbContextExtensions
{
    public static void SeedDatabase(this DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder
            .UseSeeding((context, _) =>
            {
                if (context.Set<Ad>().Any())
                    return;

                AddDemoAds(context);
                context.SaveChanges();
            })
            .UseAsyncSeeding(async (context, _, ct) =>
            {
                if (await context.Set<Ad>().AnyAsync(ct))
                    return;

                AddDemoAds(context);
                await context.SaveChangesAsync(ct);
            });
    }

    private static void AddDemoAds(DbContext context)
    {
        var transmissionTypes = TransmissionTypeSnapshotFaker.Fake(3);
        var bodyTypes = BodyTypeSnapshotFaker.Fake(4);
        var driveTypes = AutoDriveTypeSnapshotFaker.Fake(3);
        var fuelTypes = FuelTypeSnapshotFaker.Fake(3);
        var brands = BrandSnapshotFaker.Fake(4);
        var models = ModelSnapshotFaker.Fake(4, brands);
        var generations = GenerationSnapshotFaker.Fake(4, models);
        var engines = EngineSnapshotFaker.Fake(4, generations, fuelTypes);
        var carSnapshots = CarSnapshotFaker.Fake(4, brands, models, generations, engines, transmissionTypes, driveTypes, bodyTypes);
        var money = MoneyFaker.Fake(4, CurrencyFaker.Fake(3));
        var locations = LocationFaker.Fake(4);
        var carOptions = CarOptionFaker.Fake(50);
        var ads = DemoSeller.All.Select(CreateDraft).ToArray();

        ads[1].UpdateCar(carSnapshots[0]);
        ads[1].Update("Ad 1 gfdgsd");

        ads[2].AddImages([AdImage.Of(new Guid("1c5cd26e-64ae-4557-86ce-6bc4a393e5a0")).Value]);

        ads[3].UpdateCar(carSnapshots[1]);
        ads[3].Update(
            title: "Ad 3 sdgdsgsdf",
            price: money[1],
            location: locations[1]);

        ads[3].AddImages(new List<AdImage> { AdImage.Of(new Guid("3288e3d6-fee5-4548-bebd-04417729909d")).Value });
        ads[3].Submit();

        ads[3].Deny(ModerationResult.Of(Guid.NewGuid(), DateTime.UtcNow, DenyReason.COPYRIGHT_VIOLATION, "gsdfg")
            .Value);

        ads[4].UpdateCar(carSnapshots[2]);
        ads[4].Update(
            title: "Ad 4 sdfgsdgf",
            price: money[2],
            location: locations[2]);

        ads[4].AddImages(new List<AdImage> { AdImage.Of(new Guid("3288e3d6-fee5-4548-bebd-04417729909d")).Value });
        ads[4].Submit();

        ads[4].Publish(TimeSpan.FromDays(5), ModerationResult.Of(Guid.CreateVersion7(), DateTime.UtcNow).Value);

        ads[4].UpdateComment(Comment.Create("Comment 1", ads[4].Id).Value);

        ads[5].UpdateCar(carSnapshots[3]);
        ads[5].Update(
            title: "Ad 5 sdgsdgs",
            price: money[3],
            location: locations[3]);

        ads[5].AddImages(new List<AdImage> { AdImage.Of(new Guid("7dea9638-2d79-44d8-8bb1-5edb606b207d")).Value });
        ads[5].AddCarOptions(new List<CarOption> { carOptions[0], carOptions[1], carOptions[2], carOptions[3] });

        ads[5].Submit();

        ads[5].Publish(TimeSpan.FromMicroseconds(5), ModerationResult.Of(Guid.CreateVersion7(), DateTime.UtcNow).Value);

        ads[5].Delete();

        context.Set<CarOption>().AddRange(carOptions);
        context.Set<Ad>().AddRange(ads);
        for (var i = 0; i < ads.Length; i++)
        {
            if (ads[i].Status != AdStatus.DRAFT)
                context.Set<Ad>().Add(CreateDraft(DemoSeller.All[i]));
        }
    }

    private static Ad CreateDraft(DemoSeller seller)
    {
        var contact = SellerContact.Of(
            seller.KeycloakId,
            seller.FirstName,
            PhoneNumber.Of(seller.Phone).Value).Value;

        return Ad.Create(contact).Value;
    }
}
