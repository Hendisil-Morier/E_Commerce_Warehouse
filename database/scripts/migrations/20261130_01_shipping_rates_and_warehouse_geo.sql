-- ============================================================================
-- Migration: 20261130_01_shipping_rates_and_warehouse_geo.sql
-- Mục đích : (1) Bổ sung Province, Latitude, Longitude cho Warehouses phục vụ Multi-Warehouse Routing.
--            (2) Tạo bảng ShippingRates cấu hình cước vận chuyển theo tuyến vùng & trọng lượng.
-- An toàn  : Chỉ thêm cột/bảng mới (IF NOT EXISTS), không DROP/TRUNCATE dữ liệu cũ.
-- ============================================================================

USE ECommerceWarehouse;

-- 1. Thêm cột địa lý cho Warehouses nếu chưa tồn tại
SET @col_province := (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Warehouses' AND COLUMN_NAME = 'Province');
SET @sql_province := IF(@col_province = 0, 'ALTER TABLE Warehouses ADD COLUMN Province VARCHAR(100) NULL AFTER Address', 'SELECT 1');
PREPARE stmt FROM @sql_province; EXECUTE stmt; DEALLOCATE PREPARE stmt;

SET @col_lat := (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Warehouses' AND COLUMN_NAME = 'Latitude');
SET @sql_lat := IF(@col_lat = 0, 'ALTER TABLE Warehouses ADD COLUMN Latitude DECIMAL(10,7) NULL AFTER Province', 'SELECT 1');
PREPARE stmt FROM @sql_lat; EXECUTE stmt; DEALLOCATE PREPARE stmt;

SET @col_lng := (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Warehouses' AND COLUMN_NAME = 'Longitude');
SET @sql_lng := IF(@col_lng = 0, 'ALTER TABLE Warehouses ADD COLUMN Longitude DECIMAL(10,7) NULL AFTER Latitude', 'SELECT 1');
PREPARE stmt FROM @sql_lng; EXECUTE stmt; DEALLOCATE PREPARE stmt;

-- 2. Tạo bảng cấu hình biểu phí vận chuyển nội bộ
CREATE TABLE IF NOT EXISTS ShippingRates (
    ShippingRateId     INT           NOT NULL AUTO_INCREMENT,
    ZoneType           VARCHAR(30)   NOT NULL,
    ZoneName           VARCHAR(100)  NOT NULL,
    BaseFee            DECIMAL(18,2) NOT NULL,
    BaseWeightGrams    INT           NOT NULL DEFAULT 1000,
    ExtraFeePerKg      DECIMAL(18,2) NOT NULL DEFAULT 5000,
    FreeShipThreshold  DECIMAL(18,2) NULL,
    EstimatedDaysMin   INT           NOT NULL DEFAULT 1,
    EstimatedDaysMax   INT           NOT NULL DEFAULT 3,
    IsActive           BOOLEAN       NOT NULL DEFAULT TRUE,
    UpdatedAt          DATETIME(3)   NULL,
    CONSTRAINT PK_ShippingRates PRIMARY KEY (ShippingRateId),
    CONSTRAINT UQ_ShippingRates_Zone UNIQUE (ZoneType),
    CONSTRAINT CK_ShippingRates_Zone CHECK (ZoneType IN ('IntraProvince','IntraRegion','InterRegion')),
    CONSTRAINT CK_ShippingRates_Fee CHECK (BaseFee >= 0 AND ExtraFeePerKg >= 0 AND BaseWeightGrams > 0)
) ENGINE=InnoDB;

-- 3. Seed dữ liệu cước mặc định nếu chưa có
INSERT IGNORE INTO ShippingRates
    (ZoneType, ZoneName, BaseFee, BaseWeightGrams, ExtraFeePerKg, FreeShipThreshold, EstimatedDaysMin, EstimatedDaysMax, IsActive)
VALUES
    ('IntraProvince', 'Nội tỉnh / Nội thành', 15000.00, 1000, 4000.00, 500000.00, 1, 2, TRUE),
    ('IntraRegion',   'Nội miền (cùng vùng)', 25000.00, 1000, 6000.00, 800000.00, 2, 3, TRUE),
    ('InterRegion',   'Liên miền (Bắc-Trung-Nam)', 35000.00, 1000, 8000.00, 1200000.00, 3, 5, TRUE);

-- 4. Cập nhật Province/Tọa độ mặc định cho các kho đang có dựa theo địa chỉ
UPDATE Warehouses
SET Province = 'Hà Nội', Latitude = 21.0285000, Longitude = 105.8542000
WHERE Province IS NULL AND (Address LIKE '%Hà Nội%' OR Address LIKE '%Ha Noi%');

UPDATE Warehouses
SET Province = 'TP. Hồ Chí Minh', Latitude = 10.7769000, Longitude = 106.7009000
WHERE Province IS NULL AND (Address LIKE '%Hồ Chí Minh%' OR Address LIKE '%TP.HCM%' OR Address LIKE '%TPHCM%' OR Address LIKE '%Sài Gòn%');

UPDATE Warehouses
SET Province = 'Đà Nẵng', Latitude = 16.0544000, Longitude = 108.2022000
WHERE Province IS NULL AND (Address LIKE '%Đà Nẵng%' OR Address LIKE '%Da Nang%');
