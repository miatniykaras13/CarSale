using AutoCatalog.Application.Abstractions.Search;
using BuildingBlocks.Application.Paging;

namespace AutoCatalog.Application.Cars.SearchCars;

public record SearchCarsQuery(string? Query, PageParameters Page) : IQuery<Result<SearchCarsResponse, List<Error>>>;

public class SearchCarsQueryHandler(ICarSearch search) : IQueryHandler<SearchCarsQuery, Result<SearchCarsResponse, List<Error>>>
{
    internal const string UnavailableCode = "cars.search_unavailable";

    public async Task<Result<SearchCarsResponse, List<Error>>> Handle(SearchCarsQuery query, CancellationToken cancellationToken)
    {
        var response = await search.SearchAsync(query.Query!.Trim(), query.Page, cancellationToken);

        return response is null
            ? Result.Failure<SearchCarsResponse, List<Error>>(Error.Custom(UnavailableCode, "Catalog search is temporarily unavailable."))
            : Result.Success<SearchCarsResponse, List<Error>>(response);
    }
}
