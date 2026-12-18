using FluentValidation;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Scans;

public sealed class CardScanRequestValidator : AbstractValidator<CardScanRequest>
{
    public CardScanRequestValidator()
    {
        // The domain owns the definition of a valid card id and its error messages.
        RuleFor(x => x.CardId).Custom((value, context) =>
        {
            if (!CardId.TryCreate(value, out _, out var error))
                context.AddFailure(error);
        });
    }
}
