using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;
namespace PunteriaPro;

public record Kill(string Killer, string Victim, bool Head, int Clock);
public record Player(string Id, string Name, string Operator, bool Attack, bool Ally);
public record Round(int Number, int Own, int Enemy, int StartOwn, int StartEnemy, List<Player> Players, string MyId, bool Custom, string File, List<Kill>? Kills)
{
    public Player? Me => Players.FirstOrDefault(p => p.Id == MyId);
    public bool Won => Own > StartOwn;
}
public record Match(DateTime Date, List<Round> Rounds, bool Live)
{
    public Round Last => Rounds[^1];
    public string Fecha => Date.ToString("dd/MM/yyyy HH:mm");
    public string Tipo => Live ? "Privada en vivo" : Last.Custom ? "Personalizada" : "En línea";
    // Una partida puede quedar a medias: solo se informa de quién iba por delante.
    public string Resultado => Last.Own > Last.Enemy ? "Ganando" : Last.Own < Last.Enemy ? "Perdiendo" : "Empate";
    public bool Analizada => Rounds.All(r => r.Kills != null);
    public string Marcador => $"{Last.Own} - {Last.Enemy}";
    public IEnumerable<Player> People => Rounds.SelectMany(r => r.Players).DistinctBy(p => p.Id);
}

/// <summary>Lee solo la cabecera, sin comprimir, de las repeticiones que guarda el propio juego.</summary>
public static class Replays
{
    const int HeaderLimit = 512 * 1024;
    // Una ronda dura menos que esto. Una partida en línea nunca se muestra mientras sigue en curso.
    static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);

    public static string? FindGame()
    {
        var c = new List<string>();
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
        {
            c.Add(steam);
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                c.AddRange(File.ReadLines(vdf).Where(l => l.TrimStart().StartsWith("\"path\"")).Select(l => l.Split('"')[3].Replace(@"\\", @"\")));
            c = c.Select(x => Path.Combine(x, "steamapps", "common", "Tom Clancy's Rainbow Six Siege")).ToList();
        }
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        foreach (var n in k?.GetSubKeyNames() ?? [])
            if (k!.OpenSubKey(n)?.GetValue("InstallDir") is string d && d.Contains("Rainbow Six Siege")) c.Add(d);
        return c.FirstOrDefault(d => File.Exists(Path.Combine(d, "RainbowSix.exe")));
    }

    public static List<Match> Load(string? game, bool running)
    {
        var list = new List<Match>();
        var root = game == null ? null : Path.Combine(game, "MatchReplay");
        if (!Directory.Exists(root)) return list;
        foreach (var dir in new DirectoryInfo(root).GetDirectories("Match-*"))
        {
            try
            {
                var files = dir.GetFiles("*.rec").OrderBy(f => f.Name).ToList();
                if (files.Count == 0) continue;
                var live = running && DateTime.UtcNow - files.Max(f => f.LastWriteTimeUtc) < Quiet;
                // No abre una ronda que el juego pueda estar escribiendo todavía.
                if (live) files.RemoveAll(f => DateTime.UtcNow - f.LastWriteTimeUtc < TimeSpan.FromSeconds(8));
                var rounds = files.Select(f => Parse(f.FullName)).OfType<Round>().OrderBy(r => r.Number).ToList();
                if (live && !rounds.All(r => r.Custom)) continue;
                if (rounds.Count > 0 && dir.Name.Length >= 25 &&
                    DateTime.TryParseExact(dir.Name.Substring(6, 19), "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    list.Add(new Match(date, rounds, live));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // Solo la más reciente puede estar en vivo; la anterior ya terminó aunque sea de hace minutos.
        return list.OrderByDescending(m => m.Date).Select((m, i) => i == 0 ? m : m with { Live = false }).ToList();
    }

    static Round? Parse(string file)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var b = new byte[Math.Min(s.Length, HeaderLimit)];
        s.ReadExactly(b);
        if (!b.AsSpan().StartsWith("dissect"u8)) return null;
        var p = b.AsSpan().IndexOf("playerid"u8) - 8;
        if (p < 0) return null;
        string? Next()
        {
            if (p + 8 > b.Length) return null;
            var n = BitConverter.ToInt64(b, p);
            if (n < 0 || n > 512 || p + 8 + n > b.Length) return null;
            var t = Encoding.UTF8.GetString(b, p + 8, (int)n);
            p += 8 + (int)n;
            return t;
        }
        var global = new Dictionary<string, string>();
        var people = new List<Dictionary<string, string>>();
        string[] own = ["playerid", "profileid", "playername", "team", "heroname", "alliance", "roleimage", "rolename", "roleportrait"];
        while (Next() is { Length: > 0 } key && key.All(char.IsAsciiLetterOrDigit) && Next() is { } value)
        {
            if (key == "playerid") people.Add([]);
            if (own.Contains(key) && people.Count > 0) people[^1][key] = value; else global[key] = value;
        }
        int G(string k) => int.TryParse(global.GetValueOrDefault(k), out var v) ? v : 0;
        if (!global.ContainsKey("teamscore0")) return null;
        // playerid cambia en cada sesión; profileid identifica siempre a la misma cuenta.
        static string Id(Dictionary<string, string> d) => d.GetValueOrDefault("profileid") is { Length: > 0 } x ? x : d["playerid"];
        var mine = people.FirstOrDefault(d => d["playerid"] == global.GetValueOrDefault("recordingplayerid"));
        if (mine == null) return null;
        var me = Id(mine);
        // team es el equipo (0 o 1) durante toda la partida; alliance es el bando de la ronda: 3 ataque, 4 defensa.
        var team = mine.GetValueOrDefault("team", "0");
        var players = people.Select(d => new Player(Id(d), d.GetValueOrDefault("playername", "?"), d.GetValueOrDefault("rolename", "?"),
            d.GetValueOrDefault("alliance") == "3", d.GetValueOrDefault("team") == team)).ToList();
        int a = team == "1" ? 1 : 0, e = 1 - a;
        return new Round(G("roundnumber"), G("teamscore" + a), G("teamscore" + e), G("startingteamscore" + a), G("startingteamscore" + e), players, me, G("matchtype") == 4, file, Feed.Cached(file));
    }
}
