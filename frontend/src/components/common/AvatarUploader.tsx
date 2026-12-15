import React, { useEffect, useId, useRef, useState } from "react";
import { Camera, Trash2, Upload } from "lucide-react";
import { UserAvatar } from "@/components/common/UserAvatar";
import { Button } from "@/components/ui/Button";
import {
  useRemoveMyAvatar,
  useUploadMyAvatar,
} from "@/features/customer/hooks/useUserProfile";
import { useToast } from "@/hooks/useToast";
import { validateCatalogImageFile } from "@/utils/catalogHelpers";
import { getErrorMessage } from "@/utils/errorHandler";

export interface AvatarUploaderProps {
  avatarUrl?: string | null;
  fullName?: string | null;
  size?: number;
  compact?: boolean;
  onUpdated?: (nextAvatarUrl: string | null) => void;
}

export const AvatarUploader: React.FC<AvatarUploaderProps> = ({
  avatarUrl,
  fullName,
  size = 76,
  compact = false,
  onUpdated,
}) => {
  const inputId = useId();
  const fileInputRef = useRef<HTMLInputElement>(null);
  const toast = useToast();
  const uploadAvatar = useUploadMyAvatar();
  const removeAvatar = useRemoveMyAvatar();

  const [previewUrl, setPreviewUrl] = useState<string | null>(null);
  const [localError, setLocalError] = useState<string | null>(null);

  useEffect(() => {
    return () => {
      if (previewUrl) {
        URL.revokeObjectURL(previewUrl);
      }
    };
  }, [previewUrl]);

  const isBusy = uploadAvatar.isPending || removeAvatar.isPending;
  const displayedSrc = previewUrl ?? avatarUrl ?? null;
  const hasSavedAvatar = Boolean(avatarUrl?.trim());

  const openFilePicker = () => {
    if (isBusy) return;
    fileInputRef.current?.click();
  };

  const handleFileChange = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = "";
    if (!file) return;

    const validationError = validateCatalogImageFile(file);
    if (validationError) {
      setLocalError(validationError);
      toast.error(validationError);
      return;
    }

    setLocalError(null);
    const objectUrl = URL.createObjectURL(file);
    setPreviewUrl((prev) => {
      if (prev) URL.revokeObjectURL(prev);
      return objectUrl;
    });

    try {
      const updated = await uploadAvatar.mutateAsync(file);
      onUpdated?.(updated.avatarUrl ?? null);
      toast.success("Đã cập nhật ảnh đại diện thành công.");
    } catch (err) {
      const msg = getErrorMessage(err) || "Không thể tải ảnh đại diện lên.";
      setLocalError(msg);
      toast.error(msg);
    } finally {
      setPreviewUrl((prev) => {
        if (prev) URL.revokeObjectURL(prev);
        return null;
      });
    }
  };

  const handleRemoveAvatar = async () => {
    if (!hasSavedAvatar || isBusy) return;
    setLocalError(null);
    try {
      const updated = await removeAvatar.mutateAsync();
      onUpdated?.(updated.avatarUrl ?? null);
      toast.success("Đã xóa ảnh đại diện.");
    } catch (err) {
      const msg = getErrorMessage(err) || "Không thể xóa ảnh đại diện.";
      setLocalError(msg);
      toast.error(msg);
    }
  };

  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        gap: compact ? "14px" : "18px",
        flexWrap: "wrap",
      }}
    >
      <div style={{ position: "relative", display: "inline-flex", flexShrink: 0 }}>
        <button
          type="button"
          onClick={openFilePicker}
          disabled={isBusy}
          aria-label="Chọn ảnh đại diện mới"
          title="Bấm để thay ảnh đại diện"
          style={{
            padding: 0,
            border: "none",
            background: "transparent",
            cursor: isBusy ? "wait" : "pointer",
            position: "relative",
            borderRadius: "50%",
            display: "inline-flex",
          }}
        >
          <UserAvatar
            src={displayedSrc}
            name={fullName}
            size={size}
            rounded="full"
            border="2px solid var(--color-forest-100, #d1fae5)"
          />
          <span
            aria-hidden="true"
            style={{
              position: "absolute",
              right: 0,
              bottom: 0,
              width: "26px",
              height: "26px",
              borderRadius: "50%",
              backgroundColor: "var(--color-primary, #0E7C66)",
              color: "#ffffff",
              border: "2px solid #ffffff",
              display: "inline-flex",
              alignItems: "center",
              justifyContent: "center",
              boxShadow: "0 2px 6px rgba(0, 0, 0, 0.16)",
            }}
          >
            <Camera size={13} />
          </span>
        </button>

        <input
          id={inputId}
          ref={fileInputRef}
          type="file"
          accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
          onChange={(e) => void handleFileChange(e)}
          disabled={isBusy}
          style={{ display: "none" }}
        />
      </div>

      <div style={{ display: "flex", flexDirection: "column", gap: "8px", minWidth: 0, flex: 1 }}>
        <div style={{ display: "flex", alignItems: "center", gap: "8px", flexWrap: "wrap" }}>
          <Button
            type="button"
            variant="secondary"
            size="sm"
            leftIcon={<Upload size={14} />}
            loading={uploadAvatar.isPending}
            disabled={removeAvatar.isPending}
            onClick={openFilePicker}
          >
            {hasSavedAvatar ? "Đổi ảnh đại diện" : "Tải ảnh đại diện"}
          </Button>

          {hasSavedAvatar && (
            <Button
              type="button"
              variant="danger"
              size="sm"
              leftIcon={<Trash2 size={14} />}
              loading={removeAvatar.isPending}
              disabled={uploadAvatar.isPending}
              onClick={() => void handleRemoveAvatar()}
            >
              Xóa ảnh
            </Button>
          )}
        </div>

        <p style={{ margin: 0, fontSize: "12px", color: "var(--color-muted)" }}>
          Hỗ trợ JPG, PNG, WEBP · Dung lượng tối đa 5MB.
        </p>

        {localError && (
          <p style={{ margin: 0, fontSize: "12px", color: "var(--color-danger, #dc2626)", fontWeight: 500 }}>
            {localError}
          </p>
        )}
      </div>
    </div>
  );
};
