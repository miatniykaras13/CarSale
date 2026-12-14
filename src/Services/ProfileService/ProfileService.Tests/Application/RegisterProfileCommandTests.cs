using BuildingBlocks.Errors;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Application.Abstractions.IdentityProvider;
using ProfileService.Application.Commands.RegisterProfile;
using ProfileService.Application.Dtos;
using ProfileService.Tests.Support;
using Xunit;

namespace ProfileService.Tests.Application;

public class RegisterProfileCommandTests
{
    [Fact]
    public async Task Handle_InvalidKeycloakResponsePropagatesWithoutSaving()
    {
        using var database = new ProfileTestDatabase();
        await using var context = database.CreateContext();
        var command = new RegisterProfileCommand(Guid.NewGuid());
        var keycloak = new Mock<IAdminKeycloakService>(MockBehavior.Strict);
        var failure = new InvalidDataException("Invalid Keycloak account representation.");
        keycloak.Setup(x => x.GetUserAsync(command.KeycloakId, CancellationToken.None)).ThrowsAsync(failure);
        var handler = new RegisterProfileCommandHandler(context, keycloak.Object);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => handler.Handle(command, CancellationToken.None));

        error.Should().BeSameAs(failure);
        context.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task Handle_TakenUsernameReturnsConflictBeforeSaving()
    {
        using var database = new ProfileTestDatabase();
        await database.SeedAsync(TestProfiles.Create("seller"));
        await using var context = database.CreateContext();
        var command = new RegisterProfileCommand(Guid.NewGuid());
        var handler = new RegisterProfileCommandHandler(context, KeycloakWithSeller(command.KeycloakId));

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        var error = result.Error.Should().ContainSingle().Which;
        error.Type.Should().Be(ErrorType.CONFLICT);
        error.Code.Should().Be("username.is_conflict");
        context.SaveChangesCalls.Should().Be(0);
        context.UserProfiles.Local.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ReplayReturnsOriginalProfileIdWithoutReadingKeycloakOrSaving()
    {
        using var database = new ProfileTestDatabase();
        var profile = TestProfiles.Create();
        await database.SeedAsync(profile);
        await using var context = database.CreateContext();
        var keycloak = new Mock<IAdminKeycloakService>(MockBehavior.Strict);
        var handler = new RegisterProfileCommandHandler(context, keycloak.Object);

        var result = await handler.Handle(new RegisterProfileCommand(profile.KeycloakId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(profile.Id);
        context.SaveChangesCalls.Should().Be(0);
        keycloak.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_AnotherAccountClaimsUsernameDuringSaveReturnsConflict()
    {
        using var database = new ProfileTestDatabase();
        await using var context = database.CreateContext();
        var db = new Mock<IAppDbContext>();
        db.SetupGet(x => x.UserProfiles).Returns(context.UserProfiles);
        db.Setup(x => x.SaveChangesAsync(CancellationToken.None))
            .Returns(async () =>
            {
                await database.SeedAsync(TestProfiles.Create("seller"));
                throw new DbUpdateException("Concurrent insert");
            });

        var command = new RegisterProfileCommand(Guid.NewGuid());
        var handler = new RegisterProfileCommandHandler(db.Object, KeycloakWithSeller(command.KeycloakId));

        var result = await handler.Handle(command, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().ContainSingle().Which.Code.Should().Be("username.is_conflict");
    }

    [Fact]
    public async Task Handle_UnrelatedSaveFailurePropagatesForRetry()
    {
        using var database = new ProfileTestDatabase();
        await using var context = database.CreateContext();
        context.SaveFailure = new DbUpdateException("Storage unavailable");
        var command = new RegisterProfileCommand(Guid.NewGuid());
        var handler = new RegisterProfileCommandHandler(context, KeycloakWithSeller(command.KeycloakId));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => handler.Handle(command, CancellationToken.None));

        error.Should().BeSameAs(context.SaveFailure);
    }

    private static IAdminKeycloakService KeycloakWithSeller(Guid id)
    {
        var keycloak = new Mock<IAdminKeycloakService>(MockBehavior.Strict);
        keycloak.Setup(x => x.GetUserAsync(id, CancellationToken.None))
            .ReturnsAsync(new KeycloakAccountDto(id, "seller", "seller@example.com", "Ivan", "Ivanov", "+375291234567"));
        return keycloak.Object;
    }
}
