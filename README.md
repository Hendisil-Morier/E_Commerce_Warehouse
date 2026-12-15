# KHO SÀN+ — E-Commerce & Warehouse Management System

> **Dự án:** Hệ thống Thương mại Điện tử Đa Người Bán tích hợp Quản lý Kho Tập Trung (Multi-Vendor Marketplace & Fulfillment by Platform WMS)  
> **Nhóm thực hiện:** Team-4 (6 thành viên)  
> **Kiến trúc:** Clean Architecture (Backend .NET 9) + Feature-based Architecture (Frontend React 19)  
> **Cơ sở dữ liệu:** MySQL 8.0.16+ (InnoDB, UTF8MB4, Pomelo EF Core 9)  
> **Quy mô thực tế:** 53 API Controllers · 74 Application Services · 51 Domain Entities · 61 Frontend Pages · 72 Unit Test Files (356 Test Cases) · 2 Background Services

---

## 1. Tổng quan dự án

**KHO SÀN+** là giải pháp thương mại điện tử đa người bán tích hợp quản lý kho tập trung theo mô hình **Fulfillment by Platform** (tương tự Shopee Mall / Lazada FBL / Amazon FBA), vận hành khép kín với **5 vai trò hoạt động** (`Customer`, `Seller`, `WarehouseStaff`, `WarehouseManager`, `Admin` — cùng vai trò `CustomerSupport` dự phòng trong CSDL):

- **Khách hàng (`Customer`):** Tìm kiếm, lọc sản phẩm, gợi ý cá nhân hóa bằng AI & AI Chatbot (Gemini), giỏ hàng, đặt hàng (tự tách đơn theo Shop, chọn kho sàn gần nhất, tính phí ship theo tuyến/khối lượng, áp Voucher Sàn + Voucher Shop + Flash Sale), thanh toán (**COD**, **VNPay HMAC-SHA512**, **SePay VietQR** tự động polling), theo dõi bản đồ hành trình (**Leaflet**), chat realtime với Shop (**SignalR**), xác nhận nhận hàng, đánh giá kèm ảnh và tạo/tự hủy yêu cầu trả hàng.
- **Người bán (`Seller`):** Đăng ký hồ sơ Seller, quản lý gian hàng (`Shops`), sản phẩm & biến thể (SKU/Barcode, upload ảnh), Voucher Shop, xác nhận/hủy đơn con (`SellerOrders`), theo dõi tồn kho ký gửi, duyệt yêu cầu trả hàng, chat realtime với khách và xem báo cáo tài chính/quyết toán hoa hồng.
- **Nhân viên & Quản lý kho (`WarehouseStaff` / `WarehouseManager`):** Quản lý kho & vị trí kệ phân tách khu bán được (`IsSellable = 1`) và khu không bán được (`Inbound`, `Returns`, `Damaged`), lập & duyệt phiếu nhập (`InventoryReceipts`), Putaway, xử lý phiếu xuất theo đơn (`OrderFulfillment`) và phiếu xuất đặc biệt (`Adjustment`, `Disposal`, `ReturnToSeller`), quét mã SKU/Barcode soạn hàng (Pick/Pack/Dispatch), tạo & cập nhật vận đơn (kể cả Giao thất bại / Giao lại / Hoàn hàng về kho), kiểm định hàng hoàn, điều chuyển kho (`StockTransfers`), kiểm kê (`StockCounts`) và theo dõi sổ cái tồn kho (`StockMovements`).
- **Quản trị viên (`Admin`):** Dashboard thống kê toàn sàn (`Recharts`), quản lý người dùng & RBAC, duyệt Seller & sản phẩm, quản lý danh mục, hãng vận chuyển, Voucher Sàn, Flash Sale, xử lý hoàn tiền (`Refunds`) và tạo/duyệt/thanh toán quyết toán Seller (`SellerSettlements`).

