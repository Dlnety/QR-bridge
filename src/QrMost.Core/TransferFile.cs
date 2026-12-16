namespace QrMost.Core;

internal sealed class TransferFile : IDisposable
{
    private readonly string folder;
    private readonly string temporary;

    public FileStream Stream { get; }

    public TransferFile(string folder)
    {
        this.folder = folder;
        Directory.CreateDirectory(folder);
        temporary = Path.Combine(folder, ".qrmost-" + Guid.NewGuid().ToString("N") + ".part");
        Stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            Wire.BlockSize, FileOptions.Asynchronous);
    }

    public string Finish(string name)
    {
        Stream.Dispose();
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        for (int index = 0; index < 1000; index++)
        {
            string candidate = Path.Combine(folder, index == 0 ? name : $"{stem} ({index}){extension}");
            try
            {
                File.Move(temporary, candidate);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate))
            {
                // У файла с таким именем уже есть владелец, пробуем следующее имя.
            }
        }
        throw new IOException("Слишком много файлов с таким именем.");
    }

    public void Dispose()
    {
        try { Stream.Dispose(); } catch (IOException) { }
        try { File.Delete(temporary); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public static bool IsName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160 || name != name.Trim()
            || name.EndsWith('.') || name.Any(character => char.IsControl(character) || "<>:\"/\\|?*".Contains(character))
            || System.Text.Encoding.UTF8.GetByteCount(name) > 230)
            return false;

        string root = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return root is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
            && !(root.Length == 4 && (root.StartsWith("COM") || root.StartsWith("LPT"))
                && "0123456789¹²³".Contains(root[3]));
    }

    public static bool IsLink(string? link) =>
        link is { Length: > 0 and <= 2000 } && !link.Any(char.IsControl)
        && Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && !string.IsNullOrWhiteSpace(uri.Host)
        && string.IsNullOrEmpty(uri.UserInfo);

    public static bool IsText(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= BridgeConnection.MaxTextLength
        && !text.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t'));
}

