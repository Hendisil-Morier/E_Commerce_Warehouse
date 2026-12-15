import axios, { AxiosError } from "axios";
import type { InternalAxiosRequestConfig } from "axios";
import { ROUTES } from "@/constants/routes";
import { useAuthStore } from "@/stores/authStore";
import type { ApiResponse } from "@/types/api";
import type { AuthResponse } from "@/types/auth";

interface RetryableRequestConfig extends InternalAxiosRequestConfig {
  _retry?: boolean;
}

interface FailedQueueItem {
  resolve: (token: string) => void;
  reject: (error: unknown) => void;
}

const rawApiBaseUrl = import.meta.env.VITE_API_BASE_URL;
export const API_BASE_URL =
  rawApiBaseUrl !== undefined
    ? rawApiBaseUrl.trim()
    : import.meta.env.DEV
      ? "http://localhost:5126"
      : "";

const BASE_URL = API_BASE_URL;

const axiosClient = axios.create({
  baseURL: BASE_URL,
  headers: {
    "Content-Type": "application/json",
  },
  timeout: 60000,
});

let isRefreshing = false;
let failedQueue: FailedQueueItem[] = [];

function processQueue(error: unknown, token: string | null): void {
  for (const item of failedQueue) {
    if (error || !token) {
      item.reject(error);
    } else {
      item.resolve(token);
    }
  }
  failedQueue = [];
}

function redirectToLogin(): void {
  if (
    typeof window !== "undefined" &&
    window.location.pathname !== ROUTES.LOGIN &&
    window.location.pathname !== ROUTES.REGISTER
  ) {
    window.location.assign(ROUTES.LOGIN);
  }
}

axiosClient.interceptors.request.use(
  (config) => {
    const token = useAuthStore.getState().accessToken;
    if (token) {
      config.headers.Authorization = `Bearer ${token}`;
    }
    return config;
  },
  (error: unknown) => Promise.reject(error)
);

axiosClient.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const originalRequest = error.config as RetryableRequestConfig | undefined;
    const status = error.response?.status;
    const requestUrl = originalRequest?.url ?? "";
    const lowerUrl = requestUrl.toLowerCase();
    const isAuthEndpoint =
      lowerUrl.includes("/api/v1/auth/login") ||
      lowerUrl.includes("/api/v1/auth/register") ||
      lowerUrl.includes("/api/v1/auth/refresh") ||
      lowerUrl.includes("/api/v1/auth/google") ||
      lowerUrl.includes("/api/v1/auth/forgot-password") ||
      lowerUrl.includes("/api/v1/auth/verify-otp") ||
      lowerUrl.includes("/api/v1/auth/reset-password") ||
      lowerUrl.includes("/api/v1/auth/send-otp");

    // Không tự động ép chuyển sang /forbidden khi API phụ trả 403;
    // để ProtectedRoute bảo vệ cấp route và từng màn hình/thao tác hiển thị thông báo lỗi phù hợp.
    if (status === 403 && !isAuthEndpoint) {
      return Promise.reject(error);
    }

    // Xử lý 401 Unauthorized: thử refresh token một lần, thất bại thì về /login
    if (
      status === 401 &&
      originalRequest &&
      !isAuthEndpoint &&
      !originalRequest._retry
    ) {
      const currentRefreshToken = useAuthStore.getState().refreshToken;
      if (!currentRefreshToken) {
        useAuthStore.getState().logout();
        redirectToLogin();
        return Promise.reject(error);
      }

      if (isRefreshing) {
        return new Promise<string>((resolve, reject) => {
          failedQueue.push({ resolve, reject });
        }).then((newToken) => {
          originalRequest.headers.Authorization = `Bearer ${newToken}`;
          return axiosClient(originalRequest);
        });
      }

      originalRequest._retry = true;
      isRefreshing = true;

      try {
        const refreshRes = await axios.post<ApiResponse<AuthResponse>>(
          `${BASE_URL}/api/v1/Auth/refresh`,
          { refreshToken: currentRefreshToken },
          {
            headers: { "Content-Type": "application/json" },
            timeout: 15000,
          }
        );

        const nextAuth = refreshRes.data?.data;
        if (!nextAuth?.accessToken) {
          throw new Error("Invalid refresh token response");
        }
        useAuthStore.getState().setTokens(nextAuth);
        processQueue(null, nextAuth.accessToken);

        originalRequest.headers.Authorization = `Bearer ${nextAuth.accessToken}`;
        return axiosClient(originalRequest);
      } catch (refreshError: unknown) {
        processQueue(refreshError, null);
        useAuthStore.getState().logout();
        redirectToLogin();
        return Promise.reject(refreshError);
      } finally {
        isRefreshing = false;
      }
    }

    return Promise.reject(error);
  }
);

export default axiosClient;
