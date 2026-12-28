using AdService.Domain.Aggregates;
using AdService.Domain.Enums;
using AdService.Domain.Events;
using AdService.Domain.ValueObjects;
using BuildingBlocks.Errors;
using FluentAssertions;
using Xunit;

namespace AdService.Tests.Unit;

public class AdTests
{
    [Fact]
    public void Create_ReturnsAdWithStatusDraftAndHasAdCreatedEvent()
    {
        var ad = GetAd();

        ad.CreatedBy.Should().Be("system");
        ad.Status.Should().Be(AdStatus.DRAFT);
        ad.DomainEvents.Should().Contain(new AdCreatedEvent(ad));
    }

    [Fact]
    public void Update_ExpectUpdatedAdAndAdUpdatedEventWhenStatusDraft()
    {
        var ad = GetAd();

        ad.UpdateCar(GetCarSnapshot());

        ad.Update(title: "Lorem ipsum");

        ad.Title.Should().Be("Lorem ipsum");
        ad.Description.Should().Be(null);
        ad.DomainEvents.Should().Contain(new AdUpdatedEvent(ad));
    }

    [Fact]
    public void Update_ExpectDomainErrorWhenTitleIsConflict()
    {
        var ad = GetAd();

        var result = ad.Update(title: "Lorem");

        result.Error.Type.Should().Be(ErrorType.DOMAIN);
        result.IsFailure.Should().Be(true);
        ad.DomainEvents.Should().NotContain(new AdUpdatedEvent(ad));
    }

    [Fact]
    public void Publish_ExpectDomainErrorWhenStatusIsConflict()
    {
        var ad = GetAd();

        ad.Update(title: "Lorem ipsum");

        var result = ad.Publish(TimeSpan.FromHours(7), GetSuccessfulModerationResult());

        result.Error.Type.Should().Be(ErrorType.DOMAIN);
        result.IsFailure.Should().Be(true);
        ad.DomainEvents.Should().NotContain(new AdPublishedEvent(ad));
    }

    [Fact]
    public void Submit_ExpectDomainErrorWhenPropertiesAreConflict()
    {
        var ad = GetAd();

        ad.Update(title: "Lorem ipsum");

        var result = ad.Submit();

        result.IsFailure.Should().Be(true);
        result.Error.Type.Should().Be(ErrorType.DOMAIN);
        ad.DomainEvents.Should().NotContain(new AdSubmittedEvent(ad));
    }

    [Fact]
    public void Submit_ExpectAdStatusPendingAndAdSubmittedEvent()
    {
        var ad = GetAd();

        ad.UpdateCar(GetCarSnapshot());
        ad.Update(
            title: "Lorem ipsum",
            price: GetMoney(),
            location: GetLocation());

        ad.AddImages(new List<AdImage>([AdImage.Of(Guid.NewGuid()).Value]));
        var result = ad.Submit();

        result.IsSuccess.Should().Be(true);
        ad.Status.Should().Be(AdStatus.PENDING);
        ad.DomainEvents.Should().Contain(new AdSubmittedEvent(ad));
    }

    [Theory]
    [InlineData(AdStatus.DRAFT, false, false)]
    [InlineData(AdStatus.DRAFT, false, true)]
    [InlineData(AdStatus.DRAFT, true, false)]
    [InlineData(AdStatus.DRAFT, true, true)]
    [InlineData(AdStatus.DENIED, false, false)]
    [InlineData(AdStatus.DENIED, false, true)]
    [InlineData(AdStatus.DENIED, true, false)]
    [InlineData(AdStatus.DENIED, true, true)]
    public void Submit_RequiresBothContactsOnlyAtModeration(AdStatus status, bool hasName, bool hasPhone)
    {
        var ad = GetAd();
        ad.UpdateCar(GetCarSnapshot());
        ad.Update(title: "Lorem ipsum", price: GetMoney(), location: GetLocation());
        ad.AddImages(GetImages());
        if (status == AdStatus.DENIED)
        {
            ad.Submit().IsSuccess.Should().BeTrue();
            ad.Deny(GetFailedModerationResult()).IsSuccess.Should().BeTrue();
        }

        var contact = SellerContact.Of(ad.Seller.SellerId, hasName ? "Seller" : null, hasPhone ? GetPhoneNumber() : null);
        ad.UpdateMergePatch(ad.Title, ad.Description, ad.Price, ad.Location, contact.Value).IsSuccess.Should().BeTrue();
        var before = ad.DomainEvents.ToArray();

        var result = ad.Submit();

        if (hasName && hasPhone)
        {
            result.IsSuccess.Should().BeTrue();
            ad.Status.Should().Be(AdStatus.PENDING);
            ad.DomainEvents.Skip(before.Length).Should().Contain(new AdSubmittedEvent(ad));
        }
        else
        {
            result.IsFailure.Should().BeTrue();
            result.Error.Code.Should().Be("ad.seller_contact.is_conflict");
            ad.Status.Should().Be(status);
            ad.DomainEvents.Should().Equal(before);
        }
    }

    [Fact]
    public void Deny_ExpectAdStatusDeniedAndAdDeniedEvent()
    {
        var ad = GetAd();
        ad.UpdateCar(GetCarSnapshot());
        ad.Update(
            title: "Lorem ipsum",
            price: GetMoney(),
            location: GetLocation());

        ad.AddImages(GetImages());
        ad.Submit();

        var result = ad.Deny(GetFailedModerationResult());

        result.IsSuccess.Should().Be(true);
        ad.Status.Should().Be(AdStatus.DENIED);
        ad.DomainEvents.Should().Contain(new AdDeniedEvent(ad));
    }

