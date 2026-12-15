import React, { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Flame, Plus, Power, Tag, Trash2 } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import { useToast } from "@/hooks/useToast";
import {
  promotionService,
  type DiscountType,
} from "@/services/promotion.service";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

function toLocalDateTimeInput(d: Date): string {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export const AdminPromotionsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [tab, setTab] = useState<"vouchers" | "flashsales">("vouchers");

  // Voucher Modal
  const [voucherModalOpen, setVoucherModalOpen] = useState(false);
  const now = new Date();
  const nextWeek = new Date(now.getTime() + 7 * 86400_000);
  const [vCode, setVCode] = useState("");
  const [vTitle, setVTitle] = useState("");
  const [vType, setVType] = useState<DiscountType>("FixedAmount");
  const [vValue, setVValue] = useState("30000");
  const [vMaxDisc, setVMaxDisc] = useState("");
  const [vMinOrder, setVMinOrder] = useState("200000");
  const [vLimit, setVLimit] = useState("200");
  const [vPerUser, setVPerUser] = useState("1");
  const [vStart, setVStart] = useState(toLocalDateTimeInput(now));
  const [vEnd, setVEnd] = useState(toLocalDateTimeInput(nextWeek));

  // Flash Sale Modal
  const [fsModalOpen, setFsModalOpen] = useState(false);
  const [fsTitle, setFsTitle] = useState("");
  const [fsDesc, setFsDesc] = useState("");
  const [fsStart, setFsStart] = useState(toLocalDateTimeInput(now));
  const [fsEnd, setFsEnd] = useState(toLocalDateTimeInput(new Date(now.getTime() + 4 * 3600_000)));
  const [fsItems, setFsItems] = useState<
    Array<{ variantId: string; salePrice: string; quantityLimit: string; maxPerCustomer: string }>
  >([{ variantId: "", salePrice: "", quantityLimit: "20", maxPerCustomer: "2" }]);

  const vouchersQuery = useQuery({
    queryKey: ["admin", "vouchers"],
    queryFn: () => promotionService.getAdminVouchers(),
  });

  const flashSalesQuery = useQuery({
    queryKey: ["admin", "flash-sales"],
    queryFn: () => promotionService.getAdminFlashSales(),
  });

  const createVoucherMutation = useMutation({
    mutationFn: () =>
      promotionService.createAdminVoucher({
        code: vCode.trim().toUpperCase(),
        title: vTitle.trim(),
        discountType: vType,
        discountValue: Number(vValue),
        maxDiscountAmount: vType === "Percentage" && vMaxDisc.trim() ? Number(vMaxDisc) : null,
        minOrderAmount: Number(vMinOrder || 0),
        usageLimit: Number(vLimit),
        perUserLimit: Number(vPerUser),
        startTime: new Date(vStart).toISOString(),
        endTime: new Date(vEnd).toISOString(),
      }),
    onSuccess: async (created) => {
      await queryClient.invalidateQueries({ queryKey: ["admin", "vouchers"] });
      toast.success(`Đã tạo mã giảm giá sàn ${created.code}.`);
      setVoucherModalOpen(false);
      setVCode("");
      setVTitle("");
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const toggleVoucherMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: number; isActive: boolean }) =>
      promotionService.setAdminVoucherStatus(id, isActive),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ["admin", "vouchers"] });
      toast.success("Đã cập nhật trạng thái voucher.");
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const createFlashSaleMutation = useMutation({
    mutationFn: () =>
      promotionService.createAdminFlashSale({
        title: fsTitle.trim(),
        description: fsDesc.trim() || undefined,
        startTime: new Date(fsStart).toISOString(),
        endTime: new Date(fsEnd).toISOString(),
        items: fsItems.map((i) => ({
          variantId: Number(i.variantId),
          salePrice: Number(i.salePrice),
          quantityLimit: Number(i.quantityLimit),
          maxPerCustomer: Number(i.maxPerCustomer),
        })),
      }),
    onSuccess: async (created) => {
      await queryClient.invalidateQueries({ queryKey: ["admin", "flash-sales"] });
      toast.success(`Đã tạo chương trình Flash Sale "${created.title}".`);
      setFsModalOpen(false);
      setFsTitle("");
      setFsDesc("");
      setFsItems([{ variantId: "", salePrice: "", quantityLimit: "20", maxPerCustomer: "2" }]);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const toggleFlashSaleMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: number; isActive: boolean }) =>
      promotionService.setAdminFlashSaleStatus(id, isActive),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ["admin", "flash-sales"] });
      toast.success("Đã cập nhật trạng thái Flash Sale.");
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const vouchers = vouchersQuery.data ?? [];
  const flashSales = flashSalesQuery.data ?? [];

  return (
    <section>
      <PageHeader
        title="Khuyến mãi: Voucher & Flash Sale"
        subtitle="Quản lý mã giảm giá toàn sàn (chi phí sàn chịu, không trừ đối soát Seller) và các khung giờ Flash Sale giới hạn suất mua."
        actions={
          tab === "vouchers" ? (
            <Button variant="primary" leftIcon={<Plus size={16} />} onClick={() => setVoucherModalOpen(true)}>
              Tạo mã giảm giá sàn
            </Button>
          ) : (
            <Button variant="primary" leftIcon={<Plus size={16} />} onClick={() => setFsModalOpen(true)}>
              Tạo Flash Sale
            </Button>
          )
        }
      />

      <div className="ew-tabs-bar" role="tablist" style={{ marginBottom: "16px" }}>
        <button
          type="button"
          role="tab"
          aria-selected={tab === "vouchers"}
          className={`ew-tab-btn ${tab === "vouchers" ? "ew-tab-btn--active" : ""}`}
          onClick={() => setTab("vouchers")}
        >
          <Tag size={15} />
          <span>Voucher ({vouchers.length})</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={tab === "flashsales"}
          className={`ew-tab-btn ${tab === "flashsales" ? "ew-tab-btn--active" : ""}`}
          onClick={() => setTab("flashsales")}
        >
          <Flame size={15} />
          <span>Flash Sale ({flashSales.length})</span>
        </button>
      </div>

      {tab === "vouchers" ? (
        vouchersQuery.isLoading ? (
          <div className="ew-card" style={{ padding: "20px" }}>
            <Skeleton lines={5} height={24} gap={12} />
          </div>
        ) : vouchersQuery.isError ? (
          <ErrorState
            title="Không tải được danh sách voucher"
            message={getErrorMessage(vouchersQuery.error)}
            onRetry={() => void vouchersQuery.refetch()}
          />
        ) : vouchers.length === 0 ? (
          <EmptyState
            icon={<Tag size={36} />}
            title="Chưa có mã giảm giá nào"
            description="Tạo mã giảm giá toàn sàn để kích cầu mua sắm."
          />
        ) : (
          <div className="ew-card" style={{ overflowX: "auto" }}>
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Mã &amp; Tiêu đề</th>
                  <th>Phạm vi</th>
                  <th>Mức giảm</th>
                  <th style={{ textAlign: "right" }}>Đơn tối thiểu</th>
                  <th style={{ textAlign: "right" }}>Đã dùng / Giới hạn</th>
                  <th>Hiệu lực</th>
                  <th>Trạng thái</th>
                  <th style={{ textAlign: "right" }}>Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {vouchers.map((v) => (
                  <tr key={v.voucherId}>
                    <td>
                      <code style={{ fontWeight: 700, fontSize: "13px" }}>{v.code}</code>
                      <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>{v.title}</div>
                    </td>
                    <td>
                      <StatusBadge
                        status={v.scope === "Platform" ? "Platform" : "Seller"}
                        labelOverride={v.scope === "Platform" ? "Toàn sàn" : (v.shopName ?? "Shop")}
                      />
                    </td>
                    <td className="ks-tabular" style={{ fontWeight: 600 }}>
                      {v.discountType === "Percentage"
                        ? `${v.discountValue}%${v.maxDiscountAmount ? ` (tối đa ${formatCurrency(v.maxDiscountAmount)})` : ""}`
                        : formatCurrency(v.discountValue)}
                    </td>
                    <td className="ks-tabular" style={{ textAlign: "right" }}>{formatCurrency(v.minOrderAmount)}</td>
                    <td className="ks-tabular" style={{ textAlign: "right" }}>
                      {v.usedCount} / {v.usageLimit}
                    </td>
                    <td style={{ fontSize: "12px", whiteSpace: "nowrap" }}>
                      {formatDate(v.startTime)} → {formatDate(v.endTime)}
                    </td>
                    <td>
                      <StatusBadge status={v.isActive ? "Active" : "Inactive"} labelOverride={v.isActive ? "Đang bật" : "Tạm tắt"} />
                    </td>
                    <td style={{ textAlign: "right" }}>
                      <Button
                        size="sm"
                        variant={v.isActive ? "danger" : "primary"}
                        leftIcon={<Power size={14} />}
                        disabled={toggleVoucherMutation.isPending}
                        onClick={() => toggleVoucherMutation.mutate({ id: v.voucherId, isActive: !v.isActive })}
                      >
                        {v.isActive ? "Tắt" : "Bật"}
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )
      ) : flashSalesQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : flashSalesQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách Flash Sale"
          message={getErrorMessage(flashSalesQuery.error)}
          onRetry={() => void flashSalesQuery.refetch()}
        />
      ) : flashSales.length === 0 ? (
        <EmptyState
          icon={<Flame size={36} />}
          title="Chưa có chương trình Flash Sale"
          description="Tạo chiến dịch Flash Sale theo khung giờ với giới hạn số suất mua nguyên tử."
        />
      ) : (
        <div style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          {flashSales.map((fs) => (
            <div key={fs.flashSaleId} className="ew-card" style={{ padding: "18px 20px" }}>
              <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", flexWrap: "wrap", gap: "10px", marginBottom: "12px" }}>
                <div>
                  <div style={{ display: "flex", alignItems: "center", gap: "8px" }}>
                    <strong style={{ fontSize: "16px" }}>{fs.title}</strong>
                    <StatusBadge
                      status={fs.liveStatus === "Live" ? "Active" : fs.liveStatus === "Upcoming" ? "Pending" : "Inactive"}
                      labelOverride={fs.liveStatus === "Live" ? "Đang diễn ra" : fs.liveStatus === "Upcoming" ? "Sắp mở" : "Đã kết thúc"}
                    />
                  </div>
                  <div style={{ fontSize: "12px", color: "var(--color-muted)", marginTop: "2px" }}>
                    {formatDate(fs.startTime)} → {formatDate(fs.endTime)}
                    {fs.description ? ` · ${fs.description}` : ""}
                  </div>
                </div>
                <Button
                  size="sm"
                  variant={fs.isActive ? "danger" : "primary"}
                  leftIcon={<Power size={14} />}
                  disabled={toggleFlashSaleMutation.isPending}
                  onClick={() => toggleFlashSaleMutation.mutate({ id: fs.flashSaleId, isActive: !fs.isActive })}
                >
                  {fs.isActive ? "Tạm tắt" : "Kích hoạt"}
                </Button>
              </div>

              <div style={{ overflowX: "auto" }}>
                <table className="ew-table">
                  <thead>
                    <tr>
                      <th>Biến thể / Sản phẩm</th>
                      <th style={{ textAlign: "right" }}>Giá gốc</th>
                      <th style={{ textAlign: "right" }}>Giá Flash Sale</th>
                      <th style={{ textAlign: "right" }}>Đã bán / Suất</th>
                      <th style={{ textAlign: "right" }}>Tối đa / khách</th>
                    </tr>
                  </thead>
                  <tbody>
                    {fs.items.map((item) => (
                      <tr key={item.flashSaleItemId}>
                        <td>
                          <div style={{ fontWeight: 600 }}>{item.productName} ({item.variantName})</div>
                          <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>Variant #{item.variantId} · SKU: {item.sku}</div>
                        </td>
                        <td className="ks-tabular" style={{ textAlign: "right", textDecoration: "line-through", color: "var(--color-muted)" }}>
                          {formatCurrency(item.originalPrice)}
                        </td>
                        <td className="ks-tabular" style={{ textAlign: "right", fontWeight: 700, color: "#dc2626" }}>
                          {formatCurrency(item.salePrice)}
                        </td>
                        <td className="ks-tabular" style={{ textAlign: "right" }}>
                          {item.soldQuantity} / {item.quantityLimit}
                        </td>
                        <td className="ks-tabular" style={{ textAlign: "right" }}>{item.maxPerCustomer}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          ))}
        </div>
      )}

      {/* Modal tạo Voucher Sàn */}
      <Modal open={voucherModalOpen} title="Tạo mã giảm giá toàn sàn" onClose={() => setVoucherModalOpen(false)}>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (vType === "Percentage" && Number(vValue) > 100) {
              toast.error("Phần trăm giảm giá không được vượt quá 100%.");
              return;
            }
            if (vStart && vEnd && new Date(vEnd) <= new Date(vStart)) {
              toast.error("Thời điểm kết thúc phải sau thời điểm bắt đầu.");
              return;
            }
            createVoucherMutation.mutate();
          }}
          style={{ display: "flex", flexDirection: "column", gap: "12px" }}
        >
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1.5fr", gap: "10px" }}>
            <FormField label="Mã Voucher" required>
              <Input required value={vCode} onChange={(e) => setVCode(e.target.value)} placeholder="VD: SAN30K" />
            </FormField>
            <FormField label="Tiêu đề hiển thị" required>
              <Input required value={vTitle} onChange={(e) => setVTitle(e.target.value)} placeholder="Giảm 30K đơn từ 200K" />
            </FormField>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Loại giảm giá" required>
              <Select
                value={vType}
                onChange={(e) => setVType(e.target.value as DiscountType)}
                options={[
                  { value: "FixedAmount", label: "Giảm cố định (VNĐ)" },
                  { value: "Percentage", label: "Giảm theo %" },
                ]}
              />
            </FormField>
            <FormField label={vType === "Percentage" ? "Phần trăm giảm (%)" : "Số tiền giảm (VNĐ)"} required>
              <Input type="number" min={1} required value={vValue} onChange={(e) => setVValue(e.target.value)} />
            </FormField>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Đơn tối thiểu (VNĐ)" required>
              <Input type="number" min={0} required value={vMinOrder} onChange={(e) => setVMinOrder(e.target.value)} />
            </FormField>
            {vType === "Percentage" ? (
              <FormField label="Giảm tối đa (VNĐ)">
                <Input type="number" min={0} value={vMaxDisc} onChange={(e) => setVMaxDisc(e.target.value)} placeholder="Để trống nếu không giới hạn" />
              </FormField>
            ) : (
              <FormField label="Giới hạn mỗi khách" required>
                <Input type="number" min={1} required value={vPerUser} onChange={(e) => setVPerUser(e.target.value)} />
              </FormField>
            )}
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Tổng lượt sử dụng" required>
              <Input type="number" min={1} required value={vLimit} onChange={(e) => setVLimit(e.target.value)} />
            </FormField>
            {vType === "Percentage" && (
              <FormField label="Giới hạn mỗi khách" required>
                <Input type="number" min={1} required value={vPerUser} onChange={(e) => setVPerUser(e.target.value)} />
              </FormField>
            )}
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Bắt đầu" required>
              <Input type="datetime-local" required value={vStart} onChange={(e) => setVStart(e.target.value)} />
            </FormField>
            <FormField label="Kết thúc" required>
              <Input type="datetime-local" required value={vEnd} onChange={(e) => setVEnd(e.target.value)} />
            </FormField>
          </div>
          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
            <Button type="button" variant="secondary" onClick={() => setVoucherModalOpen(false)}>Hủy</Button>
            <Button type="submit" variant="primary" loading={createVoucherMutation.isPending}>Tạo Voucher</Button>
          </div>
        </form>
      </Modal>

      {/* Modal tạo Flash Sale */}
      <Modal open={fsModalOpen} title="Tạo chương trình Flash Sale" size="lg" onClose={() => setFsModalOpen(false)}>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (fsStart && fsEnd && new Date(fsEnd) <= new Date(fsStart)) {
              toast.error("Giờ kết thúc Flash Sale phải sau giờ bắt đầu.");
              return;
            }
            const invalidQuota = fsItems.some(
              (item) => Number(item.maxPerCustomer) > Number(item.quantityLimit)
            );
            if (invalidQuota) {
              toast.error("Giới hạn mỗi khách không được vượt quá tổng số lượng Flash Sale.");
              return;
            }
            createFlashSaleMutation.mutate();
          }}
          style={{ display: "flex", flexDirection: "column", gap: "12px" }}
        >
          <FormField label="Tên chương trình" required>
            <Input required value={fsTitle} onChange={(e) => setFsTitle(e.target.value)} placeholder="VD: Flash Sale Siêu Tốc 12H" />
          </FormField>
          <FormField label="Mô tả">
            <Textarea rows={2} value={fsDesc} onChange={(e) => setFsDesc(e.target.value)} />
          </FormField>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Giờ bắt đầu" required>
              <Input type="datetime-local" required value={fsStart} onChange={(e) => setFsStart(e.target.value)} />
            </FormField>
            <FormField label="Giờ kết thúc" required>
              <Input type="datetime-local" required value={fsEnd} onChange={(e) => setFsEnd(e.target.value)} />
            </FormField>
          </div>

          <div>
            <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: "8px" }}>
              <strong style={{ fontSize: "14px" }}>Sản phẩm / Biến thể tham gia (nhập VariantId)</strong>
              <Button
                type="button"
                size="sm"
                variant="secondary"
                leftIcon={<Plus size={14} />}
                onClick={() =>
                  setFsItems((prev) => [
                    ...prev,
                    { variantId: "", salePrice: "", quantityLimit: "20", maxPerCustomer: "2" },
                  ])
                }
              >
                Thêm biến thể
              </Button>
            </div>

            {fsItems.map((row, idx) => (
              <div key={idx} style={{ display: "grid", gridTemplateColumns: "1fr 1.2fr 1fr 1fr auto", gap: "8px", marginBottom: "8px", alignItems: "center" }}>
                <Input
                  type="number"
                  min={1}
                  required
                  placeholder="Variant ID"
                  value={row.variantId}
                  onChange={(e) => setFsItems((p) => p.map((x, i) => (i === idx ? { ...x, variantId: e.target.value } : x)))}
                />
                <Input
                  type="number"
                  min={0}
                  required
                  placeholder="Giá Sale (VNĐ)"
                  value={row.salePrice}
                  onChange={(e) => setFsItems((p) => p.map((x, i) => (i === idx ? { ...x, salePrice: e.target.value } : x)))}
                />
                <Input
                  type="number"
                  min={1}
                  required
                  placeholder="Số suất"
                  value={row.quantityLimit}
                  onChange={(e) => setFsItems((p) => p.map((x, i) => (i === idx ? { ...x, quantityLimit: e.target.value } : x)))}
                />
                <Input
                  type="number"
                  min={1}
                  required
                  placeholder="Max/khách"
                  value={row.maxPerCustomer}
                  onChange={(e) => setFsItems((p) => p.map((x, i) => (i === idx ? { ...x, maxPerCustomer: e.target.value } : x)))}
                />
                <Button
                  type="button"
                  size="sm"
                  variant="danger"
                  disabled={fsItems.length === 1}
                  onClick={() => setFsItems((p) => p.filter((_, i) => i !== idx))}
                >
                  <Trash2 size={14} />
                </Button>
              </div>
            ))}
          </div>

          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
            <Button type="button" variant="secondary" onClick={() => setFsModalOpen(false)}>Hủy</Button>
            <Button type="submit" variant="primary" loading={createFlashSaleMutation.isPending}>Tạo Flash Sale</Button>
          </div>
        </form>
      </Modal>
    </section>
  );
};
