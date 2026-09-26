import type { JWTResponse } from "../types";
import { apiClient } from "./client";

export const authApi = {

    //POST /api/v1/identity/account/login
    async login(username: string, password: string): Promise<JWTResponse> {
        const response = await apiClient.post<JWTResponse>('/identity/account/login', {
            username,
            password,
        })
        return response.data
    },

    //POST /api/v1/identity/account/register
    async register(username: string, password: string, firstname: string, lastname: string): Promise<JWTResponse> {
        const response = await apiClient.post<JWTResponse>('/identity/account/register', {
            username,
            password,
            firstname,
            lastname,
        })
        return response.data
    },

    //POST /api/v1/identity/account/refreshtokendata
    async refreshToken(jwt: string, refreshToken: string): Promise<JWTResponse> {
        const response = await apiClient.post<JWTResponse>('/identity/account/refreshtokendata', {
            jwt,
            refreshToken,
        })
        return response.data
    },

    //POST /api/v1/identity/account/logout
    async logout(refreshToken: string): Promise<void> {
        await apiClient.post('/identity/account/logout', {
            refreshToken,
        })
    },
}