    [Fact]
    public void Publish_ExpectAdStatusPublishedAndAdPublishedEvent()
    {
        var ad = GetAd();

        ad.UpdateCar(GetCarSnapshot());
        ad.Update(
            title: "Lorem ipsum",
            price: GetMoney(),
            location: GetLocation());

        ad.AddImages(GetImages());
        ad.Submit();

        var result = ad.Publish(TimeSpan.FromHours(7), GetSuccessfulModerationResult());

        result.IsSuccess.Should().Be(true);
        ad.Status.Should().Be(AdStatus.PUBLISHED);
        ad.DomainEvents.Should().Contain(new AdPublishedEvent(ad));
    }

    [Fact]
    public void Publish_ExpectConflictErrorWhenModerationResultNotAccepted()
    {
        var ad = GetAd();

        ad.UpdateCar(GetCarSnapshot());
        ad.Update(
            title: "Lorem ipsum",
            price: GetMoney(),
            location: GetLocation());

        ad.AddImages(GetImages());
        ad.Submit();

        var result = ad.Publish(TimeSpan.FromHours(7), GetFailedModerationResult());

        result.IsFailure.Should().Be(true);
        ad.Status.Should().NotBe(AdStatus.PUBLISHED);
        ad.DomainEvents.Should().NotContain(new AdPublishedEvent(ad));
    }

    [Fact]
    public void Expire_ExpectConflictErrorWhenAdNotExpiredYet()
    {
        var ad = GetAd();

        ad.UpdateCar(GetCarSnapshot());
        ad.Update(
            title: "Lorem ipsum",
            price: GetMoney(),
            location: GetLocation());

        ad.AddImages(GetImages());
        ad.Submit();

        ad.Publish(TimeSpan.FromHours(7), GetSuccessfulModerationResult());

        var result = ad.Expire();

        result.IsFailure.Should().Be(true);
        ad.Status.Should().NotBe(AdStatus.EXPIRED);
        ad.DomainEvents.Should().NotContain(new AdExpiredEvent(ad));
    }

    [Fact]
    public void Pause_ExpectAdStatusPausedAndAdPausedEvent()
    {
        var ad = GetAd();

        ad.UpdateCar(GetCarSnapshot());
        ad.Update(
            title: "Lorem ipsum",
            price: GetMoney(),
            location: GetLocation());

        ad.AddImages(GetImages());
        ad.Submit();

        ad.Publish(TimeSpan.FromHours(7), GetSuccessfulModerationResult());

        var result = ad.Pause();

        result.IsSuccess.Should().Be(true);
        ad.Status.Should().Be(AdStatus.PAUSED);
        ad.DomainEvents.Should().Contain(new AdPausedEvent(ad));
    }

    private CarSnapshot GetCarSnapshot() =>
        CarSnapshot.Of(
            Guid.CreateVersion7(),
            GetBrandSnapshot(),
            GetModelSnapshot(),
            GetGenerationSnapshot(),
            GetEngineSnapshot(),
            GetAutoDriveTypeSnapshot(),
            GetTransmissionTypeSnapshot(),
            GetBodyTypeSnapshot(),
            2015,
            null,
            20000,
            3.5f,
            "black").Value;

    private TransmissionTypeSnapshot GetTransmissionTypeSnapshot() => TransmissionTypeSnapshot.Of(1, "Manual").Value;

    private AutoDriveTypeSnapshot GetAutoDriveTypeSnapshot() => AutoDriveTypeSnapshot.Of(1, "FWD").Value;

    private BodyTypeSnapshot GetBodyTypeSnapshot() => BodyTypeSnapshot.Of(1, "Liftback").Value;

    private FuelTypeSnapshot GetFuelTypeSnapshot() => FuelTypeSnapshot.Of(1, "Hybrid").Value;


    private BrandSnapshot GetBrandSnapshot() => BrandSnapshot.Of(1, "Toyota").Value;

    private ModelSnapshot GetModelSnapshot() => ModelSnapshot.Of(2, "Prius", 1).Value;

    private GenerationSnapshot GetGenerationSnapshot() =>
        GenerationSnapshot.Of(3, "III - Restyling", 2, 1999, 2004).Value;

    private EngineSnapshot GetEngineSnapshot() =>
        EngineSnapshot.Of(4, "2.0 HEV", 300, 2.5f, GetFuelTypeSnapshot(), 3).Value;


    private Money GetMoney() => Money.Of(Currency.Of("BYN").Value, 1200).Value;

    private SellerContact GetSellerContact(Guid sellerId) =>
        SellerContact.Of(sellerId, "gsd", GetPhoneNumber()).Value;

    private Location GetLocation() => Location.Of("fdasgs", "fdgsgs").Value;

    private PhoneNumber GetPhoneNumber() => PhoneNumber.Of("+375297304300").Value;

    private Ad GetAd() => Ad.Create(GetSellerContact(Guid.CreateVersion7())).Value;

    private ModerationResult GetFailedModerationResult() =>
        ModerationResult.Of(Guid.NewGuid(), DateTime.UtcNow, DenyReason.FRAUD_SUSPICION).Value;

    private ModerationResult GetSuccessfulModerationResult() =>
        ModerationResult.Of(Guid.NewGuid(), DateTime.UtcNow).Value;

    private IList<AdImage> GetImages() => new List<AdImage>([AdImage.Of(Guid.NewGuid()).Value]);
}