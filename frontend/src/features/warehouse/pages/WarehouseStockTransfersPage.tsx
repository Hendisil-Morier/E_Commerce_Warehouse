import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowLeftRight, CheckCircle2, Eye, PackageCheck, Plus, Send, Trash2, XCircle } from "lucide-react";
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
  type StockTransferListItemApiDto,
} from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

interface DraftTransferLine {
  inventoryId: string;
  destinationLocationId: string;
  quantity: string;
}

const TRANSFER_TABS: Array<{ value: "ALL" | StockTransferListItemApiDto["status"]; label: string }> = [
  { value: "ALL", label: "Tất cả" },
  { value: "Draft", label: "Nháp" },
  { value: "Approved", label: "Đã duyệt" },
  { value: "InTransit", label: "Đang vận chuyển" },
  { value: "Received", label: "Đã nhận đủ" },
  { value: "Cancelled", label: "Đã hủy" },
];

export const WarehouseStockTransfersPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isManager = hasRole(currentUser, ROLES.WAREHOUSE_MANAGER);

  const [statusTab, setStatusTab] = useState<"ALL" | StockTransferListItemApiDto["status"]>("ALL");
  const [search, setSearch] = useState("");
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [createOpen, setCreateOpen] = useState(false);

  // Create form state
  const [sourceWarehouseId, setSourceWarehouseId] = useState("");
  const [destWarehouseId, setDestWarehouseId] = useState("");
  const [note, setNote] = useState("");
  const [lines, setLines] = useState<DraftTransferLine[]>([
    { inventoryId: "", destinationLocationId: "", quantity: "1" },
  ]);

  // Receive form state (keyed by transferDetailId)
  const [receiveQuantities, setReceiveQuantities] = useState<Record<number, string>>({});

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "warehouses", "all"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 100 }),
  });

  const transfersQuery = useQuery({
    queryKey: ["warehouse", "stock-transfers", { search: search.trim() }],
    queryFn: () =>
      warehouseService.getStockTransfers({
        search: search.trim() || undefined,
        page: 1,
        pageSize: 100,
      }),
  });

  const detailQuery = useQuery({
    queryKey: ["warehouse", "stock-transfer", selectedId],
    queryFn: () => warehouseService.getStockTransferById(selectedId!),
    enabled: selectedId !== null,
  });

  const sourceInventoryQuery = useQuery({
    queryKey: ["warehouse", "inventory", "for-transfer", sourceWarehouseId],
    queryFn: () =>
      warehouseService.getInventory({
        warehouseId: Number(sourceWarehouseId),
        page: 1,
        pageSize: 200,
      }),
    enabled: createOpen && Boolean(sourceWarehouseId),
  });

  const destLocationsQuery = useQuery({
    queryKey: ["warehouse", "locations", "for-transfer", destWarehouseId],
    queryFn: () => warehouseService.getLocations(Number(destWarehouseId)),
    enabled: createOpen && Boolean(destWarehouseId),
  });

  const invalidate = async () => {
    await queryClient.invalidateQueries({ queryKey: ["warehouse", "stock-transfers"] });
    await queryClient.invalidateQueries({ queryKey: ["warehouse", "inventory"] });
    if (selectedId !== null) {
      await queryClient.invalidateQueries({ queryKey: ["warehouse", "stock-transfer", selectedId] });
    }
  };

  const createMutation = useMutation({
    mutationFn: () => {
      const invList = sourceInventoryQuery.data?.items ?? [];
      const mapped = lines.map((line) => {
        const inv = invList.find((i) => String(i.inventoryId) === line.inventoryId);
        if (!inv) {
          throw new Error("Vui lòng chọn dòng tồn kho nguồn hợp lệ.");
        }
        return {
          variantId: inv.variantId,
          sourceLocationId: inv.locationId,
          destinationLocationId: Number(line.destinationLocationId),
          quantity: Number(line.quantity),
        };
      });

      return warehouseService.createStockTransfer({
        sourceWarehouseId: Number(sourceWarehouseId),
        destinationWarehouseId: Number(destWarehouseId),
        note: note.trim() || undefined,
        items: mapped,
      });
    },
    onSuccess: async (created) => {
      await invalidate();
      toast.success(`Đã tạo phiếu điều chuyển ${created.transferCode}.`);
      setCreateOpen(false);
      setNote("");
      setLines([{ inventoryId: "", destinationLocationId: "", quantity: "1" }]);
      setSelectedId(created.transferId);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const approveMutation = useMutation({
    mutationFn: (id: number) => warehouseService.approveStockTransfer(id),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã duyệt phiếu điều chuyển ${updated.transferCode}.`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const dispatchMutation = useMutation({
    mutationFn: (id: number) => warehouseService.dispatchStockTransfer(id),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã xuất hàng rời kho nguồn (${updated.transferCode}).`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const receiveMutation = useMutation({
    mutationFn: (id: number) => {
      const detail = detailQuery.data;
      if (!detail) throw new Error("Không có dữ liệu phiếu điều chuyển.");
      return warehouseService.receiveStockTransfer(id, {
        items: detail.details.map((d) => ({
          transferDetailId: d.transferDetailId,
          destinationLocationId: d.destinationLocationId ?? undefined,
          receivedQuantity: Number(receiveQuantities[d.transferDetailId] ?? d.quantity),
        })),
      });
    },
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã xác nhận nhận hàng tại kho đích (${updated.transferCode}).`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const cancelMutation = useMutation({
    mutationFn: (id: number) => warehouseService.cancelStockTransfer(id),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã hủy phiếu điều chuyển ${updated.transferCode}.`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const warehouses = warehousesQuery.data?.items ?? [];
  const allTransfers = useMemo(() => transfersQuery.data?.items ?? [], [transfersQuery.data]);
  const filteredTransfers = useMemo(
    () => (statusTab === "ALL" ? allTransfers : allTransfers.filter((t) => t.status === statusTab)),
    [allTransfers, statusTab]
  );

  const sourceInventories = useMemo(
    () => (sourceInventoryQuery.data?.items ?? []).filter((i) => i.availableQuantity > 0),
    [sourceInventoryQuery.data]
  );
  const destLocations = useMemo(
    () => (destLocationsQuery.data ?? []).filter((l) => l.isActive),
    [destLocationsQuery.data]
  );

  const handleOpenCreate = () => {
    if (!sourceWarehouseId && warehouses.length > 0) {
      setSourceWarehouseId(String(warehouses[0].warehouseId));
    }
    if (!destWarehouseId && warehouses.length > 1) {
      setDestWarehouseId(String(warehouses[1].warehouseId));
    }
    setCreateOpen(true);
  };

  const handleCreateSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!sourceWarehouseId || !destWarehouseId) {
      toast.error("Vui lòng chọn kho nguồn và kho đích.");
      return;
    }
    if (sourceWarehouseId === destWarehouseId) {
      toast.error("Kho nguồn và kho đích phải khác nhau.");
      return;
    }
    if (lines.some((l) => !l.inventoryId || !l.destinationLocationId || Number(l.quantity) <= 0)) {
      toast.error("Vui lòng điền đầy đủ sản phẩm, vị trí đích và số lượng > 0 cho mọi dòng.");
      return;
    }
    createMutation.mutate();
  };

  const detail = detailQuery.data;
  const canApprove =
    Boolean(detail) &&
    detail!.status === "Draft" &&
    isManager &&
    currentUser?.userId !== detail!.createdBy;

  return (
    <section>
      <PageHeader
        title="Điều chuyển tồn kho liên kho"
        subtitle="Luân chuyển hàng giữa các kho theo quy trình Draft → Approved (tách quyền) → InTransit (xuất kho nguồn) → Received (nhập kho đích)."
        actions={
          <Button variant="primary" leftIcon={<Plus size={16} />} onClick={handleOpenCreate}>
            Tạo phiếu điều chuyển
          </Button>
        }
      />

      <div className="ew-tabs-bar" role="tablist">
        {TRANSFER_TABS.map((tab) => {
          const active = statusTab === tab.value;
          const count =
            tab.value === "ALL"
              ? allTransfers.length
              : allTransfers.filter((t) => t.status === tab.value).length;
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
            placeholder="Tìm theo mã phiếu điều chuyển hoặc ghi chú..."
            ariaLabel="Tìm kiếm phiếu điều chuyển"
          />
        </div>
      </div>

      {transfersQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : transfersQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách điều chuyển kho"
          message={getErrorMessage(transfersQuery.error)}
          onRetry={() => void transfersQuery.refetch()}
        />
      ) : filteredTransfers.length === 0 ? (
        <EmptyState
          icon={<ArrowLeftRight size={36} />}
          title="Chưa có phiếu điều chuyển kho"
          description="Tạo phiếu điều chuyển để cân bằng tồn kho giữa các kho hàng."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>Mã phiếu</th>
                <th>Kho nguồn → Kho đích</th>
                <th style={{ textAlign: "right" }}>Tổng SL</th>
                <th>Trạng thái</th>
                <th>Ngày tạo</th>
                <th style={{ textAlign: "right" }}>Chi tiết</th>
              </tr>
            </thead>
            <tbody>
              {filteredTransfers.map((tr) => (
                <tr key={tr.transferId}>
                  <td>
                    <div style={{ fontWeight: 600 }}>{tr.transferCode}</div>
                    {tr.note && (
                      <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>{tr.note}</div>
                    )}
                  </td>
                  <td>
                    <strong>{tr.sourceWarehouseName}</strong> → <strong>{tr.destinationWarehouseName}</strong>
                  </td>
                  <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 600 }}>
                    {tr.totalQuantity}
                  </td>
                  <td>
                    <StatusBadge status={tr.status} />
                  </td>
                  <td style={{ fontSize: "12px", color: "var(--color-muted)", whiteSpace: "nowrap" }}>
                    {formatDate(tr.createdAt)}
                  </td>
                  <td style={{ textAlign: "right" }}>
                    <Button
                      size="sm"
                      variant="secondary"
                      leftIcon={<Eye size={14} />}
                      onClick={() => {
                        setReceiveQuantities({});
                        setSelectedId(tr.transferId);
                      }}
                    >
                      Xử lý
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Modal tạo phiếu */}
      <Modal
        open={createOpen}
        title="Tạo phiếu điều chuyển kho"
        size="lg"
        onClose={() => setCreateOpen(false)}
      >
        <form onSubmit={handleCreateSubmit} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "12px" }}>
            <FormField label="Kho nguồn (xuất)" required>
              <Select
                value={sourceWarehouseId}
                onChange={(e) => {
                  setSourceWarehouseId(e.target.value);
                  setLines([{ inventoryId: "", destinationLocationId: "", quantity: "1" }]);
                }}
                options={[
                  { value: "", label: "-- Chọn kho nguồn --" },
                  ...warehouses.map((w) => ({
                    value: String(w.warehouseId),
                    label: w.warehouseName,
                  })),
                ]}
              />
            </FormField>

            <FormField label="Kho đích (nhận)" required>
              <Select
                value={destWarehouseId}
                onChange={(e) => {
                  setDestWarehouseId(e.target.value);
                  setLines((prev) => prev.map((l) => ({ ...l, destinationLocationId: "" })));
                }}
                options={[
                  { value: "", label: "-- Chọn kho đích --" },
                  ...warehouses.map((w) => ({
                    value: String(w.warehouseId),
                    label: w.warehouseName,
                  })),
                ]}
              />
            </FormField>
          </div>

          <FormField label="Ghi chú">
            <Textarea
              rows={2}
              value={note}
              onChange={(e) => setNote(e.target.value)}
              placeholder="Ví dụ: Cân bằng tồn kho miền Bắc → miền Nam"
            />
          </FormField>

          <div style={{ display: "flex", flexDirection: "column", gap: "10px" }}>
            <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
              <strong style={{ fontSize: "14px" }}>Danh sách mặt hàng điều chuyển</strong>
              <Button
                type="button"
                size="sm"
                variant="secondary"
                leftIcon={<Plus size={14} />}
                onClick={() =>
                  setLines((prev) => [
                    ...prev,
                    { inventoryId: "", destinationLocationId: "", quantity: "1" },
                  ])
                }
              >
                Thêm dòng
              </Button>
            </div>

            {lines.map((line, idx) => (
              <div
                key={idx}
                style={{
                  display: "grid",
                  gridTemplateColumns: "2fr 1.2fr 90px auto",
                  gap: "8px",
                  alignItems: "center",
                }}
              >
                <Select
                  value={line.inventoryId}
                  onChange={(e) =>
                    setLines((prev) =>
                      prev.map((item, i) => (i === idx ? { ...item, inventoryId: e.target.value } : item))
                    )
                  }
                  options={[
                    { value: "", label: "-- Chọn SKU & kệ nguồn --" },
                    ...sourceInventories.map((inv) => ({
                      value: String(inv.inventoryId),
                      label: `${inv.sku} · ${inv.productName} [${inv.locationCode}] (Khả dụng: ${inv.availableQuantity})`,
                    })),
                  ]}
                />

                <Select
                  value={line.destinationLocationId}
                  onChange={(e) =>
                    setLines((prev) =>
                      prev.map((item, i) =>
                        i === idx ? { ...item, destinationLocationId: e.target.value } : item
                      )
                    )
                  }
                  options={[
                    { value: "", label: "-- Kệ đích --" },
                    ...destLocations.map((loc) => ({
                      value: String(loc.locationId),
                      label: `${loc.locationCode} (${loc.storageType})`,
                    })),
                  ]}
                />

                <Input
                  type="number"
                  min={1}
                  value={line.quantity}
                  onChange={(e) =>
                    setLines((prev) =>
                      prev.map((item, i) => (i === idx ? { ...item, quantity: e.target.value } : item))
                    )
                  }
                />

                <Button
                  type="button"
                  size="sm"
                  variant="danger"
                  disabled={lines.length === 1}
                  onClick={() => setLines((prev) => prev.filter((_, i) => i !== idx))}
                >
                  <Trash2 size={14} />
                </Button>
              </div>
            ))}
          </div>

          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
            <Button type="button" variant="secondary" onClick={() => setCreateOpen(false)}>
              Hủy
            </Button>
            <Button type="submit" variant="primary" loading={createMutation.isPending}>
              Tạo phiếu nháp
            </Button>
          </div>
        </form>
      </Modal>

      {/* Modal chi tiết & xử lý */}
      <Modal
        open={selectedId !== null}
        title={detail ? `Phiếu điều chuyển ${detail.transferCode}` : "Chi tiết điều chuyển"}
        size="lg"
        onClose={() => setSelectedId(null)}
      >
        {detailQuery.isLoading ? (
          <Skeleton lines={5} height={22} gap={10} />
        ) : detailQuery.isError || !detail ? (
          <ErrorState
            title="Không tải được chi tiết phiếu"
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
                <div style={{ fontWeight: 700 }}>
                  {detail.sourceWarehouseName} → {detail.destinationWarehouseName}
                </div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "2px" }}>
                  Tạo lúc: {formatDate(detail.createdAt)} · Người tạo: #{detail.createdBy}
                </div>
              </div>
              <StatusBadge status={detail.status} />
            </div>

            {detail.status === "Draft" && currentUser?.userId === detail.createdBy && (
              <div style={{ fontSize: "13px", color: "#b45309", background: "#fffbeb", padding: "10px 12px", borderRadius: "8px", border: "1px solid #fde68a" }}>
                Quy tắc tách quyền: Người tạo phiếu không được tự duyệt. Vui lòng dùng tài khoản Quản lý kho khác để duyệt.
              </div>
            )}

            <div style={{ overflowX: "auto" }}>
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>SKU / Sản phẩm</th>
                    <th>Kệ nguồn</th>
                    <th>Kệ đích</th>
                    <th style={{ textAlign: "right" }}>SL chuyển</th>
                    <th style={{ textAlign: "right" }}>SL thực nhận</th>
                  </tr>
                </thead>
                <tbody>
                  {detail.details.map((line) => (
                    <tr key={line.transferDetailId}>
                      <td>
                        <div style={{ fontWeight: 600 }}>{line.productName}</div>
                        <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>{line.sku}</div>
                      </td>
                      <td><code>{line.sourceLocationCode}</code></td>
                      <td><code>{line.destinationLocationCode ?? "—"}</code></td>
                      <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 600 }}>
                        {line.quantity}
                      </td>
                      <td style={{ textAlign: "right", width: "120px" }}>
                        {detail.status === "InTransit" ? (
                          <Input
                            type="number"
                            min={1}
                            max={line.quantity}
                            value={receiveQuantities[line.transferDetailId] ?? String(line.quantity)}
                            onChange={(e) =>
                              setReceiveQuantities((prev) => ({
                                ...prev,
                                [line.transferDetailId]: e.target.value,
                              }))
                            }
                          />
                        ) : (
                          <span className="ks-tabular">{line.receivedQuantity ?? "—"}</span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", flexWrap: "wrap" }}>
              {(detail.status === "Draft" || detail.status === "Approved") && (
                <Button
                  variant="danger"
                  leftIcon={<XCircle size={15} />}
                  loading={cancelMutation.isPending}
                  onClick={() => cancelMutation.mutate(detail.transferId)}
                >
                  Hủy phiếu
                </Button>
              )}
              {canApprove && (
                <Button
                  variant="primary"
                  leftIcon={<CheckCircle2 size={15} />}
                  loading={approveMutation.isPending}
                  onClick={() => approveMutation.mutate(detail.transferId)}
                >
                  Duyệt điều chuyển
                </Button>
              )}
              {detail.status === "Approved" && (
                <Button
                  variant="primary"
                  leftIcon={<Send size={15} />}
                  loading={dispatchMutation.isPending}
                  onClick={() => dispatchMutation.mutate(detail.transferId)}
                >
                  Xuất kho nguồn (InTransit)
                </Button>
              )}
              {detail.status === "InTransit" && (
                <Button
                  variant="primary"
                  leftIcon={<PackageCheck size={15} />}
                  loading={receiveMutation.isPending}
                  onClick={() => receiveMutation.mutate(detail.transferId)}
                >
                  Xác nhận nhận hàng tại kho đích
                </Button>
              )}
            </div>
          </div>
        )}
      </Modal>
    </section>
  );
};
