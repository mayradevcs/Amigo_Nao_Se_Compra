import axios, { type AxiosError, type InternalAxiosRequestConfig } from "axios";
import { clearAccessToken, getAccessToken, setAccessToken } from "./authToken";

const API_BASE_URL = import.meta.env.VITE_API_URL || "/api";

interface RetryableRequestConfig extends InternalAxiosRequestConfig {
  _retry?: boolean;
}

export const authApi = axios.create({
  baseURL: API_BASE_URL,
  withCredentials: true,
});

const api = axios.create({
  baseURL: API_BASE_URL,
  withCredentials: true,
});

let activeRefreshPromise: Promise<string | null> | null = null;
let initialBootstrapPromise: Promise<string | null> | null = null;
let sessionExpiredHandler: (() => void) | null = null;

export function setSessionExpiredHandler(handler: (() => void) | null): void {
  sessionExpiredHandler = handler;
}

export async function refreshAccessToken(): Promise<string | null> {
  if (!activeRefreshPromise) {
    activeRefreshPromise = authApi
      .post<{ token: string }>("/auth/refresh")
      .then((response) => {
        const nextToken = response.data?.token;
        if (!nextToken) {
          clearAccessToken();
          return null;
        }
        setAccessToken(nextToken);
        return nextToken;
      })
      .catch(() => {
        clearAccessToken();
        return null;
      })
      .finally(() => {
        activeRefreshPromise = null;
      });
  }

  return activeRefreshPromise;
}

/**
 * Single-flight session restoration on initial mount (safe under React.StrictMode double-effects).
 */
export function bootstrapAuthSession(): Promise<string | null> {
  if (getAccessToken()) {
    return Promise.resolve(getAccessToken());
  }

  if (!initialBootstrapPromise) {
    initialBootstrapPromise = refreshAccessToken();
  }

  return initialBootstrapPromise;
}

api.interceptors.request.use((config) => {
  const token = getAccessToken();
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

api.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const originalRequest = error.config as RetryableRequestConfig | undefined;
    const requestUrl = originalRequest?.url ?? "";

    const isAuthRoute =
      requestUrl.includes("/auth/login") ||
      requestUrl.includes("/auth/refresh") ||
      requestUrl.includes("/auth/logout");

    if (
      error.response?.status === 401 &&
      originalRequest &&
      !originalRequest._retry &&
      !isAuthRoute
    ) {
      originalRequest._retry = true;

      const newToken = await refreshAccessToken();
      if (newToken) {
        originalRequest.headers.Authorization = `Bearer ${newToken}`;
        return api(originalRequest);
      }

      clearAccessToken();
      sessionExpiredHandler?.();
    }

    return Promise.reject(error);
  },
);

export default api;
