/*
================================================================================
 Script khắc phục dữ liệu (BUG-M08) — CHỈ CHẠY THỦ CÔNG BỞI DBA SAU KHI RÀ SOÁT
 Mục đích: Phát hiện và chuyển các sản phẩm đang ở trạng thái 'Active' nhưng
           không có bất kỳ biến thể IsActive = 1 nào về trạng thái 'Inactive'.
================================================================================
*/

USE ECommerceWarehouse;

-- Bước 1: Xem trước các sản phẩm vi phạm (READ-ONLY)
SELECT p.ProductId, p.ShopId, p.ProductName, p.ProductStatus, p.UpdatedAt
FROM Products p
WHERE p.ProductStatus = 'Active'
  AND NOT EXISTS (
      SELECT 1
      FROM ProductVariants v
      WHERE v.ProductId = p.ProductId
        AND v.IsActive = 1
  );

-- Bước 2: Bỏ comment khối bên dưới để thực thi khắc phục trong transaction sau khi xác nhận Bước 1
/*
START TRANSACTION;

UPDATE Products p
SET p.ProductStatus = 'Inactive',
    p.UpdatedAt = UTC_TIMESTAMP(3)
WHERE p.ProductStatus = 'Active'
  AND NOT EXISTS (
      SELECT 1
      FROM ProductVariants v
      WHERE v.ProductId = p.ProductId
        AND v.IsActive = 1
  );

SELECT ROW_COUNT() AS UpdatedProductsCount;

COMMIT;
*/
