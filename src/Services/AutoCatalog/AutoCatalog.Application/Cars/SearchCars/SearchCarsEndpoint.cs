using BuildingBlocks.Application.Paging;
using BuildingBlocks.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi.Models;

namespace AutoCatalog.Application.Cars.SearchCars;

public class SearchCarsEndpoint : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        app.MapGet("/cars/search", async (
                HttpContext context,
                [AsParameters] PageParameters page,
                ISender sender,
                [FromQuery(Name = "q")] string? q = null,
                CancellationToken cancellationToken = default) =>
            {
                var result = await sender.Send(new SearchCarsQuery(q, page), cancellationToken);
                if (result.IsSuccess)
                    return Results.Ok(result.Value);

                var error = result.Error[0];
                if (error.Code != SearchCarsQueryHandler.UnavailableCode)
                    return error.ToProblemDetails(context);

                return Results.Problem(
                    title: "Catalog search unavailable",
                    detail: error.Message,
                    instance: context.Request.Path,
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    extensions: new Dictionary<string, object?> { ["errorCode"] = error.Code, ["traceId"] = context.TraceIdentifier });
            })
            .AllowAnonymous()
            .WithName("SearchCars")
            .WithTags("Cars")
            .Produces<SearchCarsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithOpenApi(operation =>
            {
                operation.Summary = "Search car configurations";
                operation.Description = "Matches catalog specification names and returns configurations in relevance order. " +
                    "Page number defaults to 1. Page size defaults to 5 and must be between 1 and 100.";
                operation.Security = [new OpenApiSecurityRequirement()];

                var query = operation.Parameters.FirstOrDefault(parameter => parameter.Name == "q");
                if (query is not null)
                    query.Required = true;

                return operation;
            });
    }
}
