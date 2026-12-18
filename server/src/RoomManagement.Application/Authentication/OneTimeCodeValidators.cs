using FluentValidation;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

public sealed class NfcAuthRequestValidator : AbstractValidator<NfcAuthRequest>
{
    public NfcAuthRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();

        // The domain owns the shape of a code; the validator only reports it per field.
        RuleFor(x => x.Code)
            .Must(OneTimeCode.IsWellFormed)
            .WithMessage($"The code must consist of exactly {OneTimeCode.CodeLength} digits.");
    }
}
