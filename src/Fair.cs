using System.Text;
namespace PunteriaPro;

/// <summary>Un instante concreto que conviene mirar en la repetición.</summary>
public record Moment(DateTime Date, int Round, int Clock, string Texto, int Peso)
{
    public string Cuando => $"{Date:dd/MM/yyyy HH:mm}, ronda {Round}, reloj {Clock / 60}:{Clock % 60:00}";
}
/// <summary>Una partida de un jugador, para compararlo consigo mismo.</summary>
public record Past(DateTime Date, int Rounds, int Kills, int Heads, bool Odd)
{
    public string Fecha => Date.ToString("dd/MM/yyyy HH:mm");
    public string Bajas => $"{Kills} {(Kills == 1 ? "baja" : "bajas")} en {Rounds} {(Rounds == 1 ? "ronda" : "rondas")}";
    public string Cabeza => Kills == 0 ? "-" : $"{Heads} a la cabeza ({(double)Heads / Kills:P0})";
    public string Marca => Odd ? "Muy por encima de lo suyo" : "";
}
public record Alert(int Round, string Name, string Texto) { public string Ronda => $"Ronda {Round}"; }

/// <summary>Busca números poco habituales en rondas ya terminadas. Son indicios, no una prueba de trampa.</summary>
public record Fair(string Nivel, List<string> Razones, List<Moment> Momentos, List<Past> Historial)
{
    // Media de un jugador honrado muy bueno. Con un valor más bajo se marcaba a demasiada gente limpia.
    const double UsualHeads = .65;
    const int MatchKills = 6, BaseKills = 15, LongRun = 7, OddRun = 16, LiveRounds = 10;
    public string Motivos => string.Join(". ", Razones) + ".";
    public System.Windows.Media.Brush Color => Ui.B(Nivel is "Normal" ? "Win" : Nivel is "Pocos datos" ? "Mute" : Nivel is "Dudoso" ? "Accent" : "Loss");
    public int Orden => Nivel switch { "Muy raro" => 0, "Dudoso" => 1, "Normal" => 2, _ => 3 };

    /// <summary>Bajas a rivales de un jugador en una ronda, en orden. Null si no jugó o si falta analizarla.</summary>
    static List<Kill>? Kills(Round r, string id)
    {
        if (r.Kills == null || r.Players.FirstOrDefault(p => p.Id == id) is not { } me) return null;
        return r.Kills.Where(k => k.Killer == me.Name && r.Players.Any(p => p.Name == k.Victim && p.Ally != me.Ally)).ToList();
    }
    /// <summary>Tres bajas a la cabeza en 2 segundos. El reloj sube al plantar, por eso se descartan las diferencias negativas.</summary>
    static Kill? Burst(List<Kill> k)
    {
        for (var i = 2; i < k.Count; i++)
            if (k[i - 2].Clock - k[i].Clock is >= 0 and <= 2 && k[i - 1].Clock <= k[i - 2].Clock && k[i - 2].Head && k[i - 1].Head && k[i].Head) return k[i - 2];
        return null;
    }
    /// <summary>¿Esta partida se sale de lo que hace él mismo en las demás? El límite baja cuantas más partidas se comparan.</summary>
    static bool Jump(int kills, int heads, int otherKills, int otherHeads, int matches) =>
        kills >= MatchKills && otherKills >= BaseKills && Tail(kills, heads, (otherHeads + 1.0) / (otherKills + 2)) < .01 / Math.Max(1, matches);

