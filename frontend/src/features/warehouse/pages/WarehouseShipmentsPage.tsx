import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, Eye, Plus, Truck, XCircle } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { InspectionDrawer } from "@/components/common/InspectionDrawer";
import { PageHeader } from "@/components/common/PageHeader";
import { ReasonActionModal } from "@/components/common/ReasonActionModal";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Pagination } from "@/components/ui/Pagination";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useToast } from "@/hooks/useToast";
import { warehouseService, type ShipmentApiDto } from "@/services/warehouse.service";
import type { ShippingStatus } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

const NEXT_STATUS_ACTION: Partial<
  Record<ShippingStatus, { next: ShippingStatus; label: string }>
> = {
  Preparing: { next: "PickedUp", label: "Đánh dấu Đã lấy hàng (PickedUp)" },
  PickedUp: { next: "InTransit", label: "Cập nhật Đang giao (InTransit)" },
  InTransit: { next: "Delivered", label: "Xác nhận Đã giao (Delivered)" },
};

export const WarehouseShipmentsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const carriersQuery = useQuery({
    queryKey: ["warehouse", "carriers"],
    queryFn: () => warehouseService.getCarriers(),
  });

  const shipmentsQuery = useQuery({
    queryKey: ["warehouse", "shipments", page, pageSize],
    queryFn: () => warehouseService.getShipments({ page, pageSize }),
  });

  // Dùng các phiếu xuất Packed/Dispatched gắn SellerOrder để gợi ý đơn con sẵn sàng tạo vận đơn
  const issuesQuery = useQuery({
    queryKey: ["warehouse", "issues", "for-shipments"],
    queryFn: () => warehouseService.getIssues({ page: 1, pageSize: 100 }),
  });

  const carriers = carriersQuery.data ?? [];
  const shipments = useMemo(
    () => shipmentsQuery.data?.items ?? [],
    [shipmentsQuery.data]
  );

  const shippedSellerOrderIds = useMemo(
    () => new Set(shipments.map((s) => s.sellerOrderId)),
    [shipments]
  );

  const eligibleIssues = useMemo(
    () =>
      (issuesQuery.data?.items ?? []).filter(
        (iss) =>
          iss.sellerOrderId !== null &&
          (iss.status === "Packed" || iss.status === "Dispatched") &&
          !shippedSellerOrderIds.has(iss.sellerOrderId)
      ),
    [issuesQuery.data, shippedSellerOrderIds]
  );

  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [failTarget, setFailTarget] = useState<ShipmentApiDto | null>(null);

  const [openCreate, setOpenCreate] = useState(false);
  const [sellerOrderIdInput, setSellerOrderIdInput] = useState("");
  const [carrierId, setCarrierId] = useState("1");
  const [trackingNumber, setTrackingNumber] = useState("");
  const [codAmount, setCodAmount] = useState("0");
  const [formError, setFormError] = useState<string | null>(null);

  const createMutation = useMutation({
    mutationFn: (vars: {
      sellerOrderId: number;
      carrierId: number;
      trackingNumber: string;
      codAmount: number;
    }) =>
      warehouseService.createShipment(vars.sellerOrderId, {
        carrierId: vars.carrierId,
        trackingNumber: vars.trackingNumber,
        codAmount: vars.codAmount,
      }),
    onSuccess: (created) => {
      toast.success(`Đã tạo vận đơn ${created.trackingNumber ?? `#${created.shipmentId}`}.`);
      setOpenCreate(false);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => setFormError(getErrorMessage(err)),
  });

  const updateStatusMutation = useMutation({
    mutationFn: (vars: { shipmentId: number; status: ShippingStatus; failedReason?: string }) =>
      warehouseService.updateShipmentStatus(vars.shipmentId, {
        status: vars.status,
        failedReason: vars.failedReason ?? null,
      }),
    onSuccess: (updated) => {
      toast.success(`Đã cập nhật trạng thái vận đơn ${updated.trackingNumber} → ${updated.shippingStatus}.`);
      setFailTarget(null);
      queryClient.invalidateQueries({ queryKey: ["warehouse", "shipments"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const failShipmentMutation = useMutation({
    mutationFn: (vars: { shipmentId: number; reason: string }) =>
      warehouseService.failShipment(vars.shipmentId, vars.reason),
    onSuccess: (updated) => {
      toast.success(`Đã ghi nhận giao thất bại cho vận đơn ${updated.trackingNumber ?? `#${updated.shipmentId}`} (lần ${updated.deliveryAttempts}/3).`);
      setFailTarget(null);
      queryClient.invalidateQueries({ queryKey: ["warehouse", "shipments"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const redeliverMutation = useMutation({
    mutationFn: (shipmentId: number) => warehouseService.redeliverShipment(shipmentId),
    onSuccess: (updated) => {
      toast.success(`Đã kích hoạt giao lại vận đơn ${updated.trackingNumber ?? `#${updated.shipmentId}`}.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse", "shipments"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const returnShipmentMutation = useMutation({
    mutationFn: (vars: { shipmentId: number; reason?: string }) =>
      warehouseService.returnShipment(vars.shipmentId, vars.reason),
    onSuccess: (updated) => {
      toast.success(`Đã chuyển hoàn vận đơn ${updated.trackingNumber ?? `#${updated.shipmentId}`} về kho và tạo phiếu nhập hoàn nháp.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const shipmentActionPending =
    updateStatusMutation.isPending ||
    failShipmentMutation.isPending ||
    redeliverMutation.isPending ||
    returnShipmentMutation.isPending;

  const selected = shipments.find((s) => s.shipmentId === selectedId) ?? null;

  const openCreateModal = (preselectedSellerOrderId?: number) => {
    const firstId = preselectedSellerOrderId ?? eligibleIssues[0]?.sellerOrderId ?? "";
    setSellerOrderIdInput(firstId ? String(firstId) : "");
    const firstCarrier = carriers[0];
    setCarrierId(String(firstCarrier?.carrierId ?? 1));
    const now = new Date();
    const yymmdd = `${String(now.getFullYear()).slice(-2)}${String(now.getMonth() + 1).padStart(2, "0")}${String(now.getDate()).padStart(2, "0")}`;
    const randomSuffix = String(Math.floor(100000 + Math.random() * 900000));
    setTrackingNumber(`${firstCarrier?.carrierCode ?? "GHN"}${yymmdd}${randomSuffix}`);
    setCodAmount("0");
    setFormError(null);
    setOpenCreate(true);
  };

  const handleCreate = (e: React.FormEvent) => {
    e.preventDefault();
    const parsedSellerOrderId = Number(sellerOrderIdInput);
    if (!Number.isFinite(parsedSellerOrderId) || parsedSellerOrderId <= 0) {
      setFormError("Vui lòng chọn hoặc nhập mã SellerOrderId hợp lệ.");
      return;
    }
    if (!trackingNumber.trim()) {
      setFormError("Vui lòng nhập mã vận đơn (TrackingNumber).");
      return;
    }
    setFormError(null);
    createMutation.mutate({
      sellerOrderId: parsedSellerOrderId,
      carrierId: Number(carrierId),
      trackingNumber: trackingNumber.trim().toUpperCase(),
      codAmount: Math.max(0, Number(codAmount) || 0),
    });
  };

  return (
    <section>
      <PageHeader
        title="Quản lý vận đơn"
        subtitle="Tạo vận đơn cho các đơn con đã đóng gói/xuất kho và cập nhật trạng thái giao hàng."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={16} />}
            onClick={() => openCreateModal()}
          >
            Tạo vận đơn mới ({eligibleIssues.length} chờ)
          </Button>
        }
      />

      {eligibleIssues.length > 0 && (
        <div className="ew-card" style={{ marginBottom: "18px" }}>
          <div className="ew-card-head">
            <h2 className="ew-card-title">
              <Truck size={17} color="var(--color-primary)" aria-hidden="true" />
              <span>Đơn con sẵn sàng tạo vận đơn ({eligibleIssues.length})</span>
            </h2>
          </div>
          <div className="ew-card-body" style={{ display: "flex", flexDirection: "column", gap: "10px" }}>
            {eligibleIssues.map((iss) => (
              <div key={iss.issueId} className="ew-line-item">
                <div>
                  <div className="ew-line-item__title ks-tabular">
                    SellerOrder #{iss.sellerOrderId} · Đơn {iss.orderCode ?? "—"}
                  </div>
                  <div className="ew-line-item__meta">
                    <span>Phiếu xuất: {iss.issueCode}</span>
                    <span>·</span>
                    <span>Trạng thái phiếu: {iss.status}</span>
                  </div>
                </div>
                <Button
                  variant="primary"
                  size="sm"
                  leftIcon={<Plus size={14} />}
                  onClick={() => openCreateModal(iss.sellerOrderId ?? undefined)}
                >
                  Gắn mã vận đơn
                </Button>
              </div>
            ))}
          </div>
        </div>
      )}

      {shipmentsQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={22} />
          </div>
        </div>
      ) : shipmentsQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(shipmentsQuery.error)}
            onRetry={() => shipmentsQuery.refetch()}
          />
        </div>
      ) : shipments.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<Truck size={28} />}
            title="Chưa có vận đơn nào được tạo"
            description="Hoàn tất đóng gói & xuất kho để tạo vận đơn cho đơn con."
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã vận đơn / Đơn hàng</th>
                  <th>Hãng vận chuyển</th>
                  <th>Ngày tạo</th>
                  <th className="ew-table__cell--right">Thu hộ (COD)</th>
                  <th>Trạng thái giao</th>
                  <th className="ew-table__cell--right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {shipments.map((sh) => {
                  const nextAction = NEXT_STATUS_ACTION[sh.shippingStatus];
                  return (
                    <tr key={sh.shipmentId}>
                      <td>
                        <div className="ks-tabular" style={{ fontWeight: 800, color: "var(--color-dark)" }}>
                          {sh.trackingNumber ?? `SHP-${sh.shipmentId}`}
                        </div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SellerOrder #{sh.sellerOrderId} · {sh.orderCode}
                        </div>
                      </td>
                      <td>
                        <div style={{ fontWeight: 700 }}>{sh.carrierName ?? "—"}</div>
                        <div className="ks-tabular" style={{ fontSize: "0.75rem", color: "var(--color-muted)" }}>
                          Mã hãng: {sh.carrierCode ?? "—"}
                        </div>
                      </td>
                      <td className="ks-tabular" style={{ fontSize: "0.82rem" }}>
                        {formatDate(sh.createdAt)}
                      </td>
                      <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 700 }}>
                        {formatCurrency(sh.codAmount)}
                      </td>
                      <td>
                        <StatusBadge status={sh.shippingStatus} domain="shipment" />
                        {(sh.deliveryAttempts ?? 0) > 0 && (
                          <div style={{ fontSize: "0.72rem", color: "#b91c1c", marginTop: "3px" }}>
                            Thất bại: {sh.deliveryAttempts}/3 lần
                          </div>
                        )}
                      </td>
                      <td className="ew-table__cell--right">
                        <div style={{ display: "inline-flex", gap: "6px", flexWrap: "wrap", justifyContent: "flex-end" }}>
                          {nextAction && (
                            <Button
                              variant="primary"
                              size="sm"
                              disabled={shipmentActionPending}
                              onClick={() =>
                                updateStatusMutation.mutate({
                                  shipmentId: sh.shipmentId,
                                  status: nextAction.next,
                                })
                              }
                            >
                              {nextAction.next === "PickedUp"
                                ? "Đã lấy"
                                : nextAction.next === "InTransit"
                                  ? "Đang giao"
                                  : "Đã giao"}
                            </Button>
                          )}
                          {(sh.shippingStatus === "PickedUp" || sh.shippingStatus === "InTransit") && (
                            <Button
                              variant="danger"
                              size="sm"
                              disabled={shipmentActionPending}
                              onClick={() => setFailTarget(sh)}
                            >
                              Giao thất bại
                            </Button>
                          )}
                          {sh.shippingStatus === "Failed" && (sh.deliveryAttempts ?? 0) < 3 && (
                            <Button
                              variant="primary"
                              size="sm"
                              disabled={shipmentActionPending}
                              onClick={() => redeliverMutation.mutate(sh.shipmentId)}
                            >
                              Giao lại
                            </Button>
                          )}
                          {sh.shippingStatus === "Failed" && (
                            <Button
                              variant="secondary"
                              size="sm"
                              disabled={shipmentActionPending}
                              onClick={() => returnShipmentMutation.mutate({ shipmentId: sh.shipmentId })}
                            >
                              Hoàn hàng
                            </Button>
                          )}
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Eye size={14} />}
                            onClick={() => setSelectedId(sh.shipmentId)}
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
          {shipmentsQuery.data && shipmentsQuery.data.totalItems > 0 && (
            <div style={{ padding: "12px 16px", borderTop: "1px solid var(--color-border)" }}>
              <Pagination
                page={shipmentsQuery.data.page}
                pageSize={shipmentsQuery.data.pageSize}
                totalItems={shipmentsQuery.data.totalItems}
                totalPages={shipmentsQuery.data.totalPages}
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
        title={selected ? `Vận đơn ${selected.trackingNumber ?? `#${selected.shipmentId}`}` : ""}
        subtitle={selected ? `${selected.carrierName ?? "—"} (${selected.carrierCode ?? "—"})` : undefined}
        headerBadge={
          selected ? (
            <StatusBadge status={selected.shippingStatus} domain="shipment" size="md" />
          ) : undefined
        }
        onClose={() => setSelectedId(null)}
        footer={
          selected ? (
            <>
              {NEXT_STATUS_ACTION[selected.shippingStatus] && (
                <Button
                  variant="primary"
                  fullWidth
                  loading={updateStatusMutation.isPending}
                  leftIcon={<CheckCircle2 size={15} />}
                  onClick={() =>
                    updateStatusMutation.mutate({
                      shipmentId: selected.shipmentId,
                      status: NEXT_STATUS_ACTION[selected.shippingStatus]!.next,
                    })
                  }
                >
                  {NEXT_STATUS_ACTION[selected.shippingStatus]!.label}
                </Button>
              )}
              {(selected.shippingStatus === "PickedUp" || selected.shippingStatus === "InTransit") && (
                <Button
                  variant="danger"
                  fullWidth
                  leftIcon={<XCircle size={15} />}
                  onClick={() => setFailTarget(selected)}
                >
                  Báo giao thất bại (Failed)
                </Button>
              )}
              {selected.shippingStatus === "Failed" && (selected.deliveryAttempts ?? 0) < 3 && (
                <Button
                  variant="primary"
                  fullWidth
                  loading={redeliverMutation.isPending}
                  leftIcon={<Truck size={15} />}
                  onClick={() => redeliverMutation.mutate(selected.shipmentId)}
                >
                  Giao lại (Lần {(selected.deliveryAttempts ?? 0) + 1}/3)
                </Button>
              )}
              {selected.shippingStatus === "Failed" && (
                <Button
                  variant="secondary"
                  fullWidth
                  loading={returnShipmentMutation.isPending}
                  onClick={() => returnShipmentMutation.mutate({ shipmentId: selected.shipmentId })}
                >
                  Chuyển hoàn hàng về kho
                </Button>
              )}
            </>
          ) : undefined
        }
      >
        {selected && (
          <div className="ew-drawer__section">
            <span className="ew-drawer__section-title">Thông tin chi tiết vận đơn</span>
            <div className="ew-info-list">
              <div className="ew-info-row">
                <span className="ew-info-key">Đơn tổng / Đơn con</span>
                <span className="ew-info-val ks-tabular">
                  {selected.orderCode} (#SO-{selected.sellerOrderId})
                </span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Thu hộ (COD)</span>
                <span className="ew-info-val ks-tabular">{formatCurrency(selected.codAmount)}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Ngày tạo vận đơn</span>
                <span className="ew-info-val ks-tabular">{formatDate(selected.createdAt)}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Thời điểm bàn giao</span>
                <span className="ew-info-val ks-tabular">
                  {selected.shippedAt ? formatDate(selected.shippedAt) : "Chưa bàn giao"}
                </span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Thời điểm giao hàng</span>
                <span className="ew-info-val ks-tabular">
                  {selected.deliveredAt ? formatDate(selected.deliveredAt) : "Chưa giao"}
                </span>
              </div>
            </div>

            {selected.failedReason && (
              <div className="ew-notice ew-notice--danger" style={{ marginTop: "10px" }}>
                <div className="ew-notice__head">Lý do giao thất bại</div>
                <div>{selected.failedReason}</div>
              </div>
            )}
          </div>
        )}
      </InspectionDrawer>

      <Modal
        open={openCreate}
        onClose={() => setOpenCreate(false)}
        title="Tạo vận đơn mới"
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setOpenCreate(false)}>
              Hủy
            </Button>
            <Button variant="primary" loading={createMutation.isPending} onClick={handleCreate}>
              Tạo vận đơn
            </Button>
          </>
        }
      >
        <form onSubmit={handleCreate} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <FormField label="Đơn con (SellerOrderId)" required>
            {eligibleIssues.length > 0 ? (
              <Select
                value={sellerOrderIdInput}
                options={eligibleIssues.map((iss) => ({
                  value: String(iss.sellerOrderId),
                  label: `SellerOrder #${iss.sellerOrderId} (${iss.orderCode ?? iss.issueCode})`,
                }))}
                onChange={(e) => setSellerOrderIdInput(e.target.value)}
              />
            ) : (
              <Input
                type="number"
                min={1}
                placeholder="Nhập SellerOrderId đã đóng gói..."
                value={sellerOrderIdInput}
                onChange={(e) => setSellerOrderIdInput(e.target.value)}
              />
            )}
          </FormField>

          <FormField label="Hãng vận chuyển" required>
            <Select
              value={carrierId}
              options={carriers.map((c) => ({
                value: String(c.carrierId),
                label: `${c.carrierCode} — ${c.carrierName}`,
              }))}
              onChange={(e) => setCarrierId(e.target.value)}
            />
          </FormField>

          <FormField label="Mã vận đơn" required>
            <Input
              value={trackingNumber}
              onChange={(e) => setTrackingNumber(e.target.value)}
              placeholder="Nhập mã vận đơn từ đơn vị vận chuyển"
            />
          </FormField>

          <FormField label="Số tiền thu hộ COD (VND)">
            <Input
              type="number"
              min={0}
              value={codAmount}
              onChange={(e) => setCodAmount(e.target.value)}
            />
          </FormField>

          {formError && <p className="ew-field__error">{formError}</p>}
        </form>
      </Modal>

      <ReasonActionModal
        isOpen={Boolean(failTarget)}
        title="Cập nhật giao thất bại"
        description={failTarget ? `Vận đơn ${failTarget.trackingNumber ?? `#${failTarget.shipmentId}`}.` : ""}
        confirmLabel="Xác nhận giao thất bại"
        tone="danger"
        requireReason
        reasonLabel="Lý do giao thất bại"
        onConfirm={async (reason) => {
          if (!failTarget) return;
          await failShipmentMutation.mutateAsync({
            shipmentId: failTarget.shipmentId,
            reason,
          });
        }}
        onClose={() => setFailTarget(null)}
      />
    </section>
  );
};
