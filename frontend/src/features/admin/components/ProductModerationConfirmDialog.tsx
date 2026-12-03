import React from "react";
import { ConfirmDialog } from "@/components/ui/ConfirmDialog";
import type { ProductModerationAction } from "@/features/admin/components/AdminProductsTable";

export interface ProductModerationTarget {
  productId: number;
  productName: string;
  shopName: string;
  action: ProductModerationAction;
  initialReason?: string;
}

export interface ProductModerationConfirmDialogProps {
  target: ProductModerationTarget | null;
  loading: boolean;
  onCancel: () => void;
  onConfirm: (reason?: string) => Promise<void>;
}

export const ProductModerationConfirmDialog: React.FC<
  ProductModerationConfirmDialogProps
> = ({ target, loading, onCancel, onConfirm }) => {
  if (!target) return null;

  const isReject = target.action === "reject";
  const isHide = target.action === "hide";
  const needsReason = isReject || isHide;

  const title = isReject
    ? "Từ chối sản phẩm"
    : isHide
      ? "Ẩn sản phẩm vi phạm"
      : "Duyệt sản phẩm lên sàn";

  const description = isReject
    ? `Nhập lý do từ chối sản phẩm "${target.productName}" của shop ${target.shopName} để người bán chỉnh sửa và gửi duyệt lại.`
    : isHide
      ? `Xác nhận ẩn sản phẩm vi phạm "${target.productName}" của shop ${target.shopName}? Sản phẩm sẽ ngừng hiển thị trên sàn (Inactive) và gửi kèm lý do cho người bán.`
      : `Xác nhận duyệt sản phẩm "${target.productName}" của shop ${target.shopName}? Sau khi duyệt, sản phẩm sẽ chuyển sang trạng thái Đang bán.`;

  const confirmText = isReject
    ? "Xác nhận từ chối"
    : isHide
      ? "Xác nhận ẩn SP"
      : "Duyệt sản phẩm";

  return (
    <ConfirmDialog
      open
      title={title}
      description={description}
      variant={needsReason ? "danger" : "primary"}
      confirmText={confirmText}
      requireReason={needsReason}
      reasonLabel={isHide ? "Lý do vi phạm" : "Lý do từ chối"}
      reasonPlaceholder={
        isHide
          ? "Ví dụ: Sản phẩm giả mạo thương hiệu, hình ảnh phản cảm hoặc hàng cấm..."
          : "Ví dụ: Ảnh sản phẩm mờ, thiếu thông số kích thước hoặc sai danh mục..."
      }
      initialReason={target.initialReason}
      loading={loading}
      onClose={onCancel}
      onConfirm={onConfirm}
    />
  );
};
