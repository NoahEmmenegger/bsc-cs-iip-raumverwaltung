using FluentValidation;
using RoomManagement.Domain.Billing;

namespace RoomManagement.Application.Billing;

public sealed class ListInvoicesQueryValidator : AbstractValidator<ListInvoicesQuery>
{
    public ListInvoicesQueryValidator()
    {
        RuleFor(x => x.Status).IsInEnum().When(x => x.Status is not null);
    }
}
