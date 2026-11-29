import { createContext, useCallback, useContext, useEffect, useState } from "react";
import {
  authApi,
  bootstrapAuthSession,
  setSessionExpiredHandler,
} from "../services/api";
import {
  clearAccessToken,
  purgeLegacyAuthStorage,
  setAccessToken,
} from "../services/authToken";

interface AuthContextValue {
  isAuthenticated: boolean;
  isBootstrapping: boolean;
  login: (username: string, password: string) => Promise<void>;
  logout: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [isAuthenticated, setIsAuthenticated] = useState(false);
  const [isBootstrapping, setIsBootstrapping] = useState(true);

  useEffect(() => {
    let active = true;
    purgeLegacyAuthStorage();

    setSessionExpiredHandler(() => {
      clearAccessToken();
      setIsAuthenticated(false);
    });

    bootstrapAuthSession()
      .then((token) => {
        if (active) {
          setIsAuthenticated(Boolean(token));
        }
      })
      .finally(() => {
        if (active) {
          setIsBootstrapping(false);
        }
      });

    return () => {
      active = false;
      setSessionExpiredHandler(null);
    };
  }, []);

  const login = useCallback(async (username: string, password: string) => {
    const response = await authApi.post<{ token: string }>("/auth/login", {
      username,
      password,
    });
    const { token } = response.data;
    setAccessToken(token);
    setIsAuthenticated(true);
  }, []);

  const logout = useCallback(async () => {
    try {
      await authApi.post("/auth/logout");
    } finally {
      clearAccessToken();
      purgeLegacyAuthStorage();
      setIsAuthenticated(false);
    }
  }, []);

  return (
    <AuthContext.Provider
      value={{ isAuthenticated, isBootstrapping, login, logout }}
    >
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) {
    throw new Error("useAuth deve ser utilizado dentro de AuthProvider.");
  }
  return context;
}
