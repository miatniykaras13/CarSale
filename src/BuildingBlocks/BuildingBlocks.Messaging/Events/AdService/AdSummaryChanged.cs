namespace BuildingBlocks.Messaging.Events.AdService;

public sealed record AdSummaryChanged(
    Guid OwnerId,
    Guid AdId,
    long Revision,
    string Status,
    string? Title,
    string? DisplayName,
    string? PhoneNumber,
    AdSummaryCar? Car,
    AdSummaryPrice? Price)
{
    public const string Queue = "profile-ad-summaries";
}

public sealed record AdSummaryCar(
    string? Brand,
    string? Model,
    string? Generation,
    int? Year,
    string? DriveType,
    string? TransmissionType,
    double? EngineVolume,
    string? FuelType,
    string? BodyType);

public sealed record AdSummaryPrice(int Amount, string Currency);