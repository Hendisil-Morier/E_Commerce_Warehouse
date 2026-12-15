import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, Eye, PackageCheck, ShieldAlert } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { InspectionDrawer } from "@/components/common/InspectionDrawer";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Pagination } from "@/components/ui/Pagination";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import { useToast } from "@/hooks/useToast";
import { warehouseService, type ReturnItemApiDto } from "@/services/warehouse.service";
import type { InspectionResult } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

export const WarehouseReturnsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [selectedWarehouseId, setSelectedWarehouseId] = useState<number>(0);

  const returnsQuery = useQuery({
    queryKey: ["warehouse", "returns", page, pageSize],
    queryFn: () => warehouseService.getReturns({ page, pageSize }),
  });

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "list"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 50 }),
  });

  const activeWarehouses = useMemo(
    () => (warehousesQuery.data?.items ?? []).filter((w) => w.isActive),
    [warehousesQuery.data]
  );

  const activeWarehouseId =
    selectedWarehouseId > 0 && activeWarehouses.some((w) => w.warehouseId === selectedWarehouseId)
      ? selectedWarehouseId
      : activeWarehouses[0]?.warehouseId ?? 0;

  const locationsQuery = useQuery({
    queryKey: ["warehouse", "locations", activeWarehouseId],
    queryFn: () => warehouseService.getLocations(activeWarehouseId),
    enabled: activeWarehouseId > 0,
  });

  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [inspectingItemId, setInspectingItemId] = useState<number | null>(null);
  const [resultChoice, setResultChoice] = useState<Exclude<InspectionResult, "Pending">>("Good");
  const [restockLocationId, setRestockLocationId] = useState<string>("");
  const [inspectionNote, setInspectionNote] = useState("");

  const locations = useMemo(
    () => locationsQuery.data ?? [],
    [locationsQuery.data]
  );

  const warehouseReturns = useMemo(
    () =>
      (returnsQuery.data?.items ?? []).filter((r) =>
        ["Approved", "ItemsReceived", "Inspected", "Completed"].includes(r.status)
      ),
    [returnsQuery.data]
  );

  const selected =
    warehouseReturns.find((r) => r.returnRequestId === selectedId) ?? null;

  const sellableLocations = useMemo(
    () => locations.filter((l) => l.isSellable && l.isActive),
    [locations]
  );
  const damagedLocations = useMemo(
    () => locations.filter((l) => l.storageType === "Damaged" && l.isActive),
    [locations]
  );

  const receiveMutation = useMutation({
    mutationFn: (returnRequestId: number) => warehouseService.receiveReturn(returnRequestId),
    onSuccess: (updated) => {
      toast.success(`Đã tiếp nhận hàng hoàn ${updated.requestCode} vào khu Returns.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const inspectMutation = useMutation({
    mutationFn: (vars: {
      returnRequestId: number;
      returnItemId: number;
      inspectionResult: Exclude<InspectionResult, "Pending">;
      restockLocationId: number;
      inspectionNote?: string;
    }) =>
      warehouseService.inspectReturnItem(vars.returnRequestId, vars.returnItemId, {
        inspectionResult: vars.inspectionResult,
        restockLocationId: vars.restockLocationId,
        inspectionNote: vars.inspectionNote || null,
      }),
    onSuccess: () => {
      toast.success("Đã lưu kết quả kiểm định và chuyển hàng về kệ đích.");
      setInspectingItemId(null);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const startInspectingItem = (item: ReturnItemApiDto) => {
    setInspectingItemId(item.returnItemId);
    setResultChoice("Good");
    setRestockLocationId(String(sellableLocations[0]?.locationId ?? ""));
    setInspectionNote("");
  };

  const handleResultChoiceChange = (nextResult: Exclude<InspectionResult, "Pending">) => {
    setResultChoice(nextResult);
    if (nextResult === "Damaged") {
      setRestockLocationId(String(damagedLocations[0]?.locationId ?? ""));
    } else {
      setRestockLocationId(String(sellableLocations[0]?.locationId ?? ""));
    }
  };

  const handleInspectSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!selected || !inspectingItemId) return;
    const locId = Number(restockLocationId);
    if (!Number.isFinite(locId) || locId <= 0) {
      toast.error("Vui lòng chọn vị trí kệ đích hợp lệ.");
      return;
    }

    inspectMutation.mutate({
      returnRequestId: selected.returnRequestId,
      returnItemId: inspectingItemId,
      inspectionResult: resultChoice,
      restockLocationId: locId,
      inspectionNote: inspectionNote.trim(),
    });
  };

  const targetLocations =
    resultChoice === "Damaged" ? damagedLocations : sellableLocations;

  return (
    <section>
      <PageHeader
        title="Xử lý hàng trả về"
        subtitle="Tiếp nhận kiện hàng hoàn đã duyệt và kiểm định từng sản phẩm trước khi đưa lại lên kệ bán hoặc khu cách ly."
        actions={
          activeWarehouses.length > 1 ? (
            <div style={{ minWidth: "240px" }}>
              <Select
                aria-label="Chọn kho kiểm định"
                value={String(activeWarehouseId)}
                options={activeWarehouses.map((w) => ({
                  value: String(w.warehouseId),
                  label: `Kho kiểm định: ${w.warehouseName}`,
                }))}
                onChange={(e) => {
                  setSelectedWarehouseId(Number(e.target.value));
                  setRestockLocationId("");
                }}
              />
            </div>
          ) : undefined
        }
      />

      <div className="ew-notice ew-notice--info" style={{ marginBottom: "16px" }}>
        <div className="ew-notice__head">
          <ShieldAlert size={15} aria-hidden="true" />
          <span>Nguyên tắc an toàn tồn kho hàng hoàn</span>
        </div>
        Hàng trả về <strong>không tự cộng vào tồn bán được</strong> khi nhận tại khu <code>RETURNS</code>. Chỉ sau khi Quản lý kho kiểm tra từng dòng hàng và chọn vị trí đích (<code>Good</code> → kệ bán, <code>Damaged</code> → khu <code>DAMAGED</code>), hệ thống mới ghi chuyển tồn và sổ cái.
      </div>

      {returnsQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : returnsQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(returnsQuery.error)}
            onRetry={() => returnsQuery.refetch()}
          />
        </div>
      ) : warehouseReturns.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<PackageCheck size={28} />}
            title="Không có kiện hàng trả về chờ kiểm ở trang này"
            description="Khi Seller hoặc Admin duyệt yêu cầu trả hàng (Approved), phiếu sẽ xuất hiện tại đây."
          />
          {returnsQuery.data && returnsQuery.data.totalPages > 1 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={returnsQuery.data.page}
                pageSize={returnsQuery.data.pageSize}
                totalItems={returnsQuery.data.totalItems}
                totalPages={returnsQuery.data.totalPages}
                onPageChange={setPage}
                onPageSizeChange={(nextSize) => {
                  setPageSize(nextSize);
                  setPage(1);
                }}
              />
            </div>
          )}
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã yêu cầu / Đơn hàng</th>
                  <th>Khách hàng</th>
                  <th>Số dòng cần kiểm</th>
                  <th>Lý do trả hàng</th>
                  <th>Trạng thái</th>
                  <th className="ew-table__cell--right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {warehouseReturns.map((rma) => {
                  const inspectedCount = rma.items.filter(
                    (it) => it.inspectionResult !== "Pending"
                  ).length;
                  return (
                    <tr key={rma.returnRequestId}>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {rma.requestCode}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          {rma.orderCode} (#SO-{rma.sellerOrderId})
                        </div>
                      </td>
                      <td>
                        <div style={{ fontWeight: 600 }}>{rma.customerName}</div>
                      </td>
                      <td className="ks-tabular">
                        <strong>{inspectedCount}</strong> / {rma.items.length} dòng đã kiểm
                      </td>
                      <td style={{ maxWidth: "280px" }}>{rma.reason}</td>
                      <td>
                        <StatusBadge status={rma.status} domain="return" />
                      </td>
                      <td className="ew-table__cell--right">
                        <div style={{ display: "inline-flex", gap: "6px" }}>
                          {rma.status === "Approved" && (
                            <Button
                              variant="primary"
                              size="sm"
                              disabled={receiveMutation.isPending}
                              onClick={() => receiveMutation.mutate(rma.returnRequestId)}
                            >
                              Đã nhận hàng
                            </Button>
                          )}
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Eye size={14} />}
                            onClick={() => {
                              setSelectedId(rma.returnRequestId);
                              setInspectingItemId(null);
                            }}
                          >
                            Kiểm hàng
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {returnsQuery.data && returnsQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={returnsQuery.data.page}
                pageSize={returnsQuery.data.pageSize}
                totalItems={returnsQuery.data.totalItems}
                totalPages={returnsQuery.data.totalPages}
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

      <InspectionDrawer
        isOpen={Boolean(selected)}
        title={selected ? `Kiểm hàng hoàn ${selected.requestCode}` : ""}
        subtitle={
          selected
            ? `Đơn ${selected.orderCode} · Duyệt lúc ${formatDate(selected.reviewedAt)}`
            : undefined
        }
        headerBadge={
          selected ? <StatusBadge status={selected.status} domain="return" size="md" /> : undefined
        }
        onClose={() => {
          setSelectedId(null);
          setInspectingItemId(null);
        }}
        footer={
          selected && selected.status === "Approved" ? (
            <Button
              variant="primary"
              fullWidth
              loading={receiveMutation.isPending}
              leftIcon={<CheckCircle2 size={16} />}
              onClick={() => receiveMutation.mutate(selected.returnRequestId)}
            >
              Xác nhận Đã nhận kiện hàng tại khu RETURNS (receive)
            </Button>
          ) : undefined
        }
      >
        {selected && (
          <>
            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">Thông tin phiếu trả</span>
              <div className="ew-info-list">
                <div className="ew-info-row">
                  <span className="ew-info-key">Khách hàng</span>
                  <span className="ew-info-val">{selected.customerName}</span>
                </div>
                <div className="ew-info-row">
                  <span className="ew-info-key">Lý do khách trả</span>
                  <span className="ew-info-val">{selected.reason}</span>
                </div>
              </div>
            </div>

            <div className="ew-drawer__section">
              <span className="ew-drawer__section-title">
                Danh sách dòng hàng cần kiểm ({selected.items.length})
              </span>
              {selected.items.map((item) => {
                const isEditing = inspectingItemId === item.returnItemId;
                return (
                  <div
                    key={item.returnItemId}
                    className="ew-card"
                    style={{ padding: "14px", display: "flex", flexDirection: "column", gap: "10px" }}
                  >
                    <div style={{ display: "flex", justifyContent: "space-between", alignItems: "flex-start", gap: "10px" }}>
                      <div>
                        <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                          {item.productName}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SKU: {item.sku} · SL: x{item.quantity}
                        </div>
                      </div>
                      <StatusBadge status={item.inspectionResult} domain="inspection" />
                    </div>

                    {item.inspectionResult !== "Pending" ? (
                      <div className="ew-notice ew-notice--success" style={{ fontSize: "0.8rem" }}>
                        Đã nhập vào kệ <strong>{item.restockLocationCode ?? `#${item.restockLocationId}`}</strong>
                        {item.inspectionNote ? ` — "${item.inspectionNote}"` : ""}
                      </div>
                    ) : selected.status === "ItemsReceived" ? (
                      isEditing ? (
                        <form
                          onSubmit={handleInspectSubmit}
                          style={{ display: "flex", flexDirection: "column", gap: "10px", paddingTop: "6px", borderTop: "1px solid var(--color-border)" }}
                        >
                          <FormField label="Kết quả kiểm tra (InspectionResult)" required>
                            <Select
                              value={resultChoice}
                              options={[
                                { value: "Good", label: "Hàng tốt (Good) → Nhập kệ bán" },
                                { value: "MinorDefect", label: "Lỗi nhẹ (MinorDefect)" },
                                { value: "Damaged", label: "Hỏng (Damaged) → Bắt buộc khu DAMAGED" },
                              ]}
                              onChange={(e) =>
                                handleResultChoiceChange(
                                  e.target.value as Exclude<InspectionResult, "Pending">
                                )
                              }
                            />
                          </FormField>

                          <FormField label="Vị trí đích (RestockLocationId)" required>
                            <Select
                              value={restockLocationId}
                              options={targetLocations.map((loc) => ({
                                value: String(loc.locationId),
                                label: `${loc.locationCode} (${loc.storageType}${
                                  loc.isSellable ? " · Bán được" : " · Không bán được"
                                })`,
                              }))}
                              onChange={(e) => setRestockLocationId(e.target.value)}
                            />
                          </FormField>

                          <FormField label="Ghi chú kiểm định (InspectionNote)">
                            <Textarea
                              rows={2}
                              placeholder="Tình trạng tem niêm phong, phụ kiện, ngoại quan..."
                              value={inspectionNote}
                              onChange={(e) => setInspectionNote(e.target.value)}
                            />
                          </FormField>

                          <div style={{ display: "flex", gap: "8px", justifyContent: "flex-end" }}>
                            <Button
                              type="button"
                              variant="secondary"
                              size="sm"
                              onClick={() => setInspectingItemId(null)}
                            >
                              Hủy
                            </Button>
                            <Button type="submit" variant="primary" size="sm" loading={inspectMutation.isPending}>
                              Lưu kết quả &amp; Nhập kệ
                            </Button>
                          </div>
                        </form>
                      ) : (
                        <Button
                          variant="primary"
                          size="sm"
                          onClick={() => startInspectingItem(item)}
                        >
                          Kiểm tra dòng hàng này
                        </Button>
                      )
                    ) : (
                      <span style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                        Cần xác nhận Đã nhận hàng trước khi kiểm định.
                      </span>
                    )}
                  </div>
                );
              })}
            </div>
          </>
        )}
      </InspectionDrawer>
    </section>
  );
};
