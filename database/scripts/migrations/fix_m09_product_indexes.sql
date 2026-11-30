/*
================================================================================
 Script tối ưu chỉ mục Products (BUG-M09) — CHỈ CHẠY THỦ CÔNG BỞI DBA
 Mục đích: Đồng bộ IX_Products_Status_Created với truy vấn sắp xếp mặc định
           WHERE ProductStatus = 'Active' ORDER BY CreatedAt DESC, ProductId DESC.
================================================================================
*/

USE ECommerceWarehouse;

-- Kiểm tra chỉ mục hiện tại trên bảng Products
SHOW INDEX FROM Products WHERE Key_name IN ('IX_Products_Status_Created', 'FT_Products_Name');

-- Bỏ comment để tái tạo chỉ mục giảm dần trên MySQL 8.0+
/*
DROP INDEX IX_Products_Status_Created ON Products;
CREATE INDEX IX_Products_Status_Created
    ON Products (ProductStatus, CreatedAt DESC, ProductId DESC);
*/
