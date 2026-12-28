using AdService.Domain.ValueObjects;
using FluentValidation;

namespace AdService.Application.Commands.CreateAd;

public class CreateAdCommandValidator : AbstractValidator<CreateAdCommand>
{
    public const string PhoneNumberPattern = @"^\+[1-9][0-9]{5,14}(?![\s\S])";

    public CreateAdCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().WithMessage("User's id is required");

        RuleFor(x => x.DisplayName)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(SellerContact.MAX_NAME_LENGTH)
            .Must(name => !name.Contains('\0')).WithMessage("Display name must not contain a null character.");

        RuleFor(x => x.PhoneNumber)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Matches(PhoneNumberPattern).WithMessage("Phone number must be in E.164 format.");
    }
}
