using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace PrimeFone.Services;

public static class Paths
{
    public static string Root { get; } = Dir(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrimeFone"));
    public static string Logs { get; } = Dir(Path.Combine(Root, "logs"));
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string HistoryFile => Path.Combine(Root, "history.json");

    static string Dir(string p) { Directory.CreateDirectory(p); return p; }
}

public sealed class AppSettings
{
    public string Ramal { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>SIP password, encrypted for the current Windows user (DPAPI).</summary>
    public string? ProtectedPassword { get; set; }
    public bool RememberLogin { get; set; } = true;
    public int InputDevice { get; set; } = -1;
    public int OutputDevice { get; set; } = -1;
    /// <summary>Calls whose caller ID matches one of these numbers are answered automatically
    /// (the Nvoip panel rings the extension first when you dial from it).</summary>
    public string AutoAnswerNumbers { get; set; } = "551129420108";
    public bool AutoAnswerEnabled { get; set; } = true;
    /// <summary>Set once the first run has turned on start-with-Windows.</summary>
    public bool StartupConfigured { get; set; }
    /// <summary>Add Brazil's country code (55) to numbers typed with DDD only.</summary>
    public bool Add55 { get; set; } = true;
    public bool DoNotDisturb { get; set; }
    public bool AutoAnswerAll { get; set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(Paths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Paths.SettingsFile)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save() => File.WriteAllText(Paths.SettingsFile, JsonSerializer.Serialize(this, Json));

    public string? GetPassword()
    {
        if (string.IsNullOrEmpty(ProtectedPassword)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch { return null; }
    }

    public void SetPassword(string? password) => ProtectedPassword = string.IsNullOrEmpty(password)
        ? null
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));

    public bool IsAutoAnswer(string? number, string? displayName)
    {
        if (!AutoAnswerEnabled) return false;
        var list = AutoAnswerNumbers.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return list.Any(n => n == number || n == displayName);
    }
}

public static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "PrimeFone";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(Name) is string;
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(Name, $"\"{Environment.ProcessPath}\" --minimized");
        else k.DeleteValue(Name, false);
    }
}

public enum CallDirection { Outgoing, Incoming, Missed }

public sealed class CallRecord
{
    public string Number { get; set; } = "";
    public string? Name { get; set; }
    public CallDirection Direction { get; set; }
    public DateTime Start { get; set; }
    public int DurationSeconds { get; set; }
    public string? Result { get; set; }
}

public static class CallHistory
{
    static readonly object Lock = new();

    public static List<CallRecord> Load()
    {
        lock (Lock)
        {
            try
            {
                if (File.Exists(Paths.HistoryFile))
                    return JsonSerializer.Deserialize<List<CallRecord>>(File.ReadAllText(Paths.HistoryFile)) ?? new();
            }
            catch { }
            return new();
        }
    }

    public static void Clear()
    {
        lock (Lock) { try { File.Delete(Paths.HistoryFile); } catch { } }
    }

    public static void Add(CallRecord r)
    {
        lock (Lock)
        {
            var list = Load();
            list.Insert(0, r);
            if (list.Count > 300) list.RemoveRange(300, list.Count - 300);
            File.WriteAllText(Paths.HistoryFile, JsonSerializer.Serialize(list));
        }
    }
}

/// <summary>Plain-text SIP log under %APPDATA%\PrimeFone\logs, kept under ~5 MB.</summary>
public static class Log
{
    static readonly object Lock = new();
    static string FilePath => Path.Combine(Paths.Logs, "primefone.log");

    public static void Write(string text)
    {
        lock (Lock)
        {
            try
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 5_000_000)
                    File.Move(FilePath, Path.Combine(Paths.Logs, "primefone.old.log"), true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
