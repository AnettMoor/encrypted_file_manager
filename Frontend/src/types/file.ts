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