### Điểm trọng tâm kỹ thuật
- **Sổ cái Tồn kho Bất biến (`InventoryLedgerService` + `StockMovements`):** Mọi thay đổi `QuantityOnHand` / `QuantityReserved` đi qua một cổng duy nhất trong cùng Transaction và ghi log chỉ-thêm (append-only, có MySQL Trigger chặn `UPDATE`/`DELETE`).
- **Chống bán âm & Concurrency:** Tính tồn khả dụng $\text{Available} = \text{OnHand} - \text{Reserved}$; giữ chỗ bằng câu lệnh SQL nguyên tử (`TryReserveAtomicAsync`) kết hợp khóa dòng `SELECT ... FOR UPDATE`, `RowVersion` và `Idempotency-Key` khi Checkout.
- **Tài chính chuẩn sàn TMĐT:** Phân tách chi phí **Voucher Sàn** và **Voucher Shop** (`SellerOrders.ShopDiscountAmount`), tính hoàn tiền prorated, tự hoàn quota Voucher/FlashSale khi hủy/hết hạn đơn, tự tạo `Refund` khi callback thanh toán đến muộn hoặc hoàn vận đơn online.
- **Tách quyền (Separation of Duties):** Người tạo phiếu nhập/xuất/kiểm kê/quyết toán không được tự duyệt chính phiếu của mình (`SELF_APPROVAL_NOT_ALLOWED`).
- **Tự động hóa nền (`BackgroundServices`):** Tự động hủy & nhả tồn đơn `PendingPayment` quá hạn 15 phút (`OrderExpirationBackgroundService`) và tự động hoàn tất đơn `Delivered` sau 7 ngày, bỏ qua đơn đang có yêu cầu trả hàng mở (`OrderAutoCompleteBackgroundService`).

---

## 2. Công nghệ sử dụng

