using System.Text.Json.Serialization;
using BuildingBlocks.Errors;
using CSharpFunctionalExtensions;
using ProfileService.Domain.Events;
using ProfileService.Domain.ValueObjects;

namespace ProfileService.Domain.Aggregates;

public sealed class UserProfile : Aggregate<Guid>
{
    public const int MAX_NAME_LENGTH = 100;
    public const int MAX_SURNAME_LENGTH = 100;

    public const int MAX_USERNAME_LENGTH = 255;

    private readonly List<AdSnapshot> _ads = [];

    public Guid KeycloakId { get; private set; }

    public Email Email { get; private set; } = null!;

    public string Username { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public string Surname { get; private set; } = null!;

    public PhoneNumber PhoneNumber { get; private set; }

    public Guid? Picture { get; private set; }

    public IReadOnlyList<AdSnapshot> Ads => _ads.AsReadOnly();

    [JsonConstructor]
    private UserProfile()
    {
    }

    private UserProfile(
        Guid keycloakId,
        Email email,
        string username,
        string name,
        string surname,
        PhoneNumber phoneNumber,
        Guid? picture)
    {
        KeycloakId = keycloakId;
        Email = email;
        Username = username;
        Name = name;
        Surname = surname;
        PhoneNumber = phoneNumber;
        Picture = picture;
    }

    public static Result<UserProfile, Error> Create(
        Guid keycloakId,
        Email email,
        string username,
        string name,
        string surname,
        PhoneNumber phoneNumber,
        Guid? pictureId = null)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > MAX_USERNAME_LENGTH)
            return Result.Failure<UserProfile, Error>(Error.Validation($"Username must be between 1 and {MAX_USERNAME_LENGTH} characters."));

        if (string.IsNullOrWhiteSpace(name) || name.Length > MAX_NAME_LENGTH)
        {
            return Result.Failure<UserProfile, Error>(
                Error.Validation($"Name must be between 1 and {MAX_NAME_LENGTH} characters"));
        }

        if (string.IsNullOrWhiteSpace(surname) || surname.Length > MAX_SURNAME_LENGTH)
        {
            return Result.Failure<UserProfile, Error>(
                Error.Validation($"Surname must be between 1 and {MAX_SURNAME_LENGTH} characters"));
        }

        if (pictureId == Guid.Empty)
            return Result.Failure<UserProfile, Error>(Error.Validation("picture", "Picture ID must be a non-empty GUID."));

        var now = DateTime.UtcNow;
        var profile = new UserProfile
        {
            Id = Guid.CreateVersion7(),
            KeycloakId = keycloakId,
            Email = email,
            Username = username,
            Name = name,
            Surname = surname,
            PhoneNumber = phoneNumber,
            Picture = pictureId,
            CreatedAt = now,
            CreatedBy = username,
            UpdatedAt = now,
            UpdatedBy = username,
        };

