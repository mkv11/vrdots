namespace VRTochki;

/// <summary>
/// Holds the current settings, tells listeners when they change and keeps the file up to date.
/// Saving waits half a second after the last change, so dragging a slider writes the file once.
/// </summary>
public sealed class SettingsStore : IDisposable
{
    private const int SaveDelayMs = 500;

    private readonly string _path;
    private readonly object _gate = new();      // guards the settings; never held during disk I/O
    private readonly object _disk = new();      // one writer at a time, so an older save cannot land last
    private readonly System.Threading.Timer _saveTimer;
    private volatile Settings _current;
    private bool _dirty, _disposed;

    /// <summary>Raised on whichever thread made the change.</summary>
    public event Action? Changed;

    public Settings Current => _current;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VRTochki", "settings.json");

    public SettingsStore(string path)
    {
        _path = path;
        _current = Load(path);
        _saveTimer = new System.Threading.Timer(_ => Flush());
    }

    public void Update(Func<Settings, Settings> change)
    {
        lock (_gate)
        {
            Settings next = change(_current).Sanitized();
            // Records compare the hotkey table by reference, so compare the saved form instead.
            if (next.ToJson() == _current.ToJson()) return;
            _current = next;
            _dirty = true;
            if (!_disposed) _saveTimer.Change(SaveDelayMs, Timeout.Infinite);
        }
        Changed?.Invoke();
    }

    /// <summary>Writes pending changes now. Failing to save must never take the program down.</summary>
    public void Flush()
    {
        lock (_disk)
        {
            string json;
            lock (_gate)
            {
                if (!_dirty) return;
                json = _current.ToJson();
                _dirty = false;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temp = _path + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                lock (_gate) _dirty = true;   // the next change or the exit tries again
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _saveTimer.Dispose();
        Flush();
    }

    private static Settings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new Settings();
            if (Settings.FromJson(File.ReadAllText(path)) is { } loaded) return loaded;
            // Keep the unreadable file for inspection instead of silently overwriting it.
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return new Settings();
    }
}
