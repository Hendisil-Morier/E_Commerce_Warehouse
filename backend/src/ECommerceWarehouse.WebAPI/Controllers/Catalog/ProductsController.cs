using ECommerceWarehouse.Application.DTOs.AI;
using ECommerceWarehouse.Application.DTOs.Catalog;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Services.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECommerceWarehouse.WebAPI.Controllers.Catalog;

[ApiController]
[Route("api/v1/products")]
[AllowAnonymous]
public class ProductsController : ControllerBase
{
    private readonly ICatalogProductService _catalogProductService;
    private readonly IProductRecommendationService _recommendationService;

    public ProductsController(
        ICatalogProductService catalogProductService,
        IProductRecommendationService recommendationService)
    {
        _catalogProductService = catalogProductService;
        _recommendationService = recommendationService;
    }

    /// <summary>
    /// Danh sách sản phẩm công khai đang bán (lọc categoryId, shopId, q, minPrice, maxPrice, inStockOnly; sort=-createdAt|price|-price)
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PublicProductListItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<PublicProductListItemDto>>> GetPublicProducts(
        [FromQuery] PublicProductQueryDto query,
        [FromHeader(Name = "X-Session-Id")] string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query.SessionId) && !string.IsNullOrWhiteSpace(sessionId))
        {
            query.SessionId = sessionId.Trim();
        }

        var result = await _catalogProductService.GetPublicProductsAsync(query, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Xem chi tiết sản phẩm công khai (ảnh, thông tin shop, các biến thể kèm giá và tồn khả dụng)
    /// </summary>
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(PublicProductDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicProductDetailDto>> GetPublicProductById(
        long id,
        CancellationToken cancellationToken)
    {
        var result = await _catalogProductService.GetPublicProductByIdAsync(id, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Gợi ý sản phẩm liên quan — thuật toán 0-token (Co-occurrence + Content Scoring + Cache)
    /// </summary>
    [HttpGet("{id:long}/related")]
    [ProducesResponseType(typeof(IReadOnlyList<RelatedProductItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<RelatedProductItemDto>>> GetRelatedProducts(
        long id,
        [FromQuery] int limit = 8,
        CancellationToken cancellationToken = default)
    {
        var items = await _recommendationService.GetRelatedProductsAsync(id, limit, cancellationToken);
        return Ok(items);
    }
}

