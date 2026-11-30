import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, ClipboardCheck, Eye, Plus, Save, Send, XCircle } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import { useToast } from "@/hooks/useToast";
import {
  warehouseService,
  type StockCountListItemApiDto,
} from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

const COUNT_TABS: Array<{ value: "ALL" | StockCountListItemApiDto["status"]; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Draft", label: "Nháp" },
  { value: "Counting", label: "Đang kiểm" },
  { value: "PendingApproval", label: "Chờ duyệt" },
  { value: "Approved", label: "Đã duyệt" },
  { value: "Cancelled", label: "Đã hủy" },
];

export const WarehouseStockCountsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isManager = hasRole(currentUser, ROLES.WAREHOUSE_MANAGER);

  const [statusTab, setStatusTab] = useState<"ALL" | StockCountListItemApiDto["status"]>("ALL");
  const [search, setSearch] = useState("");
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [createOpen, setCreateOpen] = useState(false);

  // Create state
  const [warehouseId, setWarehouseId] = useState("");
  const [note, setNote] = useState("");
  const [selectedInventoryIds, setSelectedInventoryIds] = useState<number[]>([]);

  // Record state
  const [countedMap, setCountedMap] = useState<Record<number, string>>({});
  const [reasonMap, setReasonMap] = useState<Record<number, string>>({});

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "warehouses", "all"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 100 }),
  });

  const countsQuery = useQuery({
    queryKey: ["warehouse", "stock-counts", { search: search.trim() }],
    queryFn: () =>
      warehouseService.getStockCounts({
        search: search.trim() || undefined,
        page: 1,
        pageSize: 100,
      }),
  });

  const detailQuery = useQuery({
    queryKey: ["warehouse", "stock-count", selectedId],
    queryFn: () => warehouseService.getStockCountById(selectedId!),
    enabled: selectedId !== null,
  });

  const whInventoryQuery = useQuery({
    queryKey: ["warehouse", "inventory", "for-count", warehouseId],
    queryFn: () =>
      warehouseService.getInventory({
        warehouseId: Number(warehouseId),
        page: 1,
        pageSize: 200,
      }),
    enabled: createOpen && Boolean(warehouseId),
  });

  const invalidate = async () => {
    await queryClient.invalidateQueries({ queryKey: ["warehouse", "stock-counts"] });
    await queryClient.invalidateQueries({ queryKey: ["warehouse", "inventory"] });
    if (selectedId !== null) {
      await queryClient.invalidateQueries({ queryKey: ["warehouse", "stock-count", selectedId] });
    }
  };

  const createMutation = useMutation({
    mutationFn: () => {
      const invs = (whInventoryQuery.data?.items ?? []).filter((i) =>
        selectedInventoryIds.includes(i.inventoryId)
      );
      return warehouseService.createStockCount({
        warehouseId: Number(warehouseId),
        note: note.trim() || undefined,
        items: invs.map((i) => ({ locationId: i.locationId, variantId: i.variantId })),
      });
    },
    onSuccess: async (created) => {
      await invalidate();
      toast.success(`Đã tạo phiếu kiểm kê ${created.countCode}.`);
      setCreateOpen(false);
      setNote("");
      setSelectedInventoryIds([]);
      setSelectedId(created.stockCountId);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const recordMutation = useMutation({
    mutationFn: ({ id, submitForApproval }: { id: number; submitForApproval: boolean }) => {
      const detail = detailQuery.data;
      if (!detail) throw new Error("Không có dữ liệu phiếu kiểm kê.");
      return warehouseService.recordStockCount(id, {
        submitForApproval,
        items: detail.details.map((d) => {
          const raw = countedMap[d.stockCountDetailId];
          const qty = raw !== undefined ? Number(raw) : (d.countedQuantity ?? d.systemQuantity);
          return {
            stockCountDetailId: d.stockCountDetailId,
            countedQuantity: qty,
            reason: (reasonMap[d.stockCountDetailId] ?? d.reason ?? "").trim() || undefined,
          };
        }),
      });
    },
    onSuccess: async (updated, vars) => {
      await invalidate();
      toast.success(
        vars.submitForApproval
          ? `Đã gửi duyệt phiếu kiểm kê ${updated.countCode}.`
          : `Đã lưu kết quả đếm nháp cho ${updated.countCode}.`
      );
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const approveMutation = useMutation({
    mutationFn: (id: number) => warehouseService.approveStockCount(id),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã duyệt phiếu kiểm kê ${updated.countCode} và cập nhật điều chỉnh tồn kho.`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: (id: number) => warehouseService.cancelStockCount(id),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã hủy phiếu kiểm kê ${updated.countCode}.`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const warehouses = warehousesQuery.data?.items ?? [];
  const allCounts = useMemo(() => countsQuery.data?.items ?? [], [countsQuery.data]);
  const filteredCounts = useMemo(
    () => (statusTab === "ALL" ? allCounts : allCounts.filter((c) => c.status === statusTab)),
    [allCounts, statusTab]
  );

  const whInventories = whInventoryQuery.data?.items ?? [];
  const detail = detailQuery.data;

  const canRecord = Boolean(detail) && (detail!.status === "Draft" || detail!.status === "Counting");
  const canApprove =
    Boolean(detail) &&
    detail!.status === "PendingApproval" &&
    isManager &&
    currentUser?.userId !== detail!.createdBy;

  const toggleInvSelection = (invId: number) => {
    setSelectedInventoryIds((prev) =>
      prev.includes(invId) ? prev.filter((id) => id !== invId) : [...prev, invId]
    );
  };

  const handleCreateSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!warehouseId) {
      toast.error("Vui lòng chọn kho cần kiểm kê.");
      return;
    }
    if (selectedInventoryIds.length === 0) {
      toast.error("Vui lòng chọn ít nhất 1 dòng tồn kho để kiểm kê.");
      return;
    }
    createMutation.mutate();
  };

  return (
    <section>
      <PageHeader
        title="Kiểm kê tồn kho (Stock Counts)"
        subtitle="Chốt tồn hệ thống, ghi nhận số lượng đếm thực tế, lý do chênh lệch và duyệt điều chỉnh tồn vào sổ cái."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={16} />}
            onClick={() => {
              if (!warehouseId && warehouses.length > 0) {
                setWarehouseId(String(warehouses[0].warehouseId));
              }
              setSelectedInventoryIds([]);
              setCreateOpen(true);
            }}
          >
            Tạo phiếu kiểm kê
          </Button>
        }
      />

      <div className="ew-tabs-bar" role="tablist">
        {COUNT_TABS.map((tab) => {
          const active = statusTab === tab.value;
          const count =
            tab.value === "ALL"
              ? allCounts.length
              : allCounts.filter((c) => c.status === tab.value).length;
          return (
            <button
              key={tab.value}
              type="button"
              role="tab"
              aria-selected={active}
              className={`ew-tab-btn ${active ? "ew-tab-btn--active" : ""}`}
              onClick={() => setStatusTab(tab.value)}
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
            value={search}
            onChange={setSearch}
            placeholder="Tìm theo mã phiếu kiểm kê hoặc ghi chú..."
            ariaLabel="Tìm kiếm phiếu kiểm kê"
          />
        </div>
      </div>

      {countsQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : countsQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách kiểm kê"
          message={getErrorMessage(countsQuery.error)}
          onRetry={() => void countsQuery.refetch()}
        />
      ) : filteredCounts.length === 0 ? (
        <EmptyState
          icon={<ClipboardCheck size={36} />}
          title="Chưa có phiếu kiểm kê nào"
          description="Tạo phiếu kiểm kê định kỳ để đối chiếu tồn thực tế trên kệ với sổ cái hệ thống."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>Mã phiếu</th>
                <th>Kho kiểm kê</th>
                <th style={{ textAlign: "right" }}>Số dòng kệ/SKU</th>
                <th>Trạng thái</th>
                <th>Ngày tạo</th>
                <th style={{ textAlign: "right" }}>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {filteredCounts.map((c) => (
                <tr key={c.stockCountId}>
                  <td>
                    <div style={{ fontWeight: 600 }}>{c.countCode}</div>
                    {c.note && (
                      <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>{c.note}</div>
                    )}
                  </td>
                  <td style={{ fontWeight: 600 }}>{c.warehouseName}</td>
                  <td className="ks-tabular" style={{ textAlign: "right" }}>{c.itemCount}</td>
                  <td>
                    <StatusBadge status={c.status} />
                  </td>
                  <td style={{ fontSize: "12px", color: "var(--color-muted)", whiteSpace: "nowrap" }}>
                    {formatDate(c.createdAt)}
                  </td>
                  <td style={{ textAlign: "right" }}>
                    <Button
                      size="sm"
                      variant="secondary"
                      leftIcon={<Eye size={14} />}
                      onClick={() => {
                        setCountedMap({});
                        setReasonMap({});
                        setSelectedId(c.stockCountId);
                      }}
                    >
                      Mở phiếu
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Modal tạo phiếu kiểm kê */}
      <Modal
        open={createOpen}
        title="Tạo phiếu kiểm kê kho"
        size="lg"
        onClose={() => setCreateOpen(false)}
      >
        <form onSubmit={handleCreateSubmit} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <FormField label="Chọn kho kiểm kê" required>
            <Select
              value={warehouseId}
              onChange={(e) => {
                setWarehouseId(e.target.value);
                setSelectedInventoryIds([]);
              }}
              options={[
                { value: "", label: "-- Chọn kho --" },
                ...warehouses.map((w) => ({
                  value: String(w.warehouseId),
                  label: w.warehouseName,
                })),
              ]}
            />
          </FormField>

          <FormField label="Ghi chú kiểm kê">
            <Textarea
              rows={2}
              value={note}
              onChange={(e) => setNote(e.target.value)}
              placeholder="Ví dụ: Kiểm kê cuối tháng khu vực kệ A"
            />
          </FormField>

          <div>
            <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: "8px" }}>
              <strong style={{ fontSize: "14px" }}>
                Chọn các vị trí/SKU cần kiểm ({selectedInventoryIds.length}/{whInventories.length})
              </strong>
              {whInventories.length > 0 && (
                <Button
                  type="button"
                  size="sm"
                  variant="secondary"
                  onClick={() =>
                    setSelectedInventoryIds(
                      selectedInventoryIds.length === whInventories.length
                        ? []
                        : whInventories.map((i) => i.inventoryId)
                    )
                  }
                >
                  {selectedInventoryIds.length === whInventories.length ? "Bỏ chọn hết" : "Chọn tất cả"}
                </Button>
              )}
            </div>

            <div
              style={{
                maxHeight: "260px",
                overflowY: "auto",
                border: "1px solid var(--color-border)",
                borderRadius: "8px",
              }}
            >
              {whInventoryQuery.isLoading ? (
                <div style={{ padding: "12px" }}>
                  <Skeleton lines={3} height={20} gap={8} />
                </div>
              ) : whInventories.length === 0 ? (
                <div style={{ padding: "16px", fontSize: "13px", color: "var(--color-muted)", textAlign: "center" }}>
                  Kho này chưa có dòng tồn kho nào.
                </div>
              ) : (
                whInventories.map((inv) => {
                  const checked = selectedInventoryIds.includes(inv.inventoryId);
                  return (
                    <label
                      key={inv.inventoryId}
                      style={{
                        display: "flex",
                        alignItems: "center",
                        justifyContent: "space-between",
                        gap: "10px",
                        padding: "9px 12px",
                        borderBottom: "1px solid var(--color-border)",
                        cursor: "pointer",
                        background: checked ? "#f0fdf4" : "transparent",
                      }}
                    >
                      <span style={{ display: "flex", alignItems: "center", gap: "8px", fontSize: "13px" }}>
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => toggleInvSelection(inv.inventoryId)}
                        />
                        <code>{inv.locationCode}</code>
                        <strong>{inv.sku}</strong>
                        <span>{inv.productName}</span>
                      </span>
                      <span className="ks-tabular" style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                        Tồn: {inv.quantityOnHand} (Giữ: {inv.quantityReserved})
                      </span>
                    </label>
                  );
                })
              )}
            </div>
          </div>

          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px" }}>
            <Button type="button" variant="secondary" onClick={() => setCreateOpen(false)}>
              Hủy
            </Button>
            <Button type="submit" variant="primary" loading={createMutation.isPending}>
              Tạo phiếu kiểm kê
            </Button>
          </div>
        </form>
      </Modal>

      {/* Modal chi tiết & đếm thực tế */}
      <Modal
        open={selectedId !== null}
        title={detail ? `Phiếu kiểm kê ${detail.countCode}` : "Chi tiết phiếu kiểm kê"}
        size="lg"
        onClose={() => setSelectedId(null)}
      >
        {detailQuery.isLoading ? (
          <Skeleton lines={5} height={22} gap={10} />
        ) : detailQuery.isError || !detail ? (
          <ErrorState
            title="Không tải được chi tiết phiếu kiểm kê"
            message={getErrorMessage(detailQuery.error)}
            onRetry={() => void detailQuery.refetch()}
          />
        ) : (
          <div style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
            <div
              style={{
                display: "flex",
                justifyContent: "space-between",
                alignItems: "center",
                flexWrap: "wrap",
                gap: "10px",
                padding: "12px",
                borderRadius: "10px",
                background: "#f8fafc",
                border: "1px solid var(--color-border)",
              }}
            >
              <div>
                <div style={{ fontWeight: 700 }}>{detail.warehouseName}</div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "2px" }}>
                  Tạo lúc: {formatDate(detail.createdAt)} · Người tạo: #{detail.createdBy}
                </div>
              </div>
              <StatusBadge status={detail.status} />
            </div>

            {detail.status === "PendingApproval" && currentUser?.userId === detail.createdBy && (
              <div style={{ fontSize: "13px", color: "#b45309", background: "#fffbeb", padding: "10px 12px", borderRadius: "8px", border: "1px solid #fde68a" }}>
                Quy tắc tách quyền: Người tạo phiếu không được tự duyệt điều chỉnh kiểm kê. Vui lòng dùng tài khoản Quản lý kho khác để duyệt.
              </div>
            )}

            <div style={{ overflowX: "auto" }}>
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>Kệ</th>
                    <th>SKU / Sản phẩm</th>
                    <th style={{ textAlign: "right" }}>Hệ thống</th>
                    <th style={{ textAlign: "right" }}>Thực đếm</th>
                    <th style={{ textAlign: "right" }}>Chênh lệch</th>
                    <th>Lý do chênh lệch</th>
                  </tr>
                </thead>
                <tbody>
                  {detail.details.map((line) => {
                    const countedVal =
                      countedMap[line.stockCountDetailId] !== undefined
                        ? countedMap[line.stockCountDetailId]
                        : String(line.countedQuantity ?? line.systemQuantity);
                    const numericCounted = Number(countedVal);
                    const diff = Number.isFinite(numericCounted)
                      ? numericCounted - line.systemQuantity
                      : (line.difference ?? 0);

                    return (
                      <tr key={line.stockCountDetailId}>
                        <td><code>{line.locationCode}</code></td>
                        <td>
                          <div style={{ fontWeight: 600 }}>{line.productName}</div>
                          <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>{line.sku}</div>
                        </td>
                        <td className="ks-tabular" style={{ textAlign: "right" }}>
                          {line.systemQuantity}
                        </td>
                        <td style={{ textAlign: "right", width: "105px" }}>
                          {canRecord ? (
                            <Input
                              type="number"
                              min={0}
                              value={countedVal}
                              onChange={(e) =>
                                setCountedMap((prev) => ({
                                  ...prev,
                                  [line.stockCountDetailId]: e.target.value,
                                }))
                              }
                            />
                          ) : (
                            <span className="ks-tabular">{line.countedQuantity ?? "—"}</span>
                          )}
                        </td>
                        <td
                          className="ks-tabular"
                          style={{
                            textAlign: "right",
                            fontWeight: 700,
                            color: diff === 0 ? "#64748b" : diff > 0 ? "#059669" : "#dc2626",
                          }}
                        >
                          {diff > 0 ? `+${diff}` : diff}
                        </td>
                        <td style={{ minWidth: "180px" }}>
                          {canRecord ? (
                            <Input
                              value={reasonMap[line.stockCountDetailId] ?? line.reason ?? ""}
                              onChange={(e) =>
                                setReasonMap((prev) => ({
                                  ...prev,
                                  [line.stockCountDetailId]: e.target.value,
                                }))
                              }
                              placeholder={diff !== 0 ? "Bắt buộc nhập lý do lệch..." : "Không lệch"}
                            />
                          ) : (
                            <span style={{ fontSize: "13px" }}>{line.reason || "—"}</span>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", flexWrap: "wrap" }}>
              {detail.status !== "Approved" && detail.status !== "Cancelled" && (
                <Button
                  variant="danger"
                  leftIcon={<XCircle size={15} />}
                  loading={cancelMutation.isPending}
                  onClick={() => cancelMutation.mutate(detail.stockCountId)}
                >
                  Hủy phiếu
                </Button>
              )}
              {canRecord && (
                <>
                  <Button
                    variant="secondary"
                    leftIcon={<Save size={15} />}
                    loading={recordMutation.isPending}
                    onClick={() =>
                      recordMutation.mutate({
                        id: detail.stockCountId,
                        submitForApproval: false,
                      })
                    }
                  >
                    Lưu nháp đếm
                  </Button>
                  <Button
                    variant="primary"
                    leftIcon={<Send size={15} />}
                    loading={recordMutation.isPending}
                    onClick={() =>
                      recordMutation.mutate({
                        id: detail.stockCountId,
                        submitForApproval: true,
                      })
                    }
                  >
                    Gửi duyệt kiểm kê
                  </Button>
                </>
              )}
              {canApprove && (
                <Button
                  variant="primary"
                  leftIcon={<CheckCircle2 size={15} />}
                  loading={approveMutation.isPending}
                  onClick={() => approveMutation.mutate(detail.stockCountId)}
                >
                  Duyệt &amp; Điều chỉnh tồn
                </Button>
              )}
            </div>
          </div>
        )}
      </Modal>
    </section>
  );
};
