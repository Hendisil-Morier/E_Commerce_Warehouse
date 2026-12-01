-- ============================================================================
-- Migration: 20261130_02_vouchers_flashsale_and_evidence_images.sql
-- Mục đích :
--   1. Voucher Engine: Vouchers, VoucherUsages + SellerOrders.ShopDiscountAmount
--      (mã Sàn do Sàn chịu, mã Shop do Shop chịu khi quyết toán SellerSettlements).
--   2. Flash Sale (concurrency-safe): FlashSales, FlashSaleItems (có RowVersion & SoldQuantity <= QuantityLimit).
--   3. Ảnh bằng chứng cho Đánh giá & Trả hàng: ReviewImages, ReturnRequestImages.
-- An toàn  : Chỉ thêm bảng/cột mới (IF NOT EXISTS), không DROP/TRUNCATE.
-- ============================================================================

USE ECommerceWarehouse;

-- 1. Cột ShopDiscountAmount trên SellerOrders để tách bạch chi phí khuyến mãi giữa Sàn và Shop
SET @col_shop_disc := (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'SellerOrders' AND COLUMN_NAME = 'ShopDiscountAmount');
SET @sql_shop_disc := IF(@col_shop_disc = 0, 'ALTER TABLE SellerOrders ADD COLUMN ShopDiscountAmount DECIMAL(18,2) NOT NULL DEFAULT 0 AFTER Subtotal', 'SELECT 1');
PREPARE stmt FROM @sql_shop_disc; EXECUTE stmt; DEALLOCATE PREPARE stmt;

