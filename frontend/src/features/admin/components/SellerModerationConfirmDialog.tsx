import React, { useId, useState } from "react";
import { Button } from "@/components/ui/Button";
import { ConfirmDialog } from "@/components/ui/ConfirmDialog";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import type { SellerProfile } from "@/types/seller";

export type SellerModerationAction = "approve" | "reject" | "suspend";

export interface SellerDialogTarget {
  action: SellerModerationAction;
  seller: SellerProfile;
}

export interface SellerModerationConfirmDialogProps {
  target: SellerDialogTarget | null;
  loading?: boolean;
  onClose: () => void;
  onConfirm: (reason?: string, commissionRate?: number) => void | Promise<void>;
}

const ApproveSellerDialog: React.FC<{
  seller: SellerProfile;
  loading: boolean;
  onClose: () => void;
  onConfirm: (commissionRate?: number) => void | Promise<void>;
}> = ({ seller, loading, onClose, onConfirm }) => {
  const inputId = useId();
  const [rateValue, setRateValue] = useState(String(seller.commissionRate ?? 5));
  const [rateError, setRateError] = useState<string | null>(null);

  const handleSubmit = async () => {
    const parsed = Number(rateValue);
    if (!rateValue.trim() || !Number.isFinite(parsed) || parsed < 0 || parsed > 100) {
      setRateError("Tỷ lệ hoa hồng phải nằm trong khoảng từ 0% đến 100%.");
      return;
    }

    setRateError(null);
    await onConfirm(Math.round(parsed * 100) / 100);
  };

  return (
    <Modal
      open
      onClose={onClose}
      title="Duyệt hồ sơ người bán"
      size="sm"
      closeDisabled={loading}
      closeOnOverlayClick={!loading}
      footer={
        <>
          <Button variant="secondary" disabled={loading} onClick={onClose}>
            Hủy
          </Button>
          <Button variant="primary" loading={loading} onClick={() => void handleSubmit()}>
            Xác nhận duyệt
          </Button>
        </>
      }
    >
      <p style={{ fontSize: "0.94rem", color: "var(--color-text)", lineHeight: 1.6 }}>
        Xác nhận duyệt <strong>"{seller.businessName}"</strong>? Tài khoản chủ sở hữu sẽ
        được cấp vai trò <strong>Seller</strong> và áp dụng mức hoa hồng sàn dưới đây.
      </p>

      <div style={{ marginTop: "16px" }}>
        <FormField
          label="Tỷ lệ hoa hồng sàn (%)"
          htmlFor={inputId}
          required
          error={rateError ?? undefined}
          hint="Mặc định 5%, có thể cấu hình từ 0% đến 100%."
        >
          <Input
            id={inputId}
            type="number"
            min={0}
            max={100}
            step={0.5}
            value={rateValue}
            disabled={loading}
            hasError={Boolean(rateError)}
            onChange={(e) => {
              setRateValue(e.target.value);
              if (rateError) setRateError(null);
            }}
          />
        </FormField>
      </div>
    </Modal>
  );
};

function getDialogConfig(action: "reject" | "suspend", seller: SellerProfile) {
  if (action === "reject") {
    return {
      title: "Từ chối hồ sơ người bán",
      description: `Nhập lý do từ chối hồ sơ "${seller.businessName}" để người bán nắm thông tin và gửi lại.`,
      confirmText: "Xác nhận từ chối",
      variant: "danger" as const,
      requireReason: true,
      showReason: false,
      reasonLabel: "Lý do từ chối",
      reasonPlaceholder: "Ví dụ: Mã số thuế chưa chính xác hoặc thiếu thông tin mô tả...",
    };
  }
  return {
    title: "Khóa tài khoản người bán",
    description: `Xác nhận đình chỉ hoạt động của "${seller.businessName}"?`,
    confirmText: "Xác nhận khóa",
    variant: "danger" as const,
    requireReason: false,
    showReason: true,
    reasonLabel: "Lý do khóa tài khoản (tùy chọn)",
    reasonPlaceholder: "Nhập lý do đình chỉ nếu cần ghi chú...",
  };
}

export const SellerModerationConfirmDialog: React.FC<SellerModerationConfirmDialogProps> = ({
  target,
  loading = false,
  onClose,
  onConfirm,
}) => {
  if (!target) return null;

  if (target.action === "approve") {
    return (
      <ApproveSellerDialog
        key={target.seller.sellerId}
        seller={target.seller}
        loading={loading}
        onClose={onClose}
        onConfirm={(commissionRate) => onConfirm(undefined, commissionRate)}
      />
    );
  }

  return (
    <ConfirmDialog
      open
      onClose={onClose}
      onConfirm={(reason) => onConfirm(reason)}
      loading={loading}
      {...getDialogConfig(target.action, target.seller)}
    />
  );
};
