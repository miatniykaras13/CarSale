namespace AdService.Contracts.Ads.Default;

public record SellerContactDto(
    Guid SellerId,
    string? DisplayName,
    PhoneNumberDto? PhoneNumber);