### 2.1. Backend (.NET 9)
- **Framework:** ASP.NET Core Web API (.NET 9.0, C# 13) theo **Clean Architecture** (`Domain`, `Application`, `Infrastructure`, `WebAPI`).
- **ORM & Database:** Entity Framework Core 9 + `Pomelo.EntityFrameworkCore.MySql 9.0.0` + **MySQL 8.0.16+** (InnoDB, `utf8mb4`, Triggers & Views).
- **Auth & Security:** `JwtBearer 9.0.2` (Access Token + Refresh Token Rotation + JWT Revocation khi đổi mật khẩu), `Google.Apis.Auth 1.78.0` (Google OAuth2), `MailKit 5.1.0` (SMTP TLS OTP & thông báo), ASP.NET Core Rate Limiter, Magic-Byte Image Validation, RFC 7807 `ProblemDetails`.
- **Realtime, Payment & AI:** ASP.NET Core SignalR (`ChatHub`), VNPay (`HMAC-SHA512`), SePay VietQR Webhook, Google Gemini AI, Cloudinary / Local File Storage.
- **Validation, Docs & Testing:** `FluentValidation`, `Swashbuckle.AspNetCore 6.9.0` (`OpenAPI 3.0.1`), `xUnit` (72 file / **356 test cases**).

### 2.2. Frontend (React 19 + TypeScript)
- **Core:** React 19.3, TypeScript 5.8, Vite 8.3, React Router DOM v7.
- **State & Networking:** TanStack React Query v5, Zustand v5, Axios (silent JWT refresh queue), React Hook Form + Zod v4.
- **UI, Realtime & Visualization:** `@microsoft/signalr` (DirectChat), `leaflet` (bản đồ vận đơn, chống XSS), `recharts` (biểu đồ quản trị), `@react-oauth/google`, `lucide-react`.

### 2.3. DevOps & Deployment
- **Containerization:** Multi-stage `backend/Dockerfile` (.NET 9), `frontend/Dockerfile` (Node 22 + Nginx 1.27 Alpine với SPA fallback & reverse proxy `/api`, `/uploads`, WebSocket `/hubs`).
- **Orchestration:** `docker-compose.yml` (Dev: MySQL + Adminer), `docker-compose.prod.yml` (Production AWS EC2: MySQL + Backend + Frontend Nginx), `frontend/vercel.json` (tùy chọn Vercel).

---

## 3. Cấu trúc thư mục dự án

```text
E_Commerce_Warehouse/
├── backend/                                    # Mã nguồn Backend (.NET 9 Web API)
│   ├── Dockerfile                              # Multi-stage Docker build (.NET 9)
│   ├── ECommerceWarehouse.sln                  # Solution file
│   ├── src/
│   │   ├── ECommerceWarehouse.Domain/          # 51 Entities, Constants, Business/NotFound Exceptions
│   │   ├── ECommerceWarehouse.Application/     # 74 Services, DTOs, Validators, Contracts, Calculators
│   │   ├── ECommerceWarehouse.Infrastructure/  # EF Core MySQL, Repositories, UnitOfWork, VNPay/SePay/MailKit/Gemini
│   │   └── ECommerceWarehouse.WebAPI/          # 53 Controllers, SignalR Hubs, BackgroundServices, Middlewares
│   └── tests/
│       └── ECommerceWarehouse.UnitTests/       # 72 test files (356 xUnit test cases)
│
├── database/                                   # Database-first Scripts (MySQL 8.0.16+)
│   ├── documentation/DatabaseDesign.md         # Thiết kế CSDL & Data Dictionary
│   └── scripts/
│       ├── 01_CreateDatabase.sql               # Khởi tạo DB ECommerceWarehouse (utf8mb4)
│       ├── 02_CreateTables.sql                 # DDL đầy đủ (đã hợp nhất 4 migration 20261130_01..04)
│       ├── 03_CreateForeignKeys.sql            # Khóa ngoại toàn hệ thống
│       ├── 04_CreateIndexes.sql                # Chỉ mục tối ưu truy vấn
│       ├── 05_TriggersAndViews.sql             # Triggers bảo vệ sổ cái/đánh giá & Views đối soát
│       └── 06_SeedData.sql                     # Dữ liệu mẫu (Roles, 5 tài khoản demo, sản phẩm, kho, ĐVVC)
│
├── frontend/                                   # Mã nguồn Frontend (React 19 + TS + Vite 8)
│   ├── Dockerfile                              # Multi-stage build + Nginx 1.27
│   ├── nginx.conf                              # SPA fallback + reverse proxy /api, /hubs, /uploads
│   ├── vercel.json                             # Rewrite SPA cho Vercel
│   └── src/
│       ├── components/                         # UI components dùng chung (Modal, Table, StatusBadge, Toast...)
│       ├── constants/                          # API Endpoints, Routes, ErrorCodes, StatusLabels, Navigation
│       ├── features/                           # 61 Pages chia theo domain (admin, auth, cart, catalog, chat,
│       │                                       # customer, notifications, seller, warehouse, ai...)
│       ├── hooks/, layouts/, lib/, routes/     # Axios client, ProtectedRoute RBAC, custom hooks
│       └── services/, stores/, types/, utils/  # API services, Zustand auth/cart stores, helpers
│
├── docs/                                       # Bộ tài liệu kỹ thuật & nghiệp vụ chi tiết
│   ├── README.md                               # Mục lục tài liệu dự án
│   ├── PROGRESS.md                             # Tiến độ & nhật ký hoàn thiện dự án
│   ├── setup.md                                # Hướng dẫn cài đặt chi tiết
│   ├── business-rules.md                       # Đặc tả luật nghiệp vụ
│   ├── roles-and-permissions.md                # Ma trận phân quyền RBAC
│   ├── api-conventions.md                      # Chuẩn REST API & danh sách endpoint
│   ├── error-codes.md                          # Bảng mã lỗi ProblemDetails.code
│   └── ui-guidelines.md / ui-screens-by-role.md
│
├── .env.example                                # Mẫu cấu hình biến môi trường (Dev & Production)
├── docker-compose.yml                          # Docker local (MySQL 8.0 + Adminer)
├── docker-compose.prod.yml                     # Docker Production trọn gói (MySQL + Backend + Frontend Nginx)
└── README.md                                   # Tài liệu tổng quan dự án
```

---

## 4. Thiết kế Cơ sở dữ liệu (51 Entities / Bảng — MySQL 8.0)

| Phân hệ | Danh sách bảng chính | Mô tả nghiệp vụ |
| :--- | :--- | :--- |
| **1. Identity & Sellers** | `Users`, `Roles`, `UserRoles`, `RefreshTokens`, `EmailOtpVerifications`, `Sellers`, `Shops` | Tài khoản, RBAC, OTP xác thực email, Refresh Token rotation, hồ sơ người bán và gian hàng. |
| **2. Product Catalog** | `Categories`, `Products`, `ProductVariants`, `ProductImages` | Danh mục đa tầng, sản phẩm, biến thể (SKU, Barcode, giá, trọng lượng) và thư viện ảnh. |
| **3. Customer & Engagement** | `UserAddresses`, `Carts`, `CartItems`, `Wishlists`, `WishlistItems`, `Notifications`, `ChatConversations`, `ChatMessages`, `UserBehaviorEvents` | Địa chỉ giao hàng, giỏ hàng, yêu thích, thông báo, chat realtime SignalR và hành vi gợi ý AI. |
| **4. Orders, Promotions & Finance** | `Orders`, `SellerOrders`, `OrderItems`, `OrderStatusHistory`, `Payments`, `Refunds`, `Vouchers`, `VoucherUsages`, `FlashSales`, `FlashSaleItems`, `ShippingRates`, `SellerSettlements`, `SellerSettlementItems` | Đơn tổng & đơn con theo Shop, Voucher Sàn/Shop, FlashSale, biểu phí ship, thanh toán, hoàn tiền prorated và quyết toán hoa hồng Seller. |
| **5. Warehouse & Inventory (WMS)** | `Warehouses`, `WarehouseLocations`, `Inventory`, `StockReservations`, `InventoryReceipts`, `ReceiptDetails`, `InventoryIssues`, `IssueDetails`, `StockTransfers`, `StockTransferDetails`, `StockCounts`, `StockCountDetails`, `StockMovements` | Kho sàn, vị trí kệ (`IsSellable`), tồn kho, giữ chỗ nguyên tử, Nhập/Xuất/Chuyển/Kiểm kê và Sổ cái bất biến `StockMovements`. |
| **6. Shipping, Returns & Reviews** | `Carriers`, `Shipments`, `ShipmentTrackingEvents`, `ReturnRequests`, `ReturnRequestItems`, `ReturnRequestImages`, `Reviews`, `ReviewImages` | Đối tác vận chuyển, vận đơn & chặng hành trình, quy trình trả hàng/kiểm định và đánh giá kèm ảnh. |

---

## 5. Phân công công việc (Team-4: 6 Thành viên)

| Thành viên | Phụ trách chính | Phạm vi công việc cụ thể |
| :--- | :--- | :--- |
| **Member 1** | **Identity & Project Architecture** | Auth (OTP, JWT + Refresh Rotation, Google OAuth, Lockout), RBAC, khung Clean Architecture BE & React FE, quản trị Git/PR. |
| **Member 2** | **Catalog & Products** | Danh mục, sản phẩm, biến thể (SKU/Barcode), upload ảnh magic-byte, kiểm duyệt sản phẩm, trang Storefront tìm kiếm & lọc. |
| **Member 3** | **Warehouse & Inventory (WMS)** | Kho & vị trí kệ, `InventoryLedgerService`, `StockReservations`, Nhập/Xuất (cả xuất đặc biệt), Quét mã Pick/Pack, Kiểm kê, Chuyển kho, Thẻ kho. |
| **Member 4** | **Cart, Checkout & Promotions** | Giỏ hàng, Checkout tách `SellerOrder` & chọn kho gần nhất, phí ship, Voucher Sàn/Shop, FlashSale, Idempotency-Key & hoàn quota. |
| **Member 5** | **Payments, Shipping & Returns** | COD, VNPay (HMAC-SHA512), SePay VietQR, Vận đơn & bản đồ Leaflet, Giao thất bại/Giao lại/Hoàn hàng, Trả hàng (tạo/hủy/kiểm định) & Hoàn tiền prorated. |
| **Member 6** | **Seller Portal, Admin, AI & QA** | Kênh người bán, Quyết toán Seller (`Settlement`), Admin Dashboard, DirectChat SignalR, Gemini AI Chatbot/Gợi ý, Unit Tests (356 cases) & tài liệu. |

---

## 6. Hướng dẫn cài đặt và chạy dự án

### Yêu cầu môi trường
- **Node.js** LTS (v20+ / v22+) & **pnpm** (`npm i -g pnpm`)
- **.NET SDK 9.0** (`dotnet --version` là `9.x`)
- **MySQL Server 8.0.16+** (trực tiếp hoặc qua Docker Desktop)

### Cách A: Chạy môi trường Development (Local)

#### Bước 1: Khởi chạy MySQL & nạp dữ liệu mẫu
```bash
cp .env.example .env   # PowerShell: Copy-Item .env.example .env
docker compose up -d
```
Nạp tuần tự 6 script trong `database/scripts/` vào MySQL (`01_CreateDatabase.sql` → `02_CreateTables.sql` → `03_CreateForeignKeys.sql` → `04_CreateIndexes.sql` → `05_TriggersAndViews.sql` → `06_SeedData.sql`).

#### Bước 2: Chạy Backend (.NET 9 Web API)
Cấu hình chuỗi kết nối & secret trong `backend/src/ECommerceWarehouse.WebAPI/appsettings.Development.json` (hoặc `dotnet user-secrets`, **không commit file này lên Git**):
```bash
cd backend
dotnet restore
dotnet run --project src/ECommerceWarehouse.WebAPI
```
- **API & Swagger UI:** `http://localhost:5126/swagger`

#### Bước 3: Chạy Frontend (React + Vite)
```bash
cd frontend
pnpm install
pnpm run dev
```
- **Storefront & Portals:** `http://localhost:5173`

### Tài khoản Demo mẫu (sau khi chạy `06_SeedData.sql`)
Mật khẩu mặc định cho tất cả tài khoản mẫu: **`Demo@123`**

| Vai trò | Email |
|---|---|
| `Customer` | `customer@gmail.com` |
| `Seller` | `seller@emarket.vn` |
| `WarehouseStaff` | `whstaff@emarket.vn` |
| `WarehouseManager` | `warehouse@emarket.vn` |
| `Admin` | `admin@emarket.vn` |

### Cách B: Triển khai Production bằng Docker Compose (AWS EC2 / VPS)
```bash
cp .env.example .env
# Điền đầy đủ biến thật trong .env (DB_PASSWORD, Cors__AllowedOrigins, JwtSettings__Secret, Auth__OtpSecret, VNPay/SePay/SMTP/Gemini...)
docker compose -f docker-compose.prod.yml up -d --build
```
- Nginx tự phục vụ Frontend SPA trên cổng `80` và reverse proxy `/api/`, `/uploads/`, WebSocket `/hubs/` vào Backend.

---

## 7. Quy ước Git & Tài liệu liên quan

- Không commit trực tiếp lên `main` / `develop`; tuyệt đối không commit `.env`, `.env.local`, `appsettings.Development.json`, `node_modules/`, `bin/`, `obj/`.
- Quy chuẩn Commit Message: `feat:`, `fix:`, `docs:`, `refactor:`, `chore:`, `test:`.
- Xem toàn bộ tài liệu chi tiết tại [docs/README.md](docs/README.md) và tiến độ hoàn thiện tại [docs/PROGRESS.md](docs/PROGRESS.md).
