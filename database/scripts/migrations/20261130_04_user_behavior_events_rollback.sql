-- ============================================================================
-- Rollback: 20261130_04_user_behavior_events_rollback.sql
-- Mục đích : Gỡ bảng UserBehaviorEvents nếu cần hoàn tác migration 20261130_04.
-- CẢNH BÁO : Chỉ chạy khi chắc chắn muốn xóa toàn bộ log hành vi đã ghi nhận.
-- ============================================================================

USE ECommerceWarehouse;

DROP TABLE IF EXISTS UserBehaviorEvents;
