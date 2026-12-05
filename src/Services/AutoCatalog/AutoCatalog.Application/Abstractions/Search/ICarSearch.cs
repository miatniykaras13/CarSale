using AutoCatalog.Application.Cars.SearchCars;
using BuildingBlocks.Application.Paging;

namespace AutoCatalog.Application.Abstractions.Search;

public interface ICarSearch
{
    Task<SearchCarsResponse?> SearchAsync(string query, PageParameters page, CancellationToken cancellationToken);
}
