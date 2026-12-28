using HomeDeskGo.Contracts.Common.Enums;
using FluentValidation;

namespace HomeDeskGo.Contracts.Common.Models;

public class DeleteRequestInput
{
    public string Id { get; set; } = string.Empty;

    public string DeleteReason { get; set; } = string.Empty;
    public EntityKind EntityKind { get; set; }

    public int AssociatedEntityType { get; set; }
    public string? AssociationEntityId { get; set; }
}

public class DeleteRequestInputValidator : AbstractValidator<DeleteRequestInput>
{
    public DeleteRequestInputValidator()
    {
        RuleFor(x => x.DeleteReason)
            .NotEmpty().WithMessage("Delete Reason is required")
            .Length(5, 500).WithMessage("Delete Reason must be between 5 and 500 characters");
    }
}

public class UpdateRecordStateRequestInput
{
    public string Id { get; set; } = string.Empty;
    public RecordState? RecordState { get; set; }
    public string? RecordStateRemarks { get; set; }
}
