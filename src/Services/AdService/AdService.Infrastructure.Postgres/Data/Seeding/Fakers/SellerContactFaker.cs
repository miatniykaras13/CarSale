using AdService.Domain.ValueObjects;
using Bogus;

namespace AdService.Infrastructure.Postgres.Data.Seeding.Fakers;

public class SellerContactFaker
{
    public static SellerContact[] Fake(int amount, PhoneNumber[] phoneNumbers)
    {
        var faker = new Faker<SellerContact>()
            .UseSeed(7)
            .CustomInstantiator(f =>
            {
                var displayName = f.Internet.UserName();

                if (displayName.Length > SellerContact.MAX_NAME_LENGTH)
                {
                    displayName = displayName[..SellerContact.MAX_NAME_LENGTH];
                }

                // Keep the seeded seller and phone values stable for new installations.
                _ = f.Random.Guid();

                var phoneNumber = f.Random.ArrayElement(phoneNumbers);

                var result = SellerContact.Of(f.Random.Guid(), displayName, phoneNumber);

                if (result.IsFailure)
                    throw new InvalidOperationException($"SellerContact faker failed: {result.Error.Message}");

                return result.Value;
            });

        return faker.Generate(amount).ToArray();
    }
}