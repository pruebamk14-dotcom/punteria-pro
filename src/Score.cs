namespace PunteriaPro;

public record Play(Player Who, int Round, int Kills, int Heads, int Seconds, int Clutch, double Points)
{
    public string Frase => Clutch > 0 ? $"{Who.Name} ganó un 1 contra {Clutch}" : $"{Titulo} de {Who.Name}";
    public string Titulo => Clutch > 0 ? $"1 contra {Clutch} ganado" : Kills switch { >= 5 => "Ace", 4 => "Cuatro bajas", 3 => "Triple baja", 2 => "Doble baja", _ => "Baja decisiva" };
    public string Detalle => $"Ronda {Round}: {Kills} {(Kills == 1 ? "baja" : "bajas")}{(Kills > 1 ? $" en {Seconds} s" : "")}{(Heads > 0 ? $", {Heads} a la cabeza" : "")}.";
}
public class Stat(Player p)
{
    public Player P = p;
    public int Rounds, TeamRounds, BigRounds, BigKills, Kills, Heads, Deaths, First, FirstDeath, Clutches, TeamKills;
    public double Points;
    public double Kpr => Rounds == 0 ? 0 : (double)Kills / Rounds;
    public double HeadRate => Kills == 0 ? 0 : (double)Heads / Kills;
    /// <summary>Nota propia de 0 a 10. No es una puntuación oficial del juego.</summary>
    public double Nota => Rounds == 0 ? 0 : 10 * (1 - Math.Exp(-Math.Max(0, Points / Rounds) / 110));
    public double Impacto => 10 * (1 - Math.Exp(-Kpr / 0.7));
    public double Punteria => Math.Min(10, HeadRate * 14);
    public double Supervivencia => Rounds == 0 ? 0 : 10.0 * (Rounds - Deaths) / Rounds;
    public double Entradas => TeamRounds == 0 ? 0 : Math.Min(10, 30.0 * First / TeamRounds);
}

public static class Score
{
    public static (List<Stat> Stats, List<Play> Plays) Of(IEnumerable<Round> rounds)
    {
        var all = new Dictionary<string, Stat>();
        var plays = new List<Play>();
        foreach (var r in rounds.Where(r => r.Kills != null))
        {
            var by = r.Players.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First());
            var alive = r.Players.Select(p => p.Id).ToHashSet();
            var big = r.Players.Count(p => p.Ally) >= 4 && r.Players.Count(p => !p.Ally) >= 4;
            // En un 1 contra 1 o 2 contra 2 abrir la ronda no dice nada, así que no cuenta.
            var team = r.Players.Count(p => p.Ally) >= 3 && r.Players.Count(p => !p.Ally) >= 3;
            var kills = r.Kills!.Where(k => by.ContainsKey(k.Victim)).ToList();
            var clutch = new Dictionary<string, int>();
            foreach (var k in kills)
            {
                alive.Remove(by[k.Victim].Id);
                foreach (var side in new[] { true, false })
                {
                    var mates = r.Players.Where(p => p.Ally == side).ToList();
                    var left = mates.Where(p => alive.Contains(p.Id)).ToList();
                    var foes = r.Players.Count(p => p.Ally != side && alive.Contains(p.Id));
                    if (mates.Count > 1 && left.Count == 1 && foes > 0) clutch.TryAdd(left[0].Id, foes);
                }
            }
            var firstKill = kills.FirstOrDefault(k => by.TryGetValue(k.Killer, out var a) && a.Ally != by[k.Victim].Ally);
            foreach (var p in r.Players)
            {
                if (!all.TryGetValue(p.Id, out var s)) all[p.Id] = s = new(p);
                var mine = kills.Where(k => k.Killer == p.Name && k.Victim != p.Name).ToList();
                var good = mine.Where(k => by[k.Victim].Ally != p.Ally).ToList();
                int n = good.Count, hs = good.Count(k => k.Head), bad = mine.Count - n;
                var won = r.Won == p.Ally;
                var solo = won && n > 0 && alive.Contains(p.Id) ? clutch.GetValueOrDefault(p.Id) : 0;
                double pts = n * 100 + hs * 25 + (n > 1 ? (n - 1) * 40 : 0) + (solo > 0 ? 75 + 50 * solo : 0) + (team && n > 0 && firstKill?.Killer == p.Name ? 50 : 0);
                if (n > 0) plays.Add(new(p, r.Number + 1, n, hs, Math.Max(1, good[0].Clock - good[^1].Clock), solo, pts));
                s.Rounds++; s.Kills += n; s.Heads += hs; s.TeamKills += bad;
                if (big) { s.BigRounds++; s.BigKills += n; }
                if (!alive.Contains(p.Id)) s.Deaths++;
                if (team) s.TeamRounds++;
                if (team && firstKill?.Killer == p.Name) s.First++;
                if (team && kills.FirstOrDefault(k => by[k.Victim].Ally == p.Ally)?.Victim == p.Name) s.FirstDeath++;
                if (solo > 0) s.Clutches++;
                s.Points += pts + (alive.Contains(p.Id) ? 25 : 0) - bad * 100;
            }
        }
        return (all.Values.OrderByDescending(s => s.Nota).ToList(), plays.OrderByDescending(p => p.Points).ThenBy(p => p.Seconds).ToList());
    }

    public static string Advice(Stat s, bool bestOfTeam, bool lost)
    {
        var a = bestOfTeam && s.Kills > 0 ? (lost ? "Aunque ibas perdiendo, fuiste el mejor de tu equipo. " : "Fuiste el mejor de tu equipo. ") : "";
        if (s.TeamKills > 0) return a + $"Mataste a {s.TeamKills} de tu equipo. Mira el nombre antes de disparar.";
        if (s.TeamRounds >= 3 && s.FirstDeath * 3 > s.TeamRounds) return a + $"Fuiste la primera baja de tu equipo en {s.FirstDeath} de {s.TeamRounds} rondas en equipo. Usa el dron antes de entrar o espera a un compañero.";
        if (s.Kills >= 3 && s.HeadRate < .35) return a + $"Solo {s.Heads} de tus {s.Kills} bajas fueron a la cabeza. Lleva la mira más alta al doblar esquinas.";
        if (s.Kpr < .5) return a + "Tuviste pocas bajas. Juega cerca de un compañero para vengarlo o que te vengue.";
        if (s.Rounds < 3) return a + "Con pocas rondas todavía no hay consejo.";
        if (s.Deaths * 10 >= s.Rounds * 6) return a + $"Moriste en {s.Deaths} de {s.Rounds} rondas. Después de disparar, cambia de sitio y no te asomes dos veces por el mismo ángulo.";
        return a + "Buen nivel. Mantén la mira a la altura de la cabeza y no cambies la sensibilidad.";
    }
}
