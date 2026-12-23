namespace PunteriaPro;

/// <summary>Puesto de un jugador, calculado solo con las repeticiones guardadas en este equipo.</summary>
public record Ranked(string Id, string Name, bool You, int Pos, int Points, int? Move, Stat S, string Main, bool MainAttack, List<string> Attack, List<string> Defense);
public record DuelRound(int Number, bool AWins, bool Head, int Clock, string OpA, string OpB, int ScoreA, int ScoreB);

public static class Rank
{
    const int Goal = 4;
    public const int MinRounds = 10;

    /// <summary>Con pocas rondas la nota se acerca a la media, para que nadie sea primero por una buena ronda.</summary>
    static List<(Stat S, int Points)> Points(IEnumerable<Match> all, int min)
    {
        var stats = Score.Of(all.SelectMany(m => m.Rounds)).Stats;
        if (stats.Count == 0) return [];
        var mean = stats.Sum(s => s.Nota * s.Rounds) / stats.Sum(s => s.Rounds);
        return stats.Where(s => s.Rounds >= min).Select(s => (s, (int)Math.Round(100 * (s.Nota * s.Rounds + mean * 10) / (s.Rounds + 10)))).OrderByDescending(x => x.Item2).ThenByDescending(x => x.s.Rounds).ToList();
    }
    public static List<Ranked> Of(IReadOnlyCollection<Match> all, ISet<string> me, int min = MinRounds)
    {
        if (all.Count == 0) return [];
        var last = all.Max(m => m.Date);
        var before = Points(all.Where(m => m.Date != last), min).Select((x, i) => (x.S.P.Id, Pos: i + 1)).ToDictionary(x => x.Id, x => x.Pos);
        var used = all.SelectMany(m => m.Rounds).SelectMany(r => r.Players).ToLookup(p => p.Id);
        return Points(all, min).Select((x, i) =>
        {
            var id = x.S.P.Id;
            var main = used[id].GroupBy(p => (p.Operator, p.Attack)).OrderByDescending(g => g.Count()).First().Key;
            return new Ranked(id, x.S.P.Name, me.Contains(id), i + 1, x.Points, before.TryGetValue(id, out var old) ? old - (i + 1) : null, x.S, main.Operator, main.Attack,
                used[id].Where(p => p.Attack).Select(p => p.Operator).ToList(), used[id].Where(p => !p.Attack).Select(p => p.Operator).ToList());
        }).ToList();
    }

    /// <summary>Veces que cada uno mató al otro jugando en equipos contrarios.</summary>
    public static (int A, int B) FaceToFace(IEnumerable<Match> all, string a, string b)
    {
        int x = 0, y = 0;
        foreach (var r in all.SelectMany(m => m.Rounds).Where(r => r.Kills != null))
        {
            if (r.Players.FirstOrDefault(p => p.Id == a) is not { } pa || r.Players.FirstOrDefault(p => p.Id == b) is not { } pb || pa.Ally == pb.Ally) continue;
            x += r.Kills!.Count(k => k.Killer == pa.Name && k.Victim == pb.Name);
            y += r.Kills!.Count(k => k.Killer == pb.Name && k.Victim == pa.Name);
        }
        return (x, y);
    }
    /// <summary>Probabilidad de que A gane una ronda: bajas y muertes de cada uno, corregidas con sus duelos reales.</summary>
    public static double RoundChance(Stat a, Stat b, (int A, int B) real)
    {
        static double Power(Stat s) => (s.Kills + 5.0) / (s.Deaths + 5.0);
        var p = Power(a) / (Power(a) + Power(b));
        return Math.Clamp((real.A + 8 * p) / (real.A + real.B + 8), .05, .95);
    }
    /// <summary>Probabilidad exacta de que A llegue antes a 4 rondas.</summary>
    public static double MatchChance(double p, int a = 0, int b = 0) =>
        a == Goal ? 1 : b == Goal ? 0 : p * MatchChance(p, a + 1, b) + (1 - p) * MatchChance(p, a, b + 1);

    public static List<DuelRound> Play(Ranked a, Ranked b, double p, Random rnd)
    {
        var list = new List<DuelRound>();
        int x = 0, y = 0;
        // Sale más a menudo el operador que más usa de verdad cada uno.
        string Pick(List<string> l) => l.Count == 0 ? "?" : l[rnd.Next(l.Count)];
        while (x < Goal && y < Goal)
        {
            var win = rnd.NextDouble() < p;
            var s = win ? a.S : b.S;
            var attack = list.Count % 2 == 0;
            if (win) x++; else y++;
            list.Add(new(list.Count + 1, win, rnd.NextDouble() < (s.Heads + 2.5) / (s.Kills + 5), rnd.Next(5, 170), Pick(attack ? a.Attack : a.Defense), Pick(attack ? b.Defense : b.Attack), x, y));
        }
        return list;
    }
}
