using System.Text;
using System.Text.Json;

namespace MinuAI.Core;

/// <summary>
/// Owns the data folder and persists <see cref="AppState"/> as one JSON file.
/// Writes go to a temporary file first, so a crash never leaves half a state.
/// </summary>
public sealed class Store
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _gate = new();

    public Store(string? dataDir = null)
    {
        DataDir = string.IsNullOrWhiteSpace(dataDir)
            ? Environment.GetEnvironmentVariable("MINUAI_DATA_DIR") is { Length: > 0 } custom
                ? custom
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MinuAI")
            : dataDir;
        Directory.CreateDirectory(DataDir);
    }

    public string DataDir { get; }
    public string StatePath => Path.Combine(DataDir, "state.json");
    public string LogPath => Path.Combine(DataDir, "app.log");

    public AppState Load()
    {
        lock (_gate)
        {
            if (!File.Exists(StatePath)) return new AppState();
            try
            {
                var json = File.ReadAllText(StatePath, Encoding.UTF8);
                return JsonSerializer.Deserialize<AppState>(json, Options) ?? new AppState();
            }
            catch (Exception ex)
            {
                // Keep the broken file for inspection instead of silently deleting it.
                var backup = Path.Combine(DataDir,
                    "state.corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ".json");
                try { File.Move(StatePath, backup, overwrite: true); } catch { }
                Log("state.json could not be read: " + ex.Message);
                return new AppState();
            }
        }
    }

    public void Save(AppState state)
    {
        lock (_gate)
        {
            var json = JsonSerializer.Serialize(state, Options);
            var temp = StatePath + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, StatePath, overwrite: true);
        }
    }

    /// <summary>Appends a line to app.log. Callers must never pass secrets.</summary>
    public void Log(string message)
    {
        try
        {
            var line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine;
            File.AppendAllText(LogPath, line, new UTF8Encoding(false));
        }
        catch
        {
            // Logging must never break the app.
        }
    }
}
