import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from 'react'
import { setTokenProvider } from '../api/client'
import { authApi } from '../api/auth'

// ─── Types ───────────────────────────────────────────────────────────────────

interface AuthContextValue {
  /** In-memory JWT access token — never persisted to storage */
  accessToken: string | null
  /** True while a token refresh is in flight */
  isRefreshing: boolean
  /** Store a new JWT (called after login / register / refresh) */
  setAccessToken: (jwt: string) => void
  /** Clear auth state and call the logout endpoint */
  logout: () => Promise<void>
}

// ─── Context ─────────────────────────────────────────────────────────────────

const AuthContext = createContext<AuthContextValue | null>(null)

// ─── Provider ────────────────────────────────────────────────────────────────

export function AuthProvider({ children }: { children: ReactNode }) {
  const [accessToken, setAccessTokenState] = useState<string | null>(null)
  const [isRefreshing, setIsRefreshing] = useState(false)

  // Stable ref so the axios interceptor always reads the latest token
  // without needing to re-register the provider on every render.
  const tokenRef = useRef<string | null>(null)

  const setAccessToken = useCallback((jwt: string) => {
    tokenRef.current = jwt
    setAccessTokenState(jwt)
  }, [])

  const clearAuth = useCallback(() => {
    tokenRef.current = null
    setAccessTokenState(null)
  }, [])

  const logout = useCallback(async () => {
    try {
      await authApi.logout()
    } catch {
      // Ignore logout errors — clear local state regardless
    } finally {
      clearAuth()
    }
  }, [clearAuth])

  // Register token provider + callbacks with the axios client once on mount
  useEffect(() => {
    setTokenProvider(
      () => tokenRef.current,
      () => {
        // Called by the interceptor when refresh fails — force re-login
        clearAuth()
      },
      (newJwt: string) => {
        // Called by the interceptor after a successful silent refresh
        setIsRefreshing(false)
        setAccessToken(newJwt)
      },
    )
  }, [clearAuth, setAccessToken])

  const value: AuthContextValue = {
    accessToken,
    isRefreshing,
    setAccessToken,
    logout,
  }

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

// ─── Hook ─────────────────────────────────────────────────────────────────────

/** Consume the auth context. Must be used inside <AuthProvider>. */
export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext)
  if (!ctx) {
    throw new Error('useAuth must be used within an <AuthProvider>')
  }
  return ctx
}
