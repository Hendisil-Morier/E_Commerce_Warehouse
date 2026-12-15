import React, { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Pencil, Plus, Power, Truck } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useToast } from "@/hooks/useToast";
import { warehouseService, type CarrierApiDto, type ShippingRateApiDto } from "@/services/warehouse.service";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency } from "@/utils/formatters";

export const AdminCarriersPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<CarrierApiDto | null>(null);
  const [carrierCode, setCarrierCode] = useState("");
  const [carrierName, setCarrierName] = useState("");
  const [isActive, setIsActive] = useState(true);

  // Shipping Rate editing state
  const [editingRate, setEditingRate] = useState<ShippingRateApiDto | null>(null);
  const [rateZoneName, setRateZoneName] = useState("");
  const [rateBaseFee, setRateBaseFee] = useState("15000");
  const [rateBaseWeight, setRateBaseWeight] = useState("1000");
  const [rateExtraPerKg, setRateExtraPerKg] = useState("5000");
  const [rateFreeThreshold, setRateFreeThreshold] = useState("");
  const [rateDaysMin, setRateDaysMin] = useState("1");
  const [rateDaysMax, setRateDaysMax] = useState("3");
  const [rateActive, setRateActive] = useState(true);

  const carriersQuery = useQuery({
    queryKey: ["admin", "carriers"],
    queryFn: () => warehouseService.getAdminCarriers(),
  });

  const shippingRatesQuery = useQuery({
    queryKey: ["admin", "shipping-rates"],
    queryFn: () => warehouseService.getAdminShippingRates(),
  });

  const updateRateMutation = useMutation({
    mutationFn: () =>
      warehouseService.updateAdminShippingRate(editingRate!.shippingRateId, {
        zoneName: rateZoneName.trim(),
        baseFee: Number(rateBaseFee),
        baseWeightGrams: Number(rateBaseWeight),
        extraFeePerKg: Number(rateExtraPerKg),
        freeShipThreshold: rateFreeThreshold.trim() ? Number(rateFreeThreshold) : null,
        estimatedDaysMin: Number(rateDaysMin),
        estimatedDaysMax: Number(rateDaysMax),
        isActive: rateActive,
      }),
    onSuccess: async (updated) => {
      await queryClient.invalidateQueries({ queryKey: ["admin", "shipping-rates"] });
      toast.success(`Đã cập nhật biểu phí tuyến "${updated.zoneName}".`);
      setEditingRate(null);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const openEditRate = (r: ShippingRateApiDto) => {
    setEditingRate(r);
    setRateZoneName(r.zoneName);
    setRateBaseFee(String(r.baseFee));
    setRateBaseWeight(String(r.baseWeightGrams));
    setRateExtraPerKg(String(r.extraFeePerKg));
    setRateFreeThreshold(r.freeShipThreshold !== null ? String(r.freeShipThreshold) : "");
    setRateDaysMin(String(r.estimatedDaysMin));
    setRateDaysMax(String(r.estimatedDaysMax));
    setRateActive(r.isActive);
  };

  const invalidate = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ["admin", "carriers"] }),
      queryClient.invalidateQueries({ queryKey: ["warehouse", "carriers"] }),
    ]);
  };

  const createMutation = useMutation({
    mutationFn: (payload: { carrierCode: string; carrierName: string; isActive: boolean }) =>
      warehouseService.createAdminCarrier(payload),
    onSuccess: async (created) => {
      await invalidate();
      toast.success(`Đã thêm hãng vận chuyển "${created.carrierName}".`);
      setModalOpen(false);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const updateMutation = useMutation({
    mutationFn: ({
      id,
      payload,
    }: {
      id: number;
      payload: { carrierCode: string; carrierName: string; isActive: boolean };
    }) => warehouseService.updateAdminCarrier(id, payload),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã cập nhật hãng vận chuyển "${updated.carrierName}".`);
      setModalOpen(false);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const toggleStatusMutation = useMutation({
    mutationFn: ({ id, nextActive }: { id: number; nextActive: boolean }) =>
      warehouseService.updateAdminCarrierStatus(id, nextActive),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(
        updated.isActive
          ? `Đã kích hoạt hãng "${updated.carrierName}".`
          : `Đã tạm ngưng hãng "${updated.carrierName}".`
      );
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const openCreateModal = () => {
    setEditing(null);
    setCarrierCode("");
    setCarrierName("");
    setIsActive(true);
    setModalOpen(true);
  };

  const openEditModal = (carrier: CarrierApiDto) => {
    setEditing(carrier);
    setCarrierCode(carrier.carrierCode);
    setCarrierName(carrier.carrierName);
    setIsActive(carrier.isActive);
    setModalOpen(true);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const code = carrierCode.trim().toUpperCase();
    const name = carrierName.trim();
    if (!code || !name) {
      toast.error("Vui lòng nhập đầy đủ mã và tên đơn vị vận chuyển.");
      return;
    }

    if (editing) {
      updateMutation.mutate({
        id: editing.carrierId,
        payload: { carrierCode: code, carrierName: name, isActive },
      });
    } else {
      createMutation.mutate({ carrierCode: code, carrierName: name, isActive });
    }
  };

  const carriers = carriersQuery.data ?? [];

  return (
    <section>
      <PageHeader
        title="Quản lý đối tác vận chuyển"
        subtitle="Cấu hình danh mục đơn vị vận chuyển (GHN, GHTK, Viettel Post, SPX...) dùng khi kho tạo vận đơn."
        actions={
          <Button variant="primary" leftIcon={<Plus size={16} />} onClick={openCreateModal}>
            Thêm hãng vận chuyển
          </Button>
        }
      />

      {carriersQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : carriersQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách đối tác vận chuyển"
          message={getErrorMessage(carriersQuery.error)}
          onRetry={() => void carriersQuery.refetch()}
        />
      ) : carriers.length === 0 ? (
        <EmptyState
          icon={<Truck size={36} />}
          title="Chưa có đối tác vận chuyển"
          description="Thêm đối tác vận chuyển đầu tiên để nhân viên kho có thể tạo vận đơn."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>ID</th>
                <th>Mã hãng</th>
                <th>Tên đối tác vận chuyển</th>
                <th>Trạng thái</th>
                <th style={{ textAlign: "right" }}>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {carriers.map((c) => (
                <tr key={c.carrierId}>
                  <td className="ks-tabular">#{c.carrierId}</td>
                  <td>
                    <code style={{ fontWeight: 700 }}>{c.carrierCode}</code>
                  </td>
                  <td style={{ fontWeight: 600 }}>{c.carrierName}</td>
                  <td>
                    <StatusBadge
                      status={c.isActive ? "Active" : "Inactive"}
                      labelOverride={c.isActive ? "Đang hoạt động" : "Tạm ngưng"}
                    />
                  </td>
                  <td style={{ textAlign: "right" }}>
                    <div style={{ display: "inline-flex", gap: "8px" }}>
                      <Button
                        size="sm"
                        variant="secondary"
                        leftIcon={<Pencil size={14} />}
                        onClick={() => openEditModal(c)}
                      >
                        Sửa
                      </Button>
                      <Button
                        size="sm"
                        variant={c.isActive ? "danger" : "primary"}
                        leftIcon={<Power size={14} />}
                        loading={
                          toggleStatusMutation.isPending &&
                          toggleStatusMutation.variables?.id === c.carrierId
                        }
                        onClick={() =>
                          toggleStatusMutation.mutate({
                            id: c.carrierId,
                            nextActive: !c.isActive,
                          })
                        }
                      >
                        {c.isActive ? "Ngưng" : "Kích hoạt"}
                      </Button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <Modal
        open={modalOpen}
        title={editing ? `Cập nhật hãng #${editing.carrierId}` : "Thêm hãng vận chuyển mới"}
        onClose={() => setModalOpen(false)}
      >
        <form onSubmit={handleSubmit} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <FormField label="Mã hãng vận chuyển" required>
            <Input
              required
              maxLength={30}
              value={carrierCode}
              onChange={(e) => setCarrierCode(e.target.value)}
              placeholder="Ví dụ: GHN, GHTK, VTP, SPX"
            />
          </FormField>

          <FormField label="Tên hiển thị" required>
            <Input
              required
              maxLength={100}
              value={carrierName}
              onChange={(e) => setCarrierName(e.target.value)}
              placeholder="Ví dụ: Giao Hàng Nhanh"
            />
          </FormField>

          <label style={{ display: "inline-flex", alignItems: "center", gap: "8px", fontSize: "14px", cursor: "pointer" }}>
            <input
              type="checkbox"
              checked={isActive}
              onChange={(e) => setIsActive(e.target.checked)}
            />
            <span>Kích hoạt sử dụng ngay cho bộ phận kho</span>
          </label>

          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
            <Button type="button" variant="secondary" onClick={() => setModalOpen(false)}>
              Hủy
            </Button>
            <Button
              type="submit"
              variant="primary"
              loading={createMutation.isPending || updateMutation.isPending}
            >
              {editing ? "Lưu thay đổi" : "Tạo mới"}
            </Button>
          </div>
        </form>
      </Modal>

      {/* Bảng cấu hình cước vận chuyển theo tuyến & trọng lượng */}
      <div style={{ marginTop: "28px" }}>
        <div style={{ marginBottom: "12px" }}>
          <h2 style={{ margin: 0, fontSize: "18px" }}>Biểu phí vận chuyển nội bộ (theo tuyến &amp; trọng lượng)</h2>
          <p style={{ margin: "4px 0 0", fontSize: "13px", color: "var(--color-muted)" }}>
            Hệ thống tự động định tuyến kho sàn gần tỉnh/thành người nhận nhất và tính phí ship theo biểu phí này.
          </p>
        </div>

        {shippingRatesQuery.isLoading ? (
          <div className="ew-card" style={{ padding: "18px" }}>
            <Skeleton lines={3} height={22} gap={10} />
          </div>
        ) : shippingRatesQuery.isError ? (
          <ErrorState
            title="Không tải được biểu phí vận chuyển"
            message={getErrorMessage(shippingRatesQuery.error)}
            onRetry={() => void shippingRatesQuery.refetch()}
          />
        ) : (
          <div className="ew-card" style={{ overflowX: "auto" }}>
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã tuyến</th>
                  <th>Tên tuyến</th>
                  <th style={{ textAlign: "right" }}>Phí cơ bản</th>
                  <th style={{ textAlign: "right" }}>Khối lượng chuẩn</th>
                  <th style={{ textAlign: "right" }}>Phụ phí / kg thêm</th>
                  <th style={{ textAlign: "right" }}>Miễn phí từ</th>
                  <th>Dự kiến giao</th>
                  <th style={{ textAlign: "right" }}>Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {(shippingRatesQuery.data ?? []).map((r) => (
                  <tr key={r.shippingRateId}>
                    <td><code>{r.zoneType}</code></td>
                    <td style={{ fontWeight: 600 }}>{r.zoneName}</td>
                    <td className="ks-tabular" style={{ textAlign: "right" }}>{formatCurrency(r.baseFee)}</td>
                    <td className="ks-tabular" style={{ textAlign: "right" }}>{r.baseWeightGrams} g</td>
                    <td className="ks-tabular" style={{ textAlign: "right" }}>{formatCurrency(r.extraFeePerKg)}</td>
                    <td className="ks-tabular" style={{ textAlign: "right", color: "#059669" }}>
                      {r.freeShipThreshold !== null ? formatCurrency(r.freeShipThreshold) : "Không áp dụng"}
                    </td>
                    <td>{r.estimatedDaysMin}–{r.estimatedDaysMax} ngày</td>
                    <td style={{ textAlign: "right" }}>
                      <Button size="sm" variant="secondary" leftIcon={<Pencil size={14} />} onClick={() => openEditRate(r)}>
                        Chỉnh phí
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <Modal
        open={editingRate !== null}
        title={editingRate ? `Chỉnh biểu phí tuyến ${editingRate.zoneType}` : "Chỉnh biểu phí"}
        onClose={() => setEditingRate(null)}
      >
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (Number(rateDaysMax) < Number(rateDaysMin)) {
              toast.error("Số ngày giao tối đa phải lớn hơn hoặc bằng số ngày tối thiểu.");
              return;
            }
            updateRateMutation.mutate();
          }}
          style={{ display: "flex", flexDirection: "column", gap: "12px" }}
        >
          <FormField label="Tên hiển thị tuyến" required>
            <Input required value={rateZoneName} onChange={(e) => setRateZoneName(e.target.value)} />
          </FormField>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "12px" }}>
            <FormField label="Phí cơ bản (VNĐ)" required>
              <Input type="number" min={0} required value={rateBaseFee} onChange={(e) => setRateBaseFee(e.target.value)} />
            </FormField>
            <FormField label="Khối lượng chuẩn (gram)" required>
              <Input type="number" min={100} required value={rateBaseWeight} onChange={(e) => setRateBaseWeight(e.target.value)} />
            </FormField>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "12px" }}>
            <FormField label="Phụ phí mỗi kg thêm (VNĐ)" required>
              <Input type="number" min={0} required value={rateExtraPerKg} onChange={(e) => setRateExtraPerKg(e.target.value)} />
            </FormField>
            <FormField label="Ngưỡng miễn phí ship (để trống = tắt)">
              <Input type="number" min={0} value={rateFreeThreshold} onChange={(e) => setRateFreeThreshold(e.target.value)} />
            </FormField>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "12px" }}>
            <FormField label="Giao tối thiểu (ngày)" required>
              <Input type="number" min={1} required value={rateDaysMin} onChange={(e) => setRateDaysMin(e.target.value)} />
            </FormField>
            <FormField label="Giao tối đa (ngày)" required>
              <Input type="number" min={1} required value={rateDaysMax} onChange={(e) => setRateDaysMax(e.target.value)} />
            </FormField>
          </div>
          <label className="ew-checkbox-row">
            <input
              type="checkbox"
              checked={rateActive}
              onChange={(e) => setRateActive(e.target.checked)}
            />
            <span>Kích hoạt áp dụng biểu phí cho tuyến vận chuyển này</span>
          </label>
          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
            <Button type="button" variant="secondary" onClick={() => setEditingRate(null)}>
              Hủy
            </Button>
            <Button type="submit" variant="primary" loading={updateRateMutation.isPending}>
              Lưu biểu phí
            </Button>
          </div>
        </form>
      </Modal>
    </section>
  );
};
