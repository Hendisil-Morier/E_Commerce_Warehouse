# Tiến độ dự án E_Commerce_Warehouse (KHO SÀN+)

Cập nhật lần cuối: **2026-12-15**. Nhánh hiện tại: `feature/namnh-full` (đồng bộ `origin/feature/namnh-full`, sẵn sàng Demo & Deploy).

Quy ước: `[x]` đã xong · `[ ]` chưa làm · `[~]` đang làm.

---

## 1. Tóm tắt nhanh

| Hạng mục | Trạng thái | Chi tiết thực tế |
|---|---|---|
| Khung dự án, Clean Architecture (BE) & Feature-based (FE) | **Hoàn tất** | 53 Controllers · 74 Services · 51 Entities · 61 Pages FE |
| Xác thực, Bảo mật & Phân quyền 5 vai trò (RBAC) | **Hoàn tất** | OTP Gmail, Login Lockout, JWT + Refresh Rotation, JWT Revocation, Google OAuth, Rate Limiting, CORS Production |
| Storefront, Catalog, Đánh giá & Wishlist | **Hoàn tất** | Danh mục, Shop, Sản phẩm/Biến thể, Upload ảnh (magic-byte), Đánh giá kèm ảnh (`Delivered`/`Completed`), Wishlist |
| Giỏ hàng, Checkout, Voucher, FlashSale & Phí ship | **Hoàn tất** | Tách `SellerOrder`, chọn kho gần nhất, giữ chỗ nguyên tử, Voucher Sàn + Shop, FlashSale, Idempotency-Key, tự hoàn quota khi hủy/hết hạn |
| Thanh toán, Hoàn tiền & Đối soát Seller (Settlement) | **Hoàn tất** | COD (net sau voucher/ship), VNPay HMAC-SHA512, SePay VietQR polling, Auto-Expire 15 phút, Prorated Refund, Callback trễ tự tạo Refund, Quyết toán hoa hồng (`Delivered`/`Completed`, trừ `ShopDiscountAmount`) |
| Kho vận (WMS — Fulfillment by Platform) | **Hoàn tất** | Kho & vị trí (`IsSellable`), Phiếu nhập, Putaway, Phiếu xuất (`OrderFulfillment` + phiếu xuất đặc biệt `Adjustment`/`Disposal`/`ReturnToSeller`), Quét SKU/Barcode, Đóng gói, Kiểm kê, Chuyển kho, Sổ cái bất biến `StockMovements` + Trigger |
| Vận chuyển, Tracking & Trả hàng (Returns) | **Hoàn tất** | Hãng vận chuyển, Vận đơn, Bản đồ Leaflet (chống XSS), Giao thất bại/Giao lại/Hoàn hàng, Khách xác nhận nhận hàng, Auto-Complete 7 ngày (bỏ qua đơn có Return mở), Tạo/Hủy/Duyệt/Nhận/Kiểm định ReturnRequest |
| Thông báo, Chat Realtime (SignalR) & AI (Gemini) | **Hoàn tất** | Bell + Email notifications, DirectChat SignalR (có polling fallback), AI Chatbot & Gợi ý cá nhân hóa theo hành vi |
| Kiểm thử & Rà soát chất lượng cuối | **Hoàn tất** | 72 file Unit Tests (**356 test cases**), Backend build **0 Warning, 0 Error** (`MailKit 5.1.0`), Frontend build **0 lỗi**, đã dọn 12 file legacy |
| Đóng gói triển khai (Docker / AWS EC2) | **Hoàn tất** | `backend/Dockerfile`, `frontend/Dockerfile`, `frontend/nginx.conf`, `docker-compose.prod.yml`, `.env.example` đồng bộ 100% |

---

## 2. Quyết định kiến trúc & phạm vi đã chốt

