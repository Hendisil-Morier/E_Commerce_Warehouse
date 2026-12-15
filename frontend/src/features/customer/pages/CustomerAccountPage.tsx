import React, { useState } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { CheckCircle2, KeyRound, Mail, MapPin, Pencil, Plus, Save, ShieldCheck, Store, Trash2, User } from "lucide-react";
import { AvatarUploader } from "@/components/common/AvatarUploader";
import { EmptyState } from "@/components/common/EmptyState";
import { UserAvatar } from "@/components/common/UserAvatar";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import {
  useCreateAddress,
  useDeleteAddress,
  useMyAddresses,
  useSetDefaultAddress,
  useUpdateAddress,
} from "@/features/customer/hooks/useAddresses";
import {
  useChangePassword,
  useMyProfile,
  useUpdateMyProfile,
} from "@/features/customer/hooks/useUserProfile";
import { useToast } from "@/hooks/useToast";
import { AddressMapPicker } from "@/features/customer/components/AddressMapPicker";
import { useAuthStore } from "@/stores/authStore";
import { getErrorMessage } from "@/utils/errorHandler";
import { getUserRoles, hasRole, ROLE_LABELS, ROLES } from "@/utils/roleUtils";

export const CustomerAccountPage: React.FC = () => {
  const location = useLocation();
  const navigate = useNavigate();
  const toast = useToast();
  const user = useAuthStore((state) => state.user);

  const isAddressesTab = location.pathname.startsWith(ROUTES.ACCOUNT_ADDRESSES);
  const roles = getUserRoles(user);
  const isSeller = hasRole(user, ROLES.SELLER);

  const { data: profile } = useMyProfile();
  const updateProfile = useUpdateMyProfile();
  const changePassword = useChangePassword();

  const [fullName, setFullName] = useState(user?.fullName ?? "");
  const [phoneNumberProfile, setPhoneNumberProfile] = useState(user?.phoneNumber ?? "");
  const profileSyncKey = profile ? `${profile.userId}-${profile.fullName}-${profile.phoneNumber ?? ""}` : "";
  const [prevProfileSyncKey, setPrevProfileSyncKey] = useState("");
  if (profile && profileSyncKey !== prevProfileSyncKey) {
    setPrevProfileSyncKey(profileSyncKey);
    setFullName(profile.fullName ?? "");
    setPhoneNumberProfile(profile.phoneNumber ?? "");
  }

  const [showPasswordModal, setShowPasswordModal] = useState(false);
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");

  const { data: addresses = [], isLoading: addrLoading } = useMyAddresses();
  const createAddress = useCreateAddress();
  const updateAddress = useUpdateAddress();
  const deleteAddress = useDeleteAddress();
  const setDefaultAddress = useSetDefaultAddress();

  const [showAddModal, setShowAddModal] = useState(false);
  const [editingAddressId, setEditingAddressId] = useState<number | null>(null);
  const [editingIsDefault, setEditingIsDefault] = useState(false);
  const [recipientName, setRecipientName] = useState("");
  const [phoneNumber, setPhoneNumber] = useState("");
  const [province, setProvince] = useState("");
  const [district, setDistrict] = useState("");
  const [ward, setWard] = useState("");
  const [streetAddress, setStreetAddress] = useState("");
  const [addrLatitude, setAddrLatitude] = useState<number | null>(null);
  const [addrLongitude, setAddrLongitude] = useState<number | null>(null);

  const resetAddressForm = () => {
    setEditingAddressId(null);
    setEditingIsDefault(false);
    setRecipientName("");
    setPhoneNumber("");
    setProvince("");
    setDistrict("");
    setWard("");
    setStreetAddress("");
    setAddrLatitude(null);
    setAddrLongitude(null);
  };

  const openAddAddressModal = () => {
    resetAddressForm();
    setShowAddModal(true);
  };

  const openEditAddressModal = (addr: (typeof addresses)[number]) => {
    setEditingAddressId(addr.addressId);
    setEditingIsDefault(addr.isDefault);
    setRecipientName(addr.recipientName);
    setPhoneNumber(addr.phoneNumber);
    setProvince(addr.province);
    setDistrict(addr.district);
    setWard(addr.ward);
    setStreetAddress(addr.streetAddress);
    setAddrLatitude(addr.latitude ?? null);
    setAddrLongitude(addr.longitude ?? null);
    setShowAddModal(true);
  };

  const handleSaveAddress = async (e: React.FormEvent) => {
    e.preventDefault();
    const payload = {
      recipientName: recipientName.trim(),
      phoneNumber: phoneNumber.trim(),
      province: province.trim(),
      district: district.trim(),
      ward: ward.trim(),
      streetAddress: streetAddress.trim(),
      latitude: addrLatitude,
      longitude: addrLongitude,
      isDefault: editingAddressId ? editingIsDefault : addresses.length === 0,
    };
    try {
      if (editingAddressId) {
        await updateAddress.mutateAsync({ addressId: editingAddressId, payload });
        toast.success("Đã cập nhật địa chỉ nhận hàng.");
      } else {
        await createAddress.mutateAsync(payload);
        toast.success("Đã thêm địa chỉ nhận hàng.");
      }
      setShowAddModal(false);
      resetAddressForm();
    } catch (err) {
      toast.error(getErrorMessage(err));
    }
  };

  return (
    <div>
      <div className="ew-page-header" style={{ marginBottom: "18px" }}>
        <div>
          <h1 className="ew-page-header__title">Tài khoản &amp; Sổ địa chỉ</h1>
          <p className="ew-page-header__subtitle">
            Thông tin định danh tài khoản hiện tại và sổ địa chỉ nhận hàng trên hệ thống KHO SÀN+.
          </p>
        </div>
      </div>

      {/* Sub-tabs */}
      <div
        className="ks-tabs-bar"
        role="tablist"
        aria-label="Phân mục tài khoản"
        style={{ width: "fit-content" }}
      >
        <button
          type="button"
          role="tab"
          aria-selected={!isAddressesTab}
          className={`ks-tab-btn ${!isAddressesTab ? "ks-tab-btn--active" : ""}`}
          onClick={() => navigate(ROUTES.ACCOUNT)}
        >
          <User size={16} aria-hidden="true" />
          <span>Hồ sơ cá nhân</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={isAddressesTab}
          className={`ks-tab-btn ${isAddressesTab ? "ks-tab-btn--active" : ""}`}
          onClick={() => navigate(ROUTES.ACCOUNT_ADDRESSES)}
        >
          <MapPin size={16} aria-hidden="true" />
          <span>Sổ địa chỉ nhận hàng</span>
        </button>
      </div>

      {!isAddressesTab ? (
        <div className="ks-profile-grid">
          {/* Left: Editable User Profile connected to GET/PUT /api/v1/users/me */}
          <section className="ew-card" style={{ padding: "24px" }}>
            <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: "16px", gap: "12px" }}>
              <h2 className="ew-section-heading" style={{ margin: 0 }}>Thông tin tài khoản đăng nhập</h2>
              <Button
                type="button"
                variant="secondary"
                size="sm"
                leftIcon={<KeyRound size={14} />}
                onClick={() => setShowPasswordModal(true)}
              >
                Đổi mật khẩu
              </Button>
            </div>

            <div
              style={{
                padding: "16px",
                borderRadius: "10px",
                border: "1px solid var(--color-border)",
                backgroundColor: "#f8fafc",
                marginBottom: "18px",
              }}
            >
              <AvatarUploader
                avatarUrl={profile ? profile.avatarUrl : user?.avatarUrl}
                fullName={profile?.fullName ?? user?.fullName}
                size={76}
              />
            </div>

            <form
              onSubmit={(e) => {
                e.preventDefault();
                void updateProfile
                  .mutateAsync({
                    fullName: fullName.trim(),
                    phoneNumber: phoneNumberProfile.trim() || null,
                  })
                  .then(() => {
                    toast.success("Đã cập nhật thông tin hồ sơ.");
                  })
                  .catch((err) => toast.error(getErrorMessage(err)));
              }}
            >
              <div className="ew-form-grid-2" style={{ marginBottom: "18px" }}>
                <div className="ew-field">
                  <label htmlFor="profile-fullname" className="ew-field__label">
                    Họ và tên
                  </label>
                  <input
                    id="profile-fullname"
                    type="text"
                    required
                    className="ew-control"
                    value={fullName}
                    onChange={(e) => setFullName(e.target.value)}
                  />
                </div>

                <div className="ew-field">
                  <label htmlFor="profile-email" className="ew-field__label">
                    Địa chỉ Email
                  </label>
                  <input
                    id="profile-email"
                    type="email"
                    className="ew-control"
                    value={profile?.email ?? user?.email ?? ""}
                    readOnly
                    disabled
                  />
                </div>

                <div className="ew-field">
                  <label htmlFor="profile-userid" className="ew-field__label">
                    Mã tài khoản (User ID)
                  </label>
                  <input
                    id="profile-userid"
                    type="text"
                    className="ew-control ks-tabular"
                    value={profile ? `#${profile.userId}` : user ? `#${user.userId}` : "—"}
                    readOnly
                    disabled
                  />
                </div>

                <div className="ew-field">
                  <label htmlFor="profile-phone" className="ew-field__label">
                    Số điện thoại
                  </label>
                  <input
                    id="profile-phone"
                    type="text"
                    className="ew-control ks-tabular"
                    placeholder="Nhập số điện thoại..."
                    value={phoneNumberProfile}
                    onChange={(e) => setPhoneNumberProfile(e.target.value)}
                  />
                </div>
              </div>

              <div style={{ display: "flex", justifyContent: "flex-end" }}>
                <Button
                  type="submit"
                  variant="primary"
                  size="md"
                  leftIcon={<Save size={15} />}
                  loading={updateProfile.isPending}
                >
                  Lưu thay đổi
                </Button>
              </div>
            </form>

            <Modal
              open={showPasswordModal}
              title="Đổi mật khẩu tài khoản"
              onClose={() => setShowPasswordModal(false)}
            >
              <form
                onSubmit={(e) => {
                  e.preventDefault();
                  if (newPassword.length < 6) {
                    toast.error("Mật khẩu mới phải có tối thiểu 6 ký tự.");
                    return;
                  }
                  if (newPassword !== confirmPassword) {
                    toast.error("Mật khẩu xác nhận không khớp.");
                    return;
                  }
                  void changePassword
                    .mutateAsync({ currentPassword, newPassword, confirmPassword })
                    .then(() => {
                      toast.success("Đổi mật khẩu thành công!");
                      setShowPasswordModal(false);
                      setCurrentPassword("");
                      setNewPassword("");
                      setConfirmPassword("");
                    })
                    .catch((err) => toast.error(getErrorMessage(err)));
                }}
                style={{ display: "flex", flexDirection: "column", gap: "12px" }}
              >
                <FormField label="Mật khẩu hiện tại" required>
                  <Input type="password" required value={currentPassword} onChange={(e) => setCurrentPassword(e.target.value)} />
                </FormField>
                <FormField label="Mật khẩu mới" required>
                  <Input type="password" required value={newPassword} onChange={(e) => setNewPassword(e.target.value)} />
                </FormField>
                <FormField label="Xác nhận mật khẩu mới" required>
                  <Input type="password" required value={confirmPassword} onChange={(e) => setConfirmPassword(e.target.value)} />
                </FormField>
                <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
                  <Button type="button" variant="secondary" onClick={() => setShowPasswordModal(false)}>
                    Hủy
                  </Button>
                  <Button type="submit" variant="primary" loading={changePassword.isPending}>
                    Xác nhận đổi mật khẩu
                  </Button>
                </div>
              </form>
            </Modal>
          </section>

          {/* Right: Member Summary & Roles Card */}
          <aside className="ew-card" style={{ padding: "22px" }}>
            <div style={{ display: "flex", alignItems: "center", gap: "14px" }}>
              <UserAvatar
                src={profile ? profile.avatarUrl : user?.avatarUrl}
                name={profile?.fullName ?? user?.fullName}
                size={54}
                rounded="md"
                fontSize={18}
              />
              <div style={{ minWidth: 0 }}>
                <div style={{ fontSize: "16px", fontWeight: 700, color: "var(--color-dark)" }}>
                  {user?.fullName || "Tài khoản"}
                </div>
                <div className="ks-tabular" style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                  ID #{user?.userId ?? "—"}
                </div>
              </div>
            </div>

            <div className="ks-verify-list">
              <div className="ks-verify-row">
                <span className="ks-verify-label">
                  <Mail size={15} color="var(--color-primary)" aria-hidden="true" />
                  <span>Tài khoản Email</span>
                </span>
                <StatusBadge status="Active" labelOverride="Đã đăng nhập" size="sm" />
              </div>

              <div className="ks-verify-row">
                <span className="ks-verify-label">
                  <ShieldCheck size={15} color="var(--color-primary)" aria-hidden="true" />
                  <span>Trạng thái bảo mật</span>
                </span>
                <span
                  style={{
                    display: "inline-flex",
                    alignItems: "center",
                    gap: "4px",
                    fontSize: "12px",
                    fontWeight: 600,
                    color: "var(--color-primary)",
                  }}
                >
                  <CheckCircle2 size={14} aria-hidden="true" />
                  <span>JWT Active</span>
                </span>
              </div>
            </div>

            <div style={{ marginBottom: "16px" }}>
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

            <Link
              to={isSeller ? ROUTES.SELLER : ROUTES.BECOME_SELLER}
              className="ew-btn ew-btn--secondary ew-btn--md ew-btn--full"
            >
              <Store size={15} aria-hidden="true" />
              <span>{isSeller ? "Mở Kênh người bán" : "Đăng ký làm Người bán"}</span>
            </Link>
          </aside>
        </div>
      ) : (
        <div className="ew-card" style={{ padding: "22px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: "16px" }}>
            <h2 style={{ margin: 0, fontSize: "16px", display: "flex", alignItems: "center", gap: "8px" }}>
              <MapPin size={18} color="var(--color-primary)" />
              <span>Sổ địa chỉ nhận hàng ({addresses.length})</span>
            </h2>
            <Button
              variant="primary"
              size="sm"
              leftIcon={<Plus size={15} />}
              onClick={openAddAddressModal}
            >
              Thêm địa chỉ mới
            </Button>
          </div>

          {addrLoading ? (
            <Skeleton lines={4} height={24} gap={12} />
          ) : addresses.length === 0 ? (
            <EmptyState
              icon={<MapPin size={28} />}
              title="Bạn chưa lưu địa chỉ nhận hàng nào"
              description="Thêm địa chỉ nhận hàng để đặt hàng nhanh hơn trong các lần mua sắm tiếp theo."
              action={
                <Button variant="primary" size="md" leftIcon={<Plus size={15} />} onClick={openAddAddressModal}>
                  Thêm địa chỉ đầu tiên
                </Button>
              }
            />
          ) : (
            <div style={{ display: "flex", flexDirection: "column", gap: "12px" }}>
              {addresses.map((addr) => (
                <div
                  key={addr.addressId}
                  style={{
                    display: "flex",
                    justifyContent: "space-between",
                    alignItems: "center",
                    gap: "16px",
                    padding: "14px 16px",
                    borderRadius: "10px",
                    border: addr.isDefault
                      ? "1.5px solid var(--color-primary)"
                      : "1px solid var(--color-border)",
                    background: addr.isDefault ? "#f0fdf4" : "transparent",
                  }}
                >
                  <div>
                    <div style={{ fontWeight: 600, fontSize: "14px", display: "flex", alignItems: "center", gap: "8px" }}>
                      <span>{addr.recipientName} • {addr.phoneNumber}</span>
                      {addr.isDefault && (
                        <StatusBadge status="Active" labelOverride="Mặc định" size="sm" />
                      )}
                    </div>
                    <div style={{ fontSize: "13px", color: "var(--color-muted)", marginTop: "4px" }}>
                      {addr.fullAddress}
                    </div>
                  </div>
                  <div style={{ display: "flex", gap: "8px", flexShrink: 0 }}>
                    {!addr.isDefault && (
                      <Button
                        variant="secondary"
                        size="sm"
                        loading={setDefaultAddress.isPending}
                        onClick={() =>
                          void setDefaultAddress
                            .mutateAsync(addr.addressId)
                            .then(() => toast.success("Đã đặt làm địa chỉ mặc định."))
                            .catch((err) => toast.error(getErrorMessage(err)))
                        }
                      >
                        Đặt mặc định
                      </Button>
                    )}
                    <Button
                      variant="secondary"
                      size="sm"
                      leftIcon={<Pencil size={14} />}
                      onClick={() => openEditAddressModal(addr)}
                    >
                      Sửa
                    </Button>
                    <Button
                      variant="danger"
                      size="sm"
                      leftIcon={<Trash2 size={14} />}
                      loading={deleteAddress.isPending}
                      onClick={() =>
                        void deleteAddress
                          .mutateAsync(addr.addressId)
                          .then(() => toast.success("Đã xóa địa chỉ."))
                          .catch((err) => toast.error(getErrorMessage(err)))
                      }
                    >
                      Xóa
                    </Button>
                  </div>
                </div>
              ))}
            </div>
          )}

          <Modal
            open={showAddModal}
            title={editingAddressId ? "Chỉnh sửa địa chỉ nhận hàng" : "Thêm địa chỉ nhận hàng"}
            onClose={() => {
              setShowAddModal(false);
              resetAddressForm();
            }}
          >
            <form
              onSubmit={(e) => void handleSaveAddress(e)}
              style={{ display: "flex", flexDirection: "column", gap: "12px" }}
            >
              <FormField label="Họ tên người nhận" required>
                <Input required value={recipientName} onChange={(e) => setRecipientName(e.target.value)} placeholder="Nguyễn Văn A" />
              </FormField>
              <FormField label="Số điện thoại" required>
                <Input required value={phoneNumber} onChange={(e) => setPhoneNumber(e.target.value)} placeholder="0987654321" />
              </FormField>
              <FormField label="Tỉnh / Thành phố" required>
                <Input required value={province} onChange={(e) => setProvince(e.target.value)} placeholder="Hà Nội" />
              </FormField>
              <FormField label="Quận / Huyện" required>
                <Input required value={district} onChange={(e) => setDistrict(e.target.value)} placeholder="Cầu Giấy" />
              </FormField>
              <FormField label="Phường / Xã" required>
                <Input required value={ward} onChange={(e) => setWard(e.target.value)} placeholder="Dịch Vọng" />
              </FormField>
              <FormField label="Địa chỉ chi tiết" required>
                <Input required value={streetAddress} onChange={(e) => setStreetAddress(e.target.value)} placeholder="Số 1 Xuân Thủy" />
              </FormField>
              <FormField label="Vị trí trên bản đồ">
                <AddressMapPicker
                  latitude={addrLatitude}
                  longitude={addrLongitude}
                  onChange={(lat, lng) => {
                    setAddrLatitude(lat);
                    setAddrLongitude(lng);
                  }}
                />
              </FormField>
              <div style={{ display: "flex", justifyContent: "flex-end", gap: "8px", marginTop: "6px" }}>
                <Button type="button" variant="secondary" onClick={() => setShowAddModal(false)}>
                  Hủy
                </Button>
                <Button type="submit" variant="primary" loading={createAddress.isPending || updateAddress.isPending}>
                  Lưu địa chỉ
                </Button>
              </div>
            </form>
          </Modal>
        </div>
      )}
    </div>
  );
};
