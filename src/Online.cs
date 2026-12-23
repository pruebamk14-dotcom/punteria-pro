using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace PunteriaPro;

/// <summary>Lo único que sale de este equipo, y solo si la persona decide participar.</summary>
public record Shared(int Puntos, int Rondas, int Bajas, int Muertes, int Cabezas, int SemPuntos, int SemRondas);
public record Seat(string Apodo, int Puntos, int Rondas, int Bajas, int Muertes, int Cabezas, int SemPuntos, int SemRondas, bool Conectado, bool Yo);
public record Member(string Apodo, string Clave);
public class OnlineException(string m) : Exception(m);

/// <summary>Ranking en línea. La clave de Supabase es la pública: solo permite llamar a las cuatro funciones de servidor/supabase.sql.</summary>
public static class Online
{
    const string Url = "https://ftzwzvrzqwgjlbleqyrf.supabase.co/rest/v1/rpc/", PublicKey = "sb_publishable_G1uwQRGbidWmUshUC_KILQ_bqeioKBV";
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
    static readonly JsonSerializerOptions names = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    static string Store => Path.Combine(Environment.GetEnvironmentVariable("PUNTERIA_DATOS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PunteriaPro"), "online.json");

    public static bool ValidNick(string s) => Regex.IsMatch(s, @"\A[A-Za-z0-9_.-]{3,16}\z");

    public static Member? Load()
    {
        try { return File.Exists(Store) ? JsonSerializer.Deserialize<Member>(File.ReadAllText(Store)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
    static void Save(Member m)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllText(Store, JsonSerializer.Serialize(m));
    }

    /// <summary>Números propios. La media es fija (4,5) para que los puntos se puedan comparar entre equipos distintos.</summary>
    public static Shared? Mine(IReadOnlyCollection<Match> all, string? me)
    {
        static int Points(Stat s) => (int)Math.Round(100 * (s.Nota * s.Rounds + 45) / (s.Rounds + 10));
        Stat? Of(IEnumerable<Match> l) => Score.Of(l.SelectMany(m => m.Rounds)).Stats.FirstOrDefault(s => s.P.Id == me);
        if (me == null || Of(all) is not { Rounds: >= 10 } s) return null;
        // La semana empieza el lunes a las 00:00 UTC, igual que en el servidor.
        var today = DateTime.UtcNow.Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var w = Of(all.Where(m => m.Date.ToUniversalTime() >= monday));
        return new(Points(s), s.Rounds, s.Kills, s.Deaths, s.Heads, w == null ? 0 : Points(w), w?.Rounds ?? 0);
    }

    static async Task<string> Call(string name, object body)
    {
        try
        {
            using var q = new HttpRequestMessage(HttpMethod.Post, Url + name) { Content = new StringContent(JsonSerializer.Serialize(body, names), Encoding.UTF8, "application/json") };
            q.Headers.Add("apikey", PublicKey);
            using var r = await http.SendAsync(q);
            var t = await r.Content.ReadAsStringAsync();
            if (r.IsSuccessStatusCode) return t;
            throw new OnlineException(t.Contains("apodo ocupado") ? "Ese apodo ya está en uso. Prueba con otro." : t.Contains("ranking lleno") ? "El ranking está lleno." : $"El ranking no aceptó la petición ({(int)r.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new OnlineException("No hay conexión con el ranking. Revisa tu internet y prueba otra vez."); }
    }
    static Task Send(Member m, Shared s) => Call("pp_subir", new { m.Clave, m.Apodo, s.Puntos, s.Rondas, s.Bajas, s.Muertes, s.Cabezas, s.SemPuntos, s.SemRondas });

    public static async Task<Member> Join(string nick, Shared s)
    {
        if (!ValidNick(nick)) throw new OnlineException("El apodo lleva de 3 a 16 letras sin acentos, números, punto, guion o guion bajo.");
        var m = new Member(nick, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));
        // Se guarda antes de enviar: sin la clave no se podrían borrar los datos después.
        Save(m);
        try { await Send(m, s); }
        catch (OnlineException)
        {
            // Si se cortó la conexión justo después de entrar, intenta no dejar nada subido.
            try { await Call("pp_salir", new { m.Clave }); } catch (OnlineException) { }
            File.Delete(Store);
            throw;
        }
        return m;
    }
    public static Task Update(Member m, Shared s) => Send(m, s);
    public static Task Here(Member m) => Call("pp_aqui", new { m.Clave });
    public static async Task Leave(Member m) { await Call("pp_salir", new { m.Clave }); File.Delete(Store); }
    public static async Task<List<Seat>> Board(Member? m)
    {
        var t = await Call("pp_ranking", new { Clave = m?.Clave });
        try { return JsonSerializer.Deserialize<List<Seat>>(t, names) ?? []; }
        catch (JsonException) { throw new OnlineException("El ranking respondió algo que no se entiende."); }
    }
}
