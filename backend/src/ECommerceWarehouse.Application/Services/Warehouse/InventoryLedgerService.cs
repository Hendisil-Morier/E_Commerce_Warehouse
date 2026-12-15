using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public class InventoryLedgerService : IInventoryLedgerService
{
    private readonly IInventoryRepository _inventoryRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<InventoryQueryDto> _inventoryQueryValidator;
    private readonly IValidator<StockMovementQueryDto> _movementQueryValidator;

    public InventoryLedgerService(
        IInventoryRepository inventoryRepository,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<InventoryQueryDto> inventoryQueryValidator,
        IValidator<StockMovementQueryDto> movementQueryValidator)
    {
        _inventoryRepository = inventoryRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _inventoryQueryValidator = inventoryQueryValidator;
        _movementQueryValidator = movementQueryValidator;
    }

    public async Task IncreaseOnHandAsync(
        long warehouseId,
        long locationId,
        long variantId,
        int quantity,
        string movementType,
        string referenceType,
        long referenceId,
        long? createdBy,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Số lượng tăng tồn phải lớn hơn 0.", 400);
        }

        var inventory = await _inventoryRepository.GetByLocationAndVariantAsync(locationId, variantId, cancellationToken);
        if (inventory == null)
        {
            inventory = new Inventory
            {
                WarehouseId = warehouseId,
                LocationId = locationId,
                VariantId = variantId,
                QuantityOnHand = quantity,
                QuantityReserved = 0,
                UpdatedAt = DateTime.UtcNow
            };
            await _inventoryRepository.AddInventoryAsync(inventory, cancellationToken);
        }
        else
        {
            inventory.QuantityOnHand += quantity;
            inventory.UpdatedAt = DateTime.UtcNow;
        }

        var movement = new StockMovement
        {
            WarehouseId = warehouseId,
            LocationId = locationId,
            VariantId = variantId,
            MovementType = movementType,
            OnHandChange = quantity,
            ReservedChange = 0,
            OnHandAfter = inventory.QuantityOnHand,
            ReservedAfter = inventory.QuantityReserved,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            Note = note
        };

        await _inventoryRepository.AddStockMovementAsync(movement, cancellationToken);
    }

    public async Task AdjustOnHandAsync(
        long warehouseId,
        long locationId,
        long variantId,
        int deltaQuantity,
        string movementType,
        string referenceType,
        long referenceId,
        long? createdBy,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (deltaQuantity == 0)
        {
            return;
        }

        if (deltaQuantity > 0)
        {
            await IncreaseOnHandAsync(
                warehouseId,
                locationId,
                variantId,
                deltaQuantity,
                movementType,
                referenceType,
                referenceId,
                createdBy,
                note,
                cancellationToken);
            return;
        }

        var decreaseQty = -deltaQuantity;
        var inventory = await _inventoryRepository.GetByLocationAndVariantAsync(locationId, variantId, cancellationToken)
            ?? throw new NotFoundException("Inventory", $"{locationId}-{variantId}");

        if (inventory.QuantityOnHand - inventory.QuantityReserved < decreaseQty)
        {
            throw new BusinessException(
                ErrorCodes.InsufficientStock,
                $"Số lượng khả dụng tại vị trí #{locationId} không đủ để giảm {decreaseQty} đơn vị.",
                409);
        }

        inventory.QuantityOnHand -= decreaseQty;
        inventory.UpdatedAt = DateTime.UtcNow;

        await _inventoryRepository.AddStockMovementAsync(new StockMovement
        {
            WarehouseId = warehouseId,
            LocationId = locationId,
            VariantId = variantId,
            MovementType = movementType,
            OnHandChange = deltaQuantity,
            ReservedChange = 0,
            OnHandAfter = inventory.QuantityOnHand,
            ReservedAfter = inventory.QuantityReserved,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            Note = note
        }, cancellationToken);
    }

    public async Task ReserveStockAtomicAsync(
        long inventoryId,
        int quantity,
        long referenceId,
        long? createdBy,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Số lượng giữ chỗ phải lớn hơn 0.", 400);
        }

        var affected = await _inventoryRepository.TryReserveAtomicAsync(inventoryId, quantity, cancellationToken);
        if (affected == 0)
        {
            throw new BusinessException(
                ErrorCodes.InsufficientStock,
                "Sản phẩm không đủ tồn kho khả dụng để giữ chỗ.",
                409);
        }

        var updatedInventory = await _inventoryRepository.GetByIdAsync(inventoryId, cancellationToken)
            ?? throw new NotFoundException("Inventory", inventoryId);

        var movement = new StockMovement
        {
            WarehouseId = updatedInventory.WarehouseId,
            LocationId = updatedInventory.LocationId,
            VariantId = updatedInventory.VariantId,
            MovementType = StockMovementTypes.Reserve,
            OnHandChange = 0,
            ReservedChange = quantity,
            OnHandAfter = updatedInventory.QuantityOnHand,
            ReservedAfter = updatedInventory.QuantityReserved,
            ReferenceType = StockReferenceTypes.Reservation,
            ReferenceId = referenceId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            Note = note
        };

        await _inventoryRepository.AddStockMovementAsync(movement, cancellationToken);
    }

    public async Task ReleaseReservationAsync(
        long locationId,
        long variantId,
        int quantity,
        long referenceId,
        long? createdBy,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Số lượng nhả giữ chỗ phải lớn hơn 0.", 400);
        }

        var inventory = await _inventoryRepository.GetByLocationAndVariantAsync(locationId, variantId, cancellationToken)
            ?? throw new NotFoundException("Inventory", $"{locationId}-{variantId}");

        if (inventory.QuantityReserved < quantity)
        {
            throw new BusinessException(
                ErrorCodes.BusinessRuleViolation,
                "Số lượng giữ chỗ hiện tại nhỏ hơn số lượng cần nhả.",
                409);
        }

        inventory.QuantityReserved -= quantity;
        inventory.UpdatedAt = DateTime.UtcNow;

        var movement = new StockMovement
        {
            WarehouseId = inventory.WarehouseId,
            LocationId = inventory.LocationId,
            VariantId = inventory.VariantId,
            MovementType = StockMovementTypes.ReleaseReserve,
            OnHandChange = 0,
            ReservedChange = -quantity,
            OnHandAfter = inventory.QuantityOnHand,
            ReservedAfter = inventory.QuantityReserved,
            ReferenceType = StockReferenceTypes.Reservation,
            ReferenceId = referenceId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            Note = note
        };

        await _inventoryRepository.AddStockMovementAsync(movement, cancellationToken);
    }

    public async Task DispatchReservedStockAsync(
        long locationId,
        long variantId,
        int quantity,
        long referenceId,
        long? createdBy,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Số lượng xuất kho phải lớn hơn 0.", 400);
        }

        var inventory = await _inventoryRepository.GetByLocationAndVariantAsync(locationId, variantId, cancellationToken)
            ?? throw new NotFoundException("Inventory", $"{locationId}-{variantId}");

        if (inventory.QuantityOnHand < quantity || inventory.QuantityReserved < quantity)
        {
            throw new BusinessException(
                ErrorCodes.InsufficientStock,
                "Tồn thực hoặc tồn giữ chỗ không đủ để xuất kho.",
                409);
        }

        inventory.QuantityOnHand -= quantity;
        inventory.QuantityReserved -= quantity;
        inventory.UpdatedAt = DateTime.UtcNow;

        var movement = new StockMovement
        {
            WarehouseId = inventory.WarehouseId,
            LocationId = inventory.LocationId,
            VariantId = inventory.VariantId,
            MovementType = StockMovementTypes.Issue,
            OnHandChange = -quantity,
            ReservedChange = -quantity,
            OnHandAfter = inventory.QuantityOnHand,
            ReservedAfter = inventory.QuantityReserved,
            ReferenceType = StockReferenceTypes.Issue,
            ReferenceId = referenceId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            Note = note
        };

        await _inventoryRepository.AddStockMovementAsync(movement, cancellationToken);
    }

    public async Task TransferAdjustmentAsync(
        long warehouseId,
        long sourceLocationId,
        long destinationLocationId,
        long variantId,
        int quantity,
        string referenceType,
        long referenceId,
        long? createdBy,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Số lượng điều chuyển phải lớn hơn 0.", 400);
        }

        var sourceInventory = await _inventoryRepository.GetByLocationAndVariantAsync(sourceLocationId, variantId, cancellationToken)
            ?? throw new NotFoundException("Inventory", $"{sourceLocationId}-{variantId}");

        if (sourceInventory.QuantityOnHand - sourceInventory.QuantityReserved < quantity)
        {
            throw new BusinessException(
                ErrorCodes.InsufficientStock,
                "Số lượng hàng tại khu chờ kiểm định không đủ để điều chỉnh chuyển kệ.",
                409);
        }

        sourceInventory.QuantityOnHand -= quantity;
        sourceInventory.UpdatedAt = DateTime.UtcNow;

        await _inventoryRepository.AddStockMovementAsync(new StockMovement
        {
            WarehouseId = warehouseId,
            LocationId = sourceLocationId,
            VariantId = variantId,
            MovementType = StockMovementTypes.Adjustment,
            OnHandChange = -quantity,
            ReservedChange = 0,
            OnHandAfter = sourceInventory.QuantityOnHand,
            ReservedAfter = sourceInventory.QuantityReserved,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            Note = note
        }, cancellationToken);

        await IncreaseOnHandAsync(
            warehouseId,
            destinationLocationId,
            variantId,
            quantity,
            StockMovementTypes.Adjustment,
            referenceType,
            referenceId,
            createdBy,
            note,
            cancellationToken);
    }

    public async Task PutawayAsync(
        PutawayRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (request.WarehouseId <= 0 || request.VariantId <= 0 ||
            request.SourceLocationId <= 0 || request.DestinationLocationId <= 0 ||
            request.Quantity <= 0 || request.SourceLocationId == request.DestinationLocationId ||
            (request.Note != null && request.Note.Length > 300))
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Dữ liệu chuyển kệ (putaway) không hợp lệ: cần đủ mã kho, biến thể, số lượng > 0, vị trí đích khác nguồn và ghi chú ≤ 300 ký tự.",
                400);
        }

        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sourceLocation = await _inventoryRepository.GetLocationByIdAsync(request.SourceLocationId, ct)
                ?? throw new NotFoundException("WarehouseLocation", request.SourceLocationId);
            var destinationLocation = await _inventoryRepository.GetLocationByIdAsync(request.DestinationLocationId, ct)
                ?? throw new NotFoundException("WarehouseLocation", request.DestinationLocationId);

            if (sourceLocation.WarehouseId != request.WarehouseId ||
                destinationLocation.WarehouseId != request.WarehouseId)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidLocation,
                    "Vị trí nguồn và vị trí đích phải thuộc đúng kho được chỉ định.",
                    400);
            }

            if (!sourceLocation.IsActive || !destinationLocation.IsActive)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidLocation,
                    "Vị trí nguồn và vị trí đích đều phải đang hoạt động.",
                    400);
            }

            if ((sourceLocation.Warehouse != null && !sourceLocation.Warehouse.IsActive) ||
                (destinationLocation.Warehouse != null && !destinationLocation.Warehouse.IsActive))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidLocation,
                    "Kho hiện đang ngừng hoạt động, không thể thực hiện chuyển kệ (putaway).",
                    409);
            }

            if (sourceLocation.StorageType is StorageTypes.Returns or StorageTypes.Damaged)
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    $"Không thể Putaway trực tiếp từ khu cách ly '{sourceLocation.StorageType}'. Hàng hoàn hoặc hàng hỏng phải đi qua quy trình kiểm định/xử lý riêng.",
                    409);
            }

            if (destinationLocation.StorageType is StorageTypes.Inbound or StorageTypes.Returns)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidLocation,
                    $"Không thể Putaway hàng vào khu '{destinationLocation.StorageType}'.",
                    400);
            }

            await TransferAdjustmentAsync(
                request.WarehouseId,
                request.SourceLocationId,
                request.DestinationLocationId,
                request.VariantId,
                request.Quantity,
                StockReferenceTypes.Manual,
                0,
                userId,
                string.IsNullOrWhiteSpace(request.Note) ? "Putaway chuyển kệ nội bộ" : request.Note.Trim(),
                ct);

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);
    }

    public async Task<PagedResult<InventoryItemDto>> GetInventoryAsync(
        InventoryQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _inventoryQueryValidator.ValidateAndThrowAsync(query, cancellationToken);

        long? restrictedSellerId = null;
        var isWarehouseRole = _currentUser.IsInRole(RoleNames.WarehouseManager)
                              || _currentUser.IsInRole(RoleNames.WarehouseStaff)
                              || _currentUser.IsInRole(RoleNames.Admin);

        if (!isWarehouseRole && _currentUser.IsInRole(RoleNames.Seller))
        {
            restrictedSellerId = await _currentUser.GetSellerIdAsync(cancellationToken)
                ?? throw BusinessException.Forbidden("Không tìm thấy hồ sơ người bán cho tài khoản hiện tại.");
        }

        return await _inventoryRepository.GetPagedInventoryAsync(query, restrictedSellerId, cancellationToken);
    }

    public async Task<VariantAvailabilityDto> GetVariantAvailabilityAsync(
        long variantId,
        CancellationToken cancellationToken = default)
    {
        var isInternalRole = _currentUser.IsInRole(RoleNames.Admin)
                             || _currentUser.IsInRole(RoleNames.WarehouseManager)
                             || _currentUser.IsInRole(RoleNames.WarehouseStaff);

        if (!isInternalRole)
        {
            var isPublic = await _inventoryRepository.IsVariantPubliclyAvailableAsync(variantId, cancellationToken);
            if (!isPublic)
            {
                return new VariantAvailabilityDto
                {
                    VariantId = variantId,
                    TotalOnHand = 0,
                    TotalReserved = 0,
                    AvailableQuantity = 0
                };
            }

            var raw = await _inventoryRepository.GetVariantAvailabilityAsync(variantId, cancellationToken);
            var safeAvailable = Math.Max(0, raw.AvailableQuantity);
            return new VariantAvailabilityDto
            {
                VariantId = variantId,
                TotalOnHand = safeAvailable,
                TotalReserved = 0,
                AvailableQuantity = safeAvailable
            };
        }

        return await _inventoryRepository.GetVariantAvailabilityAsync(variantId, cancellationToken);
    }

    public async Task<PagedResult<StockMovementDto>> GetStockMovementsAsync(
        StockMovementQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _movementQueryValidator.ValidateAndThrowAsync(query, cancellationToken);
        return await _inventoryRepository.GetPagedMovementsAsync(query, cancellationToken);
    }

    public async Task<List<StockReconciliationItemDto>> GetReconciliationDiscrepanciesAsync(
        CancellationToken cancellationToken = default)
    {
        return await _inventoryRepository.GetReconciliationDiscrepanciesAsync(cancellationToken);
    }
}
