import React, { useState } from "react";
import { Link, Outlet, useLocation, useNavigate } from "react-router-dom";
import { ArrowRightLeft, KeyRound, LogOut } from "lucide-react";
import { AccountProfileModal } from "@/components/common/AccountProfileModal";
import { UserAvatar } from "@/components/common/UserAvatar";
import type { NavItem } from "@/constants/navigation";
import { ROUTES } from "@/constants/routes";
import { Sidebar } from "@/layouts/Sidebar";
import { useAuthStore } from "@/stores/authStore";
import { NotificationBell } from "@/features/notifications/components/NotificationBell";
import { authService } from "@/services/authService";
import {
  ROLE_LABELS,
  getAvailableWorkspaces,
  getPrimaryRole,
} from "@/utils/roleUtils";

interface DashboardLayoutProps {
  areaLabel: string;
  areaBadge: string;
  menuItems: readonly NavItem[];
  basePath: string;
}

function resolvePageTitle(
  pathname: string,
  menuItems: readonly NavItem[],
  fallback: string
): string {
  const exactMatch = menuItems.find((item) => item.path === pathname);
  if (exactMatch) return exactMatch.label;

  const prefixMatch = menuItems
    .filter((item) => !item.end && pathname.startsWith(item.path))
    .sort((a, b) => b.path.length - a.path.length)[0];

  return prefixMatch ? prefixMatch.label : fallback;
}

export const DashboardLayout: React.FC<DashboardLayoutProps> = ({
  areaLabel,
  areaBadge,
  menuItems,
  basePath,
}) => {
  const navigate = useNavigate();
  const location = useLocation();
  const { user, logout } = useAuthStore();
  const [profileModalOpen, setProfileModalOpen] = useState(false);

  const currentTitle = resolvePageTitle(location.pathname, menuItems, areaLabel);
  const workspaces = getAvailableWorkspaces(user);
  const switchableWorkspaces = workspaces.filter((ws) => ws.path !== basePath);
  const primaryRoleLabel = ROLE_LABELS[getPrimaryRole(user)] || "Người dùng";

  const handleLogout = async () => {
    const refreshToken = useAuthStore.getState().refreshToken;
    try {
      await authService.logout(refreshToken);
    } catch {
      // Vẫn tiếp tục đăng xuất phía client nếu token đã hết hạn hoặc mất mạng
    } finally {
      logout();
      navigate(ROUTES.LOGIN);
    }
  };

  return (
    <div className="ew-dashboard-shell">
      <Sidebar
        areaLabel={areaLabel}
        areaBadge={areaBadge}
        menuItems={menuItems}
      />

      <div className="ew-dashboard-body">
        <header className="ew-dashboard-header">
          {/* Left: Current Area & Page Title */}
          <div style={{ display: "flex", alignItems: "center", gap: "12px", minWidth: 0 }}>
            <span
              style={{
                fontSize: "0.85rem",
                fontWeight: 600,
                color: "var(--color-muted)",
              }}
            >
              {areaLabel}
            </span>
            <span style={{ color: "var(--color-slate-300)" }}>/</span>
            <span
              style={{
                fontSize: "1rem",
                fontWeight: 700,
                color: "var(--color-dark)",
                whiteSpace: "nowrap",
                overflow: "hidden",
                textOverflow: "ellipsis",
              }}
            >
              {currentTitle}
            </span>
          </div>

          {/* Right: Workspace switcher + User info + Logout */}
          <div
            style={{
              display: "flex",
              alignItems: "center",
              gap: "12px",
              flexWrap: "wrap",
              maxWidth: "100%",
            }}
          >
            {switchableWorkspaces.length > 0 && (
              <div
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: "6px",
                  flexWrap: "wrap",
                  paddingRight: "10px",
                  borderRight: "1px solid var(--color-border)",
                }}
              >
                <ArrowRightLeft size={14} color="var(--color-muted)" />
                {switchableWorkspaces.map((ws) => (
                  <Link
                    key={ws.key}
                    to={ws.path}
                    style={{
                      padding: "6px 10px",
                      borderRadius: "8px",
                      fontSize: "0.8rem",
                      fontWeight: 600,
                      color: "var(--color-forest-700)",
                      backgroundColor: "var(--color-forest-50)",
                      border: "1px solid var(--color-forest-100)",
                      textDecoration: "none",
                      whiteSpace: "nowrap",
                    }}
                  >
                    {ws.label}
                  </Link>
                ))}
              </div>
            )}

            <NotificationBell allNotificationsRoute={`${basePath}/notifications`} />

            <button
              type="button"
              onClick={() => setProfileModalOpen(true)}
              aria-label="Mở hồ sơ cá nhân và đổi ảnh đại diện"
              title="Bấm để xem hồ sơ cá nhân & đổi ảnh đại diện"
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "10px",
                padding: "4px 10px 4px 5px",
                minHeight: "44px",
                borderRadius: "10px",
                border: "1px solid var(--color-border)",
                backgroundColor: "var(--color-white)",
                cursor: "pointer",
                textAlign: "left",
              }}
            >
              <UserAvatar
                src={user?.avatarUrl}
                name={user?.fullName}
                size={34}
                rounded="full"
                backgroundColor="var(--color-forest-50)"
                color="var(--color-forest-700)"
                border="1px solid var(--color-forest-200)"
              />
              <div style={{ lineHeight: 1.25 }}>
                <div
                  style={{
                    fontSize: "0.88rem",
                    fontWeight: 700,
                    color: "var(--color-dark)",
                  }}
                >
                  {user?.fullName || "Tài khoản"}
                </div>
                <div
                  style={{
                    fontSize: "0.75rem",
                    color: "var(--color-muted)",
                    fontWeight: 500,
                  }}
                >
                  {primaryRoleLabel}
                </div>
              </div>
            </button>

            <Link
              to={ROUTES.CHANGE_PASSWORD}
              aria-label="Đổi mật khẩu"
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "6px",
                minHeight: "44px",
                padding: "0 12px",
                borderRadius: "8px",
                border: "1px solid var(--color-border)",
                backgroundColor: "var(--color-white)",
                color: "var(--color-dark)",
                fontSize: "0.83rem",
                fontWeight: 600,
                textDecoration: "none",
              }}
            >
              <KeyRound size={15} />
              <span>Đổi mật khẩu</span>
            </Link>

            <button
              type="button"
              onClick={handleLogout}
              aria-label="Đăng xuất"
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: "6px",
                minHeight: "44px",
                padding: "0 14px",
                borderRadius: "8px",
                border: "1px solid var(--color-border)",
                backgroundColor: "var(--color-white)",
                color: "var(--color-danger)",
                fontSize: "0.85rem",
                fontWeight: 600,
              }}
            >
              <LogOut size={15} />
              <span>Đăng xuất</span>
            </button>
          </div>
        </header>

        <main className="ew-dashboard-main">
          <Outlet />
        </main>
      </div>

      <AccountProfileModal
        open={profileModalOpen}
        onClose={() => setProfileModalOpen(false)}
      />
    </div>
  );
};

