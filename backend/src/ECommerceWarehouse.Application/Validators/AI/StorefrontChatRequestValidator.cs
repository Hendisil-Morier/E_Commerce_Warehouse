using ECommerceWarehouse.Application.DTOs.AI;
using FluentValidation;

namespace ECommerceWarehouse.Application.Validators.AI;

public sealed class StorefrontChatRequestValidator : AbstractValidator<StorefrontChatRequestDto>
{
    public StorefrontChatRequestValidator()
    {
        RuleFor(x => x.Message)
            .NotEmpty().WithMessage("Vui lòng nhập nội dung cần tư vấn.")
            .MaximumLength(500).WithMessage("Tin nhắn tối đa 500 ký tự.");

        RuleFor(x => x.History)
            .Must(h => h is null || h.Count <= 12)
            .WithMessage("Lịch sử hội thoại gửi kèm tối đa 12 lượt.");
    }
}
