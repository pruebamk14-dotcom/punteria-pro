using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
namespace PunteriaPro;

public record AllRow(string Nombre, int Contigo, int Contra, int Rondas, int Bajas, int Muertes, string Cabeza, string Nota, double Orden, string Revision);
public record OpRow(string Operador, string Bando, int Rondas, string Ganadas, int Bajas, string Cabeza);

public partial class MainWindow : Window
{
    const double DegreesPerCount = 0.00572957795;
    static bool Motion => SystemParameters.ClientAreaAnimation;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly string? game = Replays.FindGame(), shots;
    readonly Shell shell;
    List<Match> matches = [];
    List<AllRow> people = [];
    bool? running;
    bool busy, analyzing;
    DateTime since, loaded;

    public MainWindow(string? shots)
    {
        this.shots = shots;
        shell = new(Train);
        InitializeComponent();
        Tabs.SelectedIndex = 1;
        DataContext = shell;
        if (shots != null) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -4000; Top = 0; ShowActivated = false; ShowInTaskbar = false; }
        var s = Pc.Value(Pc.Ini(), "MouseYawSensitivity");
        if (s > 0) Sens.Value = Math.Min(30, s);
        ShowCm();
        Checks();
        LoadMouse();
        duel.Tick += (_, _) => NextDuel();
        StartOnline();
        timer.Tick += async (_, _) => await Tick();
        Loaded += async (_, _) => { await Tick(); timer.Start(); if (shots != null) await Capture(); };
    }

    async Task Tick()
    {
        if (busy) return;
        busy = true;
        try
        {
            var now = await Task.Run(Pc.GameRunning);
            var changed = running != now;
            if (changed) { running = now; since = DateTime.Now; Checks(); ShowPending(); }
            if (changed || DateTime.Now - loaded > TimeSpan.FromSeconds(15)) { await Reload(now); _ = Analyze(); }
            shell.Set(now, now ? $"Detectado hace {DateTime.Now - since:h\\:mm\\:ss}" : game == null ? "No se encontró la carpeta del juego."
                : matches.Count == 0 ? "Activa Match Replay en las opciones del juego." : "Listo para analizar tus partidas.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { shell.Set(running == true, "No se pudo leer un archivo: " + e.Message); }
        finally { busy = false; }
    }
    async Task Reload(bool now)
    {
        loaded = DateTime.Now;
        var fresh = await Task.Run(() => Replays.Load(game, now));
        static string Sig(List<Match> l) => string.Join(";", l.Select(m => $"{m.Date.Ticks},{m.Live},{m.Rounds.Count},{m.Rounds.Count(r => r.Kills != null)}"));
        if (Sig(fresh) != Sig(matches)) Show(fresh);
    }

    bool all;
    /// <summary>Avisa de las rondas sin analizar: sin ellas el ranking y los puntos salen incompletos.</summary>
    void ShowPending()
    {
        var n = matches.Where(m => !m.Live).Sum(m => m.Rounds.Count(r => r.Kills == null));
        var text = all || running != true ? $"Analizando tus partidas: faltan {n} rondas." : $"Faltan {n} rondas por analizar, así que el ranking está incompleto. Se analizan solas al cerrar el juego.";
        foreach (var (box, t) in new[] { (PendA, PendAText), (PendB, PendBText) })
        {
            box.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
            t.Text = text;
            ((UIElement)((DockPanel)box.Child).Children[0]).Visibility = all || running != true ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    async void AnalyzeNow(object s, RoutedEventArgs e) { all = true; ShowPending(); await Analyze(); }
    /// <summary>Usa un hilo de prioridad baja para no quitarle rendimiento al juego.</summary>
    static Task Quietly(string file)
    {
        var done = new TaskCompletionSource();
        new Thread(() => { try { Feed.Analyze(file); done.SetResult(); } catch (Exception e) { done.SetException(e); } }) { IsBackground = true, Priority = ThreadPriority.Lowest }.Start();
        return done.Task;
    }

    /// <summary>Con el juego abierto solo analiza la partida privada en curso, salvo que la persona pida analizar el resto.</summary>
    async Task Analyze()
    {
        if (analyzing) return;
        analyzing = true;
        try
        {
            foreach (var m in matches.Where(m => !m.Analizada).ToList())
            {
                if (running == true && !m.Live && !all) continue;
                foreach (var r in m.Rounds.Where(r => r.Kills == null))
                    try { await Quietly(r.File); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                await Task.Run(Feed.Save);
                await Reload(running == true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { analyzing = false; if (matches.All(m => m.Analizada)) all = false; ShowPending(); }
    }

    static string Pct(int a, int n) => n == 0 ? "-" : $"{a} de {n} ({100.0 * a / n:N0} %)";
    static string Head(Stat s) => s.Kills == 0 ? "-" : $"{s.Heads} ({s.HeadRate:P0})";

    void Show(List<Match> list)
    {
        var old = (MatchList.SelectedItem as MatchRow)?.M;
        var follow = old == null || list.Count > 0 && list[0].Live && matches.All(m => m.Date != list[0].Date);
        matches = list;
        MatchList.ItemsSource = list.Select(m => new MatchRow(m)).ToList();
        MatchList.SelectedIndex = list.Count == 0 ? -1 : follow ? 0 : Math.Max(0, list.FindIndex(m => m.Date == old!.Date));
        if (list.Count == 0) DetailPanel.Visibility = Visibility.Collapsed;

        var rounds = list.SelectMany(m => m.Rounds).ToList();
        var stats = Score.Of(rounds).Stats.ToDictionary(s => s.P.Id);
        var me = rounds.Select(r => r.MyId).ToHashSet();
        var fair = stats.Values.Where(s => !me.Contains(s.P.Id)).ToDictionary(s => s.P.Id, s => new FairRow(s.P.Id, s.P.Name, Fair.Of(s, list), $"{s.Rounds} {(s.Rounds == 1 ? "ronda" : "rondas")}"));
        var chosen = (FairList.SelectedItem as FairRow)?.Id;
        var order = fair.Values.OrderBy(f => f.F.Orden).ThenByDescending(f => f.F.Historial.Sum(h => h.Rounds)).ToList();
        FairList.ItemsSource = order;
        FairList.SelectedItem = order.FirstOrDefault(f => f.Id == chosen) ?? order.FirstOrDefault();
        var odd = fair.Values.Count(f => f.F.Orden < 2);
        FairTitle.Text = odd == 0 ? "Nadie con números raros" : odd == 1 ? "1 jugador con números raros" : $"{odd} jugadores con números raros";
        ShowLive(list.FirstOrDefault(m => m.Live), fair, list);
        owners = me;
        ShowPending();
        ShowRank();
        LoadDuel();
        OnlineStats();
        people = list.SelectMany(m => m.Rounds.SelectMany(r => r.Players.Select(p => (m, r, p)))).Where(x => !me.Contains(x.p.Id)).GroupBy(x => x.p.Id).Select(g =>
        {
            var s = stats.GetValueOrDefault(g.Key);
            int With(bool a) => g.Where(x => x.p.Ally == a).Select(x => x.m).Distinct().Count();
            return new AllRow(g.First().p.Name, With(true), With(false), g.Count(), s?.Kills ?? 0, s?.Deaths ?? 0, s == null ? "-" : Head(s), s == null ? "-" : s.Nota.ToString("N1"), s?.Nota ?? 0, fair.GetValueOrDefault(g.Key)?.F.Nivel ?? "Sin analizar");
        }).OrderByDescending(x => x.Rondas).ToList();
        Filter(this, null);

        var mine = rounds.Where(r => r.Me != null).ToList();
        string Side(bool a) => Pct(mine.Count(r => r.Me!.Attack == a && r.Won), mine.Count(r => r.Me!.Attack == a));
        Sides.Text = $"Rondas ganadas. Ataque: {Side(true)}. Defensa: {Side(false)}.";
        if (mine.Count > 0 && stats.GetValueOrDefault(mine[0].MyId) is { } my)
        {
            LevelNota.Text = my.Nota.ToString("N1");
            LevelText.Text = $"{my.Kills} bajas y {my.Deaths} muertes en {my.Rounds} rondas. {Score.Advice(my, false, false)}";
            LevelBars.ItemsSource = BarRow.Of(my);
        }
        OpsGrid.ItemsSource = mine.GroupBy(r => (r.Me!.Operator, r.Me.Attack)).OrderByDescending(g => g.Count()).Select(g =>
        {
            var s = Score.Of(g).Stats.FirstOrDefault(x => x.P.Id == g.First().MyId);
            return new OpRow(g.Key.Operator, g.Key.Attack ? "Ataque" : "Defensa", g.Count(), Pct(g.Count(r => r.Won), g.Count()), s?.Kills ?? 0, s == null ? "-" : Head(s));
        }).ToList();
    }

    DateTime? live;
    void ShowLive(Match? m, Dictionary<string, FairRow> fair, List<Match> all)
    {
        LiveBox.Visibility = m == null ? Visibility.Collapsed : Visibility.Visible;
        LiveEmpty.Visibility = m == null ? Visibility.Visible : Visibility.Collapsed;
        if (m != null)
        {
            LiveBox.DataContext = new MatchView(m, true);
            LiveTime.Text = $"Última ronda guardada a las {File.GetLastWriteTime(m.Last.File):HH:mm:ss}. Se actualiza sola al acabar cada ronda.";
            LiveFair.ItemsSource = m.People.Where(p => p.Id != m.Last.MyId).Select(p => fair.GetValueOrDefault(p.Id)).OfType<FairRow>().ToList();
            if (live != m.Date) Tabs.SelectedItem = LiveTab;
        }
        var alerts = m == null ? [] : Fair.Live(m, all);
        AlertList.ItemsSource = alerts;
        var seen = m?.Rounds.Count(r => r.Kills != null) ?? 0;
        AlertTitle.Text = alerts.Count == 0 ? "Sin avisos" : alerts.Count == 1 ? "1 aviso" : $"{alerts.Count} avisos";
        AlertText.Text = alerts.Count == 0 ? $"{seen} {(seen == 1 ? "ronda revisada" : "rondas revisadas")} y nada raro." : "Míralo en la repetición antes de acusar a nadie. Puede ser una buena racha.";
        AlertBox.BorderBrush = Ui.B(alerts.Count == 0 ? "Line" : "Accent");
        LiveTab.Header = alerts.Count == 0 ? "En vivo" : $"En vivo ({alerts.Count})";
        live = m?.Date;
    }

    void PickFair(object s, SelectionChangedEventArgs e)
    {
        FairDetail.DataContext = FairList.SelectedItem;
        CopyMsg.Text = "";
        if (e.RemovedItems.Count > 0) Enter(FairDetail);
    }
    void CopyReport(object s, RoutedEventArgs e)
    {
        if (FairList.SelectedItem is not FairRow f) return;
        Copy(f.F.Informe(f.Name, f.Rondas), CopyMsg);
    }
    void CopySetup(object s, RoutedEventArgs e) { LoadMouse(); Copy(SetupText.Text, SetupMsg); }
    static void Copy(string text, TextBlock msg)
    {
        try { Clipboard.SetText(text); msg.Text = "Copiado. Pégalo donde quieras."; }
        catch (System.Runtime.InteropServices.ExternalException) { msg.Text = "Otro programa está usando el portapapeles. Prueba otra vez."; }
    }

    // ---- Ranking ----
    HashSet<string> owners = [];
    void PickPeriod(object s, SelectionChangedEventArgs e) { if (IsInitialized) ShowRank(); }
    void ShowRank()
    {
        var from = Period.SelectedIndex switch { 1 => DateTime.Today, 2 => DateTime.Today.AddDays(-6), _ => DateTime.MinValue };
        var rows = Rank.Of(matches.Where(m => m.Date >= from).ToList(), owners).Select(r => new RankRow(r)).ToList();
        RankList.ItemsSource = rows;
        // Orden de podio: segundo, primero, tercero
        Podium.ItemsSource = new[] { 1, 0, 2 }.Where(i => i < rows.Count).Select(i => rows[i]).ToList();
        RankEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RankBody.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RankTitle.Text = rows.Count == 0 ? "" : rows[0].R.You ? "Vas primero" : rows.FirstOrDefault(r => r.R.You) is { } me ? $"{rows[0].Name} va primero. Tú vas en el puesto {me.Pos} de {rows.Count}." : $"{rows[0].Name} va primero.";
    }

    // ---- Simulador ----
    readonly DispatcherTimer duel = new() { Interval = TimeSpan.FromMilliseconds(850) };
    readonly System.Collections.ObjectModel.ObservableCollection<DuelRow> duelRows = [];
    Queue<DuelRow> pending = new();
    bool loadingDuel;
    void LoadDuel()
    {
        var all = Rank.Of(matches, owners, 3).Select(r => new RankRow(r)).ToList();
        string? a = (DuelA.SelectedItem as RankRow)?.R.Id, b = (DuelB.SelectedItem as RankRow)?.R.Id;
        loadingDuel = true;
        DuelA.ItemsSource = all; DuelB.ItemsSource = all;
        DuelA.SelectedItem = all.FirstOrDefault(r => r.R.Id == a) ?? all.FirstOrDefault(r => r.R.You) ?? all.FirstOrDefault();
        DuelB.SelectedItem = all.FirstOrDefault(r => r.R.Id == b) ?? all.Where(r => !Equals(r, DuelA.SelectedItem)).MaxBy(r => r.R.S.Rounds);
        loadingDuel = false;
        // Una actualización de partidas no corta la simulación que se está viendo.
        if (duelRows.Count == 0 && pending.Count == 0) ResetDuel();
    }
    void PickDuel(object s, SelectionChangedEventArgs e) { if (IsInitialized && !loadingDuel) ResetDuel(); }
    (RankRow A, RankRow B, double P)? Pair()
    {
        if (DuelA.SelectedItem is not RankRow a || DuelB.SelectedItem is not RankRow b || a.R.Id == b.R.Id) return null;
        return (a, b, Rank.RoundChance(a.R.S, b.R.S, Rank.FaceToFace(matches, a.R.Id, b.R.Id)));
    }
    void ResetDuel()
    {
        duel.Stop(); pending.Clear(); duelRows.Clear();
        DuelFeed.ItemsSource = duelRows;
        DuelScore.Text = "0 - 0"; DuelEnd.Text = "";
        DuelGo.Content = "Simular duelo";
        DuelGo.IsEnabled = Pair() != null;
        if (Pair() is not { } x) { DuelReal.Text = "Elige dos jugadores distintos."; DuelOdds.Text = ""; ChanceA.Width = ChanceB.Width = new GridLength(1, GridUnitType.Star); return; }
        var chance = Rank.MatchChance(x.P);
        var real = Rank.FaceToFace(matches, x.A.R.Id, x.B.R.Id);
        ChanceA.Width = new GridLength(chance, GridUnitType.Star); ChanceB.Width = new GridLength(1 - chance, GridUnitType.Star);
        DuelOdds.Text = $"{x.A.Name} {chance:P0}, {x.B.Name} {1 - chance:P0}";
        DuelReal.Text = real.A + real.B == 0 ? "Nunca se han matado entre ellos en tus partidas guardadas. El cálculo usa sus bajas y muertes." : $"En tus partidas de verdad: {x.A.Name} mató {real.A} {(real.A == 1 ? "vez" : "veces")} a {x.B.Name}, y {x.B.Name} {real.B} a {x.A.Name}.";
    }
    void StartDuel(object s, RoutedEventArgs e)
    {
        if (Pair() is not { } x) return;
        ResetDuel();
        pending = new(Rank.Play(x.A.R, x.B.R, x.P, Random.Shared).Select(d => new DuelRow(d, x.A.Name, x.B.Name)));
        DuelGo.IsEnabled = false;
        NextDuel();
        if (pending.Count > 0) duel.Start();
    }
    void NextDuel()
    {
        if (!pending.TryDequeue(out var r)) return;
        duelRows.Insert(0, r);
        DuelScore.Text = r.Marcador;
        if (Motion)
        {
            var pop = new DoubleAnimation(1.25, 1, TimeSpan.FromMilliseconds(350)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } };
            DuelScore.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            DuelScore.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
        if (pending.Count > 0) return;
        duel.Stop();
        DuelEnd.Text = $"Gana {(r.D.AWins ? r.A : r.B)}";
        DuelGo.Content = "Simular otra vez";
        DuelGo.IsEnabled = true;
    }

    void PickMatch(object s, SelectionChangedEventArgs e)
    {
        if (MatchList.SelectedItem is not MatchRow row) return;
        DetailPanel.Visibility = Visibility.Visible;
        DetailPanel.DataContext = new MatchView(row.M, running == true);
        Detail.ScrollToTop();
        Enter(DetailPanel);
        if (!Motion) return;
        var pop = new DoubleAnimation(.7, 1, TimeSpan.FromMilliseconds(500)) { EasingFunction = new BackEase { Amplitude = .4, EasingMode = EasingMode.EaseOut } };
        Big.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        Big.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        MvpCard.BorderBrush = new SolidColorBrush(Colors.White);
        MvpCard.BorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Colors.White, Color.FromRgb(255, 180, 59), TimeSpan.FromSeconds(1.2)));
    }
    void TabChanged(object s, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs || Tabs.SelectedContent is not FrameworkElement f) return;
        Enter(f);
        if (Tabs.SelectedItem == OnlineTab) _ = LoadBoard();
        if (Tabs.SelectedItem != MouseTab) return;
        LoadMouse();
        if (!Motion || MousePhoto.RenderTransform is not TransformGroup g) return;
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        g.Children[0].BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-14, 0, TimeSpan.FromSeconds(.9)) { EasingFunction = ease });
        g.Children[1].BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(60, 0, TimeSpan.FromSeconds(.9)) { EasingFunction = ease });
    }
    static void Enter(FrameworkElement f)
    {
        if (!Motion) return;
        var t = new TranslateTransform();
        f.RenderTransform = t;
        f.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280)));
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
    }

    void LoadMouse()
    {
        Mouse? m = null;
        try { m = Hub.Read(); }
        catch (Exception e) when (e is SqliteException or JsonException or KeyNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException) { }
        MouseName.Text = m?.Name ?? "No se pudo leer el mouse. Abre G HUB y vuelve a esta pantalla.";
        MouseDpi.Text = m?.Dpi ?? "-"; MouseRate.Text = m?.Rate ?? "-"; MouseBat.Text = m?.Battery ?? "-";
        MousePhoto.Source = m?.Photo;
        SetupText.Text = Pc.Setup(m, DegreesPerCount);
        NoPhoto.Visibility = m?.Photo == null ? Visibility.Visible : Visibility.Collapsed;
        if (m != null && int.TryParse(m.Dpi, out _)) Dpi.Text = m.Dpi;
    }
    void Checks()
    {
        var c = Pc.Checks();
        var bad = c.Count(x => !x.Ok);
        ChecksTitle.Text = bad == 0 ? "Todo listo para jugar" : bad == 1 ? "Hay 1 cosa que revisar" : $"Hay {bad} cosas que revisar";
        ChecksList.ItemsSource = c.OrderBy(x => x.Ok).Select(x => new CheckRow(x.Estado, x.Titulo, x.Detalle, Ui.B(x.Ok ? "Win" : "Loss"))).ToList();
    }
    void Filter(object s, TextChangedEventArgs? e) => AllGrid.ItemsSource = people.Where(p => p.Nombre.Contains(Search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
    void Recheck(object s, RoutedEventArgs e) => Checks();
    void Recalc(object s, TextChangedEventArgs e) => ShowCm();
    void RecalcS(object s, RoutedPropertyChangedEventArgs<double> e) => ShowCm();
    void ShowCm()
    {
        if (Cm == null || Dpi == null) return;
        Cm.Text = int.TryParse(Dpi.Text, out var d) && d > 0 ? $"{Sens.Value:N0}, o {360 / (DegreesPerCount * Sens.Value) / d * 2.54:N1} cm para girar 360°" : "Escribe tus DPI.";
    }
    void SaveSens(object s, RoutedEventArgs e)
    {
        try { SaveMsg.Text = Pc.SaveSensitivity((int)Sens.Value); Checks(); LoadMouse(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { SaveMsg.Text = "No se pudo guardar: " + x.Message; }
    }
    void Train()
    {
        var url = new Uri(Path.Combine(AppContext.BaseDirectory, "Entrenador.html")).AbsoluteUri;
        try { Process.Start(new ProcessStartInfo("msedge", $"--app=\"{url}\"") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { MessageBox.Show(this, "No se pudo abrir Microsoft Edge. Abre Entrenador.html con otro navegador.", "Puntería Pro"); }
    }

    /// <summary>Pulsa el botón de verdad, igual que lo haría una persona.</summary>
    void PendButton() => ((DockPanel)PendA.Child).Children[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    async Task Capture()
    {
        var t = Stopwatch.StartNew();
        Directory.CreateDirectory(shots!);
        if (PendA.Visibility == Visibility.Visible) { Tabs.SelectedIndex = 2; await Shot("pendiente"); PendButton(); }
        while (matches.Any(m => !m.Analizada) && t.Elapsed < TimeSpan.FromMinutes(6)) { await Task.Delay(500); if (!analyzing) await Analyze(); }
        async Task Shot(string name)
        {
            await Task.Delay(1500);
            var root = (FrameworkElement)Content;
            var v = new DrawingVisual();
            using (var d = v.RenderOpen()) { var r = new Rect(0, 0, root.ActualWidth, root.ActualHeight); d.DrawRectangle(Background, null, r); d.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = r }, null, r); }
            var b = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b));
            using var f = File.Create(Path.Combine(shots!, name + ".png")); p.Save(f);
        }
        for (var i = 0; i < Tabs.Items.Count; i++) { Tabs.SelectedIndex = i; if (Tabs.SelectedItem == DuelTab) { StartDuel(this, new()); while (pending.Count > 0) await Task.Delay(200); } if (Tabs.SelectedItem == OnlineTab) await Task.Delay(1500); await Shot(i.ToString()); }
        Tabs.SelectedIndex = 1; await Task.Delay(300); Detail.ScrollToVerticalOffset(520); await Shot("0b");
        File.WriteAllText(Path.Combine(shots!, "info.txt"), $"{t.Elapsed.TotalSeconds:N0} s, {matches.Count} partidas, {matches.Sum(m => m.Rounds.Count)} rondas, {matches.Sum(m => m.Rounds.Sum(r => r.Kills?.Count ?? 0))} bajas, {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MB max");
        Close();
    }
}
