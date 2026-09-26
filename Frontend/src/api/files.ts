import { apiClient } from './../api/client'

const BASE_PATH = 'files'

export const filesApi = {
    
    // GET
    async getFiles(): Promise<string[]> {
        const response = await apiClient.get<string[]>(`/${BASE_PATH}`)
        return response.data
    },

    // POST
    async uploadFile(file: File): Promise<void> {
        const formData = new FormData()
        formData.append('file', file)

        await apiClient.post(`/${BASE_PATH}/upload`, formData, {
            headers: {
                'Content-Type': 'multipart/form-data',
            },
        })
    },

    // DELETE
    async deleteFile(filename: string): Promise<void> {
        await apiClient.delete(`/${BASE_PATH}/${filename}`)
    },
}   