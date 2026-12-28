using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AdService.Application.Commands.CreateAd;
using AdService.Domain.ValueObjects;
using BuildingBlocks.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi.Any;

namespace AdService.Presenters.Endpoints.Post;

public record CreateAdRequest(
    [property: Required, StringLength(SellerContact.MAX_NAME_LENGTH, MinimumLength = 1)] string DisplayName,
    [property: Required, RegularExpression(CreateAdCommandValidator.PhoneNumberPattern)] string PhoneNumber);

public class CreateAd : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app) =>
        app.MapPost("/ads", async (
                HttpContext context,
                ClaimsPrincipal user,
                [FromBody] CreateAdRequest request,
                ISender sender,
                CancellationToken ct) =>
            {
                if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                    userId == Guid.Empty)
                    return Results.Unauthorized();

                var result = await sender.Send(
                    new CreateAdCommand(userId, request.DisplayName, request.PhoneNumber), ct);

                if (result.IsFailure)
                    return result.Error.ToProblemDetails(context);

                var response = result.Value;

                if (response.AdExisted)
                    return Results.Ok(response);

                return Results.CreatedAtRoute("GetAdById", new { adId = response.AdId }, response);
            })
            .RequireAuthorization()
            .WithName("CreateAd")
            .Produces<CreateAdResponse>(StatusCodes.Status201Created)
            .Produces<CreateAdResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithTags("Ads")
            .WithOpenApi(op =>
            {
                op.Summary = "Create ad";
                op.Description = "Creates a draft owned by the authenticated user and returns 201 Created. " +
                                 "Send a nonblank displayName of 1–50 characters without null characters and an E.164 phoneNumber " +
                                 "with a plus sign and 6–15 digits starting with 1–9. " +
                                 "Once the user has three ads, returns 409 Conflict. Below that limit, " +
                                 "an existing draft returns 200 OK with its original id and contact details unchanged.";
                op.RequestBody.Content["application/json"].Example = new OpenApiObject
                {
                    ["displayName"] = new OpenApiString("Ivan"),
                    ["phoneNumber"] = new OpenApiString("+375291234567"),
                };
                return op;
            });
}
