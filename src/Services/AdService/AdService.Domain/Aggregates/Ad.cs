using System.Text.Json.Serialization;
using AdService.Domain.Entities;
using AdService.Domain.Enums;
using AdService.Domain.Events;
using AdService.Domain.ValueObjects;
using BuildingBlocks.DDD;
using CSharpFunctionalExtensions;

namespace AdService.Domain.Aggregates;

public sealed class Ad : Aggregate<Guid>
{
    public const int MAX_TITLE_LENGTH = 100;
    public const int MIN_TITLE_LENGTH = 10;
    public const int MAX_DESCRIPTION_LENGTH = 400;

    private readonly List<AdImage> _images = [];
    private readonly List<CarOption> _carOptions = [];

    [JsonConstructor]
    private Ad()
    {
    }

    private Ad(
        string? title,
        string? description,
        Money? price,
        Location? location,
        int views,
        CarSnapshot? car,
        SellerContact seller,
        AdStatus status)
    {
        Title = title;
        Description = description;
        Price = price;
        Location = location;
        Views = views;
        CreatedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        Seller = seller;
        Car = car;
        Status = status;
    }

    public string? Title { get; private set; }

    public string? Description { get; private set; }

    public Money? Price { get; private set; }

    public Location? Location { get; private set; }

    public int Views { get; private set; }

    public SellerContact Seller { get; private set; } = null!;

    public CarSnapshot? Car { get; private set; }

    public AdStatus Status { get; private set; }

    public ModerationResult? ModerationResult { get; private set; }

    public DateTime? ExpiresAt { get; private set; }

    public AdStatus? StatusBeforeDeletion { get; private set; }

    public bool IsExpired => ExpiresAt.HasValue && ExpiresAt <= DateTime.UtcNow;

    public bool CanBeModified => Status is AdStatus.PUBLISHED or AdStatus.DENIED or AdStatus.PAUSED or AdStatus.DRAFT;

    public IReadOnlyList<AdImage> Images => _images.AsReadOnly();

    public Comment? Comment { get; private set; }

    public IReadOnlyList<CarOption> CarOptions => _carOptions.AsReadOnly();

    // First state - draft
    public static Result<Ad, Error> Create(SellerContact seller)
    {
        var ad = new Ad
        {
            Id = Guid.CreateVersion7(),
            Seller = seller,
            Status = AdStatus.DRAFT,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "system",
        };

        ad.AddDomainEvent(new AdCreatedEvent(ad));
        return Result.Success<Ad, Error>(ad);
    }

