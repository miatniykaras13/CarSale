using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdService.Application.Commands.CreateAd;
using AdService.Contracts.Ads.Default;
using AdService.Contracts.Ads.Extended;
using AdService.Domain.Enums;
using AdService.Domain.ValueObjects;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AdService.Tests.Integration;

public class CreateAdTests(AdsApi fixture) : IClassFixture<AdsApi>
{
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreatesDraftWithJwtOwnerAndNoContacts(bool spoof)
    {
        var owner = Guid.NewGuid();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads");
        if (spoof)
            request.Content = JsonContent.Create(new { sellerId = Guid.NewGuid(), displayName = "Injected", phoneNumber = "+375291234567" });
        fixture.Authorize(request, owner);
        using var response = await fixture.Client.SendAsync(request);
        var created = await ReadCreationResponse(response, HttpStatusCode.Created);

        created.AdExisted.Should().BeFalse();
        response.Headers.Location!.AbsolutePath.Should().Be($"/ads/{created.AdId}");
        var details = await GetDetails(created.AdId, owner);
        details.AdStatus.Should().Be("DRAFT");
        details.Seller.Should().Be(new SellerContactDto(owner, null, null));
        await using var db = fixture.CreateContext();
        var ad = await db.Ads.SingleAsync(x => x.Id == created.AdId);
        ad.CreatedBy.Should().Be("system");
        ad.Seller.SellerId.Should().Be(owner);
        ad.Seller.DisplayName.Should().BeNull();
        ad.Seller.PhoneNumber.Should().BeNull();
    }

    [PostgresTheory]
    [InlineData(1, "+375291234567")]
    [InlineData(50, "+123456789012345")]
    public async Task CanPatchContactsIndependentlyBeforeChoosingACar(int length, string number)
    {
        var owner = Guid.NewGuid();
        var draft = await CreateDraft(owner);
        var displayName = new string('A', length);
        using var name = await Patch(draft.AdId, owner, new { seller = new { displayName } });
        name.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetDetails(draft.AdId, owner)).Seller.Should().Be(new SellerContactDto(owner, displayName, null));

