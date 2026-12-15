using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Promotion;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.WebAPI.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerceWarehouse.WebAPI.Controllers.Promotion;

[ApiController]
[Produces("application/json")]
public class PromotionsController : ControllerBase
{
    private readonly IPromotionService _promotionService;

    public PromotionsController(IPromotionService promotionService)
    {
        _promotionService = promotionService;
    }

    [HttpGet("api/v1/vouchers/available")]
    [AllowAnonymous]
    public async Task<IActionResult> GetAvailableVouchers(
        [FromQuery] long? shopId,
        [FromQuery] string? scope,
        CancellationToken cancellationToken)
        => Ok(await _promotionService.GetAvailableVouchersAsync(shopId, scope, cancellationToken));

    [HttpGet("api/v1/admin/vouchers")]
    [Authorize(Policy = RoleNames.Admin)]
    public async Task<IActionResult> GetAdminVouchers(
        [FromQuery] string? scope,
        CancellationToken cancellationToken)
        => Ok(await _promotionService.GetAdminVouchersAsync(scope, cancellationToken));

    [HttpPost("api/v1/admin/vouchers")]
    [Authorize(Policy = RoleNames.Admin)]
    public async Task<IActionResult> CreatePlatformVoucher(
        [FromBody] CreateVoucherRequestDto request,
        CancellationToken cancellationToken)
    {
        var created = await _promotionService.CreatePlatformVoucherAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("api/v1/admin/vouchers/{id:long}/status")]
    [Authorize(Policy = RoleNames.Admin)]
    public async Task<IActionResult> SetAdminVoucherStatus(
        long id,
        [FromBody] UpdateStatusRequestDto request,
        CancellationToken cancellationToken)
        => Ok(await _promotionService.SetVoucherStatusAsync(id, request.IsActive, sellerScoped: false, cancellationToken));

    [HttpGet("api/v1/seller/vouchers")]
    [Authorize(Policy = RoleNames.Seller)]
    public async Task<IActionResult> GetSellerVouchers(CancellationToken cancellationToken)
        => Ok(await _promotionService.GetMySellerVouchersAsync(cancellationToken));

    [HttpPost("api/v1/seller/vouchers")]
    [Authorize(Policy = RoleNames.Seller)]
    public async Task<IActionResult> CreateSellerVoucher(
        [FromBody] CreateVoucherRequestDto request,
        CancellationToken cancellationToken)
    {
        var created = await _promotionService.CreateSellerVoucherAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("api/v1/seller/vouchers/{id:long}/status")]
    [Authorize(Policy = RoleNames.Seller)]
    public async Task<IActionResult> SetSellerVoucherStatus(
        long id,
        [FromBody] UpdateStatusRequestDto request,
        CancellationToken cancellationToken)
        => Ok(await _promotionService.SetVoucherStatusAsync(id, request.IsActive, sellerScoped: true, cancellationToken));

    // Flash Sales
    [HttpGet("api/v1/flash-sales/active")]
    [AllowAnonymous]
    public async Task<IActionResult> GetActiveFlashSales(CancellationToken cancellationToken)
        => Ok(await _promotionService.GetActiveFlashSalesAsync(cancellationToken));

    [HttpGet("api/v1/admin/flash-sales")]
    [Authorize(Policy = RoleNames.Admin)]
    public async Task<IActionResult> GetAdminFlashSales(CancellationToken cancellationToken)
        => Ok(await _promotionService.GetAdminFlashSalesAsync(cancellationToken));

    [HttpPost("api/v1/admin/flash-sales")]
    [Authorize(Policy = RoleNames.Admin)]
    public async Task<IActionResult> CreateFlashSale(
        [FromBody] CreateFlashSaleRequestDto request,
        CancellationToken cancellationToken)
    {
        var created = await _promotionService.CreateFlashSaleAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPatch("api/v1/admin/flash-sales/{id:long}/status")]
    [Authorize(Policy = RoleNames.Admin)]
    public async Task<IActionResult> SetFlashSaleStatus(
        long id,
        [FromBody] UpdateStatusRequestDto request,
        CancellationToken cancellationToken)
        => Ok(await _promotionService.SetFlashSaleStatusAsync(id, request.IsActive, cancellationToken));
}

[ApiController]
[Route("api/v1/customer/uploads")]
[Authorize(Policy = RoleNames.Customer)]
public class CustomerUploadsController : ControllerBase
{
    private readonly IFileStorageService _fileStorageService;
    private readonly FileStorageOptions _options;
    private readonly FluentValidation.IValidator<UploadImageInput> _imageValidator;

    public CustomerUploadsController(
        IFileStorageService fileStorageService,
        FileStorageOptions options,
        FluentValidation.IValidator<UploadImageInput> imageValidator)
    {
        _fileStorageService = fileStorageService;
        _options = options;
        _imageValidator = imageValidator;
    }

    public sealed class UploadEvidenceFormRequest
    {
        public IFormFile? File { get; set; }
    }

    /// <summary>
    /// Khách hàng tải lên ảnh bằng chứng cho Đánh giá hoặc Yêu cầu trả hàng (jpg, png, webp <= 5MB, kiểm tra magic-bytes)
    /// </summary>
    [HttpPost("images")]
    [EnableRateLimiting(RateLimitingExtensions.FileUploadPolicy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<ActionResult<ImageUploadResponseDto>> UploadEvidenceImage(
        [FromForm] UploadEvidenceFormRequest form,
        CancellationToken cancellationToken)
    {
        if (form.File == null || form.File.Length == 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vui lòng chọn tệp ảnh hợp lệ.", 400);
        }

        if (form.File.Length > _options.MaxImageSizeBytes)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Dung lượng ảnh vượt quá giới hạn 5MB.", 400);
        }

        if (!ECommerceWarehouse.Application.Validators.Catalog.ImageFileFormatHelper.TryGetExpectedFormat(
                form.File.FileName,
                form.File.ContentType,
                out var format))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Chỉ hỗ trợ định dạng ảnh jpg, jpeg, png hoặc webp.", 400);
        }

        await using var rawStream = form.File.OpenReadStream();
        await using var buffered = new MemoryStream();
        await rawStream.CopyToAsync(buffered, cancellationToken);
        buffered.Position = 0;

        var input = new UploadImageInput
        {
            FileName = form.File.FileName,
            ContentType = form.File.ContentType,
            SizeBytes = buffered.Length,
            Content = buffered
        };

        await FluentValidation.DefaultValidatorExtensions.ValidateAndThrowAsync(_imageValidator, input, cancellationToken);

        buffered.Position = 0;
        if (!ECommerceWarehouse.Application.Validators.Catalog.ImageFileFormatHelper.HasValidMagicBytes(buffered, format))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Nội dung tệp ảnh không khớp với định dạng khai báo.", 400);
        }

        buffered.Position = 0;
        var canonicalExt = ECommerceWarehouse.Application.Validators.Catalog.ImageFileFormatHelper.GetCanonicalExtension(format);
        var canonicalContentType = ECommerceWarehouse.Application.Validators.Catalog.ImageFileFormatHelper.GetCanonicalContentType(format);
        var stored = await _fileStorageService.SaveProductImageAsync(buffered, canonicalExt, cancellationToken);
        var dto = new ImageUploadResponseDto
        {
            Url = stored.Url,
            FileName = stored.FileName,
            ContentType = canonicalContentType,
            SizeBytes = stored.SizeBytes
        };
        return Created(stored.Url, dto);
    }
}
