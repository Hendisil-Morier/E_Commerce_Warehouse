import React, { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Plus, Power, Tag } from "lucide-react";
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
import { useSellerShopsQuery } from "@/features/seller/hooks/useSellerCatalog";
import { useToast } from "@/hooks/useToast";
import { promotionService, type DiscountType } from "@/services/promotion.service";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency, formatDate } from "@/utils/formatters";

function toLocalDateTimeInput(d: Date): string {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export const SellerVouchersPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const shopsQuery = useSellerShopsQuery();
  const vouchersQuery = useQuery({
    queryKey: ["seller", "vouchers"],
    queryFn: () => promotionService.getSellerVouchers(),
  });

  const now = new Date();
  const nextWeek = new Date(now.getTime() + 7 * 86400_000);
  const [modalOpen, setModalOpen] = useState(false);
  const [shopId, setShopId] = useState("");
  const [code, setCode] = useState("");
  const [title, setTitle] = useState("");
  const [discountType, setDiscountType] = useState<DiscountType>("FixedAmount");
  const [discountValue, setDiscountValue] = useState("20000");
  const [maxDiscount, setMaxDiscount] = useState("");
  const [minOrder, setMinOrder] = useState("150000");
  const [usageLimit, setUsageLimit] = useState("100");
  const [perUserLimit, setPerUserLimit] = useState("1");
  const [startTime, setStartTime] = useState(toLocalDateTimeInput(now));
  const [endTime, setEndTime] = useState(toLocalDateTimeInput(nextWeek));

  const createMutation = useMutation({
    mutationFn: () =>
      promotionService.createSellerVoucher({
        shopId: Number(shopId),
        code: code.trim().toUpperCase(),
        title: title.trim(),
        discountType,
        discountValue: Number(discountValue),
        maxDiscountAmount: discountType === "Percentage" && maxDiscount.trim() ? Number(maxDiscount) : null,
        minOrderAmount: Number(minOrder || 0),
        usageLimit: Number(usageLimit),
        perUserLimit: Number(perUserLimit),
        startTime: new Date(startTime).toISOString(),
        endTime: new Date(endTime).toISOString(),
      }),
    onSuccess: async (created) => {
      await queryClient.invalidateQueries({ queryKey: ["seller", "vouchers"] });
      toast.success(`Đã tạo mã giảm giá gian hàng ${created.code}.`);
      setModalOpen(false);
      setCode("");
      setTitle("");
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const toggleMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: number; isActive: boolean }) =>
      promotionService.setSellerVoucherStatus(id, isActive),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ["seller", "vouchers"] });
      toast.success("Đã cập nhật trạng thái mã giảm giá.");
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const shops = shopsQuery.data ?? [];
  const vouchers = vouchersQuery.data ?? [];

  return (
    <section>
      <PageHeader
        title="Mã giảm giá của Gian hàng"
        subtitle="Tạo voucher riêng cho khách mua sản phẩm tại Shop (chi phí mã Shop sẽ được khấu trừ trực tiếp khi quyết toán doanh thu)."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={16} />}
            onClick={() => {
              if (!shopId && shops.length > 0) setShopId(String(shops[0].shopId));
              setModalOpen(true);
            }}
          >
            Tạo mã giảm giá Shop
          </Button>
        }
      />

      {vouchersQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={5} height={24} gap={12} />
        </div>
      ) : vouchersQuery.isError ? (
        <ErrorState
          title="Không tải được mã giảm giá"
          message={getErrorMessage(vouchersQuery.error)}
          onRetry={() => void vouchersQuery.refetch()}
        />
      ) : vouchers.length === 0 ? (
        <EmptyState
          icon={<Tag size={36} />}
          title="Chưa có mã giảm giá nào"
          description="Tạo mã giảm giá đầu tiên để thu hút đơn hàng và tăng giá trị giỏ hàng."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>Mã &amp; Tiêu đề</th>
                <th>Gian hàng</th>
                <th>Mức giảm</th>
                <th style={{ textAlign: "right" }}>Đơn tối thiểu</th>
                <th style={{ textAlign: "right" }}>Lượt dùng</th>
                <th>Hiệu lực</th>
                <th>Trạng thái</th>
                <th style={{ textAlign: "right" }}>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {vouchers.map((v) => (
                <tr key={v.voucherId}>
                  <td>
                    <code style={{ fontWeight: 700 }}>{v.code}</code>
                    <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>{v.title}</div>
                  </td>
                  <td style={{ fontWeight: 600 }}>{v.shopName ?? `Shop #${v.shopId}`}</td>
                  <td className="ks-tabular" style={{ fontWeight: 600 }}>
                    {v.discountType === "Percentage"
                      ? `${v.discountValue}%${v.maxDiscountAmount ? ` (tối đa ${formatCurrency(v.maxDiscountAmount)})` : ""}`
                      : formatCurrency(v.discountValue)}
                  </td>
                  <td className="ks-tabular" style={{ textAlign: "right" }}>{formatCurrency(v.minOrderAmount)}</td>
                  <td className="ks-tabular" style={{ textAlign: "right" }}>{v.usedCount} / {v.usageLimit}</td>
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
                      disabled={toggleMutation.isPending}
                      onClick={() => toggleMutation.mutate({ id: v.voucherId, isActive: !v.isActive })}
                    >
                      {v.isActive ? "Tắt" : "Bật"}
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <Modal open={modalOpen} title="Tạo mã giảm giá gian hàng" onClose={() => setModalOpen(false)}>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (!shopId) {
              toast.error("Vui lòng chọn gian hàng áp dụng.");
              return;
            }
            if (discountType === "Percentage" && Number(discountValue) > 100) {
              toast.error("Phần trăm giảm giá không được vượt quá 100%.");
              return;
            }
            if (startTime && endTime && new Date(endTime) <= new Date(startTime)) {
              toast.error("Thời điểm kết thúc phải sau thời điểm bắt đầu.");
              return;
            }
            createMutation.mutate();
          }}
          style={{ display: "flex", flexDirection: "column", gap: "12px" }}
        >
          <FormField label="Gian hàng áp dụng" required>
            <Select
              value={shopId}
              onChange={(e) => setShopId(e.target.value)}
              options={[
                { value: "", label: "-- Chọn gian hàng --" },
                ...shops.map((s) => ({ value: String(s.shopId), label: s.shopName })),
              ]}
            />
          </FormField>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1.5fr", gap: "10px" }}>
            <FormField label="Mã Voucher" required>
              <Input required value={code} onChange={(e) => setCode(e.target.value)} placeholder="VD: SHOP20K" />
            </FormField>
            <FormField label="Tiêu đề" required>
              <Input required value={title} onChange={(e) => setTitle(e.target.value)} placeholder="Giảm 20K cho đơn từ 150K" />
            </FormField>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Loại giảm" required>
              <Select
                value={discountType}
                onChange={(e) => setDiscountType(e.target.value as DiscountType)}
                options={[
                  { value: "FixedAmount", label: "Giảm tiền cố định (VNĐ)" },
                  { value: "Percentage", label: "Giảm theo %" },
                ]}
              />
            </FormField>
            <FormField label={discountType === "Percentage" ? "Phần trăm (%)" : "Số tiền (VNĐ)"} required>
              <Input type="number" min={1} required value={discountValue} onChange={(e) => setDiscountValue(e.target.value)} />
            </FormField>
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Đơn tối thiểu (VNĐ)" required>
              <Input type="number" min={0} required value={minOrder} onChange={(e) => setMinOrder(e.target.value)} />
            </FormField>
            {discountType === "Percentage" ? (
              <FormField label="Giảm tối đa (VNĐ)">
                <Input type="number" min={0} value={maxDiscount} onChange={(e) => setMaxDiscount(e.target.value)} />
              </FormField>
            ) : (
              <FormField label="Tổng lượt sử dụng" required>
                <Input type="number" min={1} required value={usageLimit} onChange={(e) => setUsageLimit(e.target.value)} />
              </FormField>
            )}
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Lượt tối đa / khách" required>
              <Input type="number" min={1} required value={perUserLimit} onChange={(e) => setPerUserLimit(e.target.value)} />
            </FormField>
            {discountType === "Percentage" && (
              <FormField label="Tổng lượt sử dụng" required>
                <Input type="number" min={1} required value={usageLimit} onChange={(e) => setUsageLimit(e.target.value)} />
              </FormField>
            )}
          </div>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: "10px" }}>
            <FormField label="Bắt đầu" required>
              <Input type="datetime-local" required value={startTime} onChange={(e) => setStartTime(e.target.value)} />
            </FormField>
            <FormField label="Kết thúc" required>
              <Input type="datetime-local" required value={endTime} onChange={(e) => setEndTime(e.target.value)} />
            </FormField>
          </div>
          <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
            <Button type="button" variant="secondary" onClick={() => setModalOpen(false)}>Hủy</Button>
            <Button type="submit" variant="primary" loading={createMutation.isPending}>Tạo mã</Button>
          </div>
        </form>
      </Modal>
    </section>
  );
};
