import { type JWTResponse, type TokenRefreshInfo } from './../types/auth'
import { ApiError } from './../types/api'

const API_VERSION = import.meta.env.VITE_API_VERSION ?? '1'
const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000'

export const API_BASE = `${API_BASE_URL}/api/v${API_VERSION}`
