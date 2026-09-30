using App.Application.Interfaces;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace App.Infrastructure.Converters;

// The database column stores a Base64-encoded AES-256-GCM ciphertext; the plaintext
// never leaves the application process, so it is encrypted: on the network, in db memory, on disk
public sealed class EncryptedConverter : ValueConverter<string?, string?>
{
    public EncryptedConverter(IColumnEncryptionService columnEncryptionService)
        : base(
            // model → provider  (write path: encrypt before sending to DB)
            plaintext  => columnEncryptionService.Encrypt(plaintext),
            // provider → model  (read path: decrypt after reading from DB)
            ciphertext => columnEncryptionService.Decrypt(ciphertext))
    {
    }
}
