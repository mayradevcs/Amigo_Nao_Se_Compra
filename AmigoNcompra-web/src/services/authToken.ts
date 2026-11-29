const LEGACY_TOKEN_STORAGE_KEY = "@AmigoNCompra:token";

let accessToken: string | null = null;

export function getAccessToken(): string | null {
  return accessToken;
}

export function setAccessToken(token: string | null): void {
  accessToken = token;
}

export function clearAccessToken(): void {
  accessToken = null;
}

/**
 * Defensive cleanup of legacy tokens stored in browser persistent/session storage.
 */
export function purgeLegacyAuthStorage(): void {
  try {
    window.localStorage.removeItem(LEGACY_TOKEN_STORAGE_KEY);
    window.sessionStorage.removeItem(LEGACY_TOKEN_STORAGE_KEY);
  } catch {
    // Ignore storage access errors in restricted browser contexts.
  }
}
