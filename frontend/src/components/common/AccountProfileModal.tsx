import React, { useState } from "react";
import { Link } from "react-router-dom";
import { KeyRound, Save } from "lucide-react";
import { AvatarUploader } from "@/components/common/AvatarUploader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import {
  useMyProfile,
  useUpdateMyProfile,
} from "@/features/customer/hooks/useUserProfile";
import { useToast } from "@/hooks/useToast";
import { useAuthStore } from "@/stores/authStore";
import { getErrorMessage } from "@/utils/errorHandler";
import { getUserRoles, ROLE_LABELS } from "@/utils/roleUtils";

export interface AccountProfileModalProps {
  open: boolean;
  onClose: () => void;
}

export const AccountProfileModal: React.FC<AccountProfileModalProps> = ({
  open,
  onClose,
}) => {
  const toast = useToast();
  const user = useAuthStore((state) => state.user);
  const { data: profile, isLoading } = useMyProfile(open);
  const updateProfile = useUpdateMyProfile();

  const [fullName, setFullName] = useState(user?.fullName ?? "");
  const [phoneNumber, setPhoneNumber] = useState(user?.phoneNumber ?? "");
  const profileSyncKey = profile
    ? `${profile.userId}-${profile.fullName}-${profile.phoneNumber ?? ""}-${open}`
    : `${user?.userId ?? ""}-${open}`;
  const [prevSyncKey, setPrevSyncKey] = useState("");

  if (profileSyncKey !== prevSyncKey) {
    setPrevSyncKey(profileSyncKey);
    if (profile) {
      setFullName(profile.fullName ?? "");
      setPhoneNumber(profile.phoneNumber ?? "");
    } else if (user) {
      setFullName(user.fullName ?? "");
      setPhoneNumber(user.phoneNumber ?? "");
    }
  }

  const roles = profile?.roles?.length ? profile.roles : getUserRoles(user);
  const currentAvatarUrl = profile ? profile.avatarUrl : user?.avatarUrl ?? null;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = fullName.trim();
    if (!trimmedName) {
      toast.error("Họ và tên không được để trống.");
      return;
    }

    try {
      await updateProfile.mutateAsync({
        fullName: trimmedName,
        phoneNumber: phoneNumber.trim() || null,
      });
      toast.success("Đã cập nhật thông tin tài khoản.");
      onClose();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  return (
    <Modal
      open={open}
      onClose={onClose}
      title="Hồ sơ cá nhân & Ảnh đại diện"
      size="md"
    >
      {isLoading && !profile ? (
        <Skeleton lines={5} height={24} gap={12} />
      ) : (
        <div style={{ display: "flex", flexDirection: "column", gap: "18px" }}>
          <div
            style={{
              padding: "14px 16px",
              borderRadius: "10px",
              border: "1px solid var(--color-border)",
              backgroundColor: "#f8fafc",
            }}
          >
            <AvatarUploader
              avatarUrl={currentAvatarUrl}
              fullName={profile?.fullName ?? user?.fullName}
              size={72}
              compact
            />
          </div>

          <div>
            <div
              style={{
                fontSize: "12px",
                fontWeight: 700,
                color: "var(--color-muted)",
                marginBottom: "8px",
                textTransform: "uppercase",
                letterSpacing: "0.03em",
              }}
            >
              Vai trò được cấp
            </div>
            <div style={{ display: "flex", flexWrap: "wrap", gap: "6px" }}>
              {roles.map((role) => (
                <StatusBadge
                  key={role}
                  status="Active"
                  labelOverride={ROLE_LABELS[role] ?? role}
                  size="sm"
                />
              ))}
            </div>
          </div>

          <form
            onSubmit={(e) => void handleSubmit(e)}
            style={{ display: "flex", flexDirection: "column", gap: "14px" }}
          >
            <FormField label="Họ và tên" required>
              <Input
                value={fullName}
                onChange={(e) => setFullName(e.target.value)}
                required
                placeholder="Nhập họ và tên"
              />
            </FormField>

            <div className="ew-form-grid-2">
              <FormField label="Email đăng nhập">
                <Input
                  type="email"
                  value={profile?.email ?? user?.email ?? ""}
                  readOnly
                  disabled
                />
              </FormField>

              <FormField label="Số điện thoại">
                <Input
                  type="tel"
                  value={phoneNumber}
                  onChange={(e) => setPhoneNumber(e.target.value)}
                  placeholder="VD: 0912345678"
                />
              </FormField>
            </div>

            <div
              style={{
                display: "flex",
                justifyContent: "space-between",
                alignItems: "center",
                gap: "10px",
                flexWrap: "wrap",
                paddingTop: "8px",
                borderTop: "1px solid var(--color-border)",
              }}
            >
              <Link
                to={ROUTES.CHANGE_PASSWORD}
                onClick={onClose}
                className="ew-btn ew-btn--secondary ew-btn--sm"
              >
                <KeyRound size={14} aria-hidden="true" />
                <span>Đổi mật khẩu</span>
              </Link>

              <div style={{ display: "flex", gap: "8px" }}>
                <Button type="button" variant="secondary" size="sm" onClick={onClose}>
                  Đóng
                </Button>
                <Button
                  type="submit"
                  variant="primary"
                  size="sm"
                  leftIcon={<Save size={14} />}
                  loading={updateProfile.isPending}
                >
                  Lưu thay đổi
                </Button>
              </div>
            </div>
          </form>
        </div>
      )}
    </Modal>
  );
};
