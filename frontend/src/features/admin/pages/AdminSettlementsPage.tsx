import React, { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { BadgeCheck, BadgeDollarSign, CheckCircle2, Eye, Plus } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Pagination } from "@/components/ui/Pagination";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import { API_ENDPOINTS } from "@/constants/endpoints";
import { useToast } from "@/hooks/useToast";
import axiosClient from "@/lib/axios";
import { settlementService } from "@/services/settlement.service";
import type { PagedResult } from "@/types/api";
import type { SellerProfile } from "@/types/seller";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

function toDateInputValue(d: Date): string {
  return d.toISOString().slice(0, 10);
}

export const AdminSettlementsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [statusFilter, setStatusFilter] = useState("");
  const [sellerFilter, setSellerFilter] = useState("");
  const [page, setPage] = useState(1);

  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [generateOpen, setGenerateOpen] = useState(false);
  const [markPaidId, setMarkPaidId] = useState<number | null>(null);

  // Generate form state
  const today = new Date();
  const thirtyDaysAgo = new Date(today.getTime() - 30 * 86400_000);
  const [genSellerId, setGenSellerId] = useState("");
  const [genStart, setGenStart] = useState(toDateInputValue(thirtyDaysAgo));
  const [genEnd, setGenEnd] = useState(toDateInputValue(today));
  const [genNote, setGenNote] = useState("");

  // Mark Paid form state
  const [paymentRef, setPaymentRef] = useState("");
  const [paidNote, setPaidNote] = useState("");

  const sellersQuery = useQuery({
    queryKey: ["admin", "sellers", "approved-for-settlement"],
    queryFn: async () => {
      const res = await axiosClient.get<PagedResult<SellerProfile>>(
        API_ENDPOINTS.ADMIN_SELLERS.BASE,
        { params: { status: "Approved", page: 1, pageSize: 100 } }
      );
      return res.data.items;
    },
  });

  const settlementsQuery = useQuery({
    queryKey: ["admin", "settlements", { statusFilter, sellerFilter, page }],
    queryFn: () =>
      settlementService.getAdminSettlements({
        status: statusFilter || undefined,
        sellerId: sellerFilter ? Number(sellerFilter) : undefined,
        page,
        pageSize: 15,
      }),
  });

  const detailQuery = useQuery({
    queryKey: ["admin", "settlement", selectedId],
    queryFn: () => settlementService.getAdminSettlementById(selectedId!),
    enabled: selectedId !== null,
  });

  const invalidate = async () => {
    await queryClient.invalidateQueries({ queryKey: ["admin", "settlements"] });
    if (selectedId !== null) {
      await queryClient.invalidateQueries({ queryKey: ["admin", "settlement", selectedId] });
    }
  };

  const generateMutation = useMutation({
    mutationFn: () =>
      settlementService.generateSettlement({
        sellerId: Number(genSellerId),
        periodStart: `${genStart}T00:00:00Z`,
        periodEnd: `${genEnd}T23:59:59Z`,
        note: genNote.trim() || undefined,
      }),
    onSuccess: async (created) => {
      await invalidate();
      toast.success(`Đã tạo kỳ đối soát ${created.settlementCode}.`);
      setGenerateOpen(false);
      setGenNote("");
      setSelectedId(created.settlementId);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const approveMutation = useMutation({
    mutationFn: (id: number) => settlementService.approveSettlement(id),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã duyệt kỳ đối soát ${updated.settlementCode}.`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const markPaidMutation = useMutation({
    mutationFn: () =>
      settlementService.markSettlementPaid(markPaidId!, {
        paymentReference: paymentRef.trim(),
        note: paidNote.trim() || undefined,
      }),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã xác nhận chi trả kỳ ${updated.settlementCode}.`);
      setMarkPaidId(null);
      setPaymentRef("");
      setPaidNote("");
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const sellers = sellersQuery.data ?? [];
  const items = settlementsQuery.data?.items ?? [];

  const handleGenerateSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!genSellerId) {
      toast.error("Vui lòng chọn nhà bán cần chốt đối soát.");
      return;
    }
    if (genEnd < genStart) {
      toast.error("Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu.");
      return;
    }
    generateMutation.mutate();
  };

  const handleMarkPaidSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!paymentRef.trim()) {
      toast.error("Vui lòng nhập mã giao dịch chuyển khoản.");
      return;
    }
    markPaidMutation.mutate();
  };

  return (
    <section>
      <PageHeader
        title="Quyết toán & Chi trả Nhà bán"
        subtitle="Tạo kỳ đối soát cho các đơn đã giao thành công, duyệt hoa hồng sàn và ghi nhận mã giao dịch chi trả."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={16} />}
            onClick={() => {
              if (!genSellerId && sellers.length > 0) {
                setGenSellerId(String(sellers[0].sellerId));
              }
              setGenerateOpen(true);
            }}
          >
            Tạo kỳ đối soát
          </Button>
        }
      />

      <div
        className="ew-card ew-toolbar"
        style={{ marginBottom: "16px", display: "flex", gap: "12px", flexWrap: "wrap", alignItems: "center" }}
      >
        <div style={{ width: "240px" }}>
          <Select
            value={sellerFilter}
            onChange={(e) => {
              setSellerFilter(e.target.value);
              setPage(1);
            }}
            options={[
              { value: "", label: "Tất cả nhà bán" },
              ...sellers.map((s) => ({
                value: String(s.sellerId),
                label: `${s.businessName} (${s.commissionRate}%)`,
              })),
            ]}
          />
        </div>

        <div style={{ width: "190px" }}>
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

      {settlementsQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : settlementsQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách kỳ đối soát"
          message={getErrorMessage(settlementsQuery.error)}
          onRetry={() => void settlementsQuery.refetch()}
        />
      ) : items.length === 0 ? (
        <EmptyState
          icon={<BadgeDollarSign size={36} />}
          title="Chưa có kỳ đối soát nào"
          description="Nhấn 'Tạo kỳ đối soát' để tổng hợp các đơn đã giao thành công cho từng Nhà bán."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>Mã kỳ</th>
                <th>Nhà bán</th>
                <th>Kỳ đối soát</th>
                <th style={{ textAlign: "right" }}>Doanh thu</th>
                <th style={{ textAlign: "right" }}>Hoàn tiền</th>
                <th style={{ textAlign: "right" }}>Hoa hồng</th>
                <th style={{ textAlign: "right" }}>Chi trả (Net)</th>
                <th>Trạng thái</th>
                <th style={{ textAlign: "right" }}>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {items.map((st) => (
                <tr key={st.settlementId}>
                  <td>
                    <div style={{ fontWeight: 600 }}>{st.settlementCode}</div>
                    {st.paymentReference && (
                      <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                        Ref: {st.paymentReference}
                      </div>
                    )}
                  </td>
                  <td style={{ fontWeight: 600 }}>{st.sellerBusinessName}</td>
                  <td style={{ fontSize: "12px", whiteSpace: "nowrap" }}>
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
                  <td style={{ textAlign: "right", whiteSpace: "nowrap" }}>
                    <div style={{ display: "inline-flex", gap: "6px" }}>
                      <Button
                        size="sm"
                        variant="secondary"
                        leftIcon={<Eye size={14} />}
                        onClick={() => setSelectedId(st.settlementId)}
                      >
                        Xem
                      </Button>
                      {st.status === "Pending" && (
                        <Button
                          size="sm"
                          variant="primary"
                          leftIcon={<BadgeCheck size={14} />}
                          loading={
                            approveMutation.isPending && approveMutation.variables === st.settlementId
                          }
                          onClick={() => approveMutation.mutate(st.settlementId)}
                        >
                          Duyệt
                        </Button>
                      )}
                      {st.status === "Approved" && (
                        <Button
                          size="sm"
                          variant="primary"
                          leftIcon={<CheckCircle2 size={14} />}
                          onClick={() => {
                            setMarkPaidId(st.settlementId);
                            setPaymentRef("");
                            setPaidNote("");
                          }}
                        >
                          Chi trả
                        </Button>
                      )}
                    </div>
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

      {/* Modal tạo kỳ đối soát */}
      <Modal
        open={generateOpen}
        title="Tạo kỳ đối soát mới cho Nhà bán"
        onClose={() => setGenerateOpen(false)}
      >
        <form onSubmit={handleGenerateSubmit} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <FormField label="Nhà bán" required>
            <Select
              value={genSellerId}
              onChange={(e) => setGenSellerId(e.target.value)}
              options={[
                { value: "", label: "-- Chọn nhà bán --" },
                ...sellers.map((s) => ({
                  value: String(s.sellerId),
                  label: `${s.businessName} (Hoa hồng ${s.commissionRate}%)`,
                })),
              ]}
            />
          </FormField>

          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "12px" }}>
            <FormField label="Từ ngày" required>
              <Input type="date" required value={genStart} onChange={(e) => setGenStart(e.target.value)} />
            </FormField>
            <FormField label="Đến ngày" required>
              <Input type="date" required value={genEnd} onChange={(e) => setGenEnd(e.target.value)} />
            </FormField>
          </div>

          <FormField label="Ghi chú kỳ đối soát">
            <Textarea
              rows={2}
              value={genNote}
              onChange={(e) => setGenNote(e.target.value)}
              placeholder="Ví dụ: Đối soát doanh thu tháng 11/2026"
            />
          </FormField>

          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
            <Button type="button" variant="secondary" onClick={() => setGenerateOpen(false)}>
              Hủy
            </Button>
            <Button type="submit" variant="primary" loading={generateMutation.isPending}>
              Tổng hợp &amp; Tạo kỳ
            </Button>
          </div>
        </form>
      </Modal>

      {/* Modal chi tiết */}
      <Modal
        open={selectedId !== null}
        title={detailQuery.data ? `Kỳ đối soát ${detailQuery.data.settlementCode}` : "Chi tiết đối soát"}
        size="lg"
        onClose={() => setSelectedId(null)}
      >
        {detailQuery.isLoading ? (
          <Skeleton lines={5} height={22} gap={10} />
        ) : detailQuery.isError || !detailQuery.data ? (
          <ErrorState
            title="Không tải được chi tiết"
            message={getErrorMessage(detailQuery.error)}
            onRetry={() => void detailQuery.refetch()}
          />
        ) : (
          <div style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
            <div
              style={{
                display: "grid",
                gridTemplateColumns: "repeat(auto-fit, minmax(150px, 1fr))",
                gap: "10px",
                padding: "12px",
                borderRadius: "10px",
                background: "#f8fafc",
                border: "1px solid var(--color-border)",
              }}
            >
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Nhà bán</div>
                <div style={{ fontWeight: 700, marginTop: "4px" }}>{detailQuery.data.sellerBusinessName}</div>
              </div>
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Trạng thái</div>
                <div style={{ marginTop: "4px" }}>
                  <StatusBadge status={detailQuery.data.status} />
                </div>
              </div>
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Thực chi (Net)</div>
                <div className="ks-tabular" style={{ fontWeight: 700, color: "#059669", marginTop: "4px" }}>
                  {formatCurrency(detailQuery.data.netPayoutAmount)}
                </div>
              </div>
              <div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Mã giao dịch</div>
                <div style={{ fontWeight: 600, marginTop: "4px" }}>
                  {detailQuery.data.paymentReference || "—"}
                </div>
              </div>
            </div>

            <div style={{ overflowX: "auto" }}>
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>Mã đơn</th>
                    <th style={{ textAlign: "right" }}>Doanh thu</th>
                    <th style={{ textAlign: "right" }}>Hoàn tiền</th>
                    <th style={{ textAlign: "right" }}>Hoa hồng</th>
                    <th style={{ textAlign: "right" }}>Net</th>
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

      {/* Modal đánh dấu đã chi trả */}
      <Modal
        open={markPaidId !== null}
        title="Xác nhận đã chi trả cho Nhà bán"
        onClose={() => setMarkPaidId(null)}
      >
        <form onSubmit={handleMarkPaidSubmit} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <FormField label="Mã tham chiếu chuyển khoản (Payment Reference)" required>
            <Input
              required
              maxLength={100}
              value={paymentRef}
              onChange={(e) => setPaymentRef(e.target.value)}
              placeholder="Ví dụ: VCB-20261130-889911"
            />
          </FormField>
          <FormField label="Ghi chú chi trả">
            <Textarea
              rows={2}
              value={paidNote}
              onChange={(e) => setPaidNote(e.target.value)}
              placeholder="Ghi chú ngân hàng / chứng từ chuyển khoản..."
            />
          </FormField>
          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
            <Button type="button" variant="secondary" onClick={() => setMarkPaidId(null)}>
              Hủy
            </Button>
            <Button type="submit" variant="primary" loading={markPaidMutation.isPending}>
              Xác nhận đã chi trả
            </Button>
          </div>
        </form>
      </Modal>
    </section>
  );
};
