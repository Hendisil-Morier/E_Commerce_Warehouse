import React from "react";
import { Link, useNavigate } from "react-router-dom";
import { AnalyticsChartsPanel } from "@/components/common/AnalyticsChartsPanel";
import { useQuery } from "@tanstack/react-query";
import {
  ArrowRight,
  BadgeDollarSign,
  FolderTree,
  PackageCheck,
  RotateCcw,
  ShoppingBag,
  Store,
  Users,
} from "lucide-react";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useAdminProductsQuery } from "@/features/admin/hooks/useAdminProducts";
import { useAdminSellers } from "@/features/admin/hooks/useAdminSellers";
import { operationsApiService } from "@/services/operationsApi.service";
import { formatCurrency, formatDate } from "@/utils/formatters";

export const AdminDashboardPage: React.FC = () => {
  const navigate = useNavigate();

  const dashboardQuery = useQuery({
    queryKey: ["admin", "dashboard"],
    queryFn: () => operationsApiService.getAdminDashboard(),
  });
  const pendingSellersQuery = useAdminSellers({ status: "Pending", page: 1, pageSize: 5 });
  const pendingProductsQuery = useAdminProductsQuery({
    status: "PendingReview",
    page: 1,
    pageSize: 5,
  });

  const dashboard = dashboardQuery.data;
  const pendingSellersTotal = dashboard?.pendingSellers ?? pendingSellersQuery.data?.totalItems ?? 0;
  const pendingProductsTotal = dashboard?.pendingProducts ?? pendingProductsQuery.data?.totalItems ?? 0;
  const pendingRefundsCount = dashboard?.pendingRefunds ?? 0;
  const totalOrdersCount = dashboard?.totalOrders ?? 0;
  const activeOrdersCount = dashboard?.activeOrders ?? 0;

  return (
    <section>
      <PageHeader
        title="Tổng quan Quản trị sàn"
        subtitle="Theo dõi hồ sơ Seller chờ duyệt, sản phẩm chờ duyệt, yêu cầu hoàn tiền và đơn hàng toàn sàn trực tiếp từ MySQL."
        actions={
          <>
            <Button
              variant="secondary"
              leftIcon={<ShoppingBag size={16} />}
              onClick={() => navigate(ROUTES.ADMIN_ORDERS)}
            >
              Đơn toàn sàn ({totalOrdersCount})
            </Button>
            <Button
              variant="primary"
              leftIcon={<BadgeDollarSign size={16} />}
              onClick={() => navigate(ROUTES.ADMIN_REFUNDS)}
            >
              Duyệt hoàn tiền ({pendingRefundsCount})
            </Button>
          </>
        }
      />

      <div className="ew-kpi-grid ew-kpi-grid--5">
        <button
          type="button"
          className="ew-kpi-card ew-kpi-card--interactive"
          onClick={() => navigate(ROUTES.ADMIN_SELLERS)}
        >
          <span className="ew-kpi-label">Seller chờ duyệt</span>
          <span className="ew-kpi-value ew-kpi-value--warning ks-tabular">
            {dashboardQuery.isLoading ? "…" : pendingSellersTotal}
          </span>
          <span className="ew-kpi-sub">Tổng {dashboard?.totalSellers ?? 0} Seller</span>
        </button>

        <button
          type="button"
          className="ew-kpi-card ew-kpi-card--interactive"
          onClick={() => navigate(ROUTES.ADMIN_PRODUCTS)}
        >
          <span className="ew-kpi-label">Sản phẩm chờ duyệt</span>
          <span className="ew-kpi-value ew-kpi-value--warning ks-tabular">
            {dashboardQuery.isLoading ? "…" : pendingProductsTotal}
          </span>
          <span className="ew-kpi-sub">Tổng {dashboard?.totalProducts ?? 0} sản phẩm</span>
        </button>

        <button
          type="button"
          className="ew-kpi-card ew-kpi-card--interactive"
          onClick={() => navigate(ROUTES.ADMIN_REFUNDS)}
        >
          <span className="ew-kpi-label">Hoàn tiền chờ xử lý</span>
          <span className="ew-kpi-value ew-kpi-value--danger ks-tabular">
            {dashboardQuery.isLoading ? "…" : pendingRefundsCount}
          </span>
          <span className="ew-kpi-sub">
            {formatCurrency(dashboard?.pendingRefundAmount ?? 0)} chờ duyệt
          </span>
        </button>

        <button
          type="button"
          className="ew-kpi-card ew-kpi-card--interactive"
          onClick={() => navigate(ROUTES.ADMIN_ORDERS)}
        >
          <span className="ew-kpi-label">Đơn đang xử lý</span>
          <span className="ew-kpi-value ew-kpi-value--primary ks-tabular">
            {dashboardQuery.isLoading ? "…" : activeOrdersCount}
          </span>
          <span className="ew-kpi-sub">Tổng {totalOrdersCount} đơn toàn sàn</span>
        </button>

        <button
          type="button"
          className="ew-kpi-card ew-kpi-card--interactive"
          onClick={() => navigate(ROUTES.ADMIN_ORDERS)}
        >
          <span className="ew-kpi-label">Doanh thu toàn sàn</span>
          <span className="ew-kpi-value ks-tabular" style={{ fontSize: "1.15rem" }}>
            {dashboardQuery.isLoading ? "…" : formatCurrency(dashboard?.totalRevenue ?? 0)}
          </span>
          <span className="ew-kpi-sub">{dashboard?.totalUsers ?? 0} người dùng</span>
        </button>
      </div>

      <div className="ew-quick-grid">
        <button
          type="button"
          className="ew-quick-card"
          onClick={() => navigate(ROUTES.ADMIN_ORDERS)}
        >
          <span className="ew-quick-card__icon">
            <ShoppingBag size={18} aria-hidden="true" />
          </span>
          <div>
            <div className="ew-quick-card__title">Đơn hàng toàn sàn (A4)</div>
            <div className="ew-quick-card__sub">Tra cứu đơn tổng → đơn con → vận đơn</div>
          </div>
        </button>

        <button
          type="button"
          className="ew-quick-card"
          onClick={() => navigate(ROUTES.ADMIN_RETURNS)}
        >
          <span className="ew-quick-card__icon ew-quick-card__icon--warning">
            <RotateCcw size={18} aria-hidden="true" />
          </span>
          <div>
            <div className="ew-quick-card__title">Trả hàng toàn sàn (A5)</div>
            <div className="ew-quick-card__sub">Can thiệp duyệt / từ chối thay Seller</div>
          </div>
        </button>

        <button
          type="button"
          className="ew-quick-card"
          onClick={() => navigate(ROUTES.ADMIN_USERS)}
        >
          <span className="ew-quick-card__icon ew-quick-card__icon--info">
            <Users size={18} aria-hidden="true" />
          </span>
          <div>
            <div className="ew-quick-card__title">Người dùng &amp; RBAC (A7)</div>
            <div className="ew-quick-card__sub">Admin, WarehouseManager, Seller, Customer</div>
          </div>
        </button>

        <button
          type="button"
          className="ew-quick-card"
          onClick={() => navigate(ROUTES.ADMIN_CATEGORIES)}
        >
          <span className="ew-quick-card__icon">
            <FolderTree size={18} aria-hidden="true" />
          </span>
          <div>
            <div className="ew-quick-card__title">Cây danh mục (A8)</div>
            <div className="ew-quick-card__sub">Đọc trực tiếp từ API GET /categories</div>
          </div>
        </button>
      </div>

      <div className="ew-split-2">
        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">
              <Store size={17} color="var(--color-primary)" aria-hidden="true" />
              <span>Hồ sơ Seller chờ duyệt (A2)</span>
            </h2>
            <Link to={ROUTES.ADMIN_SELLERS} className="ew-back-link" style={{ marginBottom: 0 }}>
              <span>Mở danh sách</span>
              <ArrowRight size={14} aria-hidden="true" />
            </Link>
          </div>
          <div className="ew-card-body">
            {pendingSellersQuery.isLoading ? (
              <Skeleton lines={3} height={20} />
            ) : (pendingSellersQuery.data?.items.length ?? 0) === 0 ? (
              <p style={{ fontSize: "0.86rem", color: "var(--color-muted)" }}>
                Hiện không có hồ sơ Seller nào đang chờ duyệt.
              </p>
            ) : (
              <div style={{ display: "flex", flexDirection: "column", gap: "10px" }}>
                {pendingSellersQuery.data?.items.map((seller) => (
                  <div key={seller.sellerId} className="ew-line-item">
                    <div>
                      <div className="ew-line-item__title">{seller.businessName}</div>
                      <div className="ew-line-item__meta ks-tabular">
                        <span>MST: {seller.taxCode || "—"}</span>
                        <span>·</span>
                        <span>Đăng ký {formatDate(seller.createdAt)}</span>
                      </div>
                    </div>
                    <StatusBadge status={seller.status} domain="seller" />
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>

        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">
              <PackageCheck size={17} color="var(--color-primary)" aria-hidden="true" />
              <span>Sản phẩm chờ duyệt (A3)</span>
            </h2>
            <Link to={ROUTES.ADMIN_PRODUCTS} className="ew-back-link" style={{ marginBottom: 0 }}>
              <span>Mở hàng đợi</span>
              <ArrowRight size={14} aria-hidden="true" />
            </Link>
          </div>
          <div className="ew-card-body">
            {pendingProductsQuery.isLoading ? (
              <Skeleton lines={3} height={20} />
            ) : (pendingProductsQuery.data?.items.length ?? 0) === 0 ? (
              <p style={{ fontSize: "0.86rem", color: "var(--color-muted)" }}>
                Hiện không có sản phẩm nào đang chờ duyệt.
              </p>
            ) : (
              <div style={{ display: "flex", flexDirection: "column", gap: "10px" }}>
                {pendingProductsQuery.data?.items.map((p) => (
                  <div key={p.productId} className="ew-line-item">
                    <div>
                      <div className="ew-line-item__title">{p.productName}</div>
                      <div className="ew-line-item__meta">
                        <span>{p.shopName}</span>
                        <span>·</span>
                        <span>{p.categoryName}</span>
                      </div>
                    </div>
                    <StatusBadge status={p.productStatus} domain="product" />
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
      </div>

      <AnalyticsChartsPanel scope="admin" />
    </section>
  );
};
