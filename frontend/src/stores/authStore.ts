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
            email: data.email,
            role: data.role || "Customer",
            roles: data.roles || ["Customer"],
          },
          accessToken: data.accessToken,
          refreshToken: data.refreshToken,
          isAuthenticated: true,
        });
      },

      setTokens: (data: AuthResponse) => {
        set({
          user: {
            userId: data.userId,
            fullName: data.fullName,
            email: data.email,
            role: data.role || "Customer",
            roles: data.roles || ["Customer"],
          },
          accessToken: data.accessToken,
          refreshToken: data.refreshToken,
          isAuthenticated: true,
        });
      },

      logout: () => {
        queryClient.clear();
        rotateSessionOnLogout();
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
