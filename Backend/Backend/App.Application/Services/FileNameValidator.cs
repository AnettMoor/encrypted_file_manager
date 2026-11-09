namespace App.Application.Services;

// Validates client-supplied upload filenames (A03: Injection / XSS defence in depth).
// React already escapes filenames when rendering, but rejecting markup, path and control
// characters at the API boundary means a stored filename can never carry an HTML/script
// payload or a path traversal sequence, whichever client later displays it.
public static class FileNameValidator
{
    public const int MaxLength = 255;

    // Windows-reserved + HTML-significant characters. '/' and '\' are already removed
    // by Path.GetFileName but are listed so a raw name containing them is rejected.
    private static readonly char[] ForbiddenChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*', '&', '\'', '`' };

    // Returns the cleaned filename, or null with an error message if it is not acceptable.
    public static string? Validate(string? rawFileName, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            error = "File name is required.";
            return null;
        }

        // Strip any client-supplied directory component (some browsers send full paths).
        var fileName = Path.GetFileName(rawFileName.Trim());

        if (fileName.Length == 0 || fileName.Trim('.').Length == 0)
        {
            error = "File name is invalid.";
            return null;
        }

        if (fileName.Length > MaxLength)
        {
            error = $"File name must be at most {MaxLength} characters.";
            return null;
        }

        if (fileName.Any(char.IsControl) || fileName.IndexOfAny(ForbiddenChars) >= 0)
        {
            error = "File name contains characters that are not allowed: < > : \" / \\ | ? * & ' `";
            return null;
        }

        return fileName;
    }
}