| Quyết định | Nội dung thực tế triển khai |
|---|---|
| Nền tảng | Web ứng dụng (React 19 + TypeScript + Vite 8) tích hợp .NET 9 Web API + MySQL 8.0 |
| Vai trò (5 vai trò hoạt động) | `Customer`, `Seller`, `WarehouseStaff`, `WarehouseManager`, `Admin` *(vai trò `CustomerSupport` có sẵn trong bảng `Roles` cho mở rộng)* |
| Mô hình Kho | **Fulfillment by Platform** (Kho sàn tập trung, phân tách khu bán được `IsSellable = 1` và khu không bán được `Inbound`/`Returns`/`Damaged`); Seller chỉ xem tồn kho ký gửi |
| Tách quyền (SoD) | Người tạo phiếu nhập/xuất/kiểm kê/quyết toán không được tự duyệt phiếu của chính mình (`SelfApprovalNotAllowed`) |
| Cơ sở dữ liệu | Database-first (`database/scripts/01..06_*.sql` đã hợp nhất đầy đủ 4 migration `20261130_01..04`, triggers & views) |
| Chuẩn lỗi API | RFC 7807 `ProblemDetails` (`code`, `traceId`, `errors`, `extensions`) qua `GlobalExceptionMiddleware`; lỗi nghiệp vụ trả `409 Conflict` / `400 BadRequest` / `429 TooManyRequests` |
| Concurrency | `RowVersion` + cập nhật nguyên tử SQL (`TryReserveAtomicAsync`) + khóa dòng `SELECT ... FOR UPDATE` trong `ExecuteInTransactionAsync` |

---

## 3. Tiến độ màn hình Frontend (61 Pages — 100% nối API thật)

### Customer & Public Storefront
| Màn hình | Trạng thái | Ghi chú |
|---|---|---|
| Trang chủ (`/`) | [x] | Flash Sale, Gợi ý AI "Dành cho bạn", AI Chatbot |
| Đăng nhập, Đăng ký OTP, Quên/Đổi mật khẩu, Google OAuth | [x] | Đầy đủ luồng bảo mật & merge guest session |
| Danh sách sản phẩm (`/products`), Chi tiết sản phẩm (`/products/:id`), Trang Shop (`/shops/:id`) | [x] | Lọc, tìm kiếm, đánh giá kèm ảnh, thêm giỏ/wishlist |
| Giỏ hàng (`/cart`) & Đặt hàng (`/checkout`) | [x] | Chọn sản phẩm khả dụng, tính ship theo kho gần nhất, Voucher Sàn+Shop, Idempotency-Key |
| Lịch sử đơn (`/orders`), Chi tiết đơn (`/orders/:id`), Theo dõi vận đơn & Bản đồ | [x] | Hủy đơn/kiện, VietQR SePay polling, VNPay return, Xác nhận nhận hàng, Đánh giá, Tạo & Hủy yêu cầu trả hàng |
| Tài khoản (`/account`), Sổ địa chỉ, Wishlist, Thông báo, Tin nhắn trực tiếp (SignalR) | [x] | Realtime Chat với Shop |
| Đăng ký làm người bán (`/become-seller`) | [x] | Tự động refresh token khi được Admin duyệt |

### Seller (`/seller`)
| Màn hình | Trạng thái | Ghi chú |
|---|---|---|
| S1 Tổng quan (`SellerDashboardPage`) | [x] | Doanh thu, đơn hàng, tồn kho thấp, trả hàng mở |
| S2 Quản lý Shop (`SellerShopsPage`) | [x] | Tạo/sửa thông tin gian hàng |
| S3–S4 Sản phẩm & Biến thể (`SellerProductsPage`, `SellerProductFormPage`) | [x] | Upload ảnh thật, quản lý biến thể SKU/Barcode |
| S5–S6 Đơn hàng (`SellerOrdersPage`, `SellerOrderDetailPage`) | [x] | Xác nhận đơn (tự sinh phiếu xuất), hủy đơn con |
| S7 Tồn kho ký gửi (`SellerInventoryPage`) | [x] | Xem tồn kho theo kho sàn |
| S8 Trả hàng (`SellerReturnsPage`) | [x] | Duyệt/từ chối yêu cầu trả hàng |
| S9 Hồ sơ, Voucher Shop, Tài chính/Đối soát, Tin nhắn | [x] | `SellerProfilePage`, `SellerVouchersPage`, `SellerFinancePage`, `DirectChatPage` |

