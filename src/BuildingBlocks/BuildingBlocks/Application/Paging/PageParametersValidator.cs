using FluentValidation;

namespace BuildingBlocks.Application.Paging;

public class PageParametersValidator : AbstractValidator<PageParameters>
{
    public PageParametersValidator() : this(0)
    {
    }

    public PageParametersValidator(int minimumPageSize)
    {
        RuleFor(x => x.PageNumber)
            .GreaterThanOrEqualTo(1)
            .WithMessage("Page number must be greater than or equal to 1");
        RuleFor(x => x.PageSize)
            .GreaterThanOrEqualTo(minimumPageSize)
            .WithMessage($"Page size must be greater than or equal to {minimumPageSize}")
            .LessThanOrEqualTo(100)
            .WithMessage("Page size must be less than or equal to 100");
    }
}
