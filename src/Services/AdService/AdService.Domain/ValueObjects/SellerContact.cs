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


    public static Result<SellerContact, Error> Of(
        Guid sellerId,
        string? displayName,
        PhoneNumber? phoneNumber)
    {
        if (displayName?.Length > MAX_NAME_LENGTH)
        {
            return Result.Failure<SellerContact, Error>(Error.Domain(
                // Preserve the error code returned to existing API clients.
                "seller_snapshot.display_name.is.conflict",
                $"Display name must be less than or equal to {MAX_NAME_LENGTH}."));
        }

        SellerContact contact = new(sellerId, displayName, phoneNumber);
        return Result.Success<SellerContact, Error>(contact);
    }
}