### Warehouse (`/warehouse`)
| Màn hình | Trạng thái | Ghi chú |
|---|---|---|
| W1 Tổng quan (`WarehouseOverviewPage`) | [x] | Thống kê kho, cảnh báo tồn thấp |
| W2 Kho & Vị trí (`WarehousesPage`, `WarehouseLocationsPage`) | [x] | Quản lý kho sàn, tọa độ, khu kệ `IsSellable` |
| W3 Tồn kho & Dự báo hết hàng (`WarehouseInventoryPage`) | [x] | Phân quyền forecast chỉ cho `WarehouseManager` |
| W4 Thẻ kho (`WarehouseStockMovementsPage`) | [x] | Lịch sử sổ cái tồn kho bất biến |
| W5 Phiếu nhập (`WarehouseReceiptsPage`, `WarehouseReceiptCreatePage`, `WarehouseReceiptDetailPage`) | [x] | Tạo, duyệt (tách quyền), xác nhận nhập kho & Putaway |
| W6–W7 Phiếu xuất, Soạn hàng & Đóng gói (`WarehouseIssuesPage`, `Detail`, `Pick`, `Pack`) | [x] | Hỗ trợ cả `OrderFulfillment` và tạo mới phiếu xuất đặc biệt (`Adjustment`/`Disposal`/`ReturnToSeller`) |
| W8 Vận đơn (`WarehouseShipmentsPage`) | [x] | Tạo vận đơn, PickedUp/InTransit/Delivered, Giao thất bại, Giao lại, Hoàn hàng về kho |
| W9 Hàng hoàn, Kiểm kê & Chuyển kho (`WarehouseReturnsPage`, `WarehouseStockCountsPage`, `WarehouseStockTransfersPage`) | [x] | Nhận hàng hoàn, kiểm định từng dòng (Restock/Damaged), kiểm kê & điều chuyển |

### Admin (`/admin`)
| Màn hình | Trạng thái | Ghi chú |
|---|---|---|
| A1 Tổng quan (`AdminDashboardPage`) | [x] | Biểu đồ thống kê toàn sàn (`Recharts`) |
| A2–A3 Duyệt Seller & Duyệt Sản phẩm (`AdminSellersPage`, `AdminProductsPage`) | [x] | Duyệt/từ chối kèm lý do |
| A4–A6 Đơn hàng, Trả hàng & Hoàn tiền (`AdminOrdersPage`, `AdminReturnsPage`, `AdminRefundsPage`) | [x] | Quản lý đơn, duyệt/từ chối trả hàng, duyệt & xử lý hoàn tiền |
| A7–A8 Người dùng, Danh mục, Hãng vận chuyển, Khuyến mãi, Quyết toán | [x] | `AdminUsersPage`, `AdminCategoriesPage`, `AdminCarriersPage`, `AdminPromotionsPage`, `AdminSettlementsPage` |

---

## 4. Tiến độ API Backend (53 Controllers — 100% hoàn thiện)

| Module | Trạng thái | Các nhóm endpoint chính |
|---|---|---|
| Identity & Auth | [x] | `/auth/*` (register, verify-otp, login, google, refresh, logout, forgot/reset-password, change-password), `/users/me`, `/users/me/addresses`, `/admin/users/*` |
| Seller & Shop | [x] | `/sellers/*`, `/admin/sellers/*`, `/seller/shops/*`, `/shops/{id}`, `/seller/dashboard`, `/seller/finance/*` |
| Catalog & Review | [x] | `/categories`, `/seller/uploads/images`, `/seller/products/*`, `/seller/variants/*`, `/admin/products/*`, `/products/*`, `/reviews/*`, `/wishlist/*` |
| Cart, Order & Promotion | [x] | `/cart/*`, `/orders/*`, `/seller/orders/*`, `/admin/orders/*`, `/vouchers/*`, `/flash-sales/*`, `/shipping-rates/*`, `/uploads/evidence` |
| Payment, Refund & Settlement | [x] | `/payments/*` (COD, VNPay create-url/return/ipn, SePay qr/webhook), `/admin/refunds/*`, `/admin/settlements/*` |
| Warehouse (WMS) | [x] | `/warehouse/dashboard`, `/warehouses/*`, `/inventory/*`, `/stock-movements`, `/receipts/*`, `/issues/*` (bao gồm `POST /issues` xuất đặc biệt), `/stock-counts/*`, `/stock-transfers/*` |
| Shipping & Returns | [x] | `/carriers/*`, `/shipments/*` (create, status, fail, redeliver, return, tracking-events), `/seller-orders/{id}/returns`, `/returns/*` (approve, reject, cancel, receive, inspect) |
| Notification, Chat & AI | [x] | `/notifications/*`, `/chat/*` + SignalR `/hubs/chat`, `/ai/chat`, `/recommendations/*`, `/behavior-events` |

---

## 5. Nhật ký làm việc

| Ngày | Việc đã làm | Nhánh / Commit |
|---|---|---|
| 2026-12-15 | **Cập nhật tài liệu & Chuẩn bị Demo:** Đồng bộ `docs/PROGRESS.md` với trạng thái hoàn thiện thực tế của dự án (53 Controllers, 51 Entities, 74 Services, 61 Pages FE, 356 Unit Tests) và lập báo cáo doanh nghiệp + kịch bản thuyết trình. | `feature/namnh-full` |
| 2026-12-14 | **Nâng cấp hạ tầng & Deploy AWS:** Nâng `MailKit` lên `5.1.0` (**0 Warning, 0 Error**), xóa 12 file dead/legacy trên Frontend (`-3,603` dòng), thêm `frontend/Dockerfile`, `frontend/nginx.conf`, `docker-compose.prod.yml`, cập nhật `.env.example` và `axios.ts` hỗ trợ same-origin Nginx. | `feature/namnh-full` (`8616c3a`) |
| 2026-12-14 | **Hoàn thiện 2 tiện ích nghiệp vụ mở rộng:** Thêm luồng Khách tự hủy yêu cầu Trả hàng (`POST /api/v1/returns/{id}/cancel` + UI tạo/hủy trên `CustomerOrderDetailPage`) và tạo Phiếu xuất kho đặc biệt (`POST /api/v1/issues` cho `Adjustment`/`Disposal`/`ReturnToSeller` + Modal trên `WarehouseIssuesPage`). | `feature/namnh-full` (`2503332`) |
| 2026-12-14 | **Vá 2 lỗi nghiệp vụ tinh vi:** Tính `CodAmount` mặc định theo số tiền thực trả sau voucher + phí ship; loại trừ đơn đang có `ReturnRequest` mở khỏi job `OrderAutoCompleteBackgroundService`. | `feature/namnh-full` (`230dff8`) |
| 2026-12-14 | **Hoàn tất Audit H4 & H6:** Tự động hoàn quota Voucher & FlashSale khi hủy/hết hạn đơn; bổ sung khóa dòng `FOR UPDATE` và bọc `ExecuteInTransactionAsync` cho `SellerOrderService`, `ShipmentService`, `SettlementService` và `AutoCompleteDeliveredOrdersAsync`. | `feature/namnh-full` (`790ce11`) |
| 2026-12-14 | **Hoàn tất Audit Đợt 3 (Medium/Low):** Chuyển `BusinessException.Extensions` vào `ProblemDetails`, không ghi đè `PasswordHash` khi link Google, gắn Rate Limiting cho OTP/Reset/Google, xử lý sạch cảnh báo nullable, sửa UX Checkout/OrderDetail/VNPay/Google/Notifications. | `feature/namnh-full` (`1148130`) |
| 2026-12-14 | **Hoàn tất Audit Đợt 1 & 2 (Critical C1–C7 & High H1–H3, H5, H7–H11):** Khóa sandbox payment ở Production, sửa Settlement/Review cho trạng thái `Completed`, sửa Prorated Refund, sửa nút Redeliver/Fail/Return ở `WarehouseShipmentsPage`, chống XSS Leaflet, đồng bộ `02_CreateTables.sql`, gộp RateLimiter & CORS Production, tạo Refund cho callback trễ & vận đơn online hoàn, sửa JWT revocation, magic-byte upload, SignalR fallback & phân quyền route FE. | `feature/namnh-full` (`4eec7ab`) |
| 2026-11-29 | **Full System Audit & Bugfix đợt đầu** + Merge code nhánh `feature/cart-management-ofhoa` (Voucher, FlashSale, ShippingRates, DirectChat SignalR, Gemini AI & Recommendations). | `feature/namnh-full` |
| 2026-11-11 – 11-12 | Xây dựng nền tảng Clean Architecture BE, UI Core FE, luồng Auth, Seller, Catalog, Kho vận, Đơn hàng và Unit Tests. | `feature/namnh-full` (`c07c487`) |
