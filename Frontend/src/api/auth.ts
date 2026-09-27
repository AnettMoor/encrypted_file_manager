import type { JWTResponse } from "../types";
import { apiClient } from "./client";

export const authApi = {

    //POST /api/v1/auth/login
    async login(email: string, password: string): Promise<JWTResponse> {
        const response = await apiClient.post<JWTResponse>('/auth/login', {
            email,
            password,
        })
        return response.data
    },

    //POST /api/v1/auth/register
    async register(email: string, password: string, firstName: string, lastName: string): Promise<JWTResponse> {
        const response = await apiClient.post<JWTResponse>('/auth/register', {
            email,
            password,
            firstName,
            lastName,
        })
        return response.data
    },

    //POST /api/v1/auth/refresh-token
    async refreshToken(jwt: string): Promise<JWTResponse> {
        // Refresh token is sent automatically via HttpOnly cookie
        const response = await apiClient.post<JWTResponse>('/auth/refresh-token', {
            jwt,
            refreshToken: '', // cookie is used; field required by DTO but ignored when cookie present
        })
        return response.data
    },

    //POST /api/v1/auth/logout
    async logout(): Promise<void> {
        await apiClient.post('/auth/logout')
    },
}
