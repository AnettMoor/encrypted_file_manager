import { apiClient } from './../api/client'
import type { FileResponseDto } from '../types/file'

const BASE_PATH = 'files'

export const filesApi = {
    
    // GET — optional search filters by file name (case-insensitive, matched server-side)
    async getFiles(search?: string): Promise<FileResponseDto[]> {
        const response = await apiClient.get<FileResponseDto[]>(`/${BASE_PATH}`, {
            params: search ? { search } : undefined,
        })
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

    // DELETE by GUID id — soft delete, moves the file to the trash
    async deleteFile(id: string): Promise<void> {
        await apiClient.delete(`/${BASE_PATH}/${id}`)
    },

    // GET /deleted — files in the trash
    async getDeletedFiles(): Promise<FileResponseDto[]> {
        const response = await apiClient.get<FileResponseDto[]>(`/${BASE_PATH}/deleted`)
        return response.data
    },

    // POST /{id}/restore — move a file back out of the trash
    async restoreFile(id: string): Promise<void> {
        await apiClient.post(`/${BASE_PATH}/${id}/restore`)
    },

    // DELETE /{id}/permanent — permanently delete a file in the trash
    async purgeFile(id: string): Promise<void> {
        await apiClient.delete(`/${BASE_PATH}/${id}/permanent`)
    },

    // DELETE /deleted — permanently delete everything in the trash
    async emptyTrash(): Promise<void> {
        await apiClient.delete(`/${BASE_PATH}/deleted`)
    },
}   