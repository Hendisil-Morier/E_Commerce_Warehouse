import React, { useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowUpFromLine, Barcode, Eye, PackageCheck, Plus, RotateCcw, Trash2 } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Modal } from "@/components/ui/Modal";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import { useToast } from "@/hooks/useToast";
import { useUrlFilters } from "@/hooks/useUrlFilters";
import { warehouseService } from "@/services/warehouse.service";
import { ISSUE_TYPE_LABELS, type IssueStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

const ISSUE_TABS: Array<{ value: "ALL" | IssueStatus; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Draft", label: "Nháp (Chờ duyệt)" },
  { value: "Approved", label: "Đã duyệt" },
  { value: "Picking", label: "Đang soạn" },
  { value: "Packed", label: "Đã đóng gói" },
  { value: "Dispatched", label: "Đã xuất kho" },
  { value: "Cancelled", label: "Đã hủy" },
];

export const WarehouseIssuesPage: React.FC = () => {
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();
  const { filters, setFilter, resetFilters } = useUrlFilters({
    defaults: { status: "ALL", q: "" },
  });

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const [showCreateModal, setShowCreateModal] = useState(false);
  const [selectedWarehouseId, setSelectedWarehouseId] = useState<string>("");
  const [issueType, setIssueType] = useState<"Adjustment" | "Disposal" | "ReturnToSeller">("Adjustment");
  const [issueNote, setIssueNote] = useState("");
  const [selectedLines, setSelectedLines] = useState<
    Array<{ key: string; locationId: number; variantId: number; label: string; maxQty: number; quantity: number }>
  >([]);
  const [pickInventoryKey, setPickInventoryKey] = useState("");

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "warehouses", "active"],
    queryFn: () => warehouseService.getWarehouses({ isActive: true, pageSize: 100 }),
    enabled: showCreateModal,
  });

  const warehouseInventoryQuery = useQuery({
    queryKey: ["warehouse", "inventory", "for-manual-issue", selectedWarehouseId],
    queryFn: () =>
      warehouseService.getInventory({
        warehouseId: Number(selectedWarehouseId),
        page: 1,
        pageSize: 200,
      }),
    enabled: showCreateModal && Boolean(selectedWarehouseId),
  });

  const availableInventoryOptions = useMemo(() => {
    const items = warehouseInventoryQuery.data?.items ?? [];
    return items.filter((item) => item.availableQuantity > 0);
  }, [warehouseInventoryQuery.data]);

  const createManualIssueMutation = useMutation({
    mutationFn: () =>
      warehouseService.createManualIssue({
        warehouseId: Number(selectedWarehouseId),
        issueType,
        note: issueNote.trim(),
        details: selectedLines.map((l) => ({
          locationId: l.locationId,
          variantId: l.variantId,
          quantity: l.quantity,
        })),
      }),
    onSuccess: (created) => {
      toast.success(`Đã tạo phiếu xuất đặc biệt ${created.issueCode} (chờ Quản lý kho duyệt).`);
      setShowCreateModal(false);
      setSelectedWarehouseId("");
      setIssueType("Adjustment");
      setIssueNote("");
      setSelectedLines([]);
      setPickInventoryKey("");
      void queryClient.invalidateQueries({ queryKey: ["warehouse", "issues"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const issuesQuery = useQuery({
    queryKey: ["warehouse", "issues", { status: filters.status, search: filters.q.trim(), page, pageSize }],
    queryFn: () =>
      warehouseService.getIssues({
        status: filters.status !== "ALL" ? filters.status : undefined,
        search: filters.q.trim() || undefined,
        page,
        pageSize,
      }),
  });

  const issues = useMemo(
    () => issuesQuery.data?.items ?? [],
    [issuesQuery.data]
  );

  const filtered = useMemo(() => {
    if (filters.status === "ALL") return issues;
    return issues.filter((iss) => iss.status === filters.status);
  }, [issues, filters.status]);

  return (
    <section>
      <PageHeader
        title="Danh sách phiếu xuất kho"
        subtitle="Điều phối quy trình xuất kho: Draft → Approved → Picking → Packed → Dispatched (trừ tồn)."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={15} />}
            onClick={() => setShowCreateModal(true)}
          >
            Tạo phiếu xuất đặc biệt
          </Button>
        }
      />

      <div className="ew-tabs-bar" role="tablist" aria-label="Lọc trạng thái phiếu xuất">
        {ISSUE_TABS.map((tab) => {
          const active = filters.status === tab.value;
          const count =
            tab.value === "ALL"
              ? issues.length
              : issues.filter((i) => i.status === tab.value).length;
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={active}
              className={`ew-tab-btn ${active ? "ew-tab-btn--active" : ""}`}
              onClick={() => {
                setFilter("status", tab.value);
                setPage(1);
              }}
            >
              <span>{tab.label}</span>
              <span className="ew-tab-count ks-tabular">{count}</span>
            </button>
          );
        })}
      </div>

      <div className="ew-card ew-toolbar" style={{ marginBottom: "16px" }}>
        <div className="ew-toolbar__search">
          <SearchInput
            value={filters.q}
            onChange={(v) => {
              setFilter("q", v);
              setPage(1);
            }}
            placeholder="Tìm mã phiếu xuất (ISS-...), mã đơn tổng hoặc ghi chú..."
            ariaLabel="Tìm kiếm phiếu xuất kho"
          />
        </div>
        {(filters.status !== "ALL" || filters.q !== "") && (
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<RotateCcw size={14} />}
            onClick={() => {
              resetFilters();
              setPage(1);
            }}
          >
            Đặt lại
          </Button>
        )}
      </div>

      {issuesQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : issuesQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(issuesQuery.error)}
            onRetry={() => issuesQuery.refetch()}
          />
        </div>
      ) : filtered.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<ArrowUpFromLine size={28} />}
            title="Chưa có phiếu xuất kho phù hợp"
            description="Khi Seller xác nhận đơn con, phiếu xuất OrderFulfillment sẽ tự động xuất hiện tại đây."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã phiếu xuất / Ngày tạo</th>
                  <th>Đơn hàng gốc &amp; Kho</th>
                  <th>Loại xuất (IssueType)</th>
                  <th className="ew-table__cell--center">Tiến độ lấy hàng</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Trạm thao tác</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((iss) => {
                  const allPicked = iss.totalQuantity > 0 && iss.totalPickedQuantity >= iss.totalQuantity;
                  return (
                    <tr key={iss.issueId}>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {iss.issueCode}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.76rem", color: "var(--color-muted)" }}>
                          {formatDate(iss.createdAt)}
                        </div>
                      </td>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 600 }}>
                          {iss.orderCode ?? (iss.sellerOrderId ? `SellerOrder #${iss.sellerOrderId}` : "Xuất nội bộ")}
                        </div>
                        <div style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          {iss.warehouseName}
                        </div>
                      </td>
                      <td>{ISSUE_TYPE_LABELS[iss.issueType] ?? iss.issueType}</td>
                      <td className="ew-table__cell--center ks-tabular">
                        <strong>{iss.totalPickedQuantity}</strong> / {iss.totalQuantity} SP ({iss.details.length} dòng)
                      </td>
                      <td>
                        <StatusBadge status={iss.status} domain="issue" />
                      </td>
                      <td className="ew-table__cell--right">
                        <div style={{ display: "inline-flex", gap: "6px" }}>
                          {iss.status === "Picking" && (
                            <Button
                              variant="secondary"
                              size="sm"
                              leftIcon={<Barcode size={14} />}
                              onClick={() => navigate(`/warehouse/issues/${iss.issueId}/pick`)}
                            >
                              Soạn hàng
                            </Button>
                          )}
                          {iss.status === "Picking" && allPicked && (
                            <Button
                              variant="primary"
                              size="sm"
                              leftIcon={<PackageCheck size={14} />}
                              onClick={() => navigate(`/warehouse/issues/${iss.issueId}/pack`)}
                            >
                              Đóng gói
                            </Button>
                          )}
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Eye size={14} />}
                            onClick={() => navigate(`/warehouse/issues/${iss.issueId}`)}
                          >
                            Chi tiết
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {issuesQuery.data && issuesQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={issuesQuery.data.page}
                pageSize={issuesQuery.data.pageSize}
                totalItems={issuesQuery.data.totalItems}
                totalPages={issuesQuery.data.totalPages}
                onPageChange={setPage}
                onPageSizeChange={(nextSize) => {
                  setPageSize(nextSize);
                  setPage(1);
                }}
              />
            </div>
          )}
        </div>
      )}

      <Modal
        open={showCreateModal}
        title="Tạo phiếu xuất kho đặc biệt"
        onClose={() => setShowCreateModal(false)}
      >
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (!selectedWarehouseId) {
              toast.error("Vui lòng chọn kho xuất hàng.");
              return;
            }
            if (!issueNote.trim()) {
              toast.error("Vui lòng nhập lý do xuất kho.");
              return;
            }
            if (selectedLines.length === 0) {
              toast.error("Vui lòng thêm ít nhất 1 dòng hàng cần xuất.");
              return;
            }
            createManualIssueMutation.mutate();
          }}
          style={{ display: "flex", flexDirection: "column", gap: "12px" }}
        >
          <FormField label="Kho xuất" required>
            <Select
              value={selectedWarehouseId}
              onChange={(e) => {
                setSelectedWarehouseId(e.target.value);
                setSelectedLines([]);
                setPickInventoryKey("");
              }}
              options={[
                { value: "", label: "-- Chọn kho --" },
                ...(warehousesQuery.data?.items ?? []).map((w) => ({
                  value: String(w.warehouseId),
                  label: `${w.warehouseName} (${w.warehouseType})`,
                })),
              ]}
            />
          </FormField>

          <FormField label="Loại phiếu xuất đặc biệt" required>
            <Select
              value={issueType}
              onChange={(e) =>
                setIssueType(e.target.value as "Adjustment" | "Disposal" | "ReturnToSeller")
              }
              options={[
                { value: "Adjustment", label: "Xuất điều chỉnh tồn kho (Adjustment)" },
                { value: "Disposal", label: "Xuất hủy hàng hỏng / hết hạn (Disposal)" },
                { value: "ReturnToSeller", label: "Xuất hoàn hàng cho Seller (ReturnToSeller)" },
              ]}
            />
          </FormField>

          {selectedWarehouseId && (
            <FormField label="Thêm dòng hàng từ tồn khả dụng">
              <div style={{ display: "flex", gap: "8px" }}>
                <div style={{ flex: 1 }}>
                  <Select
                    value={pickInventoryKey}
                    onChange={(e) => setPickInventoryKey(e.target.value)}
                    options={[
                      {
                        value: "",
                        label: warehouseInventoryQuery.isLoading
                          ? "Đang tải tồn kho..."
                          : "-- Chọn vị trí & sản phẩm khả dụng --",
                      },
                      ...availableInventoryOptions
                        .filter((inv) => !selectedLines.some((l) => l.key === `${inv.locationId}-${inv.variantId}`))
                        .map((inv) => ({
                          value: `${inv.locationId}-${inv.variantId}`,
                          label: `[${inv.locationCode}] ${inv.sku} · ${inv.productName} (khả dụng: ${inv.availableQuantity})`,
                        })),
                    ]}
                  />
                </div>
                <Button
                  type="button"
                  variant="secondary"
                  disabled={!pickInventoryKey}
                  onClick={() => {
                    const found = availableInventoryOptions.find(
                      (inv) => `${inv.locationId}-${inv.variantId}` === pickInventoryKey
                    );
                    if (!found) return;
                    setSelectedLines((prev) => [
                      ...prev,
                      {
                        key: pickInventoryKey,
                        locationId: found.locationId,
                        variantId: found.variantId,
                        label: `[${found.locationCode}] ${found.sku} · ${found.productName}`,
                        maxQty: found.availableQuantity,
                        quantity: 1,
                      },
                    ]);
                    setPickInventoryKey("");
                  }}
                >
                  Thêm
                </Button>
              </div>
            </FormField>
          )}

          {selectedLines.length > 0 && (
            <div style={{ display: "flex", flexDirection: "column", gap: "8px" }}>
              {selectedLines.map((line) => (
                <div
                  key={line.key}
                  style={{
                    display: "flex",
                    justifyContent: "space-between",
                    alignItems: "center",
                    gap: "8px",
                    padding: "8px 10px",
                    border: "1px solid var(--color-border)",
                    borderRadius: "8px",
                    fontSize: "13px",
                  }}
                >
                  <div style={{ flex: 1 }}>
                    <div style={{ fontWeight: 600 }}>{line.label}</div>
                    <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                      Tối đa khả dụng: {line.maxQty}
                    </div>
                  </div>
                  <input
                    type="number"
                    min={1}
                    max={line.maxQty}
                    value={line.quantity}
                    onChange={(e) => {
                      const q = Math.max(1, Math.min(line.maxQty, Number(e.target.value) || 1));
                      setSelectedLines((prev) =>
                        prev.map((item) => (item.key === line.key ? { ...item, quantity: q } : item))
                      );
                    }}
                    style={{
                      width: "72px",
                      padding: "6px 8px",
                      borderRadius: "6px",
                      border: "1px solid var(--color-border)",
                    }}
                  />
                  <Button
                    type="button"
                    variant="danger"
                    size="sm"
                    onClick={() =>
                      setSelectedLines((prev) => prev.filter((item) => item.key !== line.key))
                    }
                  >
                    <Trash2 size={14} />
                  </Button>
                </div>
              ))}
            </div>
          )}

          <FormField label="Lý do / Ghi chú xuất kho" required>
            <Textarea
              required
              rows={3}
              value={issueNote}
              onChange={(e) => setIssueNote(e.target.value)}
              placeholder="Ví dụ: Xuất hủy lô hàng vỡ hỏng tại khu Damaged, hoặc xuất trả hàng tồn cho Seller..."
            />
          </FormField>

          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
            <Button type="button" variant="secondary" onClick={() => setShowCreateModal(false)}>
              Đóng
            </Button>
            <Button type="submit" variant="primary" loading={createManualIssueMutation.isPending}>
              Tạo phiếu xuất (Draft)
            </Button>
          </div>
        </form>
      </Modal>
    </section>
  );
};
