using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using ZstdSharp;
namespace PunteriaPro;

/// <summary>Extrae las bajas del cuerpo comprimido de una repetición ya terminada y guarda el resultado en caché.</summary>
public static class Feed
{
    static readonly string Store = Path.Combine(Environment.GetEnvironmentVariable("PUNTERIA_DATOS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PunteriaPro"), "bajas.json");
    static readonly ConcurrentDictionary<string, List<Kill>> cache = Read();
    static readonly byte[] Magic = [0x28, 0xB5, 0x2F, 0xFD], KillMark = [0x22, 0xD9, 0x13, 0x3C, 0xBA], VictimMark = [0x22, 0xAC, 0x19, 0x0F, 0x70],
        HeadMark = [0x22, 0xC3, 0x5B, 0xA4, 0x4E], ClockMark = [0x1F, 0x07, 0xEF, 0xC9];
    const int Tail = 400;

    static ConcurrentDictionary<string, List<Kill>> Read()
    {
        try { if (File.Exists(Store)) return JsonSerializer.Deserialize<ConcurrentDictionary<string, List<Kill>>>(File.ReadAllText(Store)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }
    static string Key(string f) => Path.GetFileName(f) + "|" + new FileInfo(f).Length;
    public static List<Kill>? Cached(string file) => cache.GetValueOrDefault(Key(file));
    public static void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllText(Store, JsonSerializer.Serialize(cache));
    }

    public static List<Kill> Analyze(string file)
    {
        var raw = File.ReadAllBytes(file);
        var kills = new List<Kill>();
        var dead = new HashSet<string>();
        var clock = 0;
        byte[] keep = [];
        for (var at = raw.AsSpan().IndexOf(Magic); at >= 0;)
        {
            var step = raw.AsSpan(at + 4).IndexOf(Magic);
            var end = step < 0 ? raw.Length : at + 4 + step;
            using var o = new MemoryStream();
            o.Write(keep);
            try { using var z = new DecompressionStream(new MemoryStream(raw, at, end - at)); z.CopyTo(o); }
            catch (Exception e) when (e is ZstdException or IOException) { }
            var b = o.GetBuffer().AsSpan(0, (int)o.Length);
            var last = step < 0;
            // Lo que quede cerca del final se vuelve a mirar unido al bloque siguiente.
            var limit = last ? b.Length : Math.Max(0, b.Length - Tail);
            Scan(b, limit, kills, dead, ref clock);
            keep = last ? [] : b[limit..].ToArray();
            at = last ? -1 : end;
        }
        cache[Key(file)] = kills;
        return kills;
    }

    static void Scan(ReadOnlySpan<byte> b, int limit, List<Kill> kills, HashSet<string> dead, ref int clock)
    {
        int pos = 0, k = Find(b, KillMark, 0), c = Find(b, ClockMark, 0);
        while (Math.Min(k, c) < limit)
        {
            if (c < k)
            {
                pos = c + 4;
                if (pos + 5 <= b.Length && b[pos] == 4 && BitConverter.ToInt32(b[(pos + 1)..]) is > 0 and < 600 and var t) clock = t;
                c = Find(b, ClockMark, pos);
                continue;
            }
            pos = k + 5;
            if (Name(b, pos, out var killer, out var p) && p + 15 < b.Length && b.Slice(p + 10, 5).SequenceEqual(VictimMark)
                && Name(b, p + 15, out var victim, out p) && victim != "" && dead.Add(victim))
            {
                var rest = b.Slice(p, Math.Min(200, b.Length - p));
                var h = rest.IndexOf(HeadMark);
                kills.Add(new(killer, victim, h >= 0 && h + 6 < rest.Length && rest[h + 6] == 1, clock));
            }
            k = Find(b, KillMark, pos);
        }
    }
    static int Find(ReadOnlySpan<byte> b, byte[] mark, int from) => b[from..].IndexOf(mark) is >= 0 and var i ? from + i : int.MaxValue;
    static bool Name(ReadOnlySpan<byte> b, int at, out string name, out int next)
    {
        name = ""; next = at;
        if (at >= b.Length || b[at] > 40 || at + 1 + b[at] > b.Length) return false;
        name = Encoding.UTF8.GetString(b.Slice(at + 1, b[at]));
        next = at + 1 + b[at];
        return true;
    }
}
