using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Customer;
using ECommerceWarehouse.Application.Validators.Catalog;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Identity;

namespace ECommerceWarehouse.Application.Services;

public class UserService : IUserService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IValidator<UpdateProfileRequestDto> _updateProfileValidator;
    private readonly IValidator<ChangePasswordRequestDto> _changePasswordValidator;
    private readonly IFileStorageService? _fileStorageService;
    private readonly IValidator<UploadImageInput>? _uploadImageValidator;
    private readonly FileStorageOptions _fileStorageOptions;

    public UserService(
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<UpdateProfileRequestDto> updateProfileValidator,
        IValidator<ChangePasswordRequestDto> changePasswordValidator,
        IFileStorageService? fileStorageService = null,
        IValidator<UploadImageInput>? uploadImageValidator = null,
        FileStorageOptions? fileStorageOptions = null)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _updateProfileValidator = updateProfileValidator;
        _changePasswordValidator = changePasswordValidator;
        _fileStorageService = fileStorageService;
        _fileStorageOptions = fileStorageOptions ?? new FileStorageOptions();
        _uploadImageValidator = uploadImageValidator ?? new UploadImageInputValidator(_fileStorageOptions);
        _passwordHasher = new PasswordHasher<User>();
    }

    public async Task<UserProfileDto> GetCurrentUserProfileAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireAuthenticatedUserId();
        var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId)
            ?? throw new NotFoundException("User", userId);

        var roles = await GetUserRolesAsync(userId);

        return new UserProfileDto
        {
            UserId = user.UserId,
            Username = user.Username,
            FullName = user.FullName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            AvatarUrl = user.AvatarUrl,
            Roles = roles,
            CreatedAt = user.CreatedAt
        };
    }

    public async Task<UserProfileDto> UpdateCurrentUserProfileAsync(
        UpdateProfileRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _updateProfileValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = RequireAuthenticatedUserId();

        var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId)
            ?? throw new NotFoundException("User", userId);

        user.FullName = request.FullName.Trim();
        user.PhoneNumber = !string.IsNullOrWhiteSpace(request.PhoneNumber)
            ? request.PhoneNumber.Trim().Replace(" ", "").Replace("-", "").Replace(".", "")
            : null;

        if (request.AvatarUrl != null)
        {
            user.AvatarUrl = string.IsNullOrWhiteSpace(request.AvatarUrl) ? null : request.AvatarUrl.Trim();
        }

        user.UpdatedAt = DateTime.UtcNow;

        _unitOfWork.Repository<User>().Update(user);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var roles = await GetUserRolesAsync(userId);

        return new UserProfileDto
        {
            UserId = user.UserId,
            Username = user.Username,
            FullName = user.FullName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            AvatarUrl = user.AvatarUrl,
            Roles = roles,
            CreatedAt = user.CreatedAt
        };
    }

    public async Task<UserProfileDto> UploadCurrentUserAvatarAsync(
        UploadImageInput input,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireAuthenticatedUserId();
        var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId)
            ?? throw new NotFoundException("User", userId);

        if (_fileStorageService == null)
        {
            throw new InvalidOperationException("Dịch vụ lưu trữ tệp chưa được khởi tạo.");
        }

        MemoryStream? bufferedStream = null;
        var workingInput = input;

        try
        {
            if (input.Content != null && !input.Content.CanSeek)
            {
                bufferedStream = await CopyBoundedStreamAsync(input.Content, cancellationToken);
                workingInput = new UploadImageInput
                {
                    FileName = input.FileName,
                    ContentType = input.ContentType,
                    SizeBytes = bufferedStream.Length,
                    Content = bufferedStream
                };
            }

            await _uploadImageValidator!.ValidateAndThrowAsync(workingInput, cancellationToken);

            ImageFileFormatHelper.TryGetExpectedFormat(workingInput.FileName, workingInput.ContentType, out var format);
            var canonicalExtension = ImageFileFormatHelper.GetCanonicalExtension(format);

            workingInput.Content!.Position = 0;
            var stored = await _fileStorageService.SaveAvatarImageAsync(
                workingInput.Content,
                canonicalExtension,
                cancellationToken);

            user.AvatarUrl = stored.Url;
            user.UpdatedAt = DateTime.UtcNow;

            _unitOfWork.Repository<User>().Update(user);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            var roles = await GetUserRolesAsync(userId);
            return MapToProfileDto(user, roles);
        }
        finally
        {
            if (bufferedStream != null)
            {
                await bufferedStream.DisposeAsync();
            }
        }
    }

    public async Task<UserProfileDto> RemoveCurrentUserAvatarAsync(CancellationToken cancellationToken = default)
    {
        var userId = RequireAuthenticatedUserId();
        var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId)
            ?? throw new NotFoundException("User", userId);

        user.AvatarUrl = null;
        user.UpdatedAt = DateTime.UtcNow;

        _unitOfWork.Repository<User>().Update(user);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var roles = await GetUserRolesAsync(userId);
        return MapToProfileDto(user, roles);
    }

    private static UserProfileDto MapToProfileDto(User user, List<string> roles) => new()
    {
        UserId = user.UserId,
        Username = user.Username,
        FullName = user.FullName,
        Email = user.Email,
        PhoneNumber = user.PhoneNumber,
        AvatarUrl = user.AvatarUrl,
        Roles = roles,
        CreatedAt = user.CreatedAt
    };

    private async Task<MemoryStream> CopyBoundedStreamAsync(Stream source, CancellationToken cancellationToken)
    {
        var maxBytes = _fileStorageOptions.MaxImageSizeBytes > 0 ? _fileStorageOptions.MaxImageSizeBytes : 5 * 1024 * 1024;
        var cap = maxBytes + 1;
        var buffer = new byte[8192];
        var memory = new MemoryStream();
        long total = 0;

        while (total < cap)
        {
            var toRead = (int)Math.Min(buffer.Length, cap - total);
            var read = await source.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
            {
                break;
            }

            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            total += read;
        }

        memory.Position = 0;
        return memory;
    }

    public async Task ChangePasswordAsync(
        ChangePasswordRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _changePasswordValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = RequireAuthenticatedUserId();

        var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId)
            ?? throw new NotFoundException("User", userId);

        var verifyResult = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword);
        if (verifyResult == PasswordVerificationResult.Failed)
        {
            throw new BusinessException(ErrorCodes.InvalidCredentials, "Mật khẩu hiện tại không chính xác.", 400);
        }

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);
            user.UpdatedAt = now;
            _unitOfWork.Repository<User>().Update(user);

            // Thu hồi toàn bộ RefreshToken đang hoạt động sau khi đổi mật khẩu (BUG-H02)
            var activeTokens = await _unitOfWork.Repository<RefreshToken>()
                .FindAsync(rt => rt.UserId == userId && rt.RevokedAt == null);
            foreach (var token in activeTokens)
            {
                token.RevokedAt = now;
                _unitOfWork.Repository<RefreshToken>().Update(token);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);
    }

    private async Task<List<string>> GetUserRolesAsync(long userId)
    {
        var userRoles = await _unitOfWork.Repository<UserRole>().FindAsync(ur => ur.UserId == userId);
        var allRoles = await _unitOfWork.Repository<Role>().GetAllAsync();

        var roleNames = (from ur in userRoles
                         join r in allRoles on ur.RoleId equals r.RoleId
                         select r.RoleName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!roleNames.Any())
        {
            roleNames.Add("Customer");
        }

        return roleNames;
    }

    private long RequireAuthenticatedUserId()
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            throw BusinessException.Unauthorized();
        }

        return _currentUser.UserId.Value;
    }
}