-- 2. Bảng Vouchers (Mã giảm giá Sàn & Mã giảm giá Shop)
CREATE TABLE IF NOT EXISTS Vouchers (
    VoucherId          BIGINT        NOT NULL AUTO_INCREMENT,
    Code               VARCHAR(40)   NOT NULL,
    Title              VARCHAR(200)  NOT NULL,
    Scope              VARCHAR(20)   NOT NULL DEFAULT 'Platform',
    ShopId             BIGINT        NULL,
    DiscountType       VARCHAR(20)   NOT NULL DEFAULT 'FixedAmount',
    DiscountValue      DECIMAL(18,2) NOT NULL,
    MaxDiscountAmount  DECIMAL(18,2) NULL,
    MinOrderAmount     DECIMAL(18,2) NOT NULL DEFAULT 0,
    UsageLimit         INT           NOT NULL DEFAULT 100,
    UsedCount          INT           NOT NULL DEFAULT 0,
    PerUserLimit       INT           NOT NULL DEFAULT 1,
    StartTime          DATETIME(3)   NOT NULL,
    EndTime            DATETIME(3)   NOT NULL,
    IsActive           BOOLEAN       NOT NULL DEFAULT TRUE,
    CreatedBy          BIGINT        NOT NULL,
    CreatedAt          DATETIME(3)   NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    RowVersion         TIMESTAMP(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    CONSTRAINT PK_Vouchers PRIMARY KEY (VoucherId),
    CONSTRAINT UQ_Vouchers_Code UNIQUE (Code),
    CONSTRAINT CK_Vouchers_Scope CHECK (
        (Scope = 'Platform' AND ShopId IS NULL) OR
        (Scope = 'Shop'     AND ShopId IS NOT NULL)),
    CONSTRAINT CK_Vouchers_Type CHECK (DiscountType IN ('FixedAmount','Percentage')),
    CONSTRAINT CK_Vouchers_Values CHECK (
        DiscountValue > 0 AND MinOrderAmount >= 0 AND UsageLimit > 0 AND UsedCount >= 0 AND UsedCount <= UsageLimit AND PerUserLimit > 0),
    CONSTRAINT FK_Vouchers_Shop FOREIGN KEY (ShopId) REFERENCES Shops(ShopId) ON DELETE RESTRICT,
    CONSTRAINT FK_Vouchers_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES Users(UserId) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS VoucherUsages (
    VoucherUsageId  BIGINT        NOT NULL AUTO_INCREMENT,
    VoucherId       BIGINT        NOT NULL,
    OrderId         BIGINT        NOT NULL,
    SellerOrderId   BIGINT        NULL,
    CustomerId      BIGINT        NOT NULL,
    DiscountAmount  DECIMAL(18,2) NOT NULL,
    UsedAt          DATETIME(3)   NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CONSTRAINT PK_VoucherUsages PRIMARY KEY (VoucherUsageId),
    CONSTRAINT CK_VoucherUsages_Amount CHECK (DiscountAmount >= 0),
    CONSTRAINT FK_VoucherUsages_Voucher FOREIGN KEY (VoucherId) REFERENCES Vouchers(VoucherId) ON DELETE RESTRICT,
    CONSTRAINT FK_VoucherUsages_Order FOREIGN KEY (OrderId) REFERENCES Orders(OrderId) ON DELETE RESTRICT,
    CONSTRAINT FK_VoucherUsages_SellerOrder FOREIGN KEY (SellerOrderId) REFERENCES SellerOrders(SellerOrderId) ON DELETE RESTRICT,
    CONSTRAINT FK_VoucherUsages_Customer FOREIGN KEY (CustomerId) REFERENCES Users(UserId) ON DELETE RESTRICT
) ENGINE=InnoDB;

-- 3. Bảng FlashSales & FlashSaleItems (Concurrency-safe)
CREATE TABLE IF NOT EXISTS FlashSales (
    FlashSaleId  BIGINT        NOT NULL AUTO_INCREMENT,
    Title        VARCHAR(200)  NOT NULL,
    Description  VARCHAR(1000) NULL,
    StartTime    DATETIME(3)   NOT NULL,
    EndTime      DATETIME(3)   NOT NULL,
    IsActive     BOOLEAN       NOT NULL DEFAULT TRUE,
    CreatedBy    BIGINT        NOT NULL,
    CreatedAt    DATETIME(3)   NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CONSTRAINT PK_FlashSales PRIMARY KEY (FlashSaleId),
    CONSTRAINT CK_FlashSales_Time CHECK (EndTime > StartTime),
    CONSTRAINT FK_FlashSales_CreatedBy FOREIGN KEY (CreatedBy) REFERENCES Users(UserId) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS FlashSaleItems (
    FlashSaleItemId  BIGINT        NOT NULL AUTO_INCREMENT,
    FlashSaleId      BIGINT        NOT NULL,
    VariantId        BIGINT        NOT NULL,
    SalePrice        DECIMAL(18,2) NOT NULL,
    QuantityLimit    INT           NOT NULL,
    SoldQuantity     INT           NOT NULL DEFAULT 0,
    MaxPerCustomer   INT           NOT NULL DEFAULT 2,
    RowVersion       TIMESTAMP(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    CONSTRAINT PK_FlashSaleItems PRIMARY KEY (FlashSaleItemId),
    CONSTRAINT UQ_FlashSaleItems_Sale_Variant UNIQUE (FlashSaleId, VariantId),
    CONSTRAINT CK_FlashSaleItems_Qty CHECK (SalePrice >= 0 AND QuantityLimit > 0 AND SoldQuantity >= 0 AND SoldQuantity <= QuantityLimit AND MaxPerCustomer > 0),
    CONSTRAINT FK_FlashSaleItems_FlashSale FOREIGN KEY (FlashSaleId) REFERENCES FlashSales(FlashSaleId) ON DELETE CASCADE,
    CONSTRAINT FK_FlashSaleItems_Variant FOREIGN KEY (VariantId) REFERENCES ProductVariants(VariantId) ON DELETE RESTRICT
) ENGINE=InnoDB;

-- 4. Ảnh bằng chứng cho Đánh giá & Yêu cầu trả hàng
CREATE TABLE IF NOT EXISTS ReviewImages (
    ReviewImageId  BIGINT        NOT NULL AUTO_INCREMENT,
    ReviewId       BIGINT        NOT NULL,
    ImageUrl       VARCHAR(1000) NOT NULL,
    DisplayOrder   INT           NOT NULL DEFAULT 0,
    CONSTRAINT PK_ReviewImages PRIMARY KEY (ReviewImageId),
    CONSTRAINT FK_ReviewImages_Review FOREIGN KEY (ReviewId) REFERENCES Reviews(ReviewId) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS ReturnRequestImages (
    ReturnImageId    BIGINT        NOT NULL AUTO_INCREMENT,
    ReturnRequestId  BIGINT        NOT NULL,
    ImageUrl         VARCHAR(1000) NOT NULL,
    DisplayOrder     INT           NOT NULL DEFAULT 0,
    CONSTRAINT PK_ReturnRequestImages PRIMARY KEY (ReturnImageId),
    CONSTRAINT FK_ReturnRequestImages_Return FOREIGN KEY (ReturnRequestId) REFERENCES ReturnRequests(ReturnRequestId) ON DELETE CASCADE
) ENGINE=InnoDB;
