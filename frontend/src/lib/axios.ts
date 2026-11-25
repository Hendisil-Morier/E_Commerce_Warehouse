/**
 * Axios HTTP client library and error typing.
 */
import axios, { AxiosError } from "axios";
/**
 * Internal Axios configuration type for attaching retry flags.
 */
import type { InternalAxiosRequestConfig } from "axios";
/**
 * Application route constants used for navigation checks and redirects.
 */
import { ROUTES } from "@/constants/routes";
/**
 * Global authentication state store managing tokens and user credentials.
 */
import { useAuthStore } from "@/stores/authStore";
/**
 * Generic API response envelope type returned by backend endpoints.
 */
import type { ApiResponse } from "@/types/api";
/**
 * Authentication payload type returned during login and refresh operations.
 */
import type { AuthResponse } from "@/types/auth";

/**
 * Configuration interface extending Axios request config with a retry marker.
 */
interface RetryableRequestConfig extends InternalAxiosRequestConfig {
  _retry?: boolean;
}

/**
 * Queue item holding promise callbacks for requests waiting on token refresh completion.
 */
interface FailedQueueItem {
  resolve: (token: string) => void;
  reject: (error: unknown) => void;
}

/**
 * Base URL for API requests resolved from environment or defaulting to localhost.
 */
export const API_BASE_URL =
  import.meta.env.VITE_API_BASE_URL || "http://localhost:5126";

const BASE_URL = API_BASE_URL;

/**
 * Pre-configured Axios instance with default headers and request timeout.
 */
const axiosClient = axios.create({
  baseURL: BASE_URL,
  headers: {
    "Content-Type": "application/json",
  },
  timeout: 15000,
});

let isRefreshing = false;
let failedQueue: FailedQueueItem[] = [];

/**
 * Resolves or rejects all pending queued requests once token refresh completes or fails.
 *
 * @param error - The refresh failure error, or null if refresh succeeded.
 * @param token - The newly issued access token, or null on failure.
 */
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

/**
 * Redirects the user to the login page if not already on an authentication route.
 */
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
    const isAuthEndpoint =
      requestUrl.includes("/api/v1/Auth/login") ||
      requestUrl.includes("/api/v1/Auth/register") ||
      requestUrl.includes("/api/v1/Auth/refresh");

    // Xử lý 403 Forbidden cho các request nghiệp vụ:
    // Từ chối promise trực tiếp để component UI hoặc route handler tự xử lý thông báo lỗi thay vì chuyển hướng cưỡng bức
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

        const nextAuth = refreshRes.data.data;
        useAuthStore.getState().setAuth(nextAuth);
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
