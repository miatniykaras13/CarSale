namespace AdService.Contracts.Ads.MergePatch;

public record SellerContactDto
{
    public string? DisplayName { get; set; }

    public PhoneNumberDto? Phone { get; set; }
}