import React, { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { BadgeDollarSign, Eye, ReceiptText, Wallet } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Modal } from "@/components/ui/Modal";
import { Pagination } from "@/components/ui/Pagination";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { settlementService } from "@/services/settlement.service";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

export const SellerFinancePage: React.FC = () => {
  const [statusFilter, setStatusFilter] = useState("");
  const [page, setPage] = useState(1);
  const [selectedSettlementId, setSelectedSettlementId] = useState<number | null>(null);

  const summaryQuery = useQuery({
    queryKey: ["seller", "finance", "summary"],
    queryFn: () => settlementService.getSellerSummary(),
  });

  const settlementsQuery = useQuery({
    queryKey: ["seller", "finance", "settlements", { statusFilter, page }],
    queryFn: () =>
      settlementService.getSellerSettlements({
        status: statusFilter || undefined,
        page,
        pageSize: 15,
      }),
  });

  const detailQuery = useQuery({
    queryKey: ["seller", "finance", "settlement", selectedSettlementId],
    queryFn: () => settlementService.getSellerSettlementById(selectedSettlementId!),
    enabled: selectedSettlementId !== null,
  });

  const summary = summaryQuery.data;
  const settlements = settlementsQuery.data?.items ?? [];

  return (
    <section>
      <PageHeader
        title="Tài chính & Đối soát doanh thu"
        subtitle="Theo dõi doanh thu chưa quyết toán, tỷ lệ hoa hồng sàn và lịch sử chi trả từng kỳ đối soát."
      />

      {/* KPI Cards */}
      {summaryQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "18px", marginBottom: "18px" }}>
          <Skeleton lines={2} height={28} gap={10} />
        </div>
      ) : summaryQuery.isError ? (
        <ErrorState
          title="Không tải được tổng quan tài chính"
          message={getErrorMessage(summaryQuery.error)}
          onRetry={() => void summaryQuery.refetch()}
        />
      ) : summary ? (
        <div
          style={{
            display: "grid",
            gridTemplateColumns: "repeat(auto-fit, minmax(210px, 1fr))",
            gap: "14px",
            marginBottom: "20px",
          }}
        >
          <div className="ew-card" style={{ padding: "16px 18px" }}>
            <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
              Chưa đối soát ({summary.unsettledOrderCount} đơn đã giao)
            </div>
            <div className="ks-tabular" style={{ fontSize: "20px", fontWeight: 700, marginTop: "6px" }}>
              {formatCurrency(summary.unsettledGross)}
            </div>
            <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "4px" }}>
              Thực nhận dự kiến: <strong style={{ color: "var(--color-primary)" }}>{formatCurrency(summary.unsettledEstimatedNet)}</strong>
            </div>
          </div>

          <div className="ew-card" style={{ padding: "16px 18px" }}>
            <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
              Tỷ lệ hoa hồng sàn áp dụng
            </div>
            <div className="ks-tabular" style={{ fontSize: "20px", fontWeight: 700, marginTop: "6px", color: "#d97706" }}>
              {summary.commissionRate}%
            </div>
            <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "4px" }}>
              Phí dự kiến kỳ mở: {formatCurrency(summary.unsettledEstimatedCommission)}
            </div>
          </div>

          <div className="ew-card" style={{ padding: "16px 18px" }}>
            <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
              Tổng đã chốt đối soát (Net)
            </div>
            <div className="ks-tabular" style={{ fontSize: "20px", fontWeight: 700, marginTop: "6px" }}>
              {formatCurrency(summary.totalSettledNet)}
            </div>
            <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "4px" }}>
              Tổng doanh thu đơn đã giao: {formatCurrency(summary.totalDeliveredGross)}
            </div>
          </div>

          <div className="ew-card" style={{ padding: "16px 18px" }}>
            <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
              Tổng tiền sàn đã chi trả
            </div>
            <div className="ks-tabular" style={{ fontSize: "20px", fontWeight: 700, marginTop: "6px", color: "#059669" }}>
              {formatCurrency(summary.totalPaidNet)}
            </div>
            <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "4px", display: "flex", alignItems: "center", gap: "4px" }}>
              <Wallet size={13} /> Đã chuyển khoản thành công
            </div>
          </div>
        </div>
      ) : null}

      {/* Toolbar */}
      <div
        className="ew-card ew-toolbar"
        style={{ marginBottom: "16px", display: "flex", justifyContent: "space-between", alignItems: "center", flexWrap: "wrap", gap: "12px" }}
      >
        <div style={{ display: "flex", alignItems: "center", gap: "8px", fontWeight: 600 }}>
          <BadgeDollarSign size={18} />
          <span>Lịch sử kỳ đối soát</span>
        </div>
        <div style={{ width: "200px" }}>
          <Select
            value={statusFilter}
            onChange={(e) => {
              setStatusFilter(e.target.value);
              setPage(1);
            }}
            options={[
              { value: "", label: "Tất cả trạng thái" },
              { value: "Pending", label: "Chờ duyệt" },
              { value: "Approved", label: "Đã duyệt" },
              { value: "Paid", label: "Đã chi trả" },
              { value: "Cancelled", label: "Đã hủy" },
            ]}
          />
        </div>
      </div>

      {/* Table */}
      {settlementsQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : settlementsQuery.isError ? (
        <ErrorState
          title="Không tải được lịch sử đối soát"
          message={getErrorMessage(settlementsQuery.error)}
          onRetry={() => void settlementsQuery.refetch()}
        />
      ) : settlements.length === 0 ? (
        <EmptyState
          icon={<ReceiptText size={36} />}
          title="Chưa có kỳ đối soát nào"
          description="Khi Admin chốt kỳ đối soát cho các đơn đã giao thành công, bảng sao kê sẽ hiển thị tại đây."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>Mã kỳ đối soát</th>
                <th>Kỳ áp dụng</th>
                <th style={{ textAlign: "right" }}>Doanh thu gộp</th>
                <th style={{ textAlign: "right" }}>Khấu trừ hoàn</th>
                <th style={{ textAlign: "right" }}>Hoa hồng</th>
                <th style={{ textAlign: "right" }}>Thực nhận (Net)</th>
                <th>Trạng thái</th>
                <th style={{ textAlign: "right" }}>Chi tiết</th>
              </tr>
            </thead>
            <tbody>
              {settlements.map((st) => (
                <tr key={st.settlementId}>
                  <td>
                    <div style={{ fontWeight: 600 }}>{st.settlementCode}</div>
                    {st.paymentReference && (
                      <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                        Ref: {st.paymentReference}
                      </div>
                    )}
                  </td>
                  <td style={{ fontSize: "13px", whiteSpace: "nowrap" }}>
                    {formatDate(st.periodStart)} → {formatDate(st.periodEnd)}
                  </td>
                  <td className="ks-tabular" style={{ textAlign: "right" }}>
                    {formatCurrency(st.grossAmount)}
                  </td>
                  <td className="ks-tabular" style={{ textAlign: "right", color: "#dc2626" }}>
                    -{formatCurrency(st.refundDeductionAmount)}
                  </td>
                  <td className="ks-tabular" style={{ textAlign: "right", color: "#d97706" }}>
                    -{formatCurrency(st.commissionAmount)} ({st.commissionRateSnapshot}%)
                  </td>
                  <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 700, color: "#059669" }}>
                    {formatCurrency(st.netPayoutAmount)}
                  </td>
                  <td>
                    <StatusBadge status={st.status} />
                  </td>
                  <td style={{ textAlign: "right" }}>
                    <Button
                      size="sm"
                      variant="secondary"
                      leftIcon={<Eye size={14} />}
                      onClick={() => setSelectedSettlementId(st.settlementId)}
                    >
                      Xem
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>

          {settlementsQuery.data && settlementsQuery.data.totalPages > 1 && (
            <div style={{ padding: "14px 16px" }}>
              <Pagination
                page={settlementsQuery.data.page}
                pageSize={settlementsQuery.data.pageSize}
                totalItems={settlementsQuery.data.totalItems}
                totalPages={settlementsQuery.data.totalPages}
                onPageChange={setPage}
              />
            </div>
          )}
        </div>
      )}

      {/* Detail Modal */}
      <Modal
        open={selectedSettlementId !== null}
        title={detailQuery.data ? `Chi tiết kỳ ${detailQuery.data.settlementCode}` : "Chi tiết kỳ đối soát"}
        size="lg"
        onClose={() => setSelectedSettlementId(null)}
      >
        {detailQuery.isLoading ? (
          <Skeleton lines={5} height={22} gap={10} />
        ) : detailQuery.isError || !detailQuery.data ? (
          <ErrorState
            title="Không tải được chi tiết đối soát"
            message={getErrorMessage(detailQuery.error)}
            onRetry={() => void detailQuery.refetch()}
          />
        ) : (
          <div style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
            <div
              style={{
                display: "grid",
                gridTemplateColumns: "repeat(auto-fit, minmax(160px, 1fr))",
                gap: "10px",
                padding: "12px",
                borderRadius: "10px",
                background: "#f8fafc",
                border: "1px solid var(--color-border)",
              }}
            >
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Trạng thái</div>
                <div style={{ marginTop: "4px" }}>
                  <StatusBadge status={detailQuery.data.status} />
                </div>
              </div>
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Hoa hồng áp dụng</div>
                <div className="ks-tabular" style={{ fontWeight: 700, marginTop: "4px" }}>
                  {detailQuery.data.commissionRateSnapshot}% ({formatCurrency(detailQuery.data.commissionAmount)})
                </div>
              </div>
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Thực nhận (Net)</div>
                <div className="ks-tabular" style={{ fontWeight: 700, color: "#059669", marginTop: "4px" }}>
                  {formatCurrency(detailQuery.data.netPayoutAmount)}
                </div>
              </div>
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Mã giao dịch chi trả</div>
                <div style={{ fontWeight: 600, marginTop: "4px" }}>
                  {detailQuery.data.paymentReference || "Chưa chi trả"}
                </div>
              </div>
            </div>

            {detailQuery.data.note && (
              <div style={{ fontSize: "13px", color: "var(--color-muted)" }}>
                Ghi chú: {detailQuery.data.note}
              </div>
            )}

            <div style={{ overflowX: "auto" }}>
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>Mã đơn hàng</th>
                    <th style={{ textAlign: "right" }}>Doanh thu</th>
                    <th style={{ textAlign: "right" }}>Hoàn tiền</th>
                    <th style={{ textAlign: "right" }}>Hoa hồng</th>
                    <th style={{ textAlign: "right" }}>Thực nhận</th>
                  </tr>
                </thead>
                <tbody>
                  {detailQuery.data.items.map((item) => (
                    <tr key={item.settlementItemId}>
                      <td style={{ fontWeight: 600 }}>{item.orderCode}</td>
                      <td className="ks-tabular" style={{ textAlign: "right" }}>
                        {formatCurrency(item.grossAmount)}
                      </td>
                      <td className="ks-tabular" style={{ textAlign: "right", color: "#dc2626" }}>
                        -{formatCurrency(item.refundAmount)}
                      </td>
                      <td className="ks-tabular" style={{ textAlign: "right", color: "#d97706" }}>
                        -{formatCurrency(item.commissionAmount)}
                      </td>
                      <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 700, color: "#059669" }}>
                        {formatCurrency(item.netAmount)}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </Modal>
    </section>
  );
};
