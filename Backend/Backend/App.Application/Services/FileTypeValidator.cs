using System.Text;

namespace App.Application.Services;

// Which check rejected an upload. Logged as the reason category, never returned to the client.
public enum FileTypeRejection
{
    None,
    Extension,
    Signature
}

// Restricts uploads to an allowlist of file types (A04: Insecure Design / malicious upload defence).
// The extension of the sanitised filename must be on the allowlist, and the first bytes of the
// content must match that extension's file signature, so a renamed HTML or executable file
// cannot be stored as e.g. a .png.
public static class FileTypeValidator
{
    // Enough for every signature below and for the .txt heuristic.
    private const int HeaderSize = 8 * 1024;

    private static readonly byte[] Pdf = "%PDF"u8.ToArray();
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF };
    private static readonly byte[] Gif87a = "GIF87a"u8.ToArray();
    private static readonly byte[] Gif89a = "GIF89a"u8.ToArray();
    private static readonly byte[] Zip = { 0x50, 0x4B, 0x03, 0x04 };

    // Allowed extensions and the signatures their content may start with.
    // An empty list means the type has no signature and is checked separately (.txt).
    private static readonly Dictionary<string, byte[][]> AllowedTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = new[] { Pdf },
            [".txt"] = Array.Empty<byte[]>(),
            [".png"] = new[] { Png },
            [".jpg"] = new[] { Jpeg },
            [".jpeg"] = new[] { Jpeg },
            [".gif"] = new[] { Gif87a, Gif89a },
            [".docx"] = new[] { Zip },
            [".xlsx"] = new[] { Zip },
            [".pptx"] = new[] { Zip },
            [".zip"] = new[] { Zip },
        };

    // Checks the extension of an already-sanitised filename (see FileNameValidator) and the
    // start of the content. Reads at most 8 KB and rewinds the stream, so the caller can
    // then read the full content from the beginning.
    public static async Task<FileTypeRejection> ValidateAsync(string fileName, Stream content)
    {
        if (!content.CanSeek)
            throw new ArgumentException("Upload stream must be seekable.", nameof(content));

        // Path.GetExtension only returns the last extension, so "report.pdf.html" is ".html".
        var extension = Path.GetExtension(fileName);

        if (string.IsNullOrEmpty(extension) || !AllowedTypes.TryGetValue(extension, out var signatures))
            return FileTypeRejection.Extension;

        var start = content.Position;
        var header = new byte[HeaderSize];
        var read = await content.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false);
        var wholeFileRead = content.Position == content.Length;
        content.Position = start;

        var bytes = header.AsSpan(0, read);

        var matches = signatures.Length == 0
            ? IsPlainText(bytes, wholeFileRead)
            : StartsWithAny(bytes, signatures);

        return matches ? FileTypeRejection.None : FileTypeRejection.Signature;
    }

    private static bool StartsWithAny(ReadOnlySpan<byte> bytes, byte[][] signatures)
    {
        foreach (var signature in signatures)
        {
            if (bytes.StartsWith(signature))
                return true;
        }

        return false;
    }

    // Plain text has no signature: reject binary content (null bytes) and anything that is
    // not valid UTF-8. If the file is longer than the sample, a multi-byte character cut off
    // at the end of the sample is not treated as invalid.
    private static bool IsPlainText(ReadOnlySpan<byte> bytes, bool wholeFileRead)
    {
        if (bytes.Contains((byte)0))
            return false;

        var decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            .GetDecoder();

        try
        {
            decoder.GetCharCount(bytes, flush: wholeFileRead);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
