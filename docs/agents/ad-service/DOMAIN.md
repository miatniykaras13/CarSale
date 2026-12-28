# Ad Service domain

## Advertisement and snapshots

An [`Ad`](../../../src/Services/AdService/AdService.Domain/Aggregates/Ad.cs) is the aggregate for an advertisement. It owns its status, a car snapshot, seller contact, price, location, images, and moderation result.

- The [seller contact](../../../src/Services/AdService/AdService.Domain/ValueObjects/SellerContact.cs) records the ad owner's account ID and the ad's nullable display name and phone number. Ownership checks use `SellerId`.
- The [car snapshot](../../../src/Services/AdService/AdService.Domain/ValueObjects/CarSnapshot.cs) stores the chosen vehicle specifications alongside ad-specific details such as year and mileage. Supported catalog updates can refresh parts of the snapshot.
- An [ad image](../../../src/Services/AdService/AdService.Domain/ValueObjects/AdImage.cs) references the original file and thumbnails stored by File Management.

## Drafts and moderation

- A new draft has only the owner's account ID in its seller contact. The owner can set the name and phone separately through merge patch, even before selecting a car. The [create handler](../../../src/Services/AdService/AdService.Application/Commands/CreateAd/CreateAdHandler.cs) checks the seller's three-ad limit before looking for an existing draft to reuse. Reusing a draft preserves its contact details.
- Submission from draft or denied status requires the seller name and phone, a valid title, at least one image, the required car specifications and year, a price, and a city and region.
- Publication requires an accepted [moderation result](../../../src/Services/AdService/AdService.Domain/ValueObjects/ModerationResult.cs) and sets the expiration time. Denial requires a rejected result.

### Status transitions

| From | Action | To | Who can do it |
| --- | --- | --- | --- |
| No existing draft | Create a draft | `DRAFT` | Authenticated seller |
| `DRAFT` or `DENIED` | [Submit for moderation](../../../src/Services/AdService/AdService.Application/Commands/SubmitAd/SubmitAdHandler.cs) | `PENDING` | Seller who owns the ad |
| `PENDING` | Cancel submission | `DRAFT` | Aggregate only |
| `PENDING` or `PAUSED` | Publish | `PUBLISHED` | Moderator or admin |
| `PENDING` | Deny publication | `DENIED` | Moderator or admin |
| `PUBLISHED` before expiry | Pause | `PAUSED` | Seller who owns the ad |
| `PUBLISHED` or `PAUSED` before expiry | Archive | `ARCHIVED` | Seller who owns the ad |
| `PUBLISHED` or `PAUSED` before expiry | Mark as sold | `SOLD` | Aggregate only |
| Any status, while the ad is unexpired | Delete | `DELETED` | Seller who owns the ad |
| `DELETED` before expiry | Restore | `DRAFT` if the previous status was `DRAFT`, `PENDING`, or `PUBLISHED`. Otherwise, the previous status. | Seller who owns the ad |
| `PUBLISHED` at or after `ExpiresAt` | [Expire](../../../src/Services/AdService/AdService.Application/Commands/ExpireAds/ExpireAdsHandler.cs) | `EXPIRED` | Background job |

**Aggregate only** means the action is defined on `Ad` and has no API endpoint.

## Listing visibility

The [list query](../../../src/Services/AdService/AdService.Application/Queries/GetAds/GetAdsHandler.cs) returns `PUBLISHED`, `ARCHIVED`, and `SOLD` ads to public callers. An authenticated seller also sees their own ads in other states. The [pagination tests](../../../src/Services/AdService/AdService.Tests/Integration/AdsPaginationTests.cs) cover visibility and filtering before paging.
