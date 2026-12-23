using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PunteriaPro;

public static class Ui
{
    public static Brush B(string k) => (Brush)Application.Current.FindResource(k);
    static Brush Make(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    public static readonly Brush Attack = Make(255, 154, 92), Defense = Make(106, 184, 255);
    static readonly ConcurrentDictionary<string, ImageSource?> icons = new();
    // JÄGER, SKOPÓS o NØKK pasan a JAGER, SKOPOS y NOKK, que es como se llaman los archivos.
    static string Plain(string o) => string.Concat(o.ToUpperInvariant().Replace('Ø', 'O').Normalize(System.Text.NormalizationForm.FormD).Where(c => char.IsAsciiLetterOrDigit(c)));
    public static ImageSource? Icon(string op) => icons.GetOrAdd(op, o =>
    {
        var f = Path.Combine(AppContext.BaseDirectory, "operadores", Plain(o) + ".png");
        if (!File.Exists(f)) return null;
        var i = new BitmapImage();
        i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 96; i.UriSource = new Uri(f); i.EndInit(); i.Freeze();
        return i;
    });
}
public class Shell(Action train) : INotifyPropertyChanged, ICommand
{
    public Brush Dot { get; private set; } = Ui.B("Mute");
    public string Game { get; private set; } = "Buscando el juego";
    public string Sub { get; private set; } = "";
    public ICommand Train => this;
    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public void Set(bool on, string sub) { Dot = Ui.B(on ? "Win" : "Mute"); Game = on ? "Juego abierto" : "Juego cerrado"; Sub = sub; PropertyChanged?.Invoke(this, new(null)); }
    public bool CanExecute(object? p) => true;
    public void Execute(object? p) => train();
}
public record MatchRow(Match M) { public string Tipo => M.Tipo; public string Fecha => M.Fecha; public string Marcador => M.Marcador; public Brush Color => Ui.B(M.Last.Own > M.Last.Enemy ? "Win" : M.Last.Own < M.Last.Enemy ? "Loss" : "Mute"); }
public record CheckRow(string Estado, string Titulo, string Detalle, Brush Color);
public record BarRow(string Name, double Value)
{
    public GridLength Fill => new(Math.Max(.001, Value), GridUnitType.Star);
    public GridLength Rest => new(Math.Max(.001, 10 - Value), GridUnitType.Star);
    public string Text => Value.ToString("N1");
    public static List<BarRow> Of(Stat s)
    {
        List<BarRow> l = [new("Impacto", s.Impacto), new("Puntería", s.Punteria), new("Supervivencia", s.Supervivencia)];
        if (s.TeamRounds > 0) l.Add(new("Primera baja", s.Entradas));
        return l;
    }
}
public record Tile(string Text, Brush Brush, string Tip);
public record FairRow(string Id, string Name, Fair F, string Rondas)
{
    public List<Moment> Momentos => F.Momentos;
    public List<Past> Historial => F.Historial;
    public Visibility SinMomentos => F.Momentos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Nivel => F.Nivel; public string Motivos => F.Motivos; public Brush Color => F.Color; }
public record RankRow(Ranked R)
{
    public string Name => R.Name; public string Pos => R.Pos.ToString(); public string Puntos => R.Points.ToString();
    public Brush NameBrush => Ui.B(R.You ? "Accent" : "Ink");
    public Brush Side => R.MainAttack ? Ui.Attack : Ui.Defense;
    public ImageSource? Icon => Ui.Icon(R.Main);
    public string Initials => Icon != null ? "" : R.Main.Length >= 2 ? R.Main[..2] : R.Main;
    public string Datos => $"{R.S.Kills} bajas, {R.S.Deaths} muertes, {R.S.Rounds} rondas";
    public string Cabeza => R.S.Kills == 0 ? "-" : $"{R.S.HeadRate:P0}";
    public string Cambio => R.Move switch { null => "Nuevo", > 0 => $"▲ {R.Move}", < 0 => $"▼ {-R.Move}", _ => "Igual" };
    public Brush CambioBrush => Ui.B(R.Move switch { > 0 => "Win", < 0 => "Loss", _ => "Mute" });
    // Podio: el primero más alto
    public double Alto => R.Pos switch { 1 => 96, 2 => 64, _ => 40 };
    public Brush Metal => R.Pos == 1 ? Ui.B("Accent") : R.Pos == 2 ? Silver : Bronze;
    static readonly Brush Silver = new SolidColorBrush(Color.FromRgb(184, 197, 205)), Bronze = new SolidColorBrush(Color.FromRgb(201, 138, 90));
    public override string ToString() => R.Name;
}
public record DuelRow(DuelRound D, string A, string B)
{
    public string Ronda => $"Ronda {D.Number}"; public string Reloj => $"{D.Clock / 60}:{D.Clock % 60:00}";
    public string Gana => D.AWins ? $"{A} ({D.OpA})" : $"{B} ({D.OpB})"; public string Pierde => D.AWins ? $"{B} ({D.OpB})" : $"{A} ({D.OpA})";
    public string Head => D.Head ? " a la cabeza" : ""; public Brush Brush => D.AWins ? Ui.Defense : Ui.Attack; public string Marcador => $"{D.ScoreA} - {D.ScoreB}";
}
public record FeedRow(string Round, string Clock, string Killer, string Victim, string Head, Brush Brush);
public record Card(string Name, string Ops, string Main, bool Attack, bool You, int Kills, int Deaths, string Heads, string Nota, string Line)
{
    public string Initials => Icon != null ? "" : Main.Length >= 2 ? Main[..2] : Main;
    public ImageSource? Icon => Ui.Icon(Main);
    public Brush Side => Attack ? Ui.Attack : Ui.Defense;
    public Brush NameBrush => Ui.B(You ? "Accent" : "Ink");
}
public class MatchView
{
    public string Result { get; } = ""; public string When { get; } = ""; public string Score { get; } = ""; public string Note { get; } = "";
    public string PlayTitle { get; } = "Sin bajas registradas"; public string PlayText { get; } = ""; public string MyNota { get; } = "-"; public string MyAdvice { get; } = "";
    public Color Tint { get; } public Brush ResultBrush { get; }
    public Visibility NoteVis { get; } = Visibility.Collapsed; public Visibility DataVis { get; } = Visibility.Visible;
    public List<Tile> Rounds { get; } public List<BarRow> Bars { get; } = []; public List<Card> Own { get; } = []; public List<Card> Foes { get; } = []; public List<FeedRow> Feed { get; } = [];
    public Card? Mvp { get; }

