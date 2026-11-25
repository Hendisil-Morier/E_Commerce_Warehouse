/*
================================================================================
 Dự án      : E-Commerce Marketplace (đa người bán) + Warehouse Management
 Database   : ECommerceWarehouse (MySQL 8.0.16+)
 File       : 07_FixMojibakeEncoding.sql
 Mục đích   : Khắc phục triệt để lỗi hiển thị tiếng Việt (Mojibake) do import
              dữ liệu qua dòng lệnh khi client chưa đặt charset utf8mb4.
================================================================================
*/

SET NAMES utf8mb4;
SET CHARACTER SET utf8mb4;

USE ECommerceWarehouse;

-- 1. Sửa lỗi mã hóa ký tự bảng Categories
UPDATE Categories
SET CategoryName = 'Điện thoại & Phụ kiện', Description = 'Điện thoại, ốp lưng, sạc, tai nghe'
WHERE CategoryName LIKE '%tho%' OR CategoryName LIKE '%ki%n%' OR CategoryName LIKE 'Äi%';

UPDATE Categories
SET CategoryName = 'Máy tính & Laptop', Description = 'Laptop, linh kiện, phụ kiện máy tính'
WHERE CategoryName LIKE '%Laptop%' OR CategoryName LIKE '%tÃ%nh%';

UPDATE Categories
SET CategoryName = 'Thời trang', Description = 'Quần áo, giày dép, phụ kiện'
WHERE CategoryName LIKE '%trang%' OR CategoryName LIKE 'Thá»i%';

UPDATE Categories
SET CategoryName = 'Nhà cửa & Đời sống', Description = 'Đồ gia dụng, nội thất, dụng cụ'
WHERE CategoryName LIKE '%cá»%' OR CategoryName LIKE '%s%ng%' OR CategoryName LIKE 'NhÃ%';

UPDATE Categories
SET CategoryName = 'Sức khỏe & Làm đẹp', Description = 'Mỹ phẩm, chăm sóc cá nhân'
WHERE CategoryName LIKE '%khá»e%' OR CategoryName LIKE '%Ä‘áº¹p%' OR CategoryName LIKE 'Sá»%';

UPDATE Categories
SET CategoryName = 'Thực phẩm & Đồ uống', Description = 'Thực phẩm khô, đồ uống, đồ ăn vặt'
WHERE CategoryName LIKE '%pháº©m%' OR CategoryName LIKE '%uá»‘ng%' OR CategoryName LIKE 'Thá»±c%';

-- 2. Sửa bảng Carriers
UPDATE Carriers SET CarrierName = 'Giao Hàng Nhanh' WHERE CarrierCode = 'GHN';
UPDATE Carriers SET CarrierName = 'Giao Hàng Tiết Kiệm' WHERE CarrierCode = 'GHTK';
UPDATE Carriers SET CarrierName = 'Viettel Post' WHERE CarrierCode = 'VTP';
UPDATE Carriers SET CarrierName = 'J&T Express' WHERE CarrierCode = 'JT';
UPDATE Carriers SET CarrierName = 'SPX Express' WHERE CarrierCode = 'SPX';

-- 3. Sửa bảng Roles (mô tả tiếng Việt)
UPDATE Roles SET Description = 'Quản trị hệ thống: người dùng, phân quyền, duyệt seller/sản phẩm, xem nhật ký' WHERE RoleName = 'Admin';
UPDATE Roles SET Description = 'Khách hàng: mua hàng, theo dõi đơn, yêu cầu trả hàng, đánh giá' WHERE RoleName = 'Customer';
UPDATE Roles SET Description = 'Người bán: quản lý shop, sản phẩm, xử lý đơn của mình, gửi hàng vào kho sàn' WHERE RoleName = 'Seller';
UPDATE Roles SET Description = 'Quản lý kho: duyệt phiếu nhập/xuất/điều chuyển/kiểm kê, xem báo cáo kho' WHERE RoleName = 'WarehouseManager';
UPDATE Roles SET Description = 'Nhân viên kho: nhận hàng, cất kệ, soạn hàng, đóng gói, kiểm tra hàng hoàn' WHERE RoleName = 'WarehouseStaff';
UPDATE Roles SET Description = 'Chăm sóc khách hàng: tra cứu đơn, hỗ trợ hủy/đổi/trả' WHERE RoleName = 'CustomerSupport';

-- 4. Sửa bảng Warehouses
UPDATE Warehouses 
SET WarehouseName = 'Kho sàn Hà Nội', Address = 'Hà Nội (cập nhật địa chỉ thực tế)'
WHERE WarehouseType = 'Platform' AND (WarehouseName LIKE '%H%N%i%' OR WarehouseName LIKE '%Kho%');
