import { apiClient } from './../api/client'
import type { FileResponseDto } from '../types/file'

const BASE_PATH = 'files'

export const filesApi = {
    
    // GET
    async getFiles(): Promise<FileResponseDto[]> {
        const response = await apiClient.get<FileResponseDto[]>(`/${BASE_PATH}`)
        return response.data
    },

    // POST
    async uploadFile(file: File): Promise<void> {
        const formData = new FormData()
        formData.append('file', file)

        await apiClient.post(`/${BASE_PATH}`, formData, {
            transformRequest: [
                (data, headers) => {
                    if (headers) {
                        delete headers['Content-Type']
                        delete headers.post?.['Content-Type']
                    }
                    return data
                },
            ],
        })
    },

    // DELETE by GUID id
    async deleteFile(id: string): Promise<void> {
        await apiClient.delete(`/${BASE_PATH}/${id}`)
    },
}   