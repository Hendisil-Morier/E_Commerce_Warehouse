-- ============================================================================
-- Migration: 20261130_04_user_behavior_events.sql
-- Mục đích : Tạo bảng UserBehaviorEvents phục vụ AI cá nhân hóa, theo dõi
--            hành vi duyệt web/tìm kiếm, đồng bộ Guest -> User và đo lường
--            hiệu quả hệ thống gợi ý (CTR, AddToCart, Purchase Attribution).
-- An toàn  : Chỉ CREATE TABLE IF NOT EXISTS, không DROP/TRUNCATE dữ liệu cũ.
-- Rollback : Xem file 20261130_04_user_behavior_events_rollback.sql
-- ============================================================================

USE ECommerceWarehouse;

CREATE TABLE IF NOT EXISTS UserBehaviorEvents (
    EventId               BIGINT        NOT NULL AUTO_INCREMENT,
    UserId                BIGINT        NULL,
    SessionId             VARCHAR(64)   NOT NULL,
    EventType             VARCHAR(40)   NOT NULL,
    ProductId             BIGINT        NULL,
    CategoryId            BIGINT        NULL,
    SearchQuery           VARCHAR(200)  NULL,
    RecommendationSource  VARCHAR(50)   NULL,
    MetadataJson          VARCHAR(500)  NULL,
    CreatedAt             DATETIME(3)   NOT NULL DEFAULT (UTC_TIMESTAMP(3)),

    CONSTRAINT PK_UserBehaviorEvents PRIMARY KEY (EventId),
    CONSTRAINT CK_UserBehaviorEvents_EventType CHECK (
        EventType IN (
            'ViewProduct',
            'Search',
            'ClickRecommendation',
            'AddToCart',
            'AddWishlist',
            'RecommendationImpression',
            'PurchaseFromRecommendation'
        )
    ),
    CONSTRAINT FK_UserBehaviorEvents_User
        FOREIGN KEY (UserId) REFERENCES Users(UserId) ON DELETE SET NULL,
    CONSTRAINT FK_UserBehaviorEvents_Product
        FOREIGN KEY (ProductId) REFERENCES Products(ProductId) ON DELETE SET NULL,
    CONSTRAINT FK_UserBehaviorEvents_Category
        FOREIGN KEY (CategoryId) REFERENCES Categories(CategoryId) ON DELETE SET NULL,

    -- 4 chỉ mục phục vụ truy vấn hồ sơ cá nhân hóa, đồng bộ session và phân tích hiệu quả
    INDEX IX_UserBehaviorEvents_User_CreatedAt (UserId, CreatedAt DESC),
    INDEX IX_UserBehaviorEvents_Session_CreatedAt (SessionId, CreatedAt DESC),
    INDEX IX_UserBehaviorEvents_Type_CreatedAt (EventType, CreatedAt DESC),
    INDEX IX_UserBehaviorEvents_Product_CreatedAt (ProductId, CreatedAt DESC)
) ENGINE=InnoDB;
