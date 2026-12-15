# Tài liệu dự án Team-4 — KHO SÀN+ (E-Commerce Warehouse)

Hệ thống **Thương mại Điện tử đa người bán tích hợp Quản lý Kho tập trung (Fulfillment by Platform)** xây dựng trên **.NET 9 (Clean Architecture)**, **React 19 + TypeScript (Vite 8)** và **MySQL 8.0**.

Đọc theo thứ tự dưới đây nếu bạn mới tham gia hoặc cần tra cứu nhanh nghiệp vụ & kỹ thuật:

| Thứ tự | File | Nội dung | Ai cần đọc |
|---|---|---|---|
| 1 | [PROGRESS.md](PROGRESS.md) | Tiến độ hoàn thiện thực tế, quy mô hệ thống & nhật ký công việc | Tất cả |
| 2 | [setup.md](setup.md) | Cài đặt môi trường local & cấu hình chạy dự án | Tất cả |
| 3 | [git-workflow.md](git-workflow.md) | Quy ước nhánh, commit và Pull Request | Tất cả |
| 4 | [business-rules.md](business-rules.md) | Luật nghiệp vụ cốt lõi (Đơn hàng, Kho, Thanh toán, Hoàn tiền, Quyết toán) | Tất cả |
| 5 | [roles-and-permissions.md](roles-and-permissions.md) | 5 vai trò hoạt động (`Customer`, `Seller`, `WarehouseStaff`, `WarehouseManager`, `Admin`) + `CustomerSupport` dự phòng & ma trận phân quyền | Tất cả |
| 6 | [api-conventions.md](api-conventions.md) | Quy ước REST API (`ProblemDetails`, phân trang, danh sách endpoint) | BE, FE |
| 7 | [error-codes.md](error-codes.md) | Bảng mã lỗi `ProblemDetails.code` đồng bộ BE–FE | BE, FE |
| 8 | [ui-guidelines.md](ui-guidelines.md) | Quy ước giao diện, theme `#0E7C66`, bộ component dùng chung | FE |
| 9 | [ui-screens-by-role.md](ui-screens-by-role.md) | Đặc tả màn hình theo từng vai trò (61 Pages FE) | FE, QA |
| 10 | [../database/documentation/DatabaseDesign.md](../database/documentation/DatabaseDesign.md) | Thiết kế CSDL MySQL 8.0 (51 Entities/Bảng, Triggers, Views, `01..06_*.sql`) | BE, DBA |
| 11 | [../docker-compose.prod.yml](../docker-compose.prod.yml) | Cấu hình triển khai Docker Production (MySQL + .NET 9 + Nginx SPA/WebSocket) | DevOps, Tất cả |

## Quy ước kỹ thuật đã chốt

- **Mã lỗi nghiệp vụ:** Chuẩn hóa trả `409 Conflict` (`BusinessException`) cho xung đột trạng thái/tồn kho/tách quyền, `400 Bad Request` cho lỗi validation đầu vào, `429 Too Many Requests` (kèm `retryAfterSeconds`) cho Rate Limiting — tất cả theo định dạng RFC 7807 `ProblemDetails`.
- **Phân quyền & Tách quyền (SoD):** 5 vai trò hoạt động đồng bộ giữa Backend `[Authorize]` và Frontend `ProtectedRoute`; người tạo chứng từ kho hoặc phiếu quyết toán không được tự duyệt chính phiếu của mình.
- **Cơ sở dữ liệu:** Database-first với bộ script chuẩn `database/scripts/01..06_*.sql` (đã hợp nhất toàn bộ 4 migration `20261130_01..04`).

## Nguyên tắc giữ tài liệu sống

- Đổi hợp đồng API hoặc mã lỗi: cập nhật `api-conventions.md` / `error-codes.md` cùng lúc với code.
- Đổi cấu trúc DB: cập nhật đồng thời `database/scripts/` và `DatabaseDesign.md`.
- Hoàn tất tính năng hoặc đợt kiểm toán mới: cập nhật `PROGRESS.md` trong cùng Pull Request.
