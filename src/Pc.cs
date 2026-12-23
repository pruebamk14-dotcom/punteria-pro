using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace PunteriaPro;

public record Check(bool Ok, string Titulo, string Detalle) { public string Estado => Ok ? "Bien" : "Revisar"; }

public static class Pc
{
    /// <summary>Solo consulta la lista de procesos de Windows por nombre. No abre el proceso del juego.</summary>
    public static bool GameRunning() => Names().Any(n => Regex.IsMatch(n, @"^RainbowSix(_Vulkan|_DX11|_DX12)?$", RegexOptions.IgnoreCase));
    static HashSet<string> Names()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) { set.Add(p.ProcessName); p.Dispose(); }
        return set;
    }

    public static string? Ini()
    {
        var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Rainbow Six - Siege");
        return Directory.Exists(d) ? new DirectoryInfo(d).GetFiles("GameSettings.ini", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName : null;
    }
    static string Text(string f) => Encoding.Latin1.GetString(File.ReadAllBytes(f));
    public static double Value(string? file, string key) => file != null &&
        double.TryParse(Regex.Match(Text(file), $@"(?m)^{key}=([\d.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1;

    public static string SaveSensitivity(int value)
    {
        if (GameRunning()) return "Cierra Rainbow Six antes de guardar. El juego sobrescribe el archivo mientras está abierto.";
        if (Ini() is not { } f) return "No se encontró GameSettings.ini. Abre el juego una vez para que lo cree.";
        var copy = f + ".punteriapro-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        File.Copy(f, copy, true);
        File.WriteAllBytes(f, Encoding.Latin1.GetBytes(Regex.Replace(Text(f), @"(?m)^(Mouse(?:Yaw|Pitch)Sensitivity)=\d+", "$1=" + value)));
        return $"Guardado: {value}/{value}. Copia anterior: {Path.GetFileName(copy)}";
    }

    public static List<Check> Checks()
    {
        var r = new List<Check>();
        var (hz, max) = Hertz();
        r.Add(new(hz >= max - 1, "Pantalla", $"Windows usa {hz} Hz y tu monitor admite {max} Hz con esta resolución."));
        var m = new int[3];
        SystemParametersInfo(3, 0, m, 0);
        r.Add(new(m[2] == 0, "Aceleración del mouse", m[2] == 0 ? "Apagada en Windows." : "Encendida. Quita «Mejorar la precisión del puntero» en Windows."));
        var ini = Ini();
        if (ini == null) r.Add(new(false, "Configuración del juego", "No se encontró GameSettings.ini."));
        else
        {
            double y = Value(ini, "MouseYawSensitivity"), p = Value(ini, "MousePitchSensitivity");
            r.Add(new(y == p, "Sensibilidad", $"Horizontal {y} y vertical {p}."));
            var raw = Value(ini, "RawInputMouseKeyboard") == 1;
            r.Add(new(raw, "Raw Input", raw ? "Activado." : "Apagado en el archivo del juego."));
            var rx = Value(ini, "NVReflex") > 0;
            r.Add(new(rx, "NVIDIA Reflex", rx ? "Activado." : "Apagado. Actívalo en las opciones gráficas si tu tarjeta lo admite."));
            var vs = Value(ini, "VSync") == 0;
            r.Add(new(vs, "VSync", vs ? "Apagado." : "Encendido. Añade retraso al mouse."));
        }
        var ms = new MemoryStatus { Length = 64 };
        GlobalMemoryStatusEx(ref ms);
        var free = ms.Available / 1073741824.0;
        r.Add(new(free >= 4, "Memoria libre", $"{free:N1} GB libres." + (free < 4 ? " Cierra programas que no uses." : "")));
        if (GameRunning())
        {
            var be = Names().Any(n => n.Equals("RainbowSix_BE", StringComparison.OrdinalIgnoreCase) || n.Equals("BEService", StringComparison.OrdinalIgnoreCase));
            r.Add(new(be, "BattlEye", be ? "El anticheat del juego está activo." : "No se ve el anticheat. Abre el juego desde Steam o Ubisoft Connect."));
        }
        var bad = Names().Where(n => Regex.IsMatch(n, "^(cheatengine.*|x64dbg|x32dbg|ProcessHacker|SystemInformer|dnSpy|ida64?)$", RegexOptions.IgnoreCase)).ToList();
        r.Add(new(bad.Count == 0, "Programas de riesgo", bad.Count == 0 ? "Ninguno conocido abierto." : "Ciérralos antes de jugar: " + string.Join(", ", bad)));
        return r;
    }

    /// <summary>Texto para compartir. Solo lleva ajustes: ni nombre de usuario, ni rutas, ni números de serie.</summary>
    public static string Setup(Mouse? m, double degreesPerCount)
    {
        var ini = Ini();
        double y = Value(ini, "MouseYawSensitivity"), p = Value(ini, "MousePitchSensitivity");
        var t = new StringBuilder("Mi configuración en Rainbow Six\n");
        t.Append($"Mouse: {m?.Name ?? "no se pudo leer"}\n");
        if (m != null) t.Append($"DPI: {m.Dpi}\nRespuesta: {m.Rate}\n");
        if (y > 0) t.Append($"Sensibilidad: {y} horizontal, {p} vertical\n");
        if (y > 0 && int.TryParse(m?.Dpi, out var d) && d > 0) t.Append($"Giro de 360°: {360 / (degreesPerCount * y) / d * 2.54:N1} cm\n");
        if (ini != null) t.Append($"Raw Input: {(Value(ini, "RawInputMouseKeyboard") == 1 ? "activado" : "apagado")}\n");
        return t.Append($"Pantalla: {Hertz().Item1} Hz").ToString();
    }

    static (int, int) Hertz()
    {
        var d = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
        EnumDisplaySettings(null, -1, ref d);
        int w = d.W, h = d.H, now = d.Hz, max = now;
        for (var i = 0; EnumDisplaySettings(null, i, ref d); i++) if (d.W == w && d.H == h) max = Math.Max(max, d.Hz);
        return (now, max);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Orient, Fixed;
        public short Color, Duplex, YRes, TT, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Log; public int Bpp, W, H, Flags, Hz, A, B, C, D, E, F, G, I;
    }
    [StructLayout(LayoutKind.Sequential)] struct MemoryStatus { public uint Length, Load; public ulong Total, Available, C, D, E, F, G; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? device, int mode, ref DevMode dm);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int p, [In, Out] int[] v, int f);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);
}
