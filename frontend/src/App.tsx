import React, { useEffect } from "react";
import { GoogleOAuthProvider } from "@react-oauth/google";
import { QueryClientProvider } from "@tanstack/react-query";
import { ToastProvider } from "@/components/ui/ToastProvider";
import { useMyProfile } from "@/features/customer/hooks/useUserProfile";
import { useNotificationRealtime } from "@/features/notifications/hooks/useNotifications";
import { queryClient } from "@/lib/queryClient";
import { AppRouter } from "@/routes/AppRouter";
import { useAuthStore } from "@/stores/authStore";

const googleClientId = import.meta.env.VITE_GOOGLE_CLIENT_ID?.trim();

const NotificationRealtimeBridge: React.FC = () => {
  useNotificationRealtime();
  return null;
};

const AuthProfileSyncBridge: React.FC = () => {
  const isAuthenticated = useAuthStore((state) => state.isAuthenticated);
  const { data: profile } = useMyProfile(isAuthenticated);

  useEffect(() => {
    if (!isAuthenticated || !profile) return;
    useAuthStore.getState().updateUser({
      fullName: profile.fullName,
      username: profile.username ?? undefined,
      phoneNumber: profile.phoneNumber ?? undefined,
      avatarUrl: profile.avatarUrl ?? null,
      roles: profile.roles.length > 0 ? profile.roles : undefined,
    });
  }, [isAuthenticated, profile]);

  return null;
};

export default function App(): React.JSX.Element {
  const appTree = (
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <AuthProfileSyncBridge />
        <NotificationRealtimeBridge />
        <AppRouter />
      </ToastProvider>
    </QueryClientProvider>
  );

  if (!googleClientId) {
    return appTree;
  }

  return <GoogleOAuthProvider clientId={googleClientId}>{appTree}</GoogleOAuthProvider>;
}
