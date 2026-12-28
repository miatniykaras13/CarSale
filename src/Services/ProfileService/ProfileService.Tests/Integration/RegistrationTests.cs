using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ProfileService.Domain.ValueObjects;
using ProfileService.Tests.Support;
using Xunit;

namespace ProfileService.Tests.Integration;

public sealed class RegistrationTests : IAsyncLifetime
{
    private readonly RegistrationEnvironment _system = new();

    public Task InitializeAsync() => _system.InitializeAsync();

    public Task DisposeAsync() => _system.DisposeAsync().AsTask();

    [RegistrationTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegistrationCannotRestoreDeletedProfile(bool delayed)
    {
        var profile = TestProfiles.Create();
        var owner = profile.KeycloakId;
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _system.Keycloak.BeforeRead = (_, ct) => resume.Task.WaitAsync(ct);
        await _system.StartConsumerAsync();
        if (delayed)
        {
            await _system.PublishAsync(owner);
            await UntilAsync(() => Task.FromResult(_system.Keycloak.Lookups.Count > 0));
        }

        await using var db = _system.Context();
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync();
        db.UserProfiles.Remove(profile);
        await db.SaveChangesAsync();
        resume.SetResult();
        if (!delayed)
            await _system.PublishAsync(owner);

        await UntilAsync(async () => (await _system.ErrorsAsync()).SingleOrDefault()?.Contains("account_missing") == true);
        _system.Keycloak.Lookups.Should().Equal(owner);
        (await db.UserProfiles.AnyAsync()).Should().BeFalse();
    }

    [RegistrationTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ParallelDeliveriesAndReplayPreserveEditedProfile(bool sameEventId)
    {
        var user = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var keycloak = _system.Keycloak;
        var bothReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Both workers have checked for an existing profile before either can write.
        keycloak.BeforeRead = (_, ct) =>
        {
            if (keycloak.Lookups.Count == 2)
                bothReading.TrySetResult();
            return bothReading.Task.WaitAsync(ct);
        };

        await _system.PublishAsync(user, eventId);
        await _system.PublishAsync(user, sameEventId ? eventId : Guid.NewGuid());
        await _system.StartConsumerAsync();
        await _system.StartConsumerAsync();
        await using var db = _system.Context();
        await UntilAsync(() => db.UserProfiles.AnyAsync());
        keycloak.Lookups.Should().Equal(user, user);

        // Block the first available worker until the other one has also acknowledged its delivery.
        var bothFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        keycloak.BeforeRead = (_, ct) =>
        {
            if (keycloak.Lookups.Count == 4)
                bothFinished.TrySetResult();
            return bothFinished.Task.WaitAsync(ct);
        };
        await _system.PublishAsync(Guid.NewGuid());
        await _system.PublishAsync(Guid.NewGuid());
        await UntilAsync(async () => await db.UserProfiles.CountAsync() == 3);
        await _system.StopConsumersAsync();
        (await _system.ErrorsAsync()).Should().BeEmpty();

        var profile = await db.UserProfiles.SingleAsync(x => x.KeycloakId == user);
        profile.Id.Should().NotBeEmpty().And.NotBe(user);
        profile.Username.Should().Be(user.ToString("N"));
        profile.Name.Should().Be("Ivan");
        profile.Surname.Should().Be("Ivanov");
        profile.Email.Value.Should().Be($"{user:N}@example.com");
        profile.PhoneNumber.E164.Should().Be("+375291234567");
        profile.Picture.Should().BeNull();

        profile.ReplaceProfile(
            "edited",
            Email.Of("edit@example.com").Value,
            "Anna",
            "Ivanova",
            PhoneNumber.Of("+123456").Value).IsSuccess.Should().BeTrue();
        profile.UpdatePicture(Guid.NewGuid()).IsSuccess.Should().BeTrue();
        profile.AddAdSnapshot(TestProfiles.CreateAd("ad")).IsSuccess.Should().BeTrue();
        await db.SaveChangesAsync();
        var edited = await db.UserProfiles.AsNoTracking().SingleAsync(x => x.KeycloakId == user);

        await _system.StartConsumerAsync();
        await _system.PublishAsync(user, eventId);
        await _system.PublishAsync(user);
        var last = Guid.NewGuid();
        await _system.PublishAsync(last);
        await UntilAsync(() => db.UserProfiles.AnyAsync(x => x.KeycloakId == last));

        var after = await db.UserProfiles.AsNoTracking().SingleAsync(x => x.KeycloakId == user);
        after.Should().BeEquivalentTo(edited);
        keycloak.Lookups.Count(id => id == user).Should().Be(2);
        (await _system.ErrorsAsync()).Should().BeEmpty();
    }

    [RegistrationTheory]
    [InlineData("LOGIN", "carsale")]
    [InlineData("REGISTER", "other")]
    public async Task UnrelatedAndInvalidEventsDoNotPreventTheNextRegistration(string type, string realm)
    {
        var keycloak = _system.Keycloak;
        var unrelated = Guid.NewGuid();
        var unknown = Guid.NewGuid();
        var missing = Guid.NewGuid();
        var malformedAccount = Guid.NewGuid();
        var conflict = Guid.NewGuid();
        var isolated = Guid.NewGuid();
        var disconnected = Guid.NewGuid();
        var valid = Guid.NewGuid();
        keycloak.BeforeRead = (id, _) => id == disconnected
            ? throw new HttpRequestException(HttpRequestError.ConnectionError)
            : Task.CompletedTask;
        keycloak.Failures.Add(missing, HttpStatusCode.NotFound);
        keycloak.Failures.Add(malformedAccount, HttpStatusCode.OK);
        keycloak.Failures.Add(isolated, HttpStatusCode.ServiceUnavailable);
        keycloak.Usernames.Add(conflict, "taken");

        await using var db = _system.Context();
        var owner = TestProfiles.Create("taken");
        db.UserProfiles.Add(owner);
        await db.SaveChangesAsync();

        await _system.StartConsumerAsync();
        await _system.PublishAsync(unrelated, realm: realm, type: type);
        await _system.PublishRawAsync("null"u8.ToArray());
        await _system.PublishRawAsync("{\"password\":\"test-password\","u8.ToArray());
        await _system.PublishRawAsync("{\"type\":\"\\uD800\",\"realm\":\"carsale\"}"u8.ToArray());
        await _system.PublishAsync(unknown, schemaVersion: 2);
        await _system.PublishAsync(missing);
        await _system.PublishAsync(malformedAccount);
        await _system.PublishAsync(conflict);
        await _system.PublishAsync(isolated);
        await _system.PublishAsync(disconnected);
        var invalidPhones = new string[][] { [], ["+123456x"], ["+123456", "+123457"] };
        foreach (var numbers in invalidPhones)
        {
            var id = Guid.NewGuid();
            keycloak.Phones[id] = numbers;
            await _system.PublishAsync(id);
        }

        await _system.PublishAsync(valid);
        await UntilAsync(() => db.UserProfiles.AnyAsync(x => x.KeycloakId == valid));
        (await db.UserProfiles.Select(x => x.KeycloakId).ToListAsync()).Should().BeEquivalentTo([owner.KeycloakId, valid]);
        keycloak.Lookups.Should().NotContain(unrelated).And.NotContain(unknown);
        keycloak.Lookups.Count(id => id == isolated).Should().Be(4);
        keycloak.Lookups.Count(id => id == disconnected).Should().Be(4);
        keycloak.Lookups.Count(id => id == missing).Should().Be(1);
        keycloak.Lookups.Count(id => id == malformedAccount).Should().Be(1);

        var errors = await _system.ErrorsAsync();
        var messages = errors.Select(e => JsonSerializer.Deserialize<JsonElement>(e)).ToList();
        messages.Select(e => e.GetProperty("reason").GetString()).Should().BeEquivalentTo(
            "malformed_registration",
            "malformed_registration",
            "malformed_registration",
            "unsupported_schema",
            "account_missing",
            "invalid_profile",
            "username_conflict",
            "processing_failed",
            "processing_failed",
            "invalid_profile",
            "invalid_profile",
            "invalid_profile");
        var collision = messages.Single(e => e.GetProperty("reason").GetString() == "username_conflict");
        collision.GetProperty("keycloakUserId").GetGuid().Should().Be(conflict);
        collision.GetProperty("eventId").GetGuid().Should().NotBeEmpty();

        (await _system.SkippedAsync()).Should().Be(0);
        var diagnostics = string.Join('\n', errors.Concat(_system.Logs));
        diagnostics.Should().NotContain("test-client-secret").And.NotContain("test-access-token")
            .And.NotContain("test-password").And.NotContain("sensitive-response").And.NotContain("+375291234567");
    }

    [RegistrationTheory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task TokenRecoveryDoesNotLoseRegistration(int failedRequests)
    {
        var user = Guid.NewGuid();
        _system.Keycloak.FailedTokenRequests = failedRequests;
        await _system.PublishAsync(user);
        await _system.StartConsumerAsync();

        await using var db = _system.Context();
        await UntilAsync(() => db.UserProfiles.AnyAsync(x => x.KeycloakId == user));
        _system.Keycloak.TokenRequests.Should().BeGreaterThan(failedRequests);
        _system.Keycloak.Lookups.Should().Equal(user);
        (await _system.ErrorsAsync()).Should().BeEmpty();
    }

    [RegistrationTheory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task DependencyOutageKeepsInflightDeliveryAndBacklog(bool database, bool restart)
    {
        var users = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var keycloak = _system.Keycloak;
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        keycloak.BeforeRead = (id, ct) => id == users[0] ? blocked.Task.WaitAsync(ct) : Task.CompletedTask;

        await _system.StartConsumerAsync();
        await _system.PublishAsync(users[0]);
        await UntilAsync(() => Task.FromResult(keycloak.Lookups.Count == 1));

        if (database)
            await _system.AllowConnectionsAsync(false);
        else
            keycloak.Offline = true;
        blocked.SetResult();

        await UntilAsync(() => Task.FromResult(database ? _system.FailedConnections >= 6 : keycloak.Probes >= 3));
        if (!database)
            keycloak.Lookups.Should().HaveCount(4);

        foreach (var user in users.Skip(1))
            await _system.PublishAsync(user);
        if (restart)
        {
            await _system.StopConsumersAsync();
            await UntilAsync(async () => await _system.PendingAsync() == users.Length);
            await _system.StartConsumerAsync();
        }

        var probes = database ? _system.FailedConnections : keycloak.Probes;
        await UntilAsync(() => Task.FromResult((database ? _system.FailedConnections : keycloak.Probes) >= probes + 2));
        keycloak.Lookups.Should().OnlyContain(id => id == users[0]);
        (await _system.PendingAsync()).Should().BeGreaterThanOrEqualTo((uint)users.Length - 1);
        (await _system.ErrorsAsync()).Should().BeEmpty();

        if (database)
            await _system.AllowConnectionsAsync(true);
        else
            keycloak.Offline = false;

        await using var db = _system.Context();
        await UntilAsync(async () => await db.UserProfiles.CountAsync() == users.Length);
        (await db.UserProfiles.Select(x => x.KeycloakId).ToListAsync()).Should().BeEquivalentTo(users);
        (await _system.ErrorsAsync()).Should().BeEmpty();
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!await condition())
            await Task.Delay(100, timeout.Token);
    }
}
