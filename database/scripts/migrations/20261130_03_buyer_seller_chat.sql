-- ============================================================================
-- Migration: 20261130_03_buyer_seller_chat.sql
-- Mục đích : Tạo bảng ChatConversations & ChatMessages cho Chat 1-1 Khách hàng <-> Shop (SignalR).
-- An toàn  : Chỉ CREATE TABLE IF NOT EXISTS, không DROP/TRUNCATE.
-- ============================================================================

USE ECommerceWarehouse;

CREATE TABLE IF NOT EXISTS ChatConversations (
    ConversationId      BIGINT        NOT NULL AUTO_INCREMENT,
    CustomerId          BIGINT        NOT NULL,
    ShopId              BIGINT        NOT NULL,
    LastMessagePreview  VARCHAR(300)  NULL,
    LastMessageAt       DATETIME(3)   NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CreatedAt           DATETIME(3)   NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CONSTRAINT PK_ChatConversations PRIMARY KEY (ConversationId),
    CONSTRAINT UQ_ChatConversations_Customer_Shop UNIQUE (CustomerId, ShopId),
    CONSTRAINT FK_ChatConversations_Customer FOREIGN KEY (CustomerId) REFERENCES Users(UserId) ON DELETE RESTRICT,
    CONSTRAINT FK_ChatConversations_Shop FOREIGN KEY (ShopId) REFERENCES Shops(ShopId) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS ChatMessages (
    MessageId       BIGINT         NOT NULL AUTO_INCREMENT,
    ConversationId  BIGINT         NOT NULL,
    SenderUserId    BIGINT         NOT NULL,
    SenderRole      VARCHAR(20)    NOT NULL,
    Content         VARCHAR(2000)  NOT NULL,
    IsRead          BOOLEAN        NOT NULL DEFAULT FALSE,
    CreatedAt       DATETIME(3)    NOT NULL DEFAULT (UTC_TIMESTAMP(3)),
    CONSTRAINT PK_ChatMessages PRIMARY KEY (MessageId),
    CONSTRAINT CK_ChatMessages_Role CHECK (SenderRole IN ('Customer','Seller')),
    CONSTRAINT FK_ChatMessages_Conversation FOREIGN KEY (ConversationId) REFERENCES ChatConversations(ConversationId) ON DELETE CASCADE,
    CONSTRAINT FK_ChatMessages_Sender FOREIGN KEY (SenderUserId) REFERENCES Users(UserId) ON DELETE RESTRICT,
    INDEX IX_ChatMessages_Conv_Time (ConversationId, CreatedAt)
) ENGINE=InnoDB;
