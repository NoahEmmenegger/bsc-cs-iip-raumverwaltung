using FluentValidation;

namespace RoomManagement.Application.Auditing;

public sealed class ListActivityLogQueryValidator : AbstractValidator<ListActivityLogQuery>
{
    public ListActivityLogQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, ListActivityLogQuery.MaxLimit).When(x => x.Limit is not null);
        RuleFor(x => x.To)
            .GreaterThan(x => x.From).WithMessage("'To' must be after 'From'.")
            .When(x => x.From is not null && x.To is not null);
    }
}
