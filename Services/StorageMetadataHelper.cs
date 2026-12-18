namespace FileBeam.Services;

internal static class StorageMetadataHelper
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3g2", ".3gp", ".asf", ".avi", ".flv", ".m2ts", ".m4v", ".mkv",
        ".mov", ".mp4", ".mpe", ".mpeg", ".mpg", ".mts", ".ogv", ".ts",
        ".vob", ".webm", ".wmv"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".avif", ".bmp", ".gif", ".heic", ".heif", ".ico", ".jpeg",
        ".jpg", ".png", ".svg", ".tif", ".tiff", ".webp"
    };

    public static string NormalizeFileName(string? fileName)
    {
        var safeFileName = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/'));
        return string.IsNullOrWhiteSpace(safeFileName) ? "upload" : safeFileName;
    }

    public static string ResolveResourceType(string fileName, string? contentType)
    {
        var extension = Path.GetExtension(fileName);
        if ((contentType?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ?? false) ||
            VideoExtensions.Contains(extension))
        {
            return "video";
        }

        if ((contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ?? false) ||
            ImageExtensions.Contains(extension))
        {
            return "image";
        }

        return "raw";
    }

    public static string? ResolveFormat(string fileName)
    {
        var extension = Path.GetExtension(fileName).TrimStart('.');
        return string.IsNullOrWhiteSpace(extension)
            ? null
            : extension.ToLowerInvariant();
    }
}