    public MatchView(Match m, bool running)
    {
        bool win = m.Last.Own > m.Last.Enemy, lost = m.Last.Own < m.Last.Enemy;
        Result = m.Live ? "Partida privada en vivo" : win ? "Terminaste ganando" : lost ? "Terminaste perdiendo" : "Terminó en empate";
        ResultBrush = Ui.B(win ? "Win" : lost ? "Loss" : "Ink");
        Tint = win ? Color.FromRgb(31, 74, 48) : lost ? Color.FromRgb(88, 38, 34) : Color.FromRgb(38, 48, 55);
        When = $"{(m.Last.Custom ? "Personalizada" : "En línea")}, {m.Fecha}. {m.Rounds.Count} {(m.Rounds.Count == 1 ? "ronda" : "rondas")}.";
        Score = m.Marcador;
        Rounds = m.Rounds.Select(r => new Tile((r.Number + 1).ToString(), Ui.B(r.Won ? "Win" : "Loss"), $"Ronda {r.Number + 1}: {(r.Won ? "ganada" : "perdida")}")).ToList();
        var ready = m.Rounds.Where(r => r.Kills != null).ToList();
        if (ready.Count < m.Rounds.Count)
        {
            Note = running && !m.Last.Custom ? "Las bajas se analizan al cerrar el juego, para no quitarle rendimiento." : $"Analizando bajas: {ready.Count} de {m.Rounds.Count} rondas.";
            NoteVis = Visibility.Visible;
        }
        if (ready.Count == 0) { DataVis = Visibility.Collapsed; return; }
        var (stats, plays) = PunteriaPro.Score.Of(ready);
        Card Make(Stat s)
        {
            var used = ready.SelectMany(r => r.Players).Where(p => p.Id == s.P.Id).ToList();
            var main = used.GroupBy(p => p.Operator).OrderByDescending(g => g.Count()).First().First();
            return new(s.P.Name, string.Join(", ", used.Select(p => p.Operator).Distinct()), main.Operator, main.Attack, s.P.Id == m.Last.MyId, s.Kills, s.Deaths,
                s.Kills == 0 ? "-" : $"{s.Heads} ({s.HeadRate:P0})", s.Nota.ToString("N1"), $"{s.Kills} {(s.Kills == 1 ? "baja" : "bajas")}, {s.Heads} a la cabeza, {s.Deaths} {(s.Deaths == 1 ? "muerte" : "muertes")}");
        }
        Own = stats.Where(s => s.P.Ally).Select(Make).ToList();
        Foes = stats.Where(s => !s.P.Ally).Select(Make).ToList();
        Mvp = Make(stats[0]);
        if (plays.Count > 0) { PlayTitle = plays[0].Frase; PlayText = plays[0].Detalle; }
        if (stats.FirstOrDefault(s => s.P.Id == m.Last.MyId) is { } me)
        {
            MyNota = me.Nota.ToString("N1");
            MyAdvice = PunteriaPro.Score.Advice(me, Own.Count > 1 && Own[0].You, lost);
            if (plays.FirstOrDefault(p => p.Who.Id == me.P.Id) is { } best && best != plays[0]) PlayText += $" La tuya: {best.Titulo.ToLower()}, ronda {best.Round}.";
            Bars = BarRow.Of(me);
        }
        Feed = ready.SelectMany(r => r.Kills!.Select(k => new FeedRow($"Ronda {r.Number + 1}", $"{k.Clock / 60}:{k.Clock % 60:00}", k.Killer == "" ? "El entorno" : k.Killer, k.Victim, k.Head ? " a la cabeza" : "",
            Ui.B(r.Players.FirstOrDefault(p => p.Name == k.Killer)?.Ally == true ? "Win" : "Loss")))).ToList();
    }
}
