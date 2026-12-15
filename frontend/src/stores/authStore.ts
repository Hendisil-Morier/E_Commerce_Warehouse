import { create } from "zustand";
import { persist } from "zustand/middleware";
import { queryClient } from "@/lib/queryClient";
import type { User, AuthResponse } from "@/types/auth";
import { rotateSessionOnLogout } from "@/utils/behaviorTracker";

interface AuthState {
  user: User | null;
  accessToken: string | null;
  refreshToken: string | null;
  isAuthenticated: boolean;
  setAuth: (data: AuthResponse) => void;
  updateUser: (patch: Partial<User>) => void;
  setTokens: (data: AuthResponse) => void;
  logout: () => void;
}

export const useAuthStore = create<AuthState>()(
  persist(
    (set) => ({
      user: null,
      accessToken: null,
      refreshToken: null,
      isAuthenticated: false,

      setAuth: (data: AuthResponse) => {
        queryClient.clear();
        set({
          user: {
            userId: data.userId,
            fullName: data.fullName,
            username: data.username,
            email: data.email,
            avatarUrl: data.avatarUrl ?? null,
            role: data.role || "Customer",
            roles: data.roles || ["Customer"],
          },
          accessToken: data.accessToken,
          refreshToken: data.refreshToken,
          isAuthenticated: true,
        });
      },

      updateUser: (patch: Partial<User>) => {
        set((state) =>
          state.user
            ? {
                user: {
                  ...state.user,
                  ...patch,
                },
              }
            : state
        );
      },

      setTokens: (data: AuthResponse) => {
        set((state) => ({
          user: {
            userId: data.userId,
            fullName: data.fullName,
            username: data.username ?? state.user?.username,
            email: data.email,
            avatarUrl: data.avatarUrl ?? state.user?.avatarUrl ?? null,
            role: data.role || "Customer",
            roles: data.roles || ["Customer"],
          },
          accessToken: data.accessToken,
          refreshToken: data.refreshToken,
          isAuthenticated: true,
        }));
      },

      logout: () => {
        queryClient.clear();
        rotateSessionOnLogout();
        try {
          if (typeof window !== "undefined") {
            window.sessionStorage.removeItem("ew_storefront_chat_messages_v1");
          }
        } catch {
          // ignore storage access errors
        }
        set({
          user: null,
          accessToken: null,
          refreshToken: null,
          isAuthenticated: false,
        });
      },
    }),
    {
      name: "ecommerce-auth-storage",
    }
  )
);