    public static Fair Of(Stat s, IEnumerable<Match> all)
    {
        var id = s.P.Id;
        var why = new List<string>();
        var moments = new List<Moment>();
        var played = all.OrderBy(m => m.Date).Select(m => (m.Date, Rounds: m.Rounds.Select(r => (r.Number, K: Kills(r, id))).Where(x => x.K != null).ToList())).Where(m => m.Rounds.Count > 0).ToList();

        int run = 0, best = 0, fast = 0;
        Moment? start = null;
        var runs = new List<(int Size, Moment At)>();
        void Close() { if (run >= LongRun) runs.Add((run, start!)); run = 0; }
        foreach (var m in played)
            foreach (var (number, k) in m.Rounds)
            {
                foreach (var x in k!)
                {
                    if (!x.Head) { Close(); continue; }
                    if (run++ == 0) start = new(m.Date, number + 1, x.Clock, "", 0);
                    best = Math.Max(best, run);
                }
                if (Burst(k) is { } b) { fast++; moments.Add(new(m.Date, number + 1, b.Clock, "Tres bajas a la cabeza en 2 segundos", 100)); }
                else if (k.Count >= 3 && k.All(x => x.Head)) moments.Add(new(m.Date, number + 1, k[0].Clock, $"Sus {k.Count} bajas de la ronda fueron a la cabeza", 40 + k.Count));
                else if (k.Count >= 4) moments.Add(new(m.Date, number + 1, k[0].Clock, $"{k.Count} bajas en una ronda", 30 + k.Count));
            }
        Close();
        moments.AddRange(runs.Select(r => r.At with { Texto = $"Empieza una racha de {r.Size} bajas seguidas a la cabeza", Peso = 50 + r.Size }));

        var totals = played.Select(m => (m.Date, Rounds: m.Rounds.Count, Kills: m.Rounds.Sum(r => r.K!.Count), Heads: m.Rounds.Sum(r => r.K!.Count(k => k.Head)))).ToList();
        int allKills = totals.Sum(t => t.Kills), allHeads = totals.Sum(t => t.Heads), tested = totals.Count(t => t.Kills >= MatchKills);
        var past = totals.Select(t => new Past(t.Date, t.Rounds, t.Kills, t.Heads, Jump(t.Kills, t.Heads, allKills - t.Kills, allHeads - t.Heads, tested))).Reverse().ToList();

        // Probabilidad de lograr tantas bajas a la cabeza, o más, jugando con una media ya buena.
        if (s.Kills >= 8 && Tail(s.Kills, s.Heads, UsualHeads) < .002) why.Add($"{s.Heads} de {s.Kills} bajas a la cabeza");
        if (s.BigRounds >= 6 && (double)s.BigKills / s.BigRounds >= 1.8) why.Add($"{(double)s.BigKills / s.BigRounds:N1} bajas por ronda en partidas de equipo");
        if (best >= OddRun) why.Add($"{best} bajas seguidas a la cabeza");
        if (fast >= 2) why.Add($"{fast} rondas con 3 bajas a la cabeza en 2 segundos");
        foreach (var p in past.Where(p => p.Odd).Take(2))
            why.Add($"El {p.Date:dd/MM} a las {p.Date:HH:mm} hizo {p.Heads} de {p.Kills} a la cabeza, y en las demás partidas {(double)(allHeads - p.Heads) / (allKills - p.Kills):P0}");

        var level = why.Count > 1 ? "Muy raro" : why.Count == 1 ? "Dudoso" : s.Kills < 8 ? "Pocos datos" : "Normal";
        if (why.Count == 0) why.Add(s.Kills < 8 ? $"Solo {s.Kills} {(s.Kills == 1 ? "baja registrada" : "bajas registradas")}. Hacen falta 8" : $"{s.Heads} de {s.Kills} a la cabeza, dentro de lo habitual");
        return new(level, why, moments.OrderByDescending(m => m.Peso).ThenByDescending(m => m.Date).Take(6).ToList(), past);
    }

    /// <summary>Avisos de la partida privada, ronda a ronda y solo con rondas ya terminadas. Lo más nuevo va primero.</summary>
    public static List<Alert> Live(Match m, IEnumerable<Match> all)
    {
        var list = new List<Alert>();
        var others = all.Where(x => x.Date != m.Date).ToList();
        foreach (var p in m.People.Where(p => p.Id != m.Last.MyId))
        {
            var before = others.SelectMany(x => x.Rounds).Select(r => Kills(r, p.Id)).OfType<List<Kill>>().SelectMany(k => k).ToList();
            int kills = 0, heads = 0, run = 0;
            var jumped = false;
            foreach (var r in m.Rounds)
            {
                if (Kills(r, p.Id) is not { } k) continue;
                void Add(string t) => list.Add(new(r.Number + 1, p.Name, t));
                if (Burst(k) != null) Add("hizo tres bajas a la cabeza en 2 segundos.");
                else if (k.Count >= 3 && k.All(x => x.Head)) Add($"hizo {k.Count} bajas, todas a la cabeza.");
                foreach (var x in k)
                {
                    kills++;
                    if (x.Head) heads++;
                    run = x.Head ? run + 1 : 0;
                    if (run == LongRun) Add($"lleva {LongRun} bajas seguidas a la cabeza.");
                }
                // Se mira al acabar cada ronda. El límite es fijo para que un aviso no cambie de ronda después.
                if (jumped || !Jump(kills, heads, before.Count, before.Count(x => x.Head), LiveRounds)) continue;
                jumped = true;
                Add($"lleva {heads} de {kills} a la cabeza. Lo suyo es {(double)before.Count(x => x.Head) / before.Count:P0}.");
            }
        }
        return list.OrderByDescending(a => a.Round).ToList();
    }

    public string Informe(string name, string rounds)
    {
        var t = new StringBuilder($"Informe de {name}\nResultado: {Nivel}, con {rounds} guardadas.\n\nMotivo\n");
        foreach (var r in Razones) t.Append($"- {r}.\n");
        t.Append("\nMomentos para mirar en la repetición\n");
        if (Momentos.Count == 0) t.Append("- Ninguno.\n");
        foreach (var m in Momentos) t.Append($"- {m.Cuando}: {m.Texto}.\n");
        t.Append("\nPartida por partida\n");
        foreach (var p in Historial) t.Append($"- {p.Fecha}: {p.Bajas}, {p.Cabeza}{(p.Odd ? ". Muy por encima de lo suyo" : "")}.\n");
        return t.Append("\nEsto es un indicio sacado de las repeticiones. No prueba que alguien haga trampa.\n").ToString();
    }

    static double Tail(int n, int k, double q)
    {
        double p = Math.Pow(1 - q, n), sum = 0;
        for (var i = 0; i <= n; i++) { if (i >= k) sum += p; p *= (double)(n - i) / (i + 1) * q / (1 - q); }
        return sum;
    }
}
