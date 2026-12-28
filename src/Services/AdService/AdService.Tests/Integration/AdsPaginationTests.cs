using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using AdService.Application;
using AdService.Application.Abstractions.Data;
using AdService.Application.Abstractions.FileStorage;
using AdService.Application.Abstractions.Helpers;
using AdService.Contracts.Ads.ListItems;
using AdService.Contracts.Files;
using AdService.Domain.Aggregates;
using AdService.Domain.Enums;
using AdService.Domain.ValueObjects;
using AdService.Infrastructure.Core.Helpers;
using AdService.Infrastructure.Postgres.Data;
using AdService.Infrastructure.Postgres.Data.Interceptors;
using AdService.Presenters.Endpoints.Get;
using AdService.Presenters.Endpoints.Patch;
using AdService.Presenters.Endpoints.Post;
using AdService.Web;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;
using ZiggyCreatures.Caching.Fusion;

namespace AdService.Tests.Integration;

public class AdsPaginationTests(AdsApi fixture) : IClassFixture<AdsApi>
{
    [PostgresTheory]
    [InlineData(null, 4)]
    [InlineData("owner", 10)]
    [InlineData("other", 5)]
    public async Task VisibilityAndSellerFilterAreAppliedBeforePaging(string? caller, int visibleCount)
    {
        var seller = caller switch
        {
            "owner" => fixture.Owner,
            "other" => fixture.Other,
            _ => (Guid?)null
        };

        var page = await fixture.GetPageAsync("pageSize=2", seller);
        page.TotalCount.Should().Be(visibleCount);
        page.Items.Should().HaveCount(2);

        var filtered = await fixture.GetPageAsync($"sellerId={fixture.Owner}&pageSize=2", seller);
        filtered.TotalCount.Should().Be(caller == "owner" ? 9 : 3);
        filtered.Items.Select(item => item.Status).Should().Equal("SOLD", caller == "owner" ? "EXPIRED" : "ARCHIVED");
        filtered.Items.Should().OnlyContain(item => item.Seller.SellerId == fixture.Owner);
    }

    [PostgresTheory]
    [InlineData("newest")]
    [InlineData("oldest")]
    public async Task TiedTimestampsHaveStableOrderAcrossPageBoundaries(string sort)
    {
        var expected = fixture.PublicAds.OrderBy(ad => ad.CreatedAt).ThenBy(ad => ad.Id).Select(ad => ad.Id);
        var orderedIds = (sort == "newest" ? expected.Reverse() : expected).ToArray();

        var first = await fixture.GetPageAsync($"sort={sort}&pageSize=2");
        var second = await fixture.GetPageAsync($"sort={sort}&pageSize=2&pageNumber=2");
        var last = await fixture.GetPageAsync($"sort={sort}&pageSize=3&pageNumber=2");
        var empty = await fixture.GetPageAsync($"sort={sort}&pageSize=3&pageNumber=3");

        first.Items.Select(ad => ad.AdId).Should().Equal(orderedIds[..2]);
        second.Items.Select(ad => ad.AdId).Should().Equal(orderedIds[2..]);
        last.Items.Select(ad => ad.AdId).Should().Equal(orderedIds[3..]);
        empty.Items.Should().BeEmpty();
        last.TotalCount.Should().Be(4);
        empty.TotalCount.Should().Be(4);
        empty.PageNumber.Should().Be(3);
        empty.PageSize.Should().Be(3);
    }

