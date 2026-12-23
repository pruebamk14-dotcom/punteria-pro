using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace PunteriaPro;

public record SeatRow(int Pos, Seat S, bool Week)
{
    public string Puesto => Pos.ToString();
    public string Apodo => S.Yo ? S.Apodo + " (tú)" : S.Apodo;
    public Brush Color => Ui.B(S.Yo ? "Accent" : "Ink");
    public Brush Punto => Ui.B(S.Conectado ? "Win" : "Line");
    public string Estado => S.Conectado ? "En línea" : "Desconectado";
    public string Datos => Week ? $"{S.SemRondas} rondas esta semana" : $"{S.Bajas} bajas, {S.Muertes} muertes, {S.Rondas} rondas";
    public string Cabeza => S.Bajas == 0 ? "-" : $"{(double)S.Cabezas / S.Bajas:P0}";
    public string Puntos => (Week ? S.SemPuntos : S.Puntos).ToString();
}

public partial class MainWindow
{
    const int WeekRounds = 5;
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMinutes(1) };
    Member? member;
    Shared? mine, sent;
    List<Seat> board = [];
    bool talking;

    void StartOnline()
    {
        member = Online.Load();
        pulse.Tick += async (_, _) => await Pulse();
        pulse.Start();
        ShowMember();
    }
    /// <summary>Se llama cada vez que cambian las partidas.</summary>
    void OnlineStats()
    {
        mine = Online.Mine(matches, matches.FirstOrDefault()?.Last.MyId);
        ShowMember();
        if (member != null && mine != sent) _ = Pulse();
    }
    void ShowMember()
    {
        JoinBox.Visibility = member == null ? Visibility.Visible : Visibility.Collapsed;
        MemberBox.Visibility = member == null ? Visibility.Collapsed : Visibility.Visible;
        MemberText.Text = $"Participas como {member?.Apodo}";
        JoinGo.IsEnabled = mine != null;
        JoinData.Text = mine == null ? "Necesitas 10 rondas analizadas para participar."
            : $"Tu apodo, {mine.Puntos} puntos, {mine.Rondas} rondas, {mine.Bajas} bajas ({mine.Cabezas} a la cabeza) y {mine.Muertes} muertes. De esta semana: {mine.SemPuntos} puntos y {mine.SemRondas} rondas. También se verá si tienes el programa abierto.";
    }
    /// <summary>Si participa, actualiza sus números o avisa de que sigue conectado. Si no participa, no envía nada.</summary>
    async Task Pulse()
    {
        if (talking) return;
        talking = true;
        try
        {
            if (member != null && shots == null)
            {
                if (mine != null && mine != sent) { var now = mine; await Online.Update(member, now); sent = now; }
                else await Online.Here(member);
            }
            if (Tabs.SelectedItem == OnlineTab) await LoadBoard();
        }
        catch (OnlineException e) { OnlineMsg.Text = e.Message; }
        finally { talking = false; }
    }
    async Task LoadBoard()
    {
        try { board = await Online.Board(member); OnlineMsg.Text = $"Actualizado a las {DateTime.Now:HH:mm:ss}."; ShowBoard(); }
        catch (OnlineException e) { OnlineMsg.Text = e.Message; }
    }
    void PickBoard(object s, SelectionChangedEventArgs e) { if (IsInitialized) ShowBoard(); }
    void ShowBoard()
    {
        var week = BoardKind.SelectedIndex == 1;
        var best = board.Where(x => x.SemRondas >= WeekRounds).OrderByDescending(x => x.SemPuntos).ToList();
        BoardList.ItemsSource = (week ? best : board).Select((x, i) => new SeatRow(i + 1, x, week)).ToList();
        var on = board.Count(x => x.Conectado);
        OnCount.Text = on.ToString();
        OnNames.Text = on == 0 ? "Nadie ahora mismo" : string.Join(", ", board.Where(x => x.Conectado).Take(6).Select(x => x.Apodo)) + (on > 6 ? $" y {on - 6} más" : "");
        BestName.Text = best.Count == 0 ? "Todavía nadie" : best[0].Apodo;
        BestText.Text = best.Count == 0 ? $"Hacen falta {WeekRounds} rondas esta semana." : $"{best[0].SemPuntos} puntos en {best[0].SemRondas} rondas";
        BoardEmpty.Visibility = BoardList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    async void Join(object s, RoutedEventArgs e)
    {
        if (mine is not { } now || talking) return;
        talking = true; JoinGo.IsEnabled = false; JoinMsg.Text = "Conectando…";
        try { member = await Online.Join(Nick.Text.Trim(), now); sent = now; JoinMsg.Text = ""; await LoadBoard(); }
        catch (Exception x) when (x is OnlineException or IOException or UnauthorizedAccessException) { JoinMsg.Text = x.Message; }
        finally { talking = false; ShowMember(); }
    }
    async void Leave(object s, RoutedEventArgs e)
    {
        if (member == null || talking) return;
        talking = true; LeaveMsg.Text = "Borrando…";
        try { await Online.Leave(member); member = null; sent = null; LeaveMsg.Text = ""; JoinMsg.Text = "Tus datos ya no están en el ranking."; await LoadBoard(); }
        catch (Exception x) when (x is OnlineException or IOException or UnauthorizedAccessException) { LeaveMsg.Text = "No se borró nada. " + x.Message; }
        finally { talking = false; ShowMember(); }
    }
}
