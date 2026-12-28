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
    [InlineData(1, "+375291234567")]
    [InlineData(50, "+123456789012345")]
    public async Task CreatesDraftWithSubmittedContactsAndJwtOwner(int nameLength, string phoneNumber)
    {
        var owner = Guid.NewGuid();
        var otherUser = Guid.NewGuid();
        var displayName = new string('A', nameLength);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads")
        {
            Content = JsonContent.Create(new { displayName, phoneNumber, sellerId = otherUser, userId = otherUser }),
        };
        fixture.Authorize(request, owner);
        using var response = await fixture.Client.SendAsync(request);
        var created = await ReadCreationResponse(response, HttpStatusCode.Created);

        created.AdExisted.Should().BeFalse();
        response.Headers.Location!.AbsolutePath.Should().Be($"/ads/{created.AdId}");
        var details = await GetDetails(created.AdId, owner);
        details.AdStatus.Should().Be("DRAFT");
        details.Seller.Should().Be(new SellerContactDto(owner, displayName, new PhoneNumberDto(phoneNumber)));
        var page = await fixture.GetPageAsync($"sellerId={otherUser}", otherUser);
        page.Items.Should().BeEmpty();
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":"Seller"}""")]
    [InlineData("""{"displayName":null,"phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":"","phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":"   ","phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":"Sell\u0000er","phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":"123456789012345678901234567890123456789012345678901","phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":42,"phoneNumber":"+375291234567"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":375291234567}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":null}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":" "}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"375291234567"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"+0123456789"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"+12345"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"+1234567890123456"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"+375291234567x"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"+375291234567\n"}""")]
    [InlineData("""{"displayName":"Seller","phoneNumber":"+1٢345678"}""")]
    public async Task InvalidContactInputReturnsBadRequestWithoutSaving(string? json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads");
        if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        fixture.Authorize(request, Guid.NewGuid());

        var before = await CountAds();
        using var response = await fixture.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAds()).Should().Be(before);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task MissingOrInvalidAuthenticationReturnsUnauthorizedWithoutSaving(string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads")
        {
            Content = JsonContent.Create(new { displayName = "Seller", phoneNumber = "+375291234567" }),
        };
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

        using var invalidReuse = await SendCreation(owner, " ", "+375251234567");
        invalidReuse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var retry = await SendCreation(owner, "Different", "+375251234567");
        var reused = await ReadCreationResponse(retry, HttpStatusCode.OK);
        reused.Should().Be(new CreateAdResponse(first.AdId, AdExisted: true));
        (await GetDetails(first.AdId, owner)).Seller.Should()
            .Be(new SellerContactDto(owner, "First", new PhoneNumberDto("+375291234567")));

        await PauseForNextDraft(first.AdId);
        var second = await CreateDraft(owner, "Second", "+375331234567");
        await PauseForNextDraft(second.AdId);
        await CreateDraft(owner, "Third", "+375441234567");

        using var atLimit = await SendCreation(owner, "Fourth", "+375291234567");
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
    public async Task SwaggerDocumentsRequiredTopLevelContactsAndExample()
    {
        using var document = await fixture.Client.GetFromJsonAsync<JsonDocument>("/swagger/v1/swagger.json");
        var root = document!.RootElement;
        var operation = root.GetProperty("paths").GetProperty("/ads").GetProperty("post");
        var requestBody = operation.GetProperty("requestBody");
        requestBody.GetProperty("required").GetBoolean().Should().BeTrue();
        var json = requestBody.GetProperty("content").GetProperty("application/json");
        var schemaName = json.GetProperty("schema").GetProperty("$ref").GetString()!.Split('/').Last();
        var schema = root.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        schema.GetProperty("required").EnumerateArray().Select(property => property.GetString())
            .Should().BeEquivalentTo(["displayName", "phoneNumber"]);

        var properties = schema.GetProperty("properties");
        properties.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["displayName", "phoneNumber"]);
        var displayName = properties.GetProperty("displayName");
        displayName.GetProperty("type").GetString().Should().Be("string");
        displayName.GetProperty("minLength").GetInt32().Should().Be(1);
        displayName.GetProperty("maxLength").GetInt32().Should().Be(50);
        var phoneNumber = properties.GetProperty("phoneNumber");
        phoneNumber.GetProperty("type").GetString().Should().Be("string");
        phoneNumber.GetProperty("pattern").GetString().Should().NotBeNullOrEmpty();
        json.GetProperty("example").GetProperty("displayName").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("example").GetProperty("phoneNumber").GetString().Should().Be("+375291234567");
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

    private async Task<CreateAdResponse> CreateDraft(Guid owner, string displayName, string phoneNumber)
    {
        using var response = await SendCreation(owner, displayName, phoneNumber);
        return await ReadCreationResponse(response, HttpStatusCode.Created);
    }

    private async Task<HttpResponseMessage> SendCreation(Guid owner, string displayName, string phoneNumber)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ads")
        {
            Content = JsonContent.Create(new { displayName, phoneNumber }),
        };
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

    private async Task<HttpResponseMessage> EditContacts(Guid adId, Guid caller)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/ads/{adId}")
        {
            Content = new StringContent(
                """{"seller":{"displayName":"Edited","phone":{"number":"+375251234567"}}}""",
                Encoding.UTF8,
                "application/merge-patch+json"),
        };
        fixture.Authorize(request, caller);
        return await fixture.Client.SendAsync(request);
    }
}
