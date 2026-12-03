using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Domain.Constants;
using FluentValidation;

namespace ECommerceWarehouse.Application.Validators.AI;

public sealed class TrackBehaviorEventRequestValidator : AbstractValidator<TrackBehaviorEventRequestDto>
{
    public TrackBehaviorEventRequestValidator()
    {
        RuleFor(x => x.SessionId)
            .NotEmpty().WithMessage("SessionId không được để trống.")
            .MaximumLength(64).WithMessage("SessionId không được vượt quá 64 ký tự.")
            .Matches("^[a-zA-Z0-9_-]+$").WithMessage("SessionId chứa ký tự không hợp lệ.");

        RuleFor(x => x.EventType)
            .NotEmpty().WithMessage("EventType không được để trống.")
            .Must(type => !string.IsNullOrWhiteSpace(type) && BehaviorEventTypes.ClientTrackable.Contains(type.Trim()))
            .WithMessage("EventType không hợp lệ hoặc không được phép gửi trực tiếp từ client.");

        RuleFor(x => x.ProductId)
            .GreaterThan(0).WithMessage("ProductId phải lớn hơn 0.")
            .When(x => x.ProductId.HasValue);

        RuleFor(x => x.CategoryId)
            .GreaterThan(0).WithMessage("CategoryId phải lớn hơn 0.")
            .When(x => x.CategoryId.HasValue);

        RuleFor(x => x.SearchQuery)
            .MaximumLength(200).WithMessage("Từ khóa tìm kiếm không được vượt quá 200 ký tự.")
            .When(x => !string.IsNullOrWhiteSpace(x.SearchQuery));

        RuleFor(x => x.RecommendationSource)
            .Must(src => string.IsNullOrWhiteSpace(src) || RecommendationSources.Valid.Contains(src.Trim()))
            .WithMessage("RecommendationSource không hợp lệ.");

        RuleFor(x => x.MetadataJson)
            .MaximumLength(500).WithMessage("MetadataJson không được vượt quá 500 ký tự.")
            .When(x => !string.IsNullOrWhiteSpace(x.MetadataJson));

        RuleFor(x => x)
            .Must(x => !x.EventType.Equals(BehaviorEventTypes.ViewProduct, StringComparison.OrdinalIgnoreCase) || x.ProductId.HasValue)
            .WithMessage("Sự kiện ViewProduct bắt buộc có ProductId.");

        RuleFor(x => x)
            .Must(x => !x.EventType.Equals(BehaviorEventTypes.Search, StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(x.SearchQuery))
            .WithMessage("Sự kiện Search bắt buộc có SearchQuery.");
    }
}

public sealed class MergeGuestSessionRequestValidator : AbstractValidator<MergeGuestSessionRequestDto>
{
    public MergeGuestSessionRequestValidator()
    {
        RuleFor(x => x.SessionId)
            .NotEmpty().WithMessage("SessionId không được để trống.")
            .MaximumLength(64).WithMessage("SessionId không được vượt quá 64 ký tự.")
            .Matches("^[a-zA-Z0-9_-]+$").WithMessage("SessionId chứa ký tự không hợp lệ.");

        RuleFor(x => x.RecentProductIds)
            .Must(ids => ids == null || ids.Count <= 30)
            .WithMessage("Chỉ hỗ trợ đồng bộ tối đa 30 sản phẩm vừa xem.");
    }
}