    // Can update only draft, denied, paused and published, can update other fields only if car is not null
    public Result<Ad, Error> Update(
        string? title = null,
        string? description = null,
        Money? price = null,
        Location? location = null,
        SellerContact? seller = null)
    {
        if (IsExpired)
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (!CanBeModified)
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.status.is_conflict",
                "Ad's status must be draft or denied to update"));
        }

        if (Car is null)
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.car_snapshot.is_conflict",
                "Car snapshot should not be null to update other properties"));
        }

        if (title is { Length: > MAX_TITLE_LENGTH or < MIN_TITLE_LENGTH })
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.title.is_conflict",
                $"Title's length must be between {MIN_TITLE_LENGTH} and {MAX_TITLE_LENGTH} to update"));
        }

        if (description is { Length: > MAX_DESCRIPTION_LENGTH })
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.description.is_conflict",
                $"Description's length must be between 0 and {MAX_DESCRIPTION_LENGTH} to update"));
        }

        if (Status is AdStatus.PUBLISHED &&
            ((title is null && Title is null) ||
             (price is null && Price is null) ||
             (location is null && Location is null) ||
             (seller is not null && (seller.DisplayName is null || seller.PhoneNumber is null))))
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.properties.is_conflict",
                $"To update published ad these properties must be provided: title, price, location, seller's display name and seller's phone number"));
        }

        if (title is not null) Title = title;
        if (description is not null) Description = description;
        if (price is not null) Price = price;
        if (location is not null) Location = location;
        if (seller is not null) Seller = seller;

        AddDomainEvent(new AdUpdatedEvent(this));
        return Result.Success<Ad, Error>(this);
    }

    // updating ad with merge patch semantics
    public Result<Ad, Error> UpdateMergePatch(
        string? title,
        string? description,
        Money? price,
        Location? location,
        SellerContact seller)
    {
        if (IsExpired)
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Status is not (AdStatus.DRAFT or AdStatus.DENIED or AdStatus.PUBLISHED or AdStatus.PAUSED))
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.status.is_conflict",
                "Ad's status must be draft, published, paused or denied to update"));
        }

        if (Car is null && (title != Title || description != Description || price != Price || location != Location))
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.car_snapshot.is_conflict",
                "Car snapshot should not be null to update other properties"));
        }

        if (title is { Length: > MAX_TITLE_LENGTH or < MIN_TITLE_LENGTH })
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.title.is_conflict",
                $"Title's length must be between {MIN_TITLE_LENGTH} and {MAX_TITLE_LENGTH} to update"));
        }

        if (description is { Length: > MAX_DESCRIPTION_LENGTH })
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.description.is_conflict",
                $"Description's length must be between 0 and {MAX_DESCRIPTION_LENGTH} to update"));
        }

        if (Status is AdStatus.PUBLISHED &&
            (title is null ||
             price is null ||
             location?.City is null || location.Region is null ||
             seller.DisplayName is null || seller.PhoneNumber is null))
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.properties.is_conflict",
                $"To update published ad these properties must be provided: title, price, location, seller's display name and seller's phone number"));
        }


        Title = title;
        Description = description;
        Price = price;
        Location = location;
        Seller = seller;


        AddDomainEvent(new AdUpdatedEvent(this));
        return Result.Success<Ad, Error>(this);
    }

    public Result<Ad, Error> UpdateCar(CarSnapshot car)
    {
        if (IsExpired)
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Status is not (AdStatus.DRAFT or AdStatus.DENIED or AdStatus.PUBLISHED or AdStatus.PAUSED))
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.status.is_conflict",
                "Ad's status must be draft, published, paused or denied to update"));
        }

        if (Status is AdStatus.PUBLISHED && (
                Car!.CarId != car.CarId ||
                Car!.Brand != car.Brand ||
                Car!.Model != car.Model ||
                Car!.Generation != car.Generation ||
                Car!.Engine != car.Engine ||
                Car!.BodyType != car.BodyType ||
                Car!.DriveType != car.DriveType ||
                Car!.TransmissionType != car.TransmissionType ||
                Car!.Year != car.Year))
        {
            return Result.Failure<Ad, Error>(Error.Domain(
                "ad.car.is_conflict",
                "Cannot change the information about the car when ad is published."));
        }

        Car = car;
        AddDomainEvent(new AdUpdatedEvent(this));
        return Result.Success<Ad, Error>(this);
    }

    // can clear draft or denied
    public UnitResult<Error> Clear()
    {
        if (Status is not (AdStatus.DRAFT or AdStatus.DENIED))
        {
            return UnitResult.Failure<Error>(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be draft or denied to be cleared"));
        }

        Title = null;
        Description = null;
        Price = null;
        Location = null;
        Car = null;

        _images.Clear();
        _carOptions.Clear();

        AddDomainEvent(new AdClearedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // can submit only with status denied or draft
    public UnitResult<Error> Submit()
    {
        if (Status is not (AdStatus.DRAFT or AdStatus.DENIED))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be draft or denied to submit."));
        }

        if (Title is null or { Length: > MAX_TITLE_LENGTH or < MIN_TITLE_LENGTH })
        {
            return UnitResult.Failure(Error.Domain(
                "ad.title.is_conflict",
                $"Title's length must be between {MIN_TITLE_LENGTH} and {MAX_TITLE_LENGTH} to submit"));
        }

        if (_images.Count == 0)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.images.is_conflict",
                "Ad cannot be submitted without any images"));
        }

        if (Car?.Brand is null ||
            Car.Model is null ||
            Car.Generation is null ||
            Car.Engine is null ||
            Car.BodyType is null ||
            Car.DriveType is null ||
            Car.TransmissionType is null ||
            Car.Year is null)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.car_snapshot.is_conflict",
                "Ad cannot be submitted without the car information"));
        }

        if (Price is null)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.price.is_conflict",
                "Ad cannot be submitted without the price"));
        }

        if (Location?.City is null || Location.Region is null)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.location.is_conflict",
                "Ad cannot be submitted without the location information"));
        }

        if (!Seller.IsComplete())
        {
            return UnitResult.Failure(Error.Domain(
                "ad.seller_contact.is_conflict",
                "A valid seller name and phone number are required to submit the ad."));
        }

        Status = AdStatus.PENDING;

        AddDomainEvent(new AdSubmittedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // can cancel submission only with status pending
    public UnitResult<Error> CancelSubmission()
    {
        if (Status != AdStatus.PENDING)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be pending to cancel submitting."));
        }

        Status = AdStatus.DRAFT;

        AddDomainEvent(new AdSubmissionCanceledEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // Publishing only if moderated and not published yet
    public UnitResult<Error> Publish(TimeSpan lifespan, ModerationResult moderationResult)
    {
        if (Status is not (AdStatus.PENDING or AdStatus.PAUSED))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be pending or paused to publish."));
        }

        if (!moderationResult.IsAccepted)
        {
            return UnitResult.Failure(Error.Domain(
                "moderation_result.is_conflict",
                "Ad is not accepted to be published"));
        }

        Status = AdStatus.PUBLISHED;
        ExpiresAt = DateTime.UtcNow.Add(lifespan);
        ModerationResult = moderationResult;

        AddDomainEvent(new AdPublishedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // Moderator can only deny a pending ad
    public UnitResult<Error> Deny(ModerationResult result)
    {
        if (Status != AdStatus.PENDING)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be pending to deny."));
        }

        if (result.IsAccepted)
        {
            return UnitResult.Failure(Error.Domain(
                "moderation_result.is_conflict",
                $"Moderation result must not be accepted to deny publication"));
        }

        Status = AdStatus.DENIED;
        ModerationResult = result;

        AddDomainEvent(new AdDeniedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // when deleted ad cannot be seen by users and can't be modified
    public UnitResult<Error> Delete()
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        StatusBeforeDeletion = Status;
        Status = AdStatus.DELETED;

        AddDomainEvent(new AdDeletedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // restores a deleted ad
    public UnitResult<Error> Restore()
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Status is not AdStatus.DELETED)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                "Ad's status must be deleted to restore."));
        }

        if (StatusBeforeDeletion is AdStatus.PUBLISHED or AdStatus.DRAFT or AdStatus.PENDING)
            Status = AdStatus.DRAFT;
        else
            Status = StatusBeforeDeletion!.Value;

        StatusBeforeDeletion = null;

        AddDomainEvent(new AdRestoredEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // when archived it can't be updated, submitted, paused or published
    public UnitResult<Error> Archive()
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be deleted."));
        }

        if (Status is not (AdStatus.PUBLISHED or AdStatus.PAUSED))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be published or paused to archive."));
        }

        Status = AdStatus.ARCHIVED;

        AddDomainEvent(new AdArchivedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // when paused, it is not visible on a marketplace
    public UnitResult<Error> Pause()
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Status != AdStatus.PUBLISHED)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be published to pause."));
        }

        Status = AdStatus.PAUSED;

        AddDomainEvent(new AdPausedEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // when sold, it is not visible on a marketplace
    public UnitResult<Error> Sell()
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Status is not (AdStatus.PUBLISHED or AdStatus.PAUSED))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                "Ad's status must be published or paused to sell."));
        }

        Status = AdStatus.SOLD;

        AddDomainEvent(new AdSoldEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> Expire()
    {
        if (Status == AdStatus.EXPIRED)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.already_expired",
                "Ad is already expired."));
        }

        if (!IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_not_expired",
                "Ad is not expired yet."));
        }

        Status = AdStatus.EXPIRED;

        AddDomainEvent(new AdExpiredEvent(this));
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    // cannot add existing images
    public UnitResult<Error> AddImages(IList<AdImage> images)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Status is not (AdStatus.DRAFT or AdStatus.PAUSED or AdStatus.PUBLISHED or AdStatus.DENIED))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                $"Ad's status must be published, paused, draft or denied to archive."));
        }

        if (images.Any(i => _images.Contains(i)))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.images.already_exist",
                "Such images already exist"));
        }

        _images.AddRange(images);
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> RemoveImage(Guid imageId)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        var image = _images.SingleOrDefault(i => i.Id == imageId);

        if (image is null)
        {
            return UnitResult.Failure(Error.NotFound(
                "ad.image.not_found",
                $"Ad does not contain image with id {imageId}"));
        }

        _images.Remove(image);
        AddDomainEvent(new AdUpdatedEvent(this));
        AddDomainEvent(new ImageRemovedEvent(image));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> UpdateComment(Comment comment)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        Comment = comment;
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> RemoveComment()
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (Comment is null)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.comment.doesnt_exist",
                "No comment in this ad."));
        }

        Comment = null;
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> AddCarOptions(IList<CarOption> carOptions)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (carOptions.Any(o => _carOptions.Contains(o)))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.car_options.already_exist",
                "Such car options already exist"));
        }

        _carOptions.AddRange(carOptions);
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> AddCarOption(CarOption carOption)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (_carOptions.Contains(carOption))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.car_option.already_exist",
                "Such car option already exist in this ad"));
        }

        _carOptions.Add(carOption);
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> RemoveCarOption(CarOption carOption)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (!_carOptions.Contains(carOption))
        {
            return UnitResult.Failure(Error.Domain(
                "ad.car_option.does_not_exist",
                "Such car option does not exist in this ad"));
        }

        _carOptions.Remove(carOption);
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }

    public UnitResult<Error> IncreaseViews(int number = 1)
    {
        if (IsExpired)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.is_expired",
                "Ad is expired and it cannot be modified."));
        }

        if (number < 1)
        {
            return UnitResult.Failure(Error.Domain(
                "ad_views.increase_number.is_invalid",
                "Number of views to increase must be greater than 0."));
        }

        if (Status is not AdStatus.PUBLISHED)
        {
            return UnitResult.Failure(Error.Domain(
                "ad.status.is_conflict",
                "Ad's status must be published to increase views."));
        }

        Views += number;
        AddDomainEvent(new AdUpdatedEvent(this));
        return UnitResult.Success<Error>();
    }
}