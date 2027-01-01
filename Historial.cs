using System.Text.Json;

namespace MtgCornerArenaBridge;

/// <summary>
/// EL HISTORIAL DE PARTIDAS, GUARDADO EN ESTE ORDENADOR.
///
/// Pedido del usuario el 2027-01-01 («una sección de histórico de partidas
/// como la que teníamos antes, donde se puede ver con cada mazo cuántas
/// victorias y derrotas y las insignias que se van ganando si se juega a
/// competitivo»). Antes lo llevaba la web; el programa autónomo no manda
/// nada a nadie, así que lo apunta él en un fichero suyo.
///
/// De dónde sale: del registro de Arena (Contexto.LectorDePartidas), que
/// dice de cada partida acabada quién ganó, en qué cola y con qué mazo, y
/// de vez en cuando el rango. Arena sólo conserva dos sesiones
/// (Player.log y Player-prev.log), así que lo leído se guarda aquí y se va
/// sumando: lo que ya está apuntado no se pierde cuando Arena gira el
/// registro.
///
/// Lo escriben dos procesos (el residente, al acabar cada partida, y la
/// ventana del programa al abrir el historial): por eso el turno entre
/// procesos y el apuntar sin repetir, por el identificador de la partida.
/// </summary>
internal static class Historial
{
    /// <summary>Una partida. <c>Clase</c> y <c>Nivel</c>: el rango con el que se jugó, sólo en las clasificatorias.</summary>
    internal sealed record Partida(string Id, DateTime Cuando, string? Mazo, string? Evento, string? Formato, bool Gane, string? Clase = null, int? Nivel = null);
    /// <summary>Todo lo guardado: las partidas, de la más antigua a la más reciente, y el último rango visto.</summary>
    internal sealed record Todo(List<Partida> Partidas, string? Clase, int? Nivel);

    private const int TOPE = 5000;
    private static string Fichero => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "partidas.json");
    private static readonly JsonSerializerOptions opciones = new() { PropertyNameCaseInsensitive = true };
    private static readonly object cerrojo = new();
    private static Contexto.LectorDePartidas? lector;
    private static bool anteriorLeido;

    /// <summary>Lo guardado hasta ahora (vacío si aún no hay nada). No lee el registro de Arena.</summary>
    internal static Todo Leer()
    {
        try
        {
            if (File.Exists(Fichero) && JsonSerializer.Deserialize<Todo>(File.ReadAllText(Fichero), opciones) is { Partidas: not null } t) return t;
        }
        catch { /* ilegible: como si no hubiera */ }
        return new Todo([], null, null);
    }

    /// <summary>
    /// Apunta las partidas del registro de Arena que aún no estén guardadas y
    /// dice cuántas eran nuevas. La primera vez repasa también la sesión
    /// anterior; después sólo lee lo que Arena ha escrito desde la última vez.
    /// </summary>
    internal static int PonerseAlDia(string? carpeta = null)
    {
        lock (cerrojo)
        {
            try
            {
                carpeta ??= LogArena.Carpeta();
                var nuevas = new List<Contexto.PartidaDelRegistro>();
                string? clase = null; int? nivel = null;
                if (!anteriorLeido)
                {
                    anteriorLeido = true;
                    var previo = new Contexto.LectorDePartidas();
                    nuevas.AddRange(previo.Leer(Path.Combine(carpeta, "Player-prev.log")));
                    (clase, nivel) = (previo.Clase, previo.Nivel);
                }
                lector ??= new Contexto.LectorDePartidas();
                nuevas.AddRange(lector.Leer(Path.Combine(carpeta, "Player.log")));
                if (lector.Clase is not null) (clase, nivel) = (lector.Clase, lector.Nivel);
                return Anotar(nuevas.Select(p => new Partida(p.Id, p.Cuando, p.Mazo, p.Evento, p.Formato, p.Gane, p.Clase, p.Nivel)), clase, nivel);
            }
            catch { return 0; }
        }
    }

    private static int Anotar(IEnumerable<Partida> nuevas, string? clase, int? nivel)
    {
        using var turno = new Mutex(false, "MtgCornerArenaCompanion.Historial");
        var mio = false;
        try { mio = turno.WaitOne(3000); } catch (AbandonedMutexException) { mio = true; }
        try
        {
            var t = Leer();
            var ids = t.Partidas.Select(p => p.Id).ToHashSet();
            var anadidas = 0;
            foreach (var p in nuevas)
                if (ids.Add(p.Id)) { t.Partidas.Add(p); anadidas++; }
            var cambiaRango = clase is not null && (clase != t.Clase || nivel != t.Nivel);
            if (anadidas == 0 && !cambiaRango) return 0;
            var lista = t.Partidas.OrderBy(p => p.Cuando).ToList();
            if (lista.Count > TOPE) lista = lista.GetRange(lista.Count - TOPE, TOPE);
            var guardar = new Todo(lista, clase ?? t.Clase, clase is not null ? nivel : t.Nivel);
            Directory.CreateDirectory(Path.GetDirectoryName(Fichero)!);
            var temporal = Fichero + ".tmp";
            File.WriteAllText(temporal, JsonSerializer.Serialize(guardar, opciones));
            File.Move(temporal, Fichero, true);
            return anadidas;
        }
        catch { return 0; }
        finally
        {
            if (mio) try { turno.ReleaseMutex(); } catch { /* ya suelto */ }
        }
    }

    // ── cómo se llama cada cola ───────────────────────────────────────────

    /// <summary>¿Es una cola con rango? («Ladder», «Traditional_Ladder», «Historic_Ladder»…).</summary>
    internal static bool Clasificatoria(string? evento) => evento?.Contains("Ladder", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// El formato de una partida, con los nombres de Program.FORMATOS_DE_MAZO
    /// («standard», «brawl»…), por el nombre de su cola; null en las que no son
    /// de mazo construido (drafts, sellado, Jump In).
    /// </summary>
    internal static string? FormatoDeEvento(string? evento, string? formatoDelMazo)
    {
        var e = evento ?? "";
        bool Lleva(string trozo) => e.Contains(trozo, StringComparison.OrdinalIgnoreCase);
        if (Lleva("Draft") || Lleva("Sealed") || Lleva("Jump_In")) return null;
        if (Lleva("Brawl"))
            return Lleva("Historic") ? "brawl"
                : formatoDelMazo?.Contains("standard", StringComparison.OrdinalIgnoreCase) == true || e.Equals("Play_Brawl", StringComparison.OrdinalIgnoreCase) ? "standardbrawl" : "brawl";
        if (Lleva("Historic")) return "historic";
        if (Lleva("Timeless")) return "timeless";
        if (Lleva("Alchemy")) return "alchemy";
        if (Lleva("Explorer") || Lleva("Pioneer")) return "pioneer";
        if (Lleva("Standard") || e is "Ladder" or "Play" or "Traditional_Ladder" or "Traditional_Play") return "standard";
        return null;
    }

    /// <summary>El nombre de una cola para leerlo: «Brawl», «Standard», «Draft»… (nombres propios de Arena, iguales en todos los idiomas).</summary>
    internal static string NombreDeEvento(string? evento, string? formatoDelMazo)
    {
        if (FormatoDeEvento(evento, formatoDelMazo) is { } formato) return Program.CasaNombreDeFormato(formato);
        var e = evento ?? "";
        if (e.Contains("Draft", StringComparison.OrdinalIgnoreCase)) return "Draft";
        if (e.Contains("Sealed", StringComparison.OrdinalIgnoreCase)) return "Sealed";
        if (e.Contains("Jump_In", StringComparison.OrdinalIgnoreCase)) return "Jump In";
        return e.Replace('_', ' ').Trim();
    }
}
