using BuildingBlocks.Application.Paging;

namespace AutoCatalog.Application.Cars.SearchCars;

public class SearchCarsQueryValidator : AbstractValidator<SearchCarsQuery>
{
    public SearchCarsQueryValidator()
    {
        RuleFor(x => x.Query).NotEmpty().OverridePropertyName("q");
        RuleFor(x => x.Page)
            .SetValidator(new PageParametersValidator(minimumPageSize: 1))
            .OverridePropertyName(string.Empty);
    }
}
