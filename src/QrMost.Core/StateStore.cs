using System.Text.Json;

namespace QrMost.Core;

public sealed record AppSettings(string DeviceName, string Folder);
public sealed record AppState(int Version, AppSettings Settings, List<Transfer> History)
{
    public static AppState Empty(string folder)
    {
        string name = Environment.MachineName;
        if (string.IsNullOrWhiteSpace(name))
            name = "Моё устройство";
        if (name.Length > 48)
            name = name[..48];

        return new AppState(1, new AppSettings(name, folder), []);
    }
}

public static class StateStore
{
    public const int HistoryLimit = 200;

    public static async Task<AppState> ReadAsync(Stream input, bool imported = false, string? fallbackFolder = null)
    {
        using var copy = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer)) > 0)
        {
            if (copy.Length + count > 4 * 1024 * 1024)
                throw new InvalidDataException("Файл состояния слишком большой.");
            copy.Write(buffer, 0, count);
        }

        copy.Position = 0;
        var state = await JsonSerializer.DeserializeAsync(copy, JsonTypes.Default.AppState);
        if (state?.Version != 1 || state.Settings is null || state.History is null
            || (fallbackFolder is null && (string.IsNullOrWhiteSpace(state.Settings.Folder) || !Path.IsPathFullyQualified(state.Settings.Folder))))
            throw new InvalidDataException("Не удалось прочитать файл состояния.");

        PairingClient.CheckName(state.Settings.DeviceName);
        var history = state.History
            .Where(item => item is not null && item.Id != Guid.Empty && !string.IsNullOrWhiteSpace(item.Name)
                && item.Name.Length <= 2000 && Enum.IsDefined(item.Kind) && Enum.IsDefined(item.Status)
                && item.Size >= 0 && item.Bytes >= 0 && item.Bytes <= item.Size
                && (item.Kind != TransferKind.Link || TransferFile.IsLink(item.Name))
                && (item.Kind != TransferKind.Text || (item.Size == 0 && TransferFile.IsText(item.Name))))
            .DistinctBy(item => (item.Id, item.Incoming))
            .Take(HistoryLimit)
            .Select(item => item with
            {
                Status = item.IsActive ? TransferStatus.Interrupted : item.Status,
                SavedPath = imported ? null : item.SavedPath
            }).ToList();
        AppSettings settings = state.Settings;
        if (fallbackFolder is not null && (string.IsNullOrWhiteSpace(settings.Folder) || !Path.IsPathFullyQualified(settings.Folder)))
            settings = settings with { Folder = fallbackFolder };
        return state with { Settings = settings, History = history };
    }

    public static Task WriteAsync(Stream output, AppState state) =>
        JsonSerializer.SerializeAsync(output, state, JsonTypes.Default.AppState);

    public static async Task SaveAsync(string path, AppState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var file = File.Create(temporary))
                await WriteAsync(file, state);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
