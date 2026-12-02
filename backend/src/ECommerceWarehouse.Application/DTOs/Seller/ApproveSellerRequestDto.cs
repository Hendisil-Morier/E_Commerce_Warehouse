using FluentValidation;

namespace ECommerceWarehouse.Application.DTOs.Seller;

public class ApproveSellerRequestDto
{
    public decimal? CommissionRate { get; set; }
}

public class ApproveSellerRequestValidator : AbstractValidator<ApproveSellerRequestDto>
{
    public ApproveSellerRequestValidator()
    {
        RuleFor(x => x.CommissionRate)
            .InclusiveBetween(0m, 100m)
            .WithMessage("Tỷ lệ hoa hồng phải nằm trong khoảng 0% đến 100%.")
            .When(x => x.CommissionRate.HasValue);
    }
}
