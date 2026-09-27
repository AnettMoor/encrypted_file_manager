// Auth Types - mirrors ASP.NET Core backend contracts exactly

/** Request body for POST /api/v1/auth/login */
export interface LoginInfo {
  email: string
  password: string
}

/** Request body for POST /api/v1/auth/register */
export interface RegisterInfo {
  email: string
  password: string
  firstName: string
  lastName: string
}

/** Request body for POST /api/v1/auth/refresh-token */
export interface TokenRefreshInfo {
  jwt: string
  refreshToken: string
}

/** Response from login, register, refresh — refresh token is in HttpOnly cookie */
export interface JWTResponse {
  jwt: string
}

/** Decoded JWT payload claims */
export interface JwtClaims {
  sub: string           // User ID
  email: string         // User email
  given_name?: string   // First name
  family_name?: string  // Last name
  exp: number           // Expiry unix timestamp
  iat: number           // Issued at unix timestamp
  iss: string           // Issuer
  aud: string           // Audience
}

/** Auth state kept in context */
export interface AuthState {
  accessToken: string | null  // In-memory only — never persisted
  isRefreshing: boolean
}