    [PostgresTheory]
    [InlineData("pageNumber=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("pageNumber=2147483647&pageSize=100")]
    [InlineData("sort=price")]
    public async Task InvalidParametersReturnBadRequestWithoutReadingDatabase(string query)
    {
        fixture.Commands.Queries.Clear();
        using var response = await fixture.Client.GetAsync($"/ads?{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        fixture.Commands.Queries.Should().BeEmpty();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheRequestedPageIsReadAndEnriched(bool includeImageUrl)
    {
        fixture.Commands.Queries.Clear();
        fixture.ImageRequests.Clear();
        var page = await fixture.GetPageAsync($"pageNumber=2&pageSize=2&includeImageUrl={includeImageUrl}");

        var queries = fixture.Commands.Queries.ToArray();
        queries.Should().HaveCount(2);
        queries[0].Sql.Should()
            .ContainEquivalentOf("count(*)")
            .And.NotContainEquivalentOf("LIMIT");
        queries[1].Sql.Should()
            .Contain("ORDER BY")
            .And.Contain("\"CreatedAt\" DESC")
            .And.Contain("\"Id\" DESC")
            .And.Contain("LIMIT")
            .And.Contain("OFFSET");
        queries.Should().OnlyContain(query => query.Isolation == System.Data.IsolationLevel.RepeatableRead);
        page.Items.Should()
            .HaveCount(2)
            .And.OnlyContain(ad => ad.ImageId.HasValue);
        var expectedImageUrls = page.Items.Select(ad => includeImageUrl ? $"https://images.test/{ad.ImageId}" : null);
        page.Items.Select(ad => ad.ImageUrl).Should().Equal(expectedImageUrls);

        var expectedImageRequests = includeImageUrl
            ? page.Items.Select(ad => ad.ImageId!.Value).Order().ToArray()
            : Array.Empty<Guid>();
        fixture.ImageRequests.Order().Should().Equal(expectedImageRequests);
    }

    [PostgresTheory]
    [InlineData("")]
    [InlineData("pageSize=100")]
    public async Task DefaultAndMaximumPageSizesAreAccepted(string query)
    {
        var page = await fixture.GetPageAsync(query);
        page.PageNumber.Should().Be(1);
        page.PageSize.Should().Be(string.IsNullOrEmpty(query) ? 5 : 100);
        page.TotalCount.Should().Be(4);
        var expectedIds = fixture.PublicAds.OrderByDescending(ad => ad.CreatedAt).ThenByDescending(ad => ad.Id)
            .Select(ad => ad.Id);
        page.Items.Select(ad => ad.AdId).Should().Equal(expectedIds);
    }
}

public sealed class AdsApi : IAsyncLifetime
{
    public const string ConnectionSetting = "AD_SERVICE_TEST_POSTGRES";
    private const string Issuer = "https://identity.test";
    private const string Audience = "ads";
    private readonly SymmetricSecurityKey signingKey = new(RandomNumberGenerator.GetBytes(32));
    private WebApplication? app;

    public Guid Owner { get; } = Guid.NewGuid();

    public Guid Other { get; } = Guid.NewGuid();

    public List<Ad> PublicAds { get; } = [];

    public ConcurrentQueue<Guid> ImageRequests { get; } = new();

    public SqlRecorder Commands { get; } = new();

    public HttpClient Client { get; private set; } = null!;

    public string? ConnectionString { get; private set; }

    public async Task InitializeAsync()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable(ConnectionSetting);
        if (string.IsNullOrWhiteSpace(baseConnectionString))
            return;

        ConnectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = $"ads_test_{Guid.NewGuid():N}",
        }.ConnectionString;

        await using (var db = CreateContext())
        {
            await db.Database.EnsureCreatedAsync();
            foreach (var status in Enum.GetValues<AdStatus>())
            {
                AddAd(db, Owner, status, (int)status);
            }

            AddAd(db, Other, AdStatus.DRAFT, 10);
            AddAd(db, Other, AdStatus.PUBLISHED, (int)AdStatus.ARCHIVED);

            await db.SaveChangesAsync();
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddApplication(builder.Configuration);
        builder.Services.AddScoped<IAppDbContext>(services => CreateContext(
            Commands,
            new AuditableEntityInterceptor(),
            new DispatchDomainEventsInterceptor(services.GetRequiredService<IMediator>())));
        builder.Services.AddSingleton<IFileStorage>(new RecordingFileStorage(ImageRequests));
        builder.Services.AddSingleton<IMergePatchHelper, MergePatchHelper>();
        builder.Services.AddFusionCache().AsHybridCache();
        builder.Services.AddEndpointsApiExplorer();

        builder.Configuration["Authentication:Audience"] = Audience;
        builder.Configuration["Authentication:ValidIssuer"] = Issuer;
        builder.Configuration["Authentication:MetadataAddress"] = $"{Issuer}/.well-known/openid-configuration";
        builder.Configuration["Keycloak:AuthorizationUrl"] = $"{Issuer}/auth";
        builder.Configuration["Keycloak:TokenUrl"] = $"{Issuer}/token";
        builder.Services.AddApiAuthentication(builder.Configuration);
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var configuration = new OpenIdConnectConfiguration
            {
                Issuer = Issuer,
            };
            configuration.SigningKeys.Add(signingKey);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        });

        app = builder.Build();
        app.UseDeveloperExceptionPage();
        app.UseSwagger();
        app.UseAuthentication();
        app.UseAuthorization();
        new GetAds().AddRoutes(app);
        new GetAdById().AddRoutes(app);
        new CreateAd().AddRoutes(app);
        new MergePatchAd().AddRoutes(app);
        await app.StartAsync();
        Client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    }

    public async Task<AdsPageDto> GetPageAsync(string query, Guid? userId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/ads?{query}");
        Authorize(request, userId);

        using var response = await Client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue("the response body was {0}", body);
        return (await response.Content.ReadFromJsonAsync<AdsPageDto>())!;
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (app is not null)
            await app.DisposeAsync();

        if (ConnectionString is not null)
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
    }

    public void Authorize(HttpRequestMessage request, Guid? userId)
    {
        if (userId is null)
            return;

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, userId.Value.ToString())]),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256),
        });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public AppDbContext CreateContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString)
            .AddInterceptors(interceptors)
            .Options;
        return new AppDbContext(options);
    }

    private void AddAd(AppDbContext db, Guid sellerId, AdStatus status, int ageOrder)
    {
        var date = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(ageOrder);
        var seller = SellerContact.Of(sellerId, "Test seller", null).Value;
        var ad = Ad.Create(seller).Value;
        ad.CreatedAt = date;
        ad.UpdatedAt = date;
        ad.UpdatedBy = "Test seller";
        ad.AddImages([AdImage.Of(Guid.NewGuid()).Value]).IsSuccess.Should().BeTrue();
        db.Ads.Add(ad);
        db.Entry(ad).Property(a => a.Status).CurrentValue = status;
        if (status is AdStatus.PUBLISHED or AdStatus.ARCHIVED or AdStatus.SOLD)
            PublicAds.Add(ad);
    }

    internal sealed class RecordingFileStorage(ConcurrentQueue<Guid> requests) : IFileStorage
    {
        public Task<string> GetDownloadLinkAsync(Guid fileId, int expirySeconds, CancellationToken ct)
        {
            requests.Enqueue(fileId);
            expirySeconds.Should().Be(600);
            return Task.FromResult($"https://images.test/{fileId}");
        }

        public Task<Guid> UploadFileAsync(Stream stream, string name, string contentType, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<bool> DeleteFileAsync(Guid fileId, CancellationToken ct) => throw new NotSupportedException();

        public Task<Guid> GenerateThumbnailAsync(Guid fileId, ThumbnailDto thumbnail, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}

public sealed class SqlRecorder : DbCommandInterceptor
{
    public ConcurrentQueue<RecordedQuery> Queries { get; } = new();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Queries.Enqueue(new RecordedQuery(command.CommandText, command.Transaction?.IsolationLevel));
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public sealed record RecordedQuery(string Sql, System.Data.IsolationLevel? Isolation);
}

public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AdsApi.ConnectionSetting)))
            Skip = $"Set {AdsApi.ConnectionSetting} to run PostgreSQL integration tests.";
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AdsApi.ConnectionSetting)))
            Skip = $"Set {AdsApi.ConnectionSetting} to run PostgreSQL integration tests.";
    }
}