        profile.AddDomainEvent(new UserProfileCreatedEvent(profile));
        return Result.Success<UserProfile, Error>(profile);
    }

    public Result<UserProfile, Error> UpdateProfile(
        string? name = null,
        string? surname = null)
    {
        if (name is not null)
        {
            if (name.Length > MAX_NAME_LENGTH)
            {
                return Result.Failure<UserProfile, Error>(
                    Error.Domain("name.is_conflict", $"Name must be between 1 and {MAX_NAME_LENGTH} characters"));
            }

            Name = name;
        }

        if (surname is not null)
        {
            if (surname.Length > MAX_SURNAME_LENGTH)
            {
                return Result.Failure<UserProfile, Error>(
                    Error.Domain($"Surname must be between 1 and {MAX_SURNAME_LENGTH} characters"));
            }

            Surname = surname;
        }

        UpdatedAt = DateTime.UtcNow;
        AddDomainEvent(new UserProfileUpdatedEvent(this));
        return Result.Success<UserProfile, Error>(this);
    }

    public Result<UserProfile, Error> ReplaceProfile(
        string username,
        Email email,
        string name,
        string surname,
        PhoneNumber phoneNumber)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > MAX_USERNAME_LENGTH)
            return Result.Failure<UserProfile, Error>(Error.Validation("username", $"Username must be between 1 and {MAX_USERNAME_LENGTH} characters."));

        if (string.IsNullOrWhiteSpace(name) || name.Length > MAX_NAME_LENGTH)
            return Result.Failure<UserProfile, Error>(Error.Validation("name", $"Name must be between 1 and {MAX_NAME_LENGTH} characters."));

        if (string.IsNullOrWhiteSpace(surname) || surname.Length > MAX_SURNAME_LENGTH)
            return Result.Failure<UserProfile, Error>(Error.Validation("surname", $"Surname must be between 1 and {MAX_SURNAME_LENGTH} characters."));

        if (Username == username && Email == email && Name == name && Surname == surname &&
            PhoneNumber == phoneNumber)
            return Result.Success<UserProfile, Error>(this);

        Username = username;
        Email = email;
        Name = name;
        Surname = surname;
        PhoneNumber = phoneNumber;
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = username;
        AddDomainEvent(new UserProfileUpdatedEvent(this));

        return Result.Success<UserProfile, Error>(this);
    }

    public Result<UserProfile, Error> UpdatePicture(Guid picture)
    {
        if (picture == Guid.Empty)
            return Result.Failure<UserProfile, Error>(Error.Validation("picture", "Picture ID must be a non-empty GUID."));

        if (Picture == picture)
            return Result.Success<UserProfile, Error>(this);

        Picture = picture;
        UpdatedAt = DateTime.UtcNow;
        AddDomainEvent(new UserProfileUpdatedEvent(this));
        return Result.Success<UserProfile, Error>(this);
    }

    public void ProjectAd(AdSnapshot snapshot)
    {
        var current = _ads.SingleOrDefault(x => x.AdId == snapshot.AdId);
        if (current is not null)
        {
            if (current.Revision >= snapshot.Revision)
                return;

            _ads.Remove(current);
        }

        // Projection updates do not count as profile edits.
        _ads.Add(snapshot);
    }

    public Result<UserProfile, Error> AddAdSnapshot(AdSnapshot adSnapshot)
    {
        if (_ads.Any(a => a.AdId == adSnapshot.AdId))
            return Result.Failure<UserProfile, Error>(Error.Conflict("Ad snapshot already exists"));

        _ads.Add(adSnapshot);
        UpdatedAt = DateTime.UtcNow;
        AddDomainEvent(new AdSnapshotAddedEvent(this, adSnapshot));
        return Result.Success<UserProfile, Error>(this);
    }

    public Result<UserProfile, Error> UpdateAdSnapshot(AdSnapshot adSnapshot)
    {
        var existingAd = _ads.FirstOrDefault(a => a.AdId == adSnapshot.AdId);
        if (existingAd is null)
            return Result.Failure<UserProfile, Error>(Error.NotFound("Ad snapshot not found"));

        _ads.Remove(existingAd);
        _ads.Add(adSnapshot);
        UpdatedAt = DateTime.UtcNow;
        AddDomainEvent(new AdSnapshotUpdatedEvent(this, adSnapshot));
        return Result.Success<UserProfile, Error>(this);
    }

    public Result<UserProfile, Error> RemoveAdSnapshot(string adId)
    {
        var adSnapshot = _ads.FirstOrDefault(a => a.AdId == adId);
        if (adSnapshot is null)
            return Result.Failure<UserProfile, Error>(Error.NotFound("Ad snapshot not found"));

        _ads.Remove(adSnapshot);
        UpdatedAt = DateTime.UtcNow;
        AddDomainEvent(new AdSnapshotRemovedEvent(this, adId));
        return Result.Success<UserProfile, Error>(this);
    }
}
