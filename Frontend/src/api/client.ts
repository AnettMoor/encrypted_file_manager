// axios HTTP client for API requests

import axios, {type AxiosError, type InternalAxiosRequestConfig, type AxiosRequestConfig} from 'axios'
import { type JWTResponse, type TokenRefreshInfo } from './../types/auth'

const API_VERSION = import.meta.env.VITE_API_VERSION ?? '1'
const API_BASE_URL =
  import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000'

export const API_BASE = `${API_BASE_URL}/api/v${API_VERSION}`

// track 403 to avoid multiple refresh requests
let IsRefreshInProgress = false
let onUserRefreshed: (() => void) | null = null

// Token provider for axios interceptor
let getAccessToken: (() => string | null) | null = null
let onAuthFailure: (() => void) | null = null

export function setTokenProvider(
  tokenProvider: () => string | null,
  failureCallback?: () => void,
) {
  getAccessToken = tokenProvider
  onAuthFailure = failureCallback ?? null
}

// Axios instance for API requests
export const apiClient = axios.create({
  baseURL: API_BASE,
  headers: {
    'Content-Type': 'application/json',
    Accept: 'application/json',
  },
  timeout: 30000,
})

// Request interceptor to add Authorization header
apiClient.interceptors.request.use(
  (config: InternalAxiosRequestConfig) => {
    if (getAccessToken) {
      const token = getAccessToken()

      if (token) {
        config.headers.Authorization = `Bearer ${token}`
      }
    }

    return config
  },
  (error: AxiosError) => Promise.reject(error),
)

// response interceptor to handle auth failures
apiClient.interceptors.response.use(
    response => response,
    async (error: AxiosError) => {
        const originalRequest = error.config as AxiosRequestConfig & { _retry?: boolean; }

        // 403
        if (error.response?.status === 403 && !originalRequest._retry === true) {
            //if request is in process wait for it
            if  (IsRefreshInProgress) {
                return new Promise<void>((resolve, reject) => {
                    const prev = onUserRefreshed

                    onUserRefreshed = () => {
                        if (prev) prev()
                        resolve()
                    }
                    
                    try {
                        resolve(apiClient(originalRequest))
                    } catch (RefreshError) {
                        reject(RefreshError)
                    }
                })
            }

            // mark request as retry
            originalRequest._retry = true
            IsRefreshInProgress = true

            try {
                if (onAuthFailure) onAuthFailure()
                return Promise.reject(error)
            } finally {
                IsRefreshInProgress = false
                if (onUserRefreshed) onUserRefreshed()
                onUserRefreshed = null
            }
        }

        return Promise.reject(error)
    },
)
