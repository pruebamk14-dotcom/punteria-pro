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
            if (changed) { running = now; since = DateTime.Now; Checks(); }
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

    /// <summary>Con el juego abierto solo analiza la partida privada en curso; el resto espera a que se cierre.</summary>
    async Task Analyze()
    {
        if (analyzing) return;
        analyzing = true;
        try
        {
            foreach (var m in matches.Where(m => !m.Analizada).ToList())
            {
                if (running == true && !m.Live && shots == null) continue;
                foreach (var r in m.Rounds.Where(r => r.Kills == null))
                    try { await Task.Run(() => Feed.Analyze(r.File)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                await Task.Run(Feed.Save);
                await Reload(running == true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { analyzing = false; }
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

    async Task Capture()
    {
        var t = Stopwatch.StartNew();
        while (matches.Any(m => !m.Analizada) && t.Elapsed < TimeSpan.FromMinutes(6)) { await Task.Delay(500); if (!analyzing) await Analyze(); }
        Directory.CreateDirectory(shots!);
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
        for (var i = 0; i < Tabs.Items.Count; i++) { Tabs.SelectedIndex = i; await Shot(i.ToString()); }
        Tabs.SelectedIndex = 1; await Task.Delay(300); Detail.ScrollToVerticalOffset(520); await Shot("0b");
        File.WriteAllText(Path.Combine(shots!, "info.txt"), $"{t.Elapsed.TotalSeconds:N0} s, {matches.Count} partidas, {matches.Sum(m => m.Rounds.Count)} rondas, {matches.Sum(m => m.Rounds.Sum(r => r.Kills?.Count ?? 0))} bajas, {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MB max");
        Close();
    }
}
