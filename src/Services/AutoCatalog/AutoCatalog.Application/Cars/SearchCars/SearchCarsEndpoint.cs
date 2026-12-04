using System.Globalization;
using BuildingBlocks.Application.Paging;
using BuildingBlocks.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;

namespace AutoCatalog.Application.Cars.SearchCars;

public class SearchCarsEndpoint : ICarterModule
{
    private static readonly PageParameters DefaultPage = new();

    public void AddRoutes(IEndpointRouteBuilder app)
    {
        app.MapGet("/cars/search", async (
                HttpContext context,
                ISender sender,
                [FromQuery(Name = "q")] string? q = null,
                CancellationToken cancellationToken = default) =>
            {
                var parameters = context.Request.Query;
                var parsedPageNumber = DefaultPage.PageNumber;
                if (parameters.TryGetValue("pageNumber", out var pageNumber) &&
                    !int.TryParse(pageNumber.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedPageNumber))
                {
                    return Error.Validation("car.page_number", "Page number must be a valid integer.").ToProblemDetails(context);
                }

                var parsedPageSize = DefaultPage.PageSize;
                if (parameters.TryGetValue("pageSize", out var pageSize) &&
                    !int.TryParse(pageSize.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedPageSize))
                {
                    return Error.Validation("car.page_size", "Page size must be a valid integer.").ToProblemDetails(context);
                }

                var page = new PageParameters(parsedPageNumber, parsedPageSize);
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
                operation.Description = "Matches catalog specification names and returns configurations in relevance order.";
                operation.Security = [new OpenApiSecurityRequirement()];
                operation.Parameters =
                [
                    new OpenApiParameter
                    {
                        Name = "q",
                        In = ParameterLocation.Query,
                        Required = true,
                        Schema = new OpenApiSchema { Type = "string" },
                    },
                    DescribePageParameter("pageNumber", DefaultPage.PageNumber, int.MaxValue),
                    DescribePageParameter("pageSize", DefaultPage.PageSize, 100),
                ];
                return operation;
            });
    }

    private static OpenApiParameter DescribePageParameter(string name, int defaultValue, int maximum) => new()
    {
        Name = name,
        In = ParameterLocation.Query,
        Schema = new OpenApiSchema
        {
            Type = "integer",
            Format = "int32",
            Default = new OpenApiInteger(defaultValue),
            Minimum = 1,
            Maximum = maximum,
        },
    };
}
