namespace AutoCatalog.Application.Cars.SearchCars;

public class SearchCarsQueryValidator : AbstractValidator<SearchCarsQuery>
{
    public SearchCarsQueryValidator()
    {
        RuleFor(x => x.Query).NotEmpty().OverridePropertyName("q");
        RuleFor(x => x.Page.PageNumber).GreaterThanOrEqualTo(1).OverridePropertyName("pageNumber");
        RuleFor(x => x.Page.PageSize).InclusiveBetween(1, 100).OverridePropertyName("pageSize");
    }
}
