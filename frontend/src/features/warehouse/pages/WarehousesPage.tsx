import React, { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Grid2x2, MapPin, Pencil, Plus, Power, Warehouse } from "lucide-react";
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
import { warehouseService, type WarehouseApiDto } from "@/services/warehouse.service";
import { useAuthStore } from "@/stores/authStore";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";
import { hasRole, ROLES } from "@/utils/roleUtils";

export const WarehousesPage: React.FC = () => {
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isWarehouseManager = hasRole(currentUser, ROLES.WAREHOUSE_MANAGER);

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "list"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 100 }),
  });

  const inventoryQuery = useQuery({
    queryKey: ["warehouse", "inventory", "summary"],
    queryFn: () => warehouseService.getInventory({ page: 1, pageSize: 100 }),
  });

  const [openModal, setOpenModal] = useState(false);
  const [editingWarehouse, setEditingWarehouse] = useState<WarehouseApiDto | null>(null);
  const [warehouseName, setWarehouseName] = useState("");
  const [province, setProvince] = useState("");
  const [address, setAddress] = useState("");
  const [error, setError] = useState<string | null>(null);

  const createMutation = useMutation({
    mutationFn: (payload: { warehouseName: string; address: string; province?: string }) =>
      warehouseService.createWarehouse({ ...payload, warehouseType: "Platform" }),
    onSuccess: (created) => {
      toast.success(`Đã tạo kho sàn "${created.warehouseName}".`);
      closeModal();
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => {
      setError(getErrorMessage(err));
    },
  });

  const updateMutation = useMutation({
    mutationFn: (vars: { warehouseId: number; warehouseName: string; address: string; province?: string }) =>
      warehouseService.updateWarehouse(vars.warehouseId, {
        warehouseName: vars.warehouseName,
        address: vars.address,
        province: vars.province,
      }),
    onSuccess: (updated) => {
      toast.success(`Đã cập nhật thông tin kho "${updated.warehouseName}".`);
      closeModal();
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => {
      setError(getErrorMessage(err));
    },
  });

  const toggleStatusMutation = useMutation({
    mutationFn: (vars: { warehouseId: number; isActive: boolean }) =>
      warehouseService.updateWarehouseStatus(vars.warehouseId, vars.isActive),
    onSuccess: (updated) => {
      toast.success(
        updated.isActive
          ? `Đã kích hoạt lại kho "${updated.warehouseName}".`
          : `Đã tạm ngưng kho "${updated.warehouseName}".`
      );
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const closeModal = () => {
    setOpenModal(false);
    setEditingWarehouse(null);
    setWarehouseName("");
    setProvince("");
    setAddress("");
    setError(null);
  };

  const openCreateModal = () => {
    setEditingWarehouse(null);
    setWarehouseName("");
    setProvince("");
    setAddress("");
    setError(null);
    setOpenModal(true);
  };

  const openEditModal = (wh: WarehouseApiDto) => {
    setEditingWarehouse(wh);
    setWarehouseName(wh.warehouseName);
    setProvince(wh.province ?? "");
    setAddress(wh.address);
    setError(null);
    setOpenModal(true);
  };

  const warehouses = warehousesQuery.data?.items ?? [];
  const inventory = inventoryQuery.data?.items ?? [];

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!warehouseName.trim() || !address.trim()) {
      setError("Vui lòng nhập đầy đủ tên kho và địa chỉ vận hành.");
      return;
    }
    setError(null);
    const payload = {
      warehouseName: warehouseName.trim(),
      address: address.trim(),
      province: province.trim() || undefined,
    };
    if (editingWarehouse) {
      updateMutation.mutate({ warehouseId: editingWarehouse.warehouseId, ...payload });
    } else {
      createMutation.mutate(payload);
    }
  };

  return (
    <section>
      <PageHeader
        title="Kho và vị trí"
        subtitle="Quản lý danh sách kho sàn trên hệ thống và truy cập sơ đồ vị trí kệ của từng kho."
        actions={
          isWarehouseManager ? (
            <Button variant="primary" leftIcon={<Plus size={16} />} onClick={openCreateModal}>
              Tạo kho sàn mới
            </Button>
          ) : undefined
        }
      />

      {warehousesQuery.isLoading ? (
        <div className="ew-card">
          <div className="ew-card-body">
            <Skeleton lines={5} height={24} />
          </div>
        </div>
      ) : warehousesQuery.isError ? (
        <div className="ew-card">
          <ErrorState
            message={getErrorMessage(warehousesQuery.error)}
            onRetry={() => warehousesQuery.refetch()}
          />
        </div>
      ) : warehouses.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<Warehouse size={28} />}
            title="Chưa có kho hàng nào"
            description="Tạo kho sàn đầu tiên để khai báo các vị trí kệ lưu trữ."
            action={
              <Button variant="primary" onClick={openCreateModal}>
                Tạo kho sàn mới
              </Button>
            }
          />
        </div>
      ) : (
        <div className="ew-hub-grid">
          {warehouses.map((wh) => {
            const whUnits = inventory
              .filter((inv) => inv.warehouseId === wh.warehouseId)
              .reduce((sum, inv) => sum + inv.quantityOnHand, 0);

            return (
              <article
                key={wh.warehouseId}
                className="ew-card"
                style={{ display: "flex", flexDirection: "column" }}
              >
                <div className="ew-card-head">
                  <div style={{ display: "flex", alignItems: "center", gap: "8px" }}>
                    <Warehouse size={18} color="var(--color-primary)" aria-hidden="true" />
                    <span className="ks-tabular" style={{ fontWeight: 800, color: "var(--color-dark)" }}>
                      Kho #{wh.warehouseId}
                    </span>
                  </div>
                  <div style={{ display: "flex", gap: "6px", alignItems: "center" }}>
                    <StatusBadge status={wh.warehouseType} />
                    <StatusBadge status={wh.isActive ? "Active" : "Inactive"} />
                  </div>
                </div>

                <div
                  className="ew-card-body"
                  style={{ display: "flex", flexDirection: "column", gap: "14px", flex: 1 }}
                >
                  <div>
                    <h2 style={{ fontSize: "1.05rem", fontWeight: 800, color: "var(--color-dark)" }}>
                      {wh.warehouseName}
                    </h2>
                    <div
                      style={{
                        display: "flex",
                        alignItems: "flex-start",
                        gap: "6px",
                        marginTop: "6px",
                        fontSize: "0.84rem",
                        color: "var(--color-muted)",
                      }}
                    >
                      <MapPin size={14} style={{ flexShrink: 0, marginTop: "3px" }} aria-hidden="true" />
                      <span>
                        {wh.address}
                        {wh.province ? ` (${wh.province})` : ""}
                      </span>
                    </div>
                  </div>

                  <div className="ew-info-list ks-tabular">
                    <div className="ew-info-row">
                      <span className="ew-info-key">Tổng vị trí kệ</span>
                      <span className="ew-info-val">{wh.locationCount} vị trí</span>
                    </div>
                    <div className="ew-info-row">
                      <span className="ew-info-key">Tổng tồn thực</span>
                      <span className="ew-info-val">{whUnits} SP</span>
                    </div>
                    <div className="ew-info-row">
                      <span className="ew-info-key">Ngày khởi tạo</span>
                      <span className="ew-info-val">{formatDate(wh.createdAt, { includeTime: false })}</span>
                    </div>
                  </div>

                  <div
                    style={{
                      marginTop: "auto",
                      paddingTop: "10px",
                      display: "grid",
                      gridTemplateColumns: "1fr 1fr",
                      gap: "8px",
                    }}
                  >
                    <Button
                      variant="secondary"
                      size="sm"
                      onClick={() => navigate(`/warehouse/warehouses/${wh.warehouseId}/locations`)}
                    >
                      Danh sách vị trí
                    </Button>
                    <Button
                      variant="primary"
                      size="sm"
                      leftIcon={<Grid2x2 size={14} />}
                      onClick={() =>
                        navigate(`/warehouse/warehouses/${wh.warehouseId}/locations?view=map`)
                      }
                    >
                      Sơ đồ 2D
                    </Button>
                    {isWarehouseManager && (
                      <>
                        <Button
                          variant="secondary"
                          size="sm"
                          leftIcon={<Pencil size={13} />}
                          onClick={() => openEditModal(wh)}
                        >
                          Sửa thông tin
                        </Button>
                        <Button
                          variant={wh.isActive ? "danger" : "secondary"}
                          size="sm"
                          leftIcon={<Power size={13} />}
                          disabled={toggleStatusMutation.isPending}
                          onClick={() =>
                            toggleStatusMutation.mutate({
                              warehouseId: wh.warehouseId,
                              isActive: !wh.isActive,
                            })
                          }
                        >
                          {wh.isActive ? "Tạm ngưng" : "Kích hoạt"}
                        </Button>
                      </>
                    )}
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}

      <Modal
        open={openModal}
        onClose={closeModal}
        title={editingWarehouse ? `Cập nhật kho #${editingWarehouse.warehouseId}` : "Khai báo kho sàn mới"}
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={closeModal}>
              Hủy
            </Button>
            <Button
              variant="primary"
              loading={createMutation.isPending || updateMutation.isPending}
              onClick={handleSubmit}
            >
              {editingWarehouse ? "Lưu thay đổi" : "Lưu kho mới"}
            </Button>
          </>
        }
      >
        <form onSubmit={handleSubmit} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          {!editingWarehouse && (
            <div className="ew-notice ew-notice--info">
              Kho sàn dùng để lưu trữ và điều phối chung hàng hóa của các gian hàng trên hệ thống.
            </div>
          )}

          <FormField label="Tên kho hàng" required>
            <Input
              placeholder="VD: Kho sàn Đà Nẵng"
              value={warehouseName}
              onChange={(e) => setWarehouseName(e.target.value)}
            />
          </FormField>

          <FormField label="Tỉnh / Thành phố (dùng tính phí vận chuyển theo vùng)">
            <Input
              placeholder="VD: Hà Nội, TP. Hồ Chí Minh, Đà Nẵng..."
              value={province}
              onChange={(e) => setProvince(e.target.value)}
            />
          </FormField>

          <FormField label="Địa chỉ vận hành" required>
            <Input
              placeholder="Số nhà, Khu công nghiệp, Quận/Huyện, Tỉnh/Thành phố..."
              value={address}
              onChange={(e) => setAddress(e.target.value)}
            />
          </FormField>

          {error && <p className="ew-field__error">{error}</p>}
        </form>
      </Modal>
    </section>
  );
};
