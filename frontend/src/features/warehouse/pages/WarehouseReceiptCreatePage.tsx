import React, { useMemo, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ArrowLeft, ClipboardPlus, Plus, Trash2 } from "lucide-react";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { ScanInput } from "@/components/ui/ScanInput";
import { Select } from "@/components/ui/Select";
import { Textarea } from "@/components/ui/Textarea";
import { ROUTES } from "@/constants/routes";
import { useToast } from "@/hooks/useToast";
import { warehouseService } from "@/services/warehouse.service";
import type { ReceiptType } from "@/types/operations";
import { getErrorMessage } from "@/utils/errorHandler";

interface DraftLine {
  key: string;
  variantId: number;
  locationId: number;
  quantity: number;
  unitCost: string;
}

export const WarehouseReceiptCreatePage: React.FC = () => {
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();

  const warehousesQuery = useQuery({
    queryKey: ["warehouse", "list"],
    queryFn: () => warehouseService.getWarehouses({ page: 1, pageSize: 100 }),
  });

  const inventoryRefQuery = useQuery({
    queryKey: ["warehouse", "inventory", "ref"],
    queryFn: () => warehouseService.getInventory({ page: 1, pageSize: 100 }),
  });

  const warehouses = useMemo(
    () => warehousesQuery.data?.items ?? [],
    [warehousesQuery.data]
  );
  const [selectedWarehouseId, setSelectedWarehouseId] = useState<number>(0);
  const warehouseId = selectedWarehouseId || warehouses[0]?.warehouseId || 0;
  const setWarehouseId = setSelectedWarehouseId;

  const locationsQuery = useQuery({
    queryKey: ["warehouse", "locations", warehouseId],
    queryFn: () => warehouseService.getLocations(warehouseId),
    enabled: warehouseId > 0,
  });

  const whLocations = useMemo(
    () => (locationsQuery.data ?? []).filter((l) => l.isActive),
    [locationsQuery.data]
  );

  // Xây danh mục biến thể & seller từ tồn kho thật trong MySQL
  const variantOptions = useMemo(() => {
    const map = new Map<number, { variantId: number; sku: string; productName: string; variantName: string; sellerId: number; shopName: string }>();
    for (const item of inventoryRefQuery.data?.items ?? []) {
      if (!map.has(item.variantId)) {
        map.set(item.variantId, {
          variantId: item.variantId,
          sku: item.sku,
          productName: item.productName,
          variantName: item.variantName,
          sellerId: item.sellerId,
          shopName: item.shopName,
        });
      }
    }
    return Array.from(map.values());
  }, [inventoryRefQuery.data]);

  const sellerOptions = useMemo(() => {
    const map = new Map<number, string>();
    for (const v of variantOptions) {
      if (!map.has(v.sellerId)) {
        map.set(v.sellerId, v.shopName);
      }
    }
    return Array.from(map.entries()).map(([sellerId, name]) => ({ sellerId, name }));
  }, [variantOptions]);

  const [receiptType, setReceiptType] = useState<ReceiptType>("SellerInbound");
  const [selectedSenderSellerId, setSelectedSenderSellerId] = useState<number>(1);
  const [manualSellerInput, setManualSellerInput] = useState(false);
  const [manualVariantKeys, setManualVariantKeys] = useState<Record<string, boolean>>({});
  const senderSellerId =
    !manualSellerInput && sellerOptions.length > 0 && !sellerOptions.some((s) => s.sellerId === selectedSenderSellerId)
      ? sellerOptions[0].sellerId
      : selectedSenderSellerId;
  const setSenderSellerId = setSelectedSenderSellerId;
  const [note, setNote] = useState("");
  const [scanError, setScanError] = useState<string | null>(null);
  const [customLines, setCustomLines] = useState<DraftLine[] | null>(null);

  const lines = useMemo<DraftLine[]>(() => {
    const validIds = new Set(whLocations.map((l) => l.locationId));
    const fallbackLocationId = whLocations[0]?.locationId ?? 0;

    if (customLines === null) {
      if (variantOptions.length === 0 || whLocations.length === 0) {
        return [];
      }
      return [
        {
          key: "line-1",
          variantId: variantOptions[0].variantId,
          locationId: fallbackLocationId,
          quantity: 10,
          unitCost: "",
        },
      ];
    }

    if (whLocations.length === 0) {
      return customLines;
    }

    return customLines.map((l) => ({
      ...l,
      locationId: validIds.has(l.locationId) ? l.locationId : fallbackLocationId,
    }));
  }, [customLines, variantOptions, whLocations]);

  const setLines = (updater: (prev: DraftLine[]) => DraftLine[]) => {
    setCustomLines((prev) => updater(prev ?? lines));
  };

  const createMutation = useMutation({
    mutationFn: warehouseService.createReceipt,
    onSuccess: (created) => {
      toast.success(`Đã tạo phiếu nhập Draft ${created.receiptCode}.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
      navigate(`/warehouse/receipts/${created.receiptId}`);
    },
    onError: (err) => {
      toast.error(getErrorMessage(err));
    },
  });

  const handleScanSku = (code: string) => {
    const q = code.trim().toLowerCase();
    const matched = variantOptions.find((v) => v.sku.toLowerCase() === q);
    if (!matched) {
      setScanError(`Không tìm thấy biến thể khớp mã SKU "${code.trim()}".`);
      return;
    }

    setScanError(null);
    setLines((prev) => {
      const existing = prev.find((l) => l.variantId === matched.variantId);
      if (existing) {
        return prev.map((l) =>
          l.variantId === matched.variantId ? { ...l, quantity: l.quantity + 1 } : l
        );
      }
      return [
        ...prev,
        {
          key: `line-${Date.now()}`,
          variantId: matched.variantId,
          locationId: whLocations[0]?.locationId ?? 0,
          quantity: 1,
          unitCost: "",
        },
      ];
    });
    toast.success(`Đã thêm / cộng +1 cho SKU ${matched.sku}.`);
  };

  const handleAddEmptyLine = () => {
    setLines((prev) => [
      ...prev,
      {
        key: `line-${Date.now()}`,
        variantId: variantOptions[0]?.variantId ?? 1,
        locationId: whLocations[0]?.locationId ?? 0,
        quantity: 10,
        unitCost: "",
      },
    ]);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (warehouseId <= 0) {
      toast.error("Vui lòng chọn kho nhập hàng.");
      return;
    }
    if (lines.length === 0) {
      toast.error("Phiếu nhập phải có ít nhất 1 dòng hàng.");
      return;
    }
    if (whLocations.length === 0) {
      toast.error("Kho đã chọn chưa có vị trí kệ đang hoạt động. Vui lòng tạo kệ trước.");
      return;
    }

    for (const l of lines) {
      if (l.unitCost.trim()) {
        const parsedCost = Number(l.unitCost);
        if (!Number.isFinite(parsedCost) || parsedCost < 0) {
          toast.error("Đơn giá vốn không được là số âm.");
          return;
        }
      }
    }

    createMutation.mutate({
      warehouseId,
      receiptType,
      senderSellerId: receiptType === "SellerInbound" ? senderSellerId : null,
      note: note.trim() || null,
      details: lines.map((l) => ({
        variantId: l.variantId,
        locationId: whLocations.some((loc) => loc.locationId === l.locationId)
          ? l.locationId
          : whLocations[0].locationId,
        quantity: Math.max(1, Number(l.quantity) || 1),
        unitCost: l.unitCost.trim() ? Number(l.unitCost) : null,
      })),
    });
  };

  return (
    <section>
      <Link to={ROUTES.WAREHOUSE_RECEIPTS} className="ew-back-link">
        <ArrowLeft size={15} aria-hidden="true" />
        <span>Quay lại Danh sách phiếu nhập</span>
      </Link>

      <PageHeader
        title="Tạo phiếu nhập kho mới (Draft)"
        subtitle="Chọn kho, nguồn hàng Seller, quét mã SKU và chỉ định vị trí kệ nhận. Sau khi lưu nháp, cần Quản lý kho khác xác nhận."
      />

      {warehouseId > 0 && !locationsQuery.isLoading && whLocations.length === 0 && (
        <div className="ew-notice ew-notice--warning" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">Kho đã chọn chưa có vị trí kệ đang hoạt động</div>
          <div>
            Vui lòng{" "}
            <Link
              to={`/warehouse/warehouses/${warehouseId}/locations`}
              style={{ textDecoration: "underline", fontWeight: 700 }}
            >
              khai báo vị trí kệ
            </Link>{" "}
            trước khi lưu phiếu nhập kho cho kho này.
          </div>
        </div>
      )}

      <div className="ew-card" style={{ marginBottom: "18px" }}>
        <div className="ew-card-body">
          <ScanInput
            label="Quét / nhập nhanh mã SKU để thêm hoặc cộng +1 dòng hàng"
            placeholder="Nhập mã SKU rồi nhấn Enter..."
            error={scanError}
            onScan={handleScanSku}
            autoFocus={false}
          />
        </div>
      </div>

      <form onSubmit={handleSubmit} style={{ display: "flex", flexDirection: "column", gap: "18px" }}>
        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">
              <ClipboardPlus size={17} color="var(--color-primary)" aria-hidden="true" />
              <span>Thông tin chứng từ nhập kho</span>
            </h2>
          </div>
          <div className="ew-card-body ew-form-grid-3">
            <FormField label="Kho nhập hàng" required>
              <Select
                value={String(warehouseId)}
                options={warehouses.map((w) => ({
                  value: String(w.warehouseId),
                  label: w.warehouseName,
                }))}
                onChange={(e) => setWarehouseId(Number(e.target.value))}
              />
            </FormField>

            <FormField label="Loại phiếu nhập" required>
              <Select
                value={receiptType}
                options={[
                  { value: "SellerInbound", label: "Nhập từ Người bán" },
                  { value: "Adjustment", label: "Nhập điều chỉnh" },
                ]}
                onChange={(e) => setReceiptType(e.target.value as ReceiptType)}
              />
            </FormField>

            {receiptType === "SellerInbound" && (
              <FormField label="Nguồn Seller gửi hàng" required>
                <div style={{ display: "flex", flexDirection: "column", gap: "6px" }}>
                  {sellerOptions.length > 0 && !manualSellerInput ? (
                    <Select
                      value={String(senderSellerId)}
                      options={sellerOptions.map((s) => ({
                        value: String(s.sellerId),
                        label: `Seller #${s.sellerId} — ${s.name}`,
                      }))}
                      onChange={(e) => setSenderSellerId(Number(e.target.value))}
                    />
                  ) : (
                    <Input
                      type="number"
                      min={1}
                      placeholder="Nhập Seller ID..."
                      value={String(senderSellerId)}
                      onChange={(e) => setSenderSellerId(Number(e.target.value) || 1)}
                    />
                  )}
                  {sellerOptions.length > 0 && (
                    <button
                      type="button"
                      onClick={() => setManualSellerInput((v) => !v)}
                      style={{
                        alignSelf: "flex-start",
                        border: "none",
                        background: "none",
                        padding: 0,
                        fontSize: "0.76rem",
                        color: "var(--color-primary)",
                        cursor: "pointer",
                        textDecoration: "underline",
                      }}
                    >
                      {manualSellerInput ? "Chọn từ danh sách Seller đã có hàng" : "Nhập tay Seller ID mới"}
                    </button>
                  )}
                </div>
              </FormField>
            )}

            <div style={{ gridColumn: "1 / -1" }}>
              <FormField label="Ghi chú phiếu nhập">
                <Textarea
                  rows={2}
                  placeholder="Tình trạng niêm phong, số xe giao hàng, ghi nhận tại cổng nhập..."
                  value={note}
                  onChange={(e) => setNote(e.target.value)}
                />
              </FormField>
            </div>
          </div>
        </div>

        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">Chi tiết dòng hàng nhập ({lines.length})</h2>
            <Button type="button" variant="secondary" size="sm" leftIcon={<Plus size={14} />} onClick={handleAddEmptyLine}>
              Thêm dòng hàng
            </Button>
          </div>
          <div className="ew-card-body" style={{ display: "flex", flexDirection: "column", gap: "16px" }}>
            <div className="ew-table-scroll">
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>Biến thể (SKU / Sản phẩm)</th>
                    <th style={{ width: "210px" }}>Vị trí kệ nhận</th>
                    <th style={{ width: "120px" }}>Số lượng</th>
                    <th style={{ width: "160px" }}>Đơn giá vốn (VND)</th>
                    <th style={{ width: "60px" }}></th>
                  </tr>
                </thead>
                <tbody>
                  {lines.map((line) => (
                    <tr key={line.key}>
                      <td>
                        <div style={{ display: "flex", flexDirection: "column", gap: "4px" }}>
                          {variantOptions.length > 0 && !manualVariantKeys[line.key] ? (
                            <Select
                              aria-label="Chọn biến thể"
                              value={String(line.variantId)}
                              options={variantOptions.map((v) => ({
                                value: String(v.variantId),
                                label: `${v.sku} — ${v.productName} (${v.variantName})`,
                              }))}
                              onChange={(e) =>
                                setLines((prev) =>
                                  prev.map((l) =>
                                    l.key === line.key
                                      ? { ...l, variantId: Number(e.target.value) }
                                      : l
                                  )
                                )
                              }
                            />
                          ) : (
                            <Input
                              type="number"
                              min={1}
                              placeholder="Nhập Variant ID sản phẩm mới..."
                              value={String(line.variantId)}
                              onChange={(e) =>
                                setLines((prev) =>
                                  prev.map((l) =>
                                    l.key === line.key
                                      ? { ...l, variantId: Number(e.target.value) || 1 }
                                      : l
                                  )
                                )
                              }
                            />
                          )}
                          {variantOptions.length > 0 && (
                            <button
                              type="button"
                              onClick={() =>
                                setManualVariantKeys((prev) => ({
                                  ...prev,
                                  [line.key]: !prev[line.key],
                                }))
                              }
                              style={{
                                alignSelf: "flex-start",
                                border: "none",
                                background: "none",
                                padding: 0,
                                fontSize: "0.74rem",
                                color: "var(--color-primary)",
                                cursor: "pointer",
                                textDecoration: "underline",
                              }}
                            >
                              {manualVariantKeys[line.key]
                                ? "Chọn từ SKU đã có tồn kho"
                                : "Nhập tay Variant ID (SP nhập lần đầu)"}
                            </button>
                          )}
                        </div>
                      </td>
                      <td>
                        <Select
                          aria-label="Chọn vị trí kệ nhận"
                          value={String(line.locationId)}
                          options={whLocations.map((loc) => ({
                            value: String(loc.locationId),
                            label: `${loc.locationCode} (${loc.storageType})`,
                          }))}
                          onChange={(e) =>
                            setLines((prev) =>
                              prev.map((l) =>
                                l.key === line.key
                                  ? { ...l, locationId: Number(e.target.value) }
                                  : l
                              )
                            )
                          }
                        />
                      </td>
                      <td>
                        <Input
                          type="number"
                          min={1}
                          value={String(line.quantity)}
                          onChange={(e) =>
                            setLines((prev) =>
                              prev.map((l) =>
                                l.key === line.key
                                  ? { ...l, quantity: Math.max(1, Number(e.target.value) || 1) }
                                  : l
                              )
                            )
                          }
                        />
                      </td>
                      <td>
                        <Input
                          type="number"
                          min={0}
                          placeholder="Tùy chọn"
                          value={line.unitCost}
                          onChange={(e) =>
                            setLines((prev) =>
                              prev.map((l) =>
                                l.key === line.key ? { ...l, unitCost: e.target.value } : l
                              )
                            )
                          }
                        />
                      </td>
                      <td>
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          aria-label="Xóa dòng"
                          disabled={lines.length <= 1}
                          onClick={() =>
                            setLines((prev) => prev.filter((l) => l.key !== line.key))
                          }
                        >
                          <Trash2 size={15} color="var(--color-danger)" />
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div style={{ display: "flex", justifyContent: "flex-end", gap: "10px" }}>
              <Button
                type="button"
                variant="secondary"
                onClick={() => navigate(ROUTES.WAREHOUSE_RECEIPTS)}
              >
                Hủy bỏ
              </Button>
              <Button type="submit" variant="primary" loading={createMutation.isPending}>
                Lưu phiếu nhập Nháp (Draft)
              </Button>
            </div>
          </div>
        </div>
      </form>
    </section>
  );
};
