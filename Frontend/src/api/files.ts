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

    // GET /{id}/download — streams the decrypted file and triggers a browser download
    async downloadFile(id: string, fileName: string): Promise<void> {
        const response = await apiClient.get(`/${BASE_PATH}/${id}/download`, {
            responseType: 'blob',
        })
        const url = URL.createObjectURL(response.data as Blob)
        const a = document.createElement('a')
        a.href = url
        a.download = fileName
        document.body.appendChild(a)
        a.click()
        a.remove()
        URL.revokeObjectURL(url)
    },

    // DELETE by GUID id
    async deleteFile(id: string): Promise<void> {
        await apiClient.delete(`/${BASE_PATH}/${id}`)
    },
}   