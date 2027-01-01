using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MtgCornerArenaBridge;

/// <summary>
/// EL MAZO, CARTA A CARTA, SIN NUESTRA WEB (versión autónoma 2.1).
///
/// El programa de antes tenía, fuera de partida, la lista de las cartas del
/// mazo elegido y, para cada una, las que hacían combo o sinergia con ella (el
/// usuario, 2027-01-01: «en el anterior programa también había, cuando no se
/// jugaba, la lista de las cartas del mazo seleccionado y para cada una te
/// decía las cartas que hacían combos o sinergias»). Aquello lo contestaba
/// mtgcorner.com con su base de datos; el programa autónomo no habla con ella,
/// así que lo pregunta el ordenador de cada uno a dos servicios públicos:
///
///  · <b>Commander Spellbook</b> (los combos en los que entra una carta): su
///    buscador de variantes, una pregunta por carta y guardada en memoria.
///    Se cita y se enlaza: cada combo lleva a su página de allí.
///  · <b>Scryfall</b> (la ilustración y la foto de cada carta, y las cartas de
///    Arena cuyo texto casa con una regla de sinergia). Sus búsquedas piden
///    como mucho dos por segundo: todo pasa por <see cref="TurnoScryfall"/>.
///
/// Se manda el nombre de la carta y nada más: ni el mazo, ni quién lo pide.
/// </summary>
internal static class MazoLocal
{
    /// <summary>Lo que se sabe de una carta por Scryfall: su foto entera, su ilustración, su precio y su página.</summary>
    /// <remarks>Tambien su linea de tipo, su coste, su identidad de color y los formatos en los que vale: las cartas de papel de un mazo pegado no estan en la base de Arena.</remarks>
    internal sealed record Ficha(string Nombre, string? Imagen, string? Arte, double? Usd, string? Pagina,
        string? Tipo = null, string? Coste = null, HashSet<string>? Legal = null, string? Identidad = null);

    /// <summary>Un combo en el que entra una carta: lo que consigue, su página y las OTRAS piezas.</summary>
    internal sealed record Combo(string Resultado, string Url, (string Nombre, string? Imagen)[] Piezas);

    private static readonly HttpClient http = CrearCliente();
    private static HttpClient CrearCliente()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaCompanion/{Program.VersionPublica} (+https://mtgcorner.com)");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    // ── Scryfall, de una en una ───────────────────────────────────────────

    private static readonly SemaphoreSlim turnoScryfall = new(1, 1);
    private static DateTime siguienteScryfall = DateTime.MinValue;

    /// <summary>
    /// Espera a que toque: dos preguntas por segundo como mucho (lo que pide
    /// Scryfall para buscar, nombrar y pedir colecciones), y medio minuto de
    /// silencio si alguna vez contesta 429. Las fotos (*.scryfall.io) no pasan
    /// por aquí: no tienen límite.
    /// </summary>
    internal static async Task TurnoScryfall(CancellationToken ct = default)
    {
        await turnoScryfall.WaitAsync(ct);
        try
        {
            var espera = siguienteScryfall - DateTime.UtcNow;
            if (espera > TimeSpan.Zero) await Task.Delay(espera, ct);
            siguienteScryfall = DateTime.UtcNow.AddMilliseconds(600);
        }
        finally { turnoScryfall.Release(); }
    }

    private static void Enfriar() => siguienteScryfall = DateTime.UtcNow.AddSeconds(30);

    private static Ficha? DeJson(JsonNode? c)
    {
        if (c?["name"]?.GetValue<string>() is not { Length: > 0 } nombre) return null;
        var fotos = c["image_uris"] ?? (c["card_faces"] as JsonArray)?.FirstOrDefault()?["image_uris"];
        double? usd = double.TryParse(c["prices"]?["usd"]?.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;
        var coste = c["mana_cost"]?.GetValue<string>() ?? (c["card_faces"] as JsonArray)?.FirstOrDefault()?["mana_cost"]?.GetValue<string>();
        var legal = (c["legalities"] as JsonObject)?.Where(p => p.Value?.GetValue<string>() is "legal" or "restricted").Select(p => p.Key).ToHashSet();
        var identidad = (c["color_identity"] as JsonArray) is { } colores ? string.Concat(colores.Select(x => x?.GetValue<string>() ?? "")) : null;
        return new Ficha(nombre, fotos?["normal"]?.GetValue<string>(), fotos?["art_crop"]?.GetValue<string>(), usd, c["scryfall_uri"]?.GetValue<string>(),
            c["type_line"]?.GetValue<string>(), coste, legal, identidad);
    }

    private static string Primera(string nombre) => nombre.Split(" // ")[0];

    /// <summary>La página de una carta en Scryfall, por su nombre.</summary>
    internal static string PaginaDe(string nombre) => "https://scryfall.com/search?q=" + Uri.EscapeDataString("!\"" + Primera(nombre) + "\"");

    private static readonly Dictionary<string, Ficha?> fichas = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Las fichas de unas cartas por su nombre, de 75 en 75 (una pregunta por
    /// tanda, no una por carta). Lo ya preguntado no se vuelve a preguntar; la
    /// que Scryfall no conoce se queda sin ficha.
    /// </summary>
    internal static async Task<Dictionary<string, Ficha>> PorNombre(IEnumerable<string> nombres, CancellationToken ct = default)
    {
        var pedidos = nombres.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] faltan;
        lock (fichas) faltan = pedidos.Where(n => !fichas.ContainsKey(n)).ToArray();
        foreach (var tanda in faltan.Chunk(75))
        {
            try
            {
                await TurnoScryfall(ct);
                var cuerpo = JsonSerializer.Serialize(new { identifiers = tanda.Select(n => new { name = Primera(n) }) });
                using var r = await http.PostAsync("https://api.scryfall.com/cards/collection", new StringContent(cuerpo, Encoding.UTF8, "application/json"), ct);
                if ((int)r.StatusCode == 429) { Enfriar(); break; }
                if (!r.IsSuccessStatusCode) break;
                var datos = (JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))?["data"] as JsonArray ?? []).Select(DeJson).Where(f => f is not null).Select(f => f!).ToList();
                lock (fichas)
                    foreach (var n in tanda)
                        fichas[n] = datos.FirstOrDefault(f => string.Equals(f.Nombre, n, StringComparison.OrdinalIgnoreCase))
                            ?? datos.FirstOrDefault(f => string.Equals(Primera(f.Nombre), Primera(n), StringComparison.OrdinalIgnoreCase));
            }
            catch (OperationCanceledException) { throw; }
            catch { break; }
        }
        var salida = new Dictionary<string, Ficha>(StringComparer.OrdinalIgnoreCase);
        lock (fichas)
            foreach (var n in pedidos)
                if (fichas.TryGetValue(n, out var f) && f is not null) salida[n] = f;
        return salida;
    }

    private static readonly Dictionary<string, List<Ficha>> busquedas = new(StringComparer.Ordinal);

    /// <summary>
    /// Las cartas que casan con una búsqueda de Scryfall, las más jugadas
    /// primero (orden de EDHREC) y sólo la primera página. Vacía si no hay
    /// ninguna; null si falló.
    /// </summary>
    internal static async Task<List<Ficha>?> Buscar(string consulta, CancellationToken ct = default)
    {
        lock (busquedas) if (busquedas.TryGetValue(consulta, out var ya)) return ya;
        try
        {
            await TurnoScryfall(ct);
            using var r = await http.GetAsync("https://api.scryfall.com/cards/search?order=edhrec&q=" + Uri.EscapeDataString(consulta), ct);
            if ((int)r.StatusCode == 429) { Enfriar(); return null; }
            // Sin resultados, Scryfall contesta 404 con un error en JSON: eso es «ninguna», no un fallo.
            List<Ficha> lista;
            if ((int)r.StatusCode == 404) lista = [];
            else if (!r.IsSuccessStatusCode) return null;
            else
            {
                var d = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
                // Una parte de la búsqueda que Scryfall no entiende la IGNORA y avisa («warnings»): lo que
                // devuelve entonces son las cartas más jugadas del formato, no lo que se buscaba. Es un fallo.
                if (d?["warnings"] is JsonArray { Count: > 0 }) return null;
                lista = (d?["data"] as JsonArray ?? []).Select(DeJson).Where(f => f is not null).Select(f => f!).Take(24).ToList();
            }
            lock (busquedas) { if (busquedas.Count > 200) busquedas.Clear(); busquedas[consulta] = lista; }
            return lista;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    // ── Commander Spellbook: los combos de un mazo entero ─────────────────

    /// <summary>Un combo del mazo: sus piezas, la que falta (null si están todas), lo que consigue y su página.</summary>
    internal sealed record ComboDelMazo(string[] Piezas, string? Falta, string Resultado, string Url);

    /// <summary>
    /// Los combos que el mazo ya lleva enteros y los que tiene A UNA CARTA, los
    /// más populares primero: es lo primero que mira quien quiere mejorar un
    /// mazo (el usuario, 2027-01-01: «que lo que más cuente sea los combos o
    /// sinergias»). Una sola pregunta a Commander Spellbook con los nombres de
    /// las cartas. Sólo con piezas que existen en Arena. Null si falló.
    /// </summary>
    internal static async Task<(List<ComboDelMazo> Listos, List<ComboDelMazo> AUna)?> CombosDelMazo(IReadOnlyCollection<string> nombres, Func<string, bool> estaEnArena, CancellationToken ct = default)
    {
        if (nombres.Count < 2) return ([], []);
        await turnoCombos.WaitAsync(ct);
        try
        {
            var espera = siguienteCombo - DateTime.UtcNow;
            if (espera > TimeSpan.Zero) await Task.Delay(espera, ct);
            siguienteCombo = DateTime.UtcNow.AddSeconds(2);
            var cuerpo = JsonSerializer.Serialize(new { commanders = Array.Empty<object>(), main = nombres.Take(300).Select(n => new { card = n, quantity = 1 }) });
            using var r = await http.PostAsync("https://backend.commanderspellbook.com/find-my-combos", new StringContent(cuerpo, Encoding.UTF8, "application/json"), ct);
            if (!r.IsSuccessStatusCode) return null;
            var resultados = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))?["results"];
            var tengo = nombres.SelectMany(n => new[] { n, Primera(n) }).ToHashSet(StringComparer.OrdinalIgnoreCase);

            static double Fama(JsonNode? v) => v?["popularity"] is JsonValue p && p.TryGetValue<double>(out var n) ? n : 0;
            ComboDelMazo? Pinta(JsonNode? v, bool entero)
            {
                if (v?["id"]?.ToString() is not { Length: > 0 } id) return null;
                var piezas = (v["uses"] as JsonArray ?? []).Select(u => u?["card"]?["name"]?.GetValue<string>()).Where(n => n is { Length: > 0 }).Select(n => n!).ToArray();
                if (piezas.Length < 2 || !piezas.All(estaEnArena)) return null;
                var faltan = piezas.Where(p => !tengo.Contains(p) && !tengo.Contains(Primera(p))).ToArray();
                if (entero ? faltan.Length != 0 : faltan.Length != 1) return null;
                // Una carta que se RECOMIENDA tiene que poderse fabricar. La base del juego trae también nombres que no se pueden
                // tener (Walking Ballista no está en Arena y salía): Brawl es el formato más amplio de Arena que esta fuente juzga.
                if (!entero && v["legalities"]?["brawl"] is JsonValue vale && vale.TryGetValue<bool>(out var enBrawl) && !enBrawl) return null;
                var hace = string.Join(" · ", (v["produces"] as JsonArray ?? []).Select(p => p?["feature"]?["name"]?.ToString()).Where(n => n is { Length: > 0 }).Take(2));
                return new ComboDelMazo(piezas, entero ? null : faltan[0], hace, $"https://commanderspellbook.com/combo/{Uri.EscapeDataString(id)}/");
            }
            var listos = (resultados?["included"] as JsonArray ?? []).OrderByDescending(Fama).Select(v => Pinta(v, true)).Where(c => c is not null).Select(c => c!).Take(12).ToList();
            var aUna = (resultados?["almostIncluded"] as JsonArray ?? []).OrderByDescending(Fama).Select(v => Pinta(v, false)).Where(c => c is not null).Select(c => c!).Take(24).ToList();
            return (listos, aUna);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
        finally { turnoCombos.Release(); }
    }

    // ── Commander Spellbook: los combos de una carta ──────────────────────

    private static readonly SemaphoreSlim turnoCombos = new(1, 1);
    private static DateTime siguienteCombo = DateTime.MinValue;
    /// <summary>Lo que contestó Commander Spellbook para cada carta, entero: el formato se filtra aquí, sin volver a preguntar.</summary>
    private static readonly Dictionary<string, JsonArray> variantes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Los formatos de la ventana que Commander Spellbook sabe juzgar; los demás (Historic, Timeless, todos) se miran por si las piezas existen en Arena.</summary>
    private static readonly Dictionary<string, string> LEGAL = new(StringComparer.OrdinalIgnoreCase)
    {
        ["standard"] = "standard", ["alchemy"] = "alchemy", ["brawl"] = "brawl", ["standardbrawl"] = "standardBrawl", ["pioneer"] = "pioneer", ["explorer"] = "pioneer",
    };

    /// <summary>
    /// Los combos conocidos en los que entra una carta, los más populares
    /// primero, con sus otras piezas. Sólo los que se pueden montar en Arena:
    /// legales en el formato si Commander Spellbook lo juzga, y si no, con
    /// todas las piezas en la base de cartas de Arena. Vacía si no hay; null si
    /// falló.
    /// </summary>
    internal static async Task<List<Combo>?> Combos(string nombre, string? formato, Func<string, bool> estaEnArena, CancellationToken ct = default)
    {
        JsonArray? lista;
        lock (variantes) variantes.TryGetValue(nombre, out lista);
        if (lista is null)
        {
            await turnoCombos.WaitAsync(ct);
            try
            {
                lock (variantes) variantes.TryGetValue(nombre, out lista);
                if (lista is null)
                {
                    var espera = siguienteCombo - DateTime.UtcNow;
                    if (espera > TimeSpan.Zero) await Task.Delay(espera, ct);
                    siguienteCombo = DateTime.UtcNow.AddSeconds(2);
                    var url = "https://backend.commanderspellbook.com/variants/?limit=80&ordering=-popularity&q=" + Uri.EscapeDataString($"card:\"{Primera(nombre)}\"");
                    using var r = await http.GetAsync(url, ct);
                    if (!r.IsSuccessStatusCode) return null;
                    lista = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))?["results"] as JsonArray ?? [];
                    lock (variantes) { if (variantes.Count > 150) variantes.Clear(); variantes[nombre] = lista; }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { return null; }
            finally { turnoCombos.Release(); }
        }

        var legal = LEGAL.GetValueOrDefault(formato ?? "");
        var salida = new List<Combo>();
        foreach (var v in lista)
        {
            if (v?["id"]?.ToString() is not { Length: > 0 } id) continue;
            var piezas = (v["uses"] as JsonArray ?? []).Select(u => u?["card"]).Where(c => c?["name"] is not null)
                .Select(c => (Nombre: c!["name"]!.GetValue<string>(), Imagen: (c["imageUriFrontNormal"] ?? c["imageUriFrontLarge"] ?? c["imageUriFrontSmall"])?.GetValue<string>())).ToArray();
            if (piezas.Length < 2) continue;
            if (legal is not null ? v["legalities"]?[legal]?.GetValue<bool>() != true : !piezas.All(p => estaEnArena(p.Nombre))) continue;
            // Las otras piezas: la carta de la que se parte ya está en la cabecera de la ventana.
            var otras = piezas.Where(p => !string.Equals(Primera(p.Nombre), Primera(nombre), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (otras.Length == 0) continue;
            var hace = string.Join(" · ", (v["produces"] as JsonArray ?? []).Select(p => p?["feature"]?["name"]?.ToString()).Where(n => n is { Length: > 0 }).Take(2));
            salida.Add(new Combo(hace, $"https://commanderspellbook.com/combo/{Uri.EscapeDataString(id)}/", otras));
            if (salida.Count >= 8) break;
        }
        return await ConFotosDeScryfall(salida);
    }

    /// <summary>
    /// LAS FOTOS DE LAS PIEZAS, DE SCRYFALL. Las que da Commander Spellbook son
    /// WebP, y Windows (GDI+) no sabe pintarlas: la ventana y los avisos dejaban
    /// el hueco de las cartas vacío (el usuario, 2027-01-01, con una captura del
    /// aviso de un combo del rival). Se piden por nombre, todas de una vez; la
    /// que Scryfall no conozca se queda sin foto, que es mejor que un hueco.
    /// </summary>
    private static async Task<List<Combo>> ConFotosDeScryfall(List<Combo> combos)
    {
        Dictionary<string, Ficha> fotos;
        try { fotos = await PorNombre(combos.SelectMany(c => c.Piezas).Select(p => p.Nombre)); }
        catch { fotos = new(StringComparer.OrdinalIgnoreCase); }
        return combos.Select(c => c with { Piezas = c.Piezas.Select(p => (p.Nombre, fotos.TryGetValue(p.Nombre, out var ficha) ? ficha.Imagen : null)).ToArray() }).ToList();
    }
}
