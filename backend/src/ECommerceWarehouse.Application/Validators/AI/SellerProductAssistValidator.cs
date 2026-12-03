using ECommerceWarehouse.Application.DTOs.AI;
using FluentValidation;

namespace ECommerceWarehouse.Application.Validators.AI;

public sealed class SellerProductAssistValidator : AbstractValidator<SellerProductAssistRequestDto>
{
    private static readonly string[] AllowedTones = ["Professional", "Friendly", "Concise"];

    public SellerProductAssistValidator()
    {
        RuleFor(x => x.ShopId)
            .GreaterThan(0).WithMessage("Vui lòng chọn gian hàng hợp lệ.");

        RuleFor(x => x.CategoryId)
            .GreaterThan(0).WithMessage("Vui lòng chọn danh mục hợp lệ.");

        RuleFor(x => x.ProductName)
            .NotEmpty().WithMessage("Vui lòng nhập tên sản phẩm.")
            .MinimumLength(3).WithMessage("Tên sản phẩm cần tối thiểu 3 ký tự để AI gợi ý chính xác.")
            .MaximumLength(255).WithMessage("Tên sản phẩm tối đa 255 ký tự.");

        RuleFor(x => x.Keywords)
            .MaximumLength(300).WithMessage("Từ khóa nổi bật tối đa 300 ký tự.")
            .When(x => !string.IsNullOrEmpty(x.Keywords));

        RuleFor(x => x.ReferencePrice)
            .GreaterThan(0).WithMessage("Giá tham khảo phải lớn hơn 0.")
            .LessThanOrEqualTo(1_000_000_000m).WithMessage("Giá tham khảo vượt mức hợp lệ.")
            .When(x => x.ReferencePrice.HasValue);

        RuleFor(x => x.Tone)
            .Must(t => AllowedTones.Contains(t, StringComparer.OrdinalIgnoreCase))
            .WithMessage("Giọng văn phải là Professional, Friendly hoặc Concise.");
    }
}
