namespace BuildingBlocks.Seeding;

public sealed record DemoSeller(Guid KeycloakId, string Username, string FirstName, string LastName, string Phone)
{
    public string Email => $"{Username}@test.com";

    public static IReadOnlyList<DemoSeller> All { get; } =
    [
        new(new("8277ffa8-2a66-2904-e932-148baf54e41f"), "alex", "Alex", "Smith", "+375291000001"),
        new(new("3fdd372f-0f16-5f85-705e-1d90df5506a4"), "bob", "Bob", "Jones", "+375291000002"),
        new(new("2d55485d-5525-3548-5545-5f607edc59ca"), "tom", "Tom", "Brown", "+375291000003"),
        new(new("3b4ad897-ed7c-1e7e-4be9-5657b4ca989d"), "anna", "Anna", "White", "+375291000004"),
        new(new("d20eaf77-8c72-e70e-54e9-33388cc5b8e1"), "kate", "Kate", "Green", "+375291000005"),
        new(new("1fc85224-4630-24ac-3ba9-8eaeb74f07ee"), "max", "Max", "Harris", "+375291000006"),
        new(new("b715afc6-a42e-4e90-91f8-8e735d735ef9"), "vlad", "vlad", "vlad", "+375291234567"),
    ];
}
