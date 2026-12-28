using System.Security.Claims;
using AdService.Application.Commands.CreateAd;
using BuildingBlocks.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace AdService.Presenters.Endpoints.Post;

public class CreateAd : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app) =>
        app.MapPost("/ads", async (
                HttpContext context,
                ClaimsPrincipal user,
                ISender sender,
                CancellationToken ct) =>
            {
                if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
                    userId == Guid.Empty)
                    return Results.Unauthorized();

                var result = await sender.Send(new CreateAdCommand(userId), ct);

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
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithTags("Ads")
            .WithOpenApi(op =>
            {
                op.Summary = "Create ad";
                op.Description = "Creates a draft owned by the authenticated user and returns 201 Created. " +
                                 "Send no body. Add the seller name and phone via PATCH /ads/{id} before submission. " +
                                 "Once the user has three ads, returns 409 Conflict. Below that limit, " +
                                 "an existing draft returns 200 OK with its original id and contact details unchanged.";
                return op;
            });
}
