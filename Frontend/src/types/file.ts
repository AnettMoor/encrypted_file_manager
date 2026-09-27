export interface FileEntity {
    id: string
    encryptedFileName: string
    fileNameNonce: string
    fileNameTag: string
    fileSize: string
    contentType: string
    storageKey: string
    contentNonce: string
    contentTag: string
}

/** Matches the backend FileResponseDto returned by GET /files */
export interface FileResponseDto {
    id: string
    fileName: string
    fileSize: number
    contentType: string
    createdAt: string | null
    createdBy: string | null
    updatedAt: string | null
    isDeleted: boolean
}