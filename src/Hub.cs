using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
namespace PunteriaPro;

public record Mouse(string Name, string Dpi, string Rate, string Battery, BitmapSource? Photo);

/// <summary>Lee, sin modificar nada, el perfil activo del mouse en la base de datos local de Logitech G HUB.</summary>
public static class Hub
{
    public static Mouse? Read()
    {
        var db = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LGHUB", "settings.db");
        if (!File.Exists(db)) return null;
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "select file from data order by _id desc limit 1";
        using var doc = q.ExecuteScalar() switch { byte[] b => JsonDocument.Parse(b), string s => JsonDocument.Parse(s), _ => null };
        if (doc == null) return null;
        var root = doc.RootElement;
        var active = Text(root, "profiles/auto_switching/s_last_used_profile");
        var profiles = root.GetProperty("profiles").GetProperty("profiles").EnumerateArray().ToList();
        var profile = profiles.FirstOrDefault(p => Text(p, "id") == active);
        if (profile.ValueKind == JsonValueKind.Undefined) profile = profiles.FirstOrDefault(p => p.TryGetProperty("activeForApplication", out _));
        if (profile.ValueKind == JsonValueKind.Undefined) return null;
        const string slot = "_mouse_sensitivity";
        var use = profile.GetProperty("assignments").EnumerateArray().FirstOrDefault(a => Text(a, "slotId").EndsWith(slot));
        if (use.ValueKind == JsonValueKind.Undefined) return null;
        var id = Text(use, "slotId")[..^slot.Length];
        var cards = root.GetProperty("cards").GetProperty("cards").EnumerateArray().ToList();
        JsonElement Card(string x) => cards.First(k => Text(k, "id") == x);
        var sens = Card(Text(use, "cardId")).GetProperty("mouseSensitivity");
        var set = Card(Text(sens, "presetId")).GetProperty("mouseSettings");
        var table = set.GetProperty("advancedDpiTable");
        var e = table.GetProperty("entries").GetProperty(sens.GetProperty("activeDpiIndex").ToString());
        var split = table.TryGetProperty("advancedEnabled", out var adv) && adv.ValueKind == JsonValueKind.True;
        var dpi = split && Text(e, "dpiX") != Text(e, "dpiY") ? Text(e, "dpiX") + " / " + Text(e, "dpiY") : Text(e, "dpi");
        var rate = set.TryGetProperty("reportRate", out var rr) ? Text(rr, "wirelessRate") + " Hz" : "Sin dato";
        var bat = root.TryGetProperty($"battery/{id}/percentage", out var bt) ? Text(bt, "percentage") + " %" : "Sin dato";
        var (name, photo) = Photo(id);
        return new(name ?? id, dpi, rate, bat, photo);
    }
    static string Text(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.ToString() : "";

    static (string?, BitmapSource?) Photo(string id)
    {
        var depots = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LGHUB", "depots"));
        if (!depots.Exists) return (null, null);
        foreach (var f in depots.EnumerateFiles("manifest.json", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }).OrderByDescending(f => f.LastWriteTime))
        {
            try
            {
                using var d = JsonDocument.Parse(File.ReadAllText(f.FullName));
                if (!d.RootElement.TryGetProperty("devices", out var devices)) continue;
                foreach (var m in devices.EnumerateArray().Where(m => Text(m, "modelId").Replace("_", "") == id))
                {
                    var name = System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Text(m, "modelId").Replace('_', ' '));
                    var src = m.GetProperty("resources").EnumerateArray().Where(r => Text(r, "key") == "device_image").Select(r => Text(r, "src")).FirstOrDefault();
                    if (src == null) return (name, null);
                    try
                    {
                        var i = new BitmapImage();
                        i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelHeight = 720;
                        i.StreamSource = new MemoryStream(File.ReadAllBytes(Path.Combine(f.DirectoryName!, src)));
                        i.EndInit(); i.Freeze();
                        return (name, i);
                    }
                    catch (Exception e) when (e is NotSupportedException or IOException or System.Runtime.InteropServices.COMException) { return (name, null); }
                }
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return (null, null);
    }
}
