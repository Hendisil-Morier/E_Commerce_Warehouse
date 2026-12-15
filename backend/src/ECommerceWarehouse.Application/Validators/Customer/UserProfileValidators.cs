using System.Text.RegularExpressions;
using ECommerceWarehouse.Application.DTOs.Customer;
using FluentValidation;

namespace ECommerceWarehouse.Application.Validators.Customer;

public class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequestDto>
{
    private static readonly Regex PhoneRegex = new(@"^(03[2-9]|05[2689]|07[06-9]|08[1-689]|09[0-46-9])\d{7}$", RegexOptions.Compiled);

    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Họ và tên không được để trống.")
            .MaximumLength(150).WithMessage("Họ và tên tối đa 150 ký tự.");

        When(x => !string.IsNullOrWhiteSpace(x.PhoneNumber), () =>
        {
            RuleFor(x => x.PhoneNumber!)
                .Must(p => PhoneRegex.IsMatch(p.Trim().Replace(" ", "").Replace("-", "").Replace(".", "")))
                .WithMessage("Số điện thoại không hợp lệ (phải gồm 10 chữ số đúng định dạng nhà mạng Việt Nam).");
        });

        When(x => !string.IsNullOrWhiteSpace(x.AvatarUrl), () =>
        {
            RuleFor(x => x.AvatarUrl!)
                .MaximumLength(1000).WithMessage("Đường dẫn ảnh đại diện tối đa 1000 ký tự.")
                .Must(IsSafeAvatarUrl)
                .WithMessage("Đường dẫn ảnh đại diện chỉ chấp nhận URL http(s) hợp lệ hoặc đường dẫn nội bộ /uploads/...");
        });
    }

    private static bool IsSafeAvatarUrl(string avatarUrl)
    {
        var trimmed = avatarUrl.Trim();
        if (trimmed.Length == 0 || trimmed.Any(char.IsControl))
        {
            return false;
        }

        if (trimmed.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
        {
            return !trimmed.Contains("..", StringComparison.Ordinal)
                && !trimmed.Contains('\\')
                && !trimmed.Contains("//", StringComparison.Ordinal);
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && !string.IsNullOrWhiteSpace(uri.Host);
        }

        return false;
    }
}

public class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequestDto>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty().WithMessage("Vui lòng nhập mật khẩu hiện tại.")
            .MaximumLength(128).WithMessage("Mật khẩu hiện tại không vượt quá 128 ký tự.");

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("Vui lòng nhập mật khẩu mới.")
            .MinimumLength(6).WithMessage("Mật khẩu mới phải có ít nhất 6 ký tự.")
            .MaximumLength(128).WithMessage("Mật khẩu mới không vượt quá 128 ký tự.")
            .NotEqual(x => x.CurrentPassword).WithMessage("Mật khẩu mới không được trùng với mật khẩu hiện tại.");

        RuleFor(x => x.ConfirmPassword)
            .Equal(x => x.NewPassword).WithMessage("Xác nhận mật khẩu mới không khớp.");
    }
}
