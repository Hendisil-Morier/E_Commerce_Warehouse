-- ============================================================================
-- Migration an toàn cho Clever Cloud MySQL 8.0 (KHÔNG xóa dữ liệu cũ)
-- Bổ sung bảng OTP (Quên mật khẩu, Xác thực đăng ký), Notifications và các cột
-- Google OAuth, tọa độ, hủy đơn, vận chuyển/tracking từ nhánh Nam.
-- ============================================================================

-- 1. Bảng Users: thêm cột GoogleSubject
ALTER TABLE Users
    ADD COLUMN GoogleSubject VARCHAR(64) NULL AFTER AvatarUrl,
    ADD CONSTRAINT UQ_Users_GoogleSubject UNIQUE (GoogleSubject);

-- 2. Tạo bảng PasswordResetOtps (Quên mật khẩu gửi OTP qua Gmail)
CREATE TABLE IF NOT EXISTS PasswordResetOtps (
    OtpId        BIGINT       NOT NULL AUTO_INCREMENT,
    UserId       BIGINT       NOT NULL,
    Email        VARCHAR(255) NOT NULL,
    OtpHash      VARCHAR(255) NOT NULL,
    ExpiresAt    DATETIME(3)  NOT NULL,
    AttemptCount INT          NOT NULL DEFAULT 0,
    IsUsed       TINYINT(1)   NOT NULL DEFAULT 0,
    CreatedAt    DATETIME(3)  NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CONSTRAINT PK_PasswordResetOtps PRIMARY KEY (OtpId),
    CONSTRAINT CK_PasswordResetOtps_Attempt CHECK (AttemptCount >= 0),
    CONSTRAINT CK_PasswordResetOtps_IsUsed CHECK (IsUsed IN (0, 1)),
    CONSTRAINT FK_PasswordResetOtps_Users FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE
) ENGINE=InnoDB;
CREATE INDEX IX_PasswordResetOtps_Email_Created ON PasswordResetOtps (Email, CreatedAt);

-- 3. Tạo bảng EmailVerificationOtps (Xác thực Gmail khi đăng ký)
CREATE TABLE IF NOT EXISTS EmailVerificationOtps (
    OtpId        BIGINT       NOT NULL AUTO_INCREMENT,
    Email        VARCHAR(255) NOT NULL,
    OtpHash      VARCHAR(255) NOT NULL,
    ExpiresAt    DATETIME(3)  NOT NULL,
    AttemptCount INT          NOT NULL DEFAULT 0,
    IsUsed       TINYINT(1)   NOT NULL DEFAULT 0,
    CreatedAt    DATETIME(3)  NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CONSTRAINT PK_EmailVerificationOtps PRIMARY KEY (OtpId),
    CONSTRAINT CK_EmailVerificationOtps_Attempt CHECK (AttemptCount >= 0),
    CONSTRAINT CK_EmailVerificationOtps_IsUsed CHECK (IsUsed IN (0, 1))
) ENGINE=InnoDB;
CREATE INDEX IX_EmailVerificationOtps_Email_Created ON EmailVerificationOtps (Email, CreatedAt);

-- 4. Tạo bảng Notifications (Thông báo trong ứng dụng)
CREATE TABLE IF NOT EXISTS Notifications (
    NotificationId BIGINT        NOT NULL AUTO_INCREMENT,
    UserId         BIGINT        NOT NULL,
    Type           VARCHAR(50)   NOT NULL,
    Title          VARCHAR(200)  NOT NULL,
    Message        VARCHAR(1000) NOT NULL,
    LinkUrl        VARCHAR(500)  NULL,
    IsRead         TINYINT(1)    NOT NULL DEFAULT 0,
    CreatedAt      DATETIME(3)   NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
    CONSTRAINT PK_Notifications PRIMARY KEY (NotificationId),
    CONSTRAINT FK_Notifications_Users FOREIGN KEY (UserId) REFERENCES Users (UserId) ON DELETE CASCADE
) ENGINE=InnoDB;
CREATE INDEX IX_Notifications_UserId_IsRead_CreatedAt ON Notifications (UserId, IsRead, CreatedAt DESC);

-- 5. Bổ sung cột mới cho Địa chỉ, Đơn hàng, Kho và Vận đơn
ALTER TABLE UserAddresses
    ADD COLUMN Latitude  DECIMAL(9,6) NULL AFTER StreetAddress,
    ADD COLUMN Longitude DECIMAL(9,6) NULL AFTER Latitude,
    ADD CONSTRAINT CK_UserAddresses_Lat CHECK (Latitude IS NULL OR (Latitude BETWEEN -90 AND 90)),
    ADD CONSTRAINT CK_UserAddresses_Lng CHECK (Longitude IS NULL OR (Longitude BETWEEN -180 AND 180));

ALTER TABLE Orders
    ADD COLUMN ShippingLatitude  DECIMAL(9,6) NULL AFTER ShippingStreetAddress,
    ADD COLUMN ShippingLongitude DECIMAL(9,6) NULL AFTER ShippingLatitude,
    ADD COLUMN CancelledBy       BIGINT       NULL AFTER CancelledAt;

ALTER TABLE SellerOrders
    ADD COLUMN CancelledBy BIGINT NULL AFTER CancelledAt,
    DROP CHECK CK_SellerOrders_Status,
    ADD CONSTRAINT CK_SellerOrders_Status CHECK (Status IN ('Pending','Confirmed','Preparing','ReadyToShip','Shipped','Delivered','Completed','DeliveryFailed','Cancelled','Returned'));

ALTER TABLE Warehouses
    ADD COLUMN Latitude  DECIMAL(9,6) NULL AFTER Address,
    ADD COLUMN Longitude DECIMAL(9,6) NULL AFTER Latitude,
    ADD CONSTRAINT CK_Warehouses_Lat CHECK (Latitude IS NULL OR (Latitude BETWEEN -90 AND 90)),
    ADD CONSTRAINT CK_Warehouses_Lng CHECK (Longitude IS NULL OR (Longitude BETWEEN -180 AND 180));

ALTER TABLE Shipments
    ADD COLUMN DeliveryAttempts    INT         NOT NULL DEFAULT 0 AFTER CodAmount,
    ADD COLUMN EstimatedDeliveryAt DATETIME(3) NULL AFTER ShippedAt,
    ADD CONSTRAINT CK_Shipments_Attempts CHECK (DeliveryAttempts >= 0);

ALTER TABLE ShipmentTrackingEvents
    DROP FOREIGN KEY FK_TrackingEvents_CreatedBy,
    CHANGE COLUMN CreatedBy CreatedByUserId BIGINT NULL,
    MODIFY COLUMN Latitude  DECIMAL(9,6) NULL,
    MODIFY COLUMN Longitude DECIMAL(9,6) NULL,
    ADD CONSTRAINT FK_TrackingEvents_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES Users (UserId);

CREATE INDEX IX_OrderItems_ProductNameSnapshot ON OrderItems (ProductNameSnapshot);
