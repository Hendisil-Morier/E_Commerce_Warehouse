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

  const catalogOptionsQuery = useQuery({
    queryKey: ["warehouse", "receipt-catalog-options"],
    queryFn: () => warehouseService.getReceiptCatalogOptions(),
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

  const [receiptType, setReceiptType] = useState<ReceiptType>("SellerInbound");

  const whLocations = useMemo(() => {
    const active = (locationsQuery.data ?? []).filter((l) => {
      if (!l.isActive) return false;
      if (
        receiptType === "SellerInbound" &&
        (l.storageType === "Returns" || l.storageType === "Damaged")
      ) {
        return false;
      }
      return true;
    });
    // Ưu tiên hiển thị kệ bán được (IsSellable = true) trước để tránh nhập nhầm vào khu Inbound chưa bán được
    return [...active].sort((a, b) => Number(b.isSellable) - Number(a.isSellable));
  }, [locationsQuery.data, receiptType]);

  // Danh mục đầy đủ mọi biến thể & seller (bao gồm cả sản phẩm mới tạo chưa có tồn kho)
  const allVariantOptions = useMemo(
    () => catalogOptionsQuery.data ?? [],
    [catalogOptionsQuery.data]
  );

  const sellerOptions = useMemo(() => {
    const map = new Map<number, { sellerId: number; name: string }>();
    for (const v of allVariantOptions) {
      if (!map.has(v.sellerId)) {
        map.set(v.sellerId, {
          sellerId: v.sellerId,
          name: `${v.shopName} (${v.sellerBusinessName})`,
        });
      }
    }
    return Array.from(map.values());
  }, [allVariantOptions]);

  const [selectedSenderSellerId, setSelectedSenderSellerId] = useState<number>(0);
  const [manualSellerInput, setManualSellerInput] = useState(false);
  const [manualVariantKeys, setManualVariantKeys] = useState<Record<string, boolean>>({});
  const senderSellerId =
    !manualSellerInput &&
    sellerOptions.length > 0 &&
    !sellerOptions.some((s) => s.sellerId === selectedSenderSellerId)
      ? sellerOptions[0].sellerId
      : selectedSenderSellerId || 1;
  const setSenderSellerId = setSelectedSenderSellerId;

  const variantOptions = useMemo(() => {
    if (receiptType !== "SellerInbound" || manualSellerInput) {
      return allVariantOptions;
    }
    const bySeller = allVariantOptions.filter((v) => v.sellerId === senderSellerId);
    return bySeller.length > 0 ? bySeller : allVariantOptions;
  }, [allVariantOptions, receiptType, manualSellerInput, senderSellerId]);

  const [note, setNote] = useState("");
  const [scanError, setScanError] = useState<string | null>(null);
  const [customLines, setCustomLines] = useState<DraftLine[] | null>(null);

  const lines = useMemo<DraftLine[]>(() => {
    const validLocIds = new Set(whLocations.map((l) => l.locationId));
    const fallbackLocationId =
      whLocations.find((l) => l.isSellable)?.locationId ?? whLocations[0]?.locationId ?? 0;
    const validVariantIds = new Set(variantOptions.map((v) => v.variantId));
    const fallbackVariantId = variantOptions[0]?.variantId ?? 0;

    if (customLines === null) {
      if (variantOptions.length === 0 || whLocations.length === 0) {
        return [];
      }
      return [
        {
          key: "line-1",
          variantId: fallbackVariantId,
          locationId: fallbackLocationId,
          quantity: 10,
          unitCost: "",
        },
      ];
    }

    return customLines.map((l) => ({
      ...l,
      variantId:
        manualVariantKeys[l.key] ||
        validVariantIds.size === 0 ||
        validVariantIds.has(l.variantId)
          ? l.variantId
          : fallbackVariantId,
      locationId:
        whLocations.length === 0 || validLocIds.has(l.locationId)
          ? l.locationId
          : fallbackLocationId,
    }));
  }, [customLines, variantOptions, whLocations, manualVariantKeys]);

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
    const matched = allVariantOptions.find(
      (v) =>
        v.sku.toLowerCase() === q ||
        (v.barcode && v.barcode.toLowerCase() === q)
    );
    if (!matched) {
      setScanError(`Không tìm thấy biến thể khớp mã SKU / Barcode "${code.trim()}".`);
      return;
    }

    if (receiptType === "SellerInbound" && matched.sellerId !== senderSellerId) {
      setManualSellerInput(false);
      setSenderSellerId(matched.sellerId);
      setCustomLines([
        {
          key: `line-${Date.now()}`,
          variantId: matched.variantId,
          locationId:
            whLocations.find((l) => l.isSellable)?.locationId ?? whLocations[0]?.locationId ?? 0,
          quantity: 1,
          unitCost: "",
        },
      ]);
      setScanError(null);
      toast.success(
        `Đã chuyển nguồn Seller sang "${matched.shopName}" và thêm SKU ${matched.sku}.`
      );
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
          locationId:
            whLocations.find((l) => l.isSellable)?.locationId ?? whLocations[0]?.locationId ?? 0,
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
        locationId:
          whLocations.find((l) => l.isSellable)?.locationId ?? whLocations[0]?.locationId ?? 0,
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
                      {manualSellerInput ? "Chọn từ danh sách Seller" : "Nhập tay Seller ID"}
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
                                label: `${v.sku} — ${v.productName} (${v.variantName}) · Tồn: ${v.availableQuantity}`,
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
                                ? "Chọn từ danh sách SKU"
                                : "Nhập tay Variant ID"}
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
                            label: `${loc.locationCode} (${loc.storageType}${loc.isSellable ? " · Bán được" : " · Chưa bán được"})`,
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