        using var phone = await Patch(draft.AdId, owner, new { seller = new { phone = new { number } } });
        phone.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetDetails(draft.AdId, owner)).Seller.Should().Be(new SellerContactDto(owner, displayName, new PhoneNumberDto(number)));

        using var title = await Patch(draft.AdId, owner, new { title = "A valid title" });
        title.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [PostgresTheory]
    [InlineData("", "+375291234567")]
    [InlineData("  ", "+375291234567")]
    [InlineData("Sell\0er", "+375291234567")]
    [InlineData("123456789012345678901234567890123456789012345678901", "+375291234567")]
    [InlineData("Seller", "375291234567")]
    [InlineData("Seller", "+0123456789")]
    [InlineData("Seller", "+12345")]
    [InlineData("Seller", "+1234567890123456")]
    [InlineData("Seller", "+375291234567x")]
    [InlineData("Seller", "+375291234567\n")]
    [InlineData("Seller", "+1٢345678")]
    [InlineData(42, "+375291234567")]
    [InlineData("Seller", 12345678)]
    public async Task InvalidContactInputReturnsBadRequestWithoutSaving(object displayName, object number)
    {
        var owner = Guid.NewGuid();
        var draft = await CreateDraft(owner);
        using var response = await Patch(draft.AdId, owner, new { seller = new { displayName, phone = new { number } } });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetDetails(draft.AdId, owner)).Seller.Should().Be(new SellerContactDto(owner, null, null));
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task MissingOrInvalidAuthenticationReturnsUnauthorizedWithoutSaving(string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var before = await CountAds();
        using var response = await fixture.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CountAds()).Should().Be(before);
    }

    [PostgresFact]
    public async Task ValidDraftReuseKeepsContactsAndLimitAppliesBeforeReuse()
    {
        var owner = Guid.NewGuid();
        var first = await CreateDraft(owner, "First", "+375291234567");

        using var retry = await SendCreation(owner);
        var reused = await ReadCreationResponse(retry, HttpStatusCode.OK);
        reused.Should().Be(new CreateAdResponse(first.AdId, AdExisted: true));
        (await GetDetails(first.AdId, owner)).Seller.Should()
            .Be(new SellerContactDto(owner, "First", new PhoneNumberDto("+375291234567")));

        await PauseForNextDraft(first.AdId);
        var second = await CreateDraft(owner, "Second", "+375331234567");
        await PauseForNextDraft(second.AdId);
        await CreateDraft(owner, "Third", "+375441234567");

        using var atLimit = await SendCreation(owner);
        atLimit.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var page = await fixture.GetPageAsync($"sellerId={owner}", owner);
        page.Items.Should().HaveCount(3);
    }

    [PostgresFact]
    public async Task OnlyOwnerCanPatchContactsAndListAgreesWithCachedDetailsForEachAd()
    {
        var owner = Guid.NewGuid();
        var first = await CreateDraft(owner, "First", "+375291234567");
        await using (var db = fixture.CreateContext())
        {
            var ad = await db.Ads.SingleAsync(ad => ad.Id == first.AdId);
            var car = CarSnapshot.Of(null, null, null, null, null, null, null, null, 2004, null, null, null, null);
            ad.UpdateCar(car.Value).IsSuccess.Should().BeTrue();
            await db.SaveChangesAsync();
        }

        await PauseForNextDraft(first.AdId);
        var second = await CreateDraft(owner, "Second", "+375331234567");

        var original = (await GetDetails(first.AdId, owner)).Seller;
        var other = (await GetDetails(second.AdId, owner)).Seller;
        fixture.Commands.Queries.Clear();
        (await GetDetails(first.AdId, owner)).Seller.Should().Be(original);
        (await GetDetails(second.AdId, owner)).Seller.Should().Be(other);
        fixture.Commands.Queries.Should().BeEmpty();

        using var forbidden = await EditContacts(first.AdId, Guid.NewGuid());
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await GetDetails(first.AdId, owner)).Seller.Should().Be(original);

        using var allowed = await EditContacts(first.AdId, owner);
        allowed.StatusCode.Should().Be(
            HttpStatusCode.OK,
            "the response body was {0}",
            await allowed.Content.ReadAsStringAsync());

        var edited = (await GetDetails(first.AdId, owner)).Seller;
        edited.Should().Be(new SellerContactDto(owner, "Edited", new PhoneNumberDto("+375251234567")));
        (await GetDetails(second.AdId, owner)).Seller.Should().Be(other);
        fixture.Commands.Queries.Clear();
        (await GetDetails(first.AdId, owner)).Seller.Should().Be(edited);
        (await GetDetails(second.AdId, owner)).Seller.Should().Be(other);
        fixture.Commands.Queries.Should().BeEmpty();

        var page = await fixture.GetPageAsync($"sellerId={owner}", owner);
        page.Items.Should().HaveCount(2);
        page.Items.Single(ad => ad.AdId == first.AdId).Seller.Should().Be(edited);
        page.Items.Single(ad => ad.AdId == second.AdId).Seller.Should().Be(other);
    }

    [PostgresFact]
    public async Task SwaggerDocumentsBodylessCreation()
    {
        using var document = await fixture.Client.GetFromJsonAsync<JsonDocument>("/swagger/v1/swagger.json");
        var operation = document!.RootElement.GetProperty("paths").GetProperty("/ads").GetProperty("post");
        operation.TryGetProperty("requestBody", out _).Should().BeFalse();
    }

    private static async Task<CreateAdResponse> ReadCreationResponse(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.Should().Be(status, "the response body was {0}", await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CreateAdResponse>())!;
    }

    private async Task<int> CountAds()
    {
        await using var db = fixture.CreateContext();
        return await db.Ads.CountAsync();
    }

    private async Task<CreateAdResponse> CreateDraft(Guid owner, string? displayName = null, string? number = null)
    {
        using var response = await SendCreation(owner);
        var created = await ReadCreationResponse(response, HttpStatusCode.Created);
        if (displayName is not null)
        {
            using var patch = await Patch(created.AdId, owner, new { seller = new { displayName, phone = new { number } } });
            patch.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        return created;
    }

    private async Task<HttpResponseMessage> SendCreation(Guid owner)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads");
        fixture.Authorize(request, owner);
        return await fixture.Client.SendAsync(request);
    }

    private async Task<AdDto> GetDetails(Guid adId, Guid owner)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/ads/{adId}");
        fixture.Authorize(request, owner);
        using var response = await fixture.Client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK, "the response body was {0}", await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AdDto>())!;
    }

    private async Task PauseForNextDraft(Guid adId)
    {
        await using var db = fixture.CreateContext();
        await db.Ads.Where(ad => ad.Id == adId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(ad => ad.Status, AdStatus.PAUSED));
    }

    private Task<HttpResponseMessage> EditContacts(Guid adId, Guid caller) =>
        Patch(adId, caller, new { seller = new { displayName = "Edited", phone = new { number = "+375251234567" } } });

    private async Task<HttpResponseMessage> Patch(Guid adId, Guid caller, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/ads/{adId}")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body),
                Encoding.UTF8,
                "application/merge-patch+json"),
        };
        fixture.Authorize(request, caller);
        return await fixture.Client.SendAsync(request);
    }
}
