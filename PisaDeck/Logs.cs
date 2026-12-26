using Microsoft.Win32;
using System.Text;
using System.Text.Json;

namespace PisaDeck;

public record Settings(string Folder = "", string Code = "", int? Player = null, bool Pin = true,
    bool Installed = false, string Consent = "unset", DateTime? ConsentTime = null, string[]? Enabled = null,
    string Skip = "", DateTime? NextCheck = null, string Location = "", double? Left = null, double? Top = null,
    double? OpponentLeft = null, double? OpponentTop = null)
{
    public static string Home => AppContext.GetData("PisaDeck.TestRoot") as string ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PisaDeck");
    static string FileName => Path.Combine(Home, "settings.json");

    public Settings WithConsent(bool yes) => this with {Consent = yes ? "allowed-v1" : "local", ConsentTime = DateTime.UtcNow};

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FileName) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) is
                { Folder: not null, Code: not null, Player: null or 1 or 2 } s) return s;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Home);
        File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FileName + ".tmp",FileName,true);
    }
}

public static class LogPaths
{
    static IEnumerable<string?> Candidates()
    {
        yield return Environment.GetEnvironmentVariable("HEARTHSTONE_LOGS");
        foreach (var key in new[] {
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone",
            @"HKEY_CURRENT_USER\Software\Blizzard Entertainment\Hearthstone" })
            foreach (var name in new[] { "InstallLocation", "InstallPath" })
                yield return Registry.GetValue(key, name, null) as string;
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            yield return Path.Combine(Environment.GetFolderPath(folder), "Hearthstone");
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            foreach (var sub in new[] { "Hearthstone", @"Games\Hearthstone", @"Program Files (x86)\Hearthstone" })
                yield return Path.Combine(drive.Name, sub);
    }

    public static string? Resolve(string folder)
    {
        foreach (var path in string.IsNullOrWhiteSpace(folder) ? Candidates() : new[] { folder })
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var logs = Path.Combine(path, "Logs");
            if (Directory.Exists(logs)) return logs;
            if (Directory.Exists(path) && (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)).Equals("Logs",
                    StringComparison.OrdinalIgnoreCase) || Latest(path) != null || folder != "")) return path;
        }
        return null;
    }

    public static FileInfo? Latest(string folder)
    {
        var root = new DirectoryInfo(folder);
        if (!root.Exists) return null;
        return root.EnumerateDirectories("Hearthstone_*").Prepend(root)
            .Select(d => new FileInfo(Path.Combine(d.FullName, "Power.log")))
            .Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.FullName)
            .FirstOrDefault();
    }
}

public sealed record Update(Snapshot State, string Status, string Path);
public sealed class LogReader(Settings options)
{
    static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);

    public event Action<Game>? Recorded;
    Tracker? tracker;
    string file = "";
    long offset;
    DateTime created, written, deckTime;
    long deckLength;
    string? root;
    bool retry;
    public Update? Poll()
    {
        if (root == null || !Directory.Exists(root)) root = LogPaths.Resolve(options.Folder);
        var latest = root == null ? null : LogPaths.Latest(root);
        if (latest == null)
        {
            tracker = null;
            return new(Snapshot.Empty, root == null ? "请在设置中选择日志目录" : "等待 Power.log", root ?? "");
        }
        var decks = new FileInfo(Path.Combine(latest.DirectoryName!, "Decks.log"));
        long bytes = decks.Exists ? decks.Length : 0;
        bool reset = tracker == null || file != latest.FullName || created != latest.CreationTimeUtc
            || latest.Length < offset || (latest.Length == offset && written != latest.LastWriteTimeUtc);
        bool reloadDecks = (deckTime != decks.LastWriteTimeUtc || bytes != deckLength) && options.Code == "";
        if (!reset && !reloadDecks && latest.Length == offset && !retry) return null;
        using var stream = Open(latest.FullName);
        if (reset || reloadDecks)
        {
            string deckLines = "";
            if (decks.Exists)
            {
                using var reader = new StreamReader(Open(decks.FullName));
                deckLines = reader.ReadToEnd();
            }
            var log = new DeckLog(deckLines.Split('\n'));
            if (reset)
            {
                tracker = new(log, Deck.Decode(options.Code), options.Player);
                var session = MatchInfo.Session(latest);
                tracker.Recorded += m => Recorded?.Invoke(m.Summary(session));
                offset = 0;
                file = latest.FullName;
                created = latest.CreationTimeUtc;
            }
            else tracker!.UpdateDecks(log);
            deckLength = bytes;
            deckTime = decks.LastWriteTimeUtc;
        }
        // Commit only newline-terminated records. UTF-8 characters may straddle writes.
        stream.Position = offset;
        byte[] buffer = new byte[128 * 1024];
        int used = 0;
        while (true)
        {
            int read = stream.Read(buffer, used, buffer.Length - used);
            if (read == 0) break;
            int end = used + read;
            int start = 0;
            for (int i = used; i < end; i++)
            {
                if (buffer[i] != '\n') continue;
                tracker!.Read(Encoding.UTF8.GetString(buffer, start, i - start));
                start = i + 1;
            }
            offset += start;
            used = end - start;
            if (used == buffer.Length)
            {
                if (used >= 4194304) throw new InvalidDataException("日志行过长");
                Array.Resize(ref buffer, buffer.Length * 2);
            }
            Buffer.BlockCopy(buffer, start, buffer, 0, used);
        }
        written = latest.LastWriteTimeUtc;
        retry = false;
        return new(tracker!.State(), "正在监听", file);
    }

    public async Task Watch(Action<Update> publish, CancellationToken stop)
    {
        Update? last = null;
        while (!stop.IsCancellationRequested)
        {
            Update? update;
            try { update = Poll(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                retry = true;
                update = new(last?.State ?? Snapshot.Empty, "读取失败，正在重试", ex.Message);
            }
            if (update != null && update != last)
            {
                publish(update);
                last = update;
            }
            await Task.Delay(400, stop);
        }
    }
}
