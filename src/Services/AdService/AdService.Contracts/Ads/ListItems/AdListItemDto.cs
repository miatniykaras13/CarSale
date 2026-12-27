using AdService.Contracts.Ads.Default;

namespace AdService.Contracts.Ads.ListItems;

public record AdListItemDto(
    Guid AdId,
    string? Title,
    string? Description,
    string Status,
    CarSnapshotListItemDto? Car,
    SellerContactDto Seller,
    Guid? ImageId,
    List<MoneyDto> Prices,
    LocationDto? Location)
{
    public string? ImageUrl { get; set; }
}