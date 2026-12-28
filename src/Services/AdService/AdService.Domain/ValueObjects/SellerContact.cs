using System.Text.Json.Serialization;
using CSharpFunctionalExtensions;

namespace AdService.Domain.ValueObjects;

public record SellerContact
{
    public const int MAX_NAME_LENGTH = 50;

    public Guid SellerId { get; private set; }

    public string? DisplayName { get; private set; }

    public PhoneNumber? PhoneNumber { get; private set; }

    protected SellerContact()
    {
    }

    [JsonConstructor]
    private SellerContact(
        Guid sellerId,
        string? displayName,
        PhoneNumber? phoneNumber)
    {
        SellerId = sellerId;
        DisplayName = displayName;
        PhoneNumber = phoneNumber;
    }


    private static bool IsValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MAX_NAME_LENGTH && !name.Contains('\0');

    public bool IsComplete() =>
        DisplayName is not null && IsValidName(DisplayName) && PhoneNumber is not null && PhoneNumber.IsValid();

    public static Result<SellerContact, Error> Of(
        Guid sellerId,
        string? displayName,
        PhoneNumber? phoneNumber)
    {
        if (displayName is not null && !IsValidName(displayName))
        {
            return Result.Failure<SellerContact, Error>(Error.Validation(
                "seller.display_name",
                $"Display name must contain 1–{MAX_NAME_LENGTH} characters and cannot be blank or contain null characters."));
        }

        SellerContact contact = new(sellerId, displayName, phoneNumber);
        return Result.Success<SellerContact, Error>(contact);
    }
}