import React, { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Grid2x2, MapPin, Plus, Warehouse } from "lucide-react";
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
import { warehouseService } from "@/services/warehouse.service";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

export const WarehousesPage: React.FC = () => {
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "list"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 100 }),
  });

  const inventoryQuery = useQuery({
    queryKey: ["warehouse", "inventory", "summary"],
    queryFn: () => warehouseService.getInventory({ page: 1, pageSize: 100 }),
  });

  const createMutation = useMutation({
    mutationFn: (payload: { warehouseName: string; address: string }) =>
      warehouseService.createWarehouse({ ...payload, warehouseType: "Platform" }),
    onSuccess: (created) => {
      toast.success(`Đã tạo kho sàn "${created.warehouseName}".`);
      setWarehouseName("");
      setAddress("");
      setError(null);
      setOpenCreate(false);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
    },
    onError: (err) => {
      setError(getErrorMessage(err));
    },
  });

  const [openCreate, setOpenCreate] = useState(false);
  const [warehouseName, setWarehouseName] = useState("");
  const [address, setAddress] = useState("");
  const [error, setError] = useState<string | null>(null);

  const warehouses = warehousesQuery.data?.items ?? [];
  const inventory = inventoryQuery.data?.items ?? [];

  const handleCreate = (e: React.FormEvent) => {
    e.preventDefault();
    if (!warehouseName.trim() || !address.trim()) {
      setError("Vui lòng nhập đầy đủ tên kho và địa chỉ vận hành.");
      return;
    }
    setError(null);
    createMutation.mutate({
      warehouseName: warehouseName.trim(),
      address: address.trim(),
    });
  };

  return (
    <section>
      <PageHeader
        title="Kho và vị trí"
        subtitle="Quản lý danh sách kho sàn (Platform) trên hệ thống và truy cập sơ đồ vị trí kệ 7 phân khu của từng kho."
        actions={
          <Button variant="primary" leftIcon={<Plus size={16} />} onClick={() => setOpenCreate(true)}>
            Tạo kho sàn mới
          </Button>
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
              <Button variant="primary" onClick={() => setOpenCreate(true)}>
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
                      <span>{wh.address}</span>
                    </div>
                  </div>

                  <div className="ew-info-list ks-tabular">
                    <div className="ew-info-row">
                      <span className="ew-info-key">Tổng vị trí kệ</span>
                      <span className="ew-info-val">{wh.locationCount} vị trí</span>
                    </div>
                    <div className="ew-info-row">
                      <span className="ew-info-key">Tổng tồn thực (OnHand)</span>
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
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}

      <Modal
        open={openCreate}
        onClose={() => setOpenCreate(false)}
        title="Khai báo kho sàn mới (Warehouses)"
        size="sm"
        footer={
          <>
            <Button variant="secondary" onClick={() => setOpenCreate(false)}>
              Hủy
            </Button>
            <Button variant="primary" loading={createMutation.isPending} onClick={handleCreate}>
              Lưu kho mới
            </Button>
          </>
        }
      >
        <form onSubmit={handleCreate} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <div className="ew-notice ew-notice--info">
            Phạm vi MVP chỉ khởi tạo <strong>Kho sàn (Platform)</strong> — lưu trữ chung hàng hóa của nhiều người bán (<code>OwnerSellerId = NULL</code>).
          </div>

          <FormField label="Tên kho hàng (WarehouseName)" required>
            <Input
              placeholder="VD: Kho sàn Đà Nẵng"
              value={warehouseName}
              onChange={(e) => setWarehouseName(e.target.value)}
            />
          </FormField>

          <FormField label="Địa chỉ vận hành (Address)" required>
            <Input
              placeholder="Khu công nghiệp, Quận/Huyện, Tỉnh/Thành phố..."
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
