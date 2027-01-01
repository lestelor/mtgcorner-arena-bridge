using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>
/// COMBOS Y SINERGIAS, SIN NUESTRA WEB (versión autónoma 2.1, 2026-12-31; el
/// usuario: «mira a ver si puedes rescatar más cosas del Arena anterior, como
/// los combos, las sinergias y los avisos para esos casos»).
///
/// Antes lo contestaba /api/puente/amenazas, con dos cosas nuestras: una copia
/// de Commander Spellbook en la base (los combos) y las etiquetas de Scryfall
/// Tagger (las sinergias). Aquí:
///
///  · LAS SINERGIAS se deducen del texto de las cartas, que ya sale de la base
///    de Arena (CartasLocales.cs): «una produce X y otra se dispara con X». Son
///    las reglas de lib/sinergias.ts de la web, las que no dan falsos avisos.
///    Sin red.
///  · LOS COMBOS se preguntan directamente a Commander Spellbook
///    (backend.commanderspellbook.com/find-my-combos), que es público y no pide
///    clave. Se le mandan los NOMBRES de las cartas de la mesa, nada más. Sus
///    condiciones: pocas peticiones, identificarse y citar y enlazar; por eso
///    se pregunta sólo cuando cambian las cartas, con pausa entre preguntas, y
///    el panel de cada combo enlaza a su página.
///
/// Devuelve los mismos registros que daba la web (RespuestaAmenazas), para que
/// los avisos y los paneles del programa sigan siendo los de siempre.
/// </summary>
internal static class AmenazasLocales
{
    // ── sinergias, del texto ──────────────────────────────────────────────

    /// <summary>Una regla: qué texto «da» y cuál «aprovecha». Con <c>TipoDa</c>, da cualquier carta de ese tipo.</summary>
    private sealed record Regla(string Nombre, string? Produce, string Aprovecha, string? TipoDa = null);

    // El nombre es el de las reglas que el programa ya sabe decir (regla_fichas…).
    // Los textos llegan en inglés y se miran en minúsculas.
    private static readonly Regla[] REGLAS =
    [
        new("fichas", @"create[s]?[^.]{0,40}\bcreature token", @"whenever (another |a |one or more )?(other )?creature[s]?[^.]{0,30}\benters?\b"),
        new("sacrificio", @"create[s]?[^.]{0,40}\bcreature token", @"sacrifice (a|another) creature"),
        new("sacrificio", @"sacrifice (a|another) creature", @"whenever[^.]{0,40}\bdies\b"),
        new("contadores", @"\+1/\+1 counter", @"proliferate"),
        new("vida", @"gain[s]? \d+ life|you gain life|\blifelink\b", @"whenever you gain life"),
        new("artefactos", @"create[s]?[^.]{0,40}\bartifact token|artifact creature token", @"whenever (an|one or more) artifacts?[^.]{0,30}\benters?\b"),
        new("encantamientos", null, @"constellation|whenever an enchantment[^.]{0,30}\benters?\b", TipoDa: "Enchantment"),
        new("tierras", @"search your library for[^.]{0,40}land[^.]{0,40}battlefield|put[^.]{0,30}land[^.]{0,30}onto the battlefield", @"landfall|whenever a land[^.]{0,30}\benters?\b"),
        new("descarte", @"discard[s]? (a|two|that) card", @"madness|whenever you discard"),
    ];

    /// <summary>Una expresión de las reglas, como búsqueda de Scryfall en el texto de las cartas (admite las mismas expresiones regulares).</summary>
    /// <remarks>
    /// Las repeticiones con tope («{0,40}») se mandan sin él («*»): con dos en
    /// la misma expresión Scryfall la ignora («Too much repetition») y devuelve
    /// todas las cartas del formato. El «[^.]» ya las deja dentro de una frase.
    /// </remarks>
    private static string Expresion(string patron) => "o:/" + Regex.Replace(patron, @"\{0,\d+\}", "*").Replace("/", @"\/") + "/";

    /// <summary>
    /// LAS REGLAS EN LAS QUE ENTRA UNA CARTA, cada una con la búsqueda de
    /// Scryfall que encuentra a sus compañeras: si la carta APROVECHA algo, las
    /// que se lo dan (Da = false); si lo DA, las que lo aprovechan (Da = true).
    /// Es la vista del mazo carta a carta (ver MazoLocal.cs): las mismas reglas
    /// que los avisos en partida, para que digan lo mismo.
    /// </summary>
    internal static List<(string Regla, bool Da, string Consulta)> ParaCarta(CartaArena carta)
    {
        var texto = carta.Texto.ToLowerInvariant();
        var salida = new List<(string Regla, bool Da, string Consulta)>();
        foreach (var r in REGLAS)
        {
            var aprovecha = Regex.IsMatch(texto, r.Aprovecha);
            var da = r.TipoDa is not null ? Regex.IsMatch(carta.Tipo, $@"\b{r.TipoDa}\b") : Regex.IsMatch(texto, r.Produce!);
            if (aprovecha && !salida.Any(s => s.Regla == r.Nombre && !s.Da))
                salida.Add((r.Nombre, false, r.TipoDa is not null ? "t:" + r.TipoDa.ToLowerInvariant() : Expresion(r.Produce!)));
            else if (da && !aprovecha && !salida.Any(s => s.Regla == r.Nombre && s.Da))
                salida.Add((r.Nombre, true, Expresion(r.Aprovecha)));
        }
        return salida.Take(4).ToList();
    }

    /// <summary>
    /// LAS SINERGIAS DENTRO DE UN MAZO: por cada carta, con cuáles de las otras
    /// se alimenta y por qué regla. Es lo que la ventana del programa marca en
    /// azul al pulsar una carta. Las mismas reglas que los avisos en partida;
    /// las tierras no cuentan (una tierra «da» demasiadas cosas por casualidad).
    /// </summary>
    internal static Dictionary<string, List<(string Regla, string Con)>> DelMazo(IEnumerable<CartaArena> cartas)
    {
        var salida = new Dictionary<string, List<(string Regla, string Con)>>(StringComparer.OrdinalIgnoreCase);
        var lista = cartas.Where(d => !d.Tierra).GroupBy(d => d.Nombre, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Carta: g.First(), Texto: g.First().Texto.ToLowerInvariant())).ToList();
        void Apuntar(string de, string regla, string con)
        {
            if (!salida.TryGetValue(de, out var suyas)) salida[de] = suyas = [];
            if (!suyas.Any(s => s.Regla == regla && s.Con == con)) suyas.Add((regla, con));
        }
        foreach (var r in REGLAS)
        {
            var aprovechan = lista.Where(c => Regex.IsMatch(c.Texto, r.Aprovecha)).ToList();
            if (aprovechan.Count == 0) continue;
            var dan = lista.Where(c => r.TipoDa is not null ? Regex.IsMatch(c.Carta.Tipo, $@"\b{r.TipoDa}\b") : Regex.IsMatch(c.Texto, r.Produce!)).ToList();
            foreach (var a in aprovechan)
                foreach (var d in dan)
                {
                    if (string.Equals(a.Carta.Nombre, d.Carta.Nombre, StringComparison.OrdinalIgnoreCase)) continue;
                    Apuntar(a.Carta.Nombre, r.Nombre, d.Carta.Nombre);
                    Apuntar(d.Carta.Nombre, r.Nombre, a.Carta.Nombre);
                }
        }
        return salida;
    }

    /// <summary>Taller: todas las búsquedas que pueden salir de las reglas, para comprobar que Scryfall las entiende.</summary>
    internal static IEnumerable<(string Regla, string Lado, string Consulta)> TodasLasConsultas()
    {
        foreach (var r in REGLAS)
        {
            yield return (r.Nombre, "da", r.TipoDa is not null ? "t:" + r.TipoDa.ToLowerInvariant() : Expresion(r.Produce!));
            yield return (r.Nombre, "aprovecha", Expresion(r.Aprovecha));
        }
    }

    private static string ImagenPorNombre(string nombre) =>
        "https://api.scryfall.com/cards/named?format=image&version=normal&exact=" + Uri.EscapeDataString(nombre.Split(" // ")[0]);
    private static string PaginaPorNombre(string nombre) =>
        "https://scryfall.com/search?q=" + Uri.EscapeDataString("!\"" + nombre.Split(" // ")[0] + "\"");

    /// <summary>
    /// Las sinergias entre las cartas que el rival ha enseñado: por cada regla,
    /// las que dan y las que aprovechan, si hay al menos una de cada y son cartas
    /// distintas. Con su explicación ya puesta (texto fijo del programa).
    /// </summary>
    internal static SinergiaRivalPuente[] Sinergias(int[] mesa, int[] vistas)
    {
        var enMesa = mesa.ToHashSet();
        var datos = CartasLocales.De(mesa.Concat(vistas));
        // Una vez por nombre, sin tierras ni fichas: una tierra «da» demasiadas cosas por casualidad.
        var cartas = datos.Values.Where(d => !d.Tierra && !d.Nombre.EndsWith(" token", StringComparison.Ordinal))
            .GroupBy(d => d.Nombre).Select(g => (Carta: g.First(), EnMesa: g.Any(d => enMesa.Contains(d.Arena)), Texto: g.First().Texto.ToLowerInvariant())).ToList();
        var salida = new List<SinergiaRivalPuente>();
        foreach (var r in REGLAS)
        {
            if (salida.Any(s => s.Regla == r.Nombre)) continue;
            var aprovechan = cartas.Where(c => Regex.IsMatch(c.Texto, r.Aprovecha)).ToList();
            if (aprovechan.Count == 0) continue;
            var dan = cartas.Where(c => !aprovechan.Any(a => a.Carta.Nombre == c.Carta.Nombre)
                && (r.TipoDa is not null ? Regex.IsMatch(c.Carta.Tipo, $@"\b{r.TipoDa}\b") : Regex.IsMatch(c.Texto, r.Produce!))).ToList();
            // Dos que aprovechan lo mismo y además lo producen también se alimentan.
            if (dan.Count == 0 && r.TipoDa is null) dan = aprovechan.Where(c => Regex.IsMatch(c.Texto, r.Produce!)).Take(1).ToList();
            if (dan.Count == 0) continue;
            var lista = dan.Take(4).Select(c => new CartaSinergiaRival(c.Carta.Nombre, ImagenPorNombre(c.Carta.Nombre), null, PaginaPorNombre(c.Carta.Nombre), "da", c.EnMesa))
                .Concat(aprovechan.Where(a => !dan.Any(d => d.Carta.Nombre == a.Carta.Nombre)).Take(4)
                    .Select(c => new CartaSinergiaRival(c.Carta.Nombre, ImagenPorNombre(c.Carta.Nombre), null, PaginaPorNombre(c.Carta.Nombre), "aprovecha", c.EnMesa)))
                .ToArray();
            if (lista.Length < 2 || !lista.Any(c => c.Papel == "aprovecha")) continue;
            salida.Add(new SinergiaRivalPuente(r.Nombre, lista, Textos.T("sin_porque_" + r.Nombre)));
        }
        return salida.ToArray();
    }

    // ── combos, de Commander Spellbook ────────────────────────────────────

    private static readonly HttpClient http = CrearCliente();
    private static HttpClient CrearCliente()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        // Se identifica, como piden sus condiciones.
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaCompanion/{Program.VersionPublica} (+https://mtgcorner.com)");
        return c;
    }

    private static readonly SemaphoreSlim turno = new(1, 1);
    private static DateTime ultimaPregunta = DateTime.MinValue;
    private static readonly Dictionary<string, (AmenazaPuente[] Listos, AmenazaPuente[] Casi)> respuestas = new();
    /// <summary>Los pasos de cada combo, en inglés, por si la IA de la persona lo resume (ver <see cref="Resumen"/>).</summary>
    private static readonly Dictionary<string, string> pasos = new();

    private static readonly Dictionary<string, string> FORMATOS = new(StringComparer.OrdinalIgnoreCase)
    {
        ["standard"] = "standard", ["alchemy"] = "alchemy", ["brawl"] = "brawl", ["historicbrawl"] = "brawl", ["standardbrawl"] = "standardBrawl",
        ["explorer"] = "pioneer", ["pioneer"] = "pioneer", ["modern"] = "modern", ["legacy"] = "legacy", ["vintage"] = "vintage", ["commander"] = "commander",
    };

    /// <summary>
    /// Los combos que se montan con estas cartas (<c>Listos</c>) y a los que les
    /// falta una (<c>Casi</c>). Con <paramref name="propio"/>, de los «casi» sólo
    /// quedan aquellos cuya carta que falta está en <paramref name="mazo"/>. Vacío
    /// si no hay nada o Commander Spellbook no contesta.
    /// </summary>
    internal static async Task<(AmenazaPuente[] Listos, AmenazaPuente[] Casi)> Combos(int[] cartas, int[] mazo, bool propio, string? formato, CancellationToken ct)
    {
        (AmenazaPuente[], AmenazaPuente[]) nada = ([], []);
        var datos = CartasLocales.De(cartas.Concat(mazo));
        static bool Cuenta(CartaArena d) => !d.Tipo.StartsWith("Basic Land", StringComparison.Ordinal) && !d.Nombre.EndsWith(" token", StringComparison.Ordinal);
        var nombres = cartas.Where(datos.ContainsKey).Select(g => datos[g]).Where(Cuenta).Select(d => d.Nombre).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
        if (nombres.Length < 2) return nada;
        var delMazo = mazo.Where(datos.ContainsKey).Select(g => datos[g].Nombre).ToHashSet();
        var legal = FORMATOS.GetValueOrDefault(formato ?? "");
        var clave = $"{(propio ? "mio" : "rival")}|{legal}|{string.Join("|", nombres)}";
        lock (respuestas) if (respuestas.TryGetValue(clave, out var ya)) return ya;

        await turno.WaitAsync(ct);
        try
        {
            lock (respuestas) if (respuestas.TryGetValue(clave, out var ya)) return ya;
            // Pocas peticiones: al menos seis segundos entre una y otra.
            var espera = ultimaPregunta.AddSeconds(6) - DateTime.UtcNow;
            if (espera > TimeSpan.Zero) await Task.Delay(espera, ct);
            ultimaPregunta = DateTime.UtcNow;
            var cuerpo = JsonSerializer.Serialize(new { commanders = Array.Empty<object>(), main = nombres.Take(120).Select(n => new { card = n, quantity = 1 }) });
            using var r = await http.PostAsync("https://backend.commanderspellbook.com/find-my-combos", new StringContent(cuerpo, Encoding.UTF8, "application/json"), ct);
            if (!r.IsSuccessStatusCode) return nada;
            var resultados = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))?["results"];
            var tengo = nombres.ToHashSet(StringComparer.OrdinalIgnoreCase);

            AmenazaPuente? Pinta(JsonNode? v, bool completo)
            {
                if (v?["id"]?.ToString() is not { Length: > 0 } id) return null;
                if (legal is not null && v["legalities"]?[legal]?.GetValue<bool>() != true) return null;
                var usa = (v["uses"] as JsonArray ?? []).Select(u => u?["card"]).Where(c => c?["name"] is not null).ToList();
                if (usa.Count == 0) return null;
                var piezas = usa.Select(c =>
                {
                    var nombre = c!["name"]!.GetValue<string>();
                    var imagen = (c["imageUriFrontNormal"] ?? c["imageUriFrontLarge"] ?? c["imageUriFrontSmall"])?.GetValue<string>();
                    return new PiezaAmenaza(nombre, imagen, null, PaginaPorNombre(nombre), tengo.Contains(nombre) || tengo.Contains(nombre.Split(" // ")[0]));
                }).ToArray();
                var faltan = piezas.Where(p => !p.EnMesa).ToArray();
                // Listo: todas están. Casi: falta exactamente una carta con nombre (y, si es mío, que esté en el mazo).
                if (completo ? faltan.Length != 0 : faltan.Length != 1) return null;
                if (!completo && (v["requires"] as JsonArray)?.Count > 0) return null;
                if (!completo && propio && !delMazo.Contains(faltan[0].Nombre!) && !delMazo.Contains(faltan[0].Nombre!.Split(" // ")[0])) return null;
                var hace = string.Join(" · ", (v["produces"] as JsonArray ?? []).Select(p => p?["feature"]?["name"]?.ToString()).Where(n => n is { Length: > 0 }).Take(3));
                if (v["description"]?.ToString() is { Length: > 0 } descripcion) lock (pasos) pasos[id] = descripcion;
                return new AmenazaPuente(id, hace, $"https://commanderspellbook.com/combo/{Uri.EscapeDataString(id)}/", piezas);
            }
            static double Fama(JsonNode? v) => v?["popularity"] is JsonValue p && p.TryGetValue<double>(out var n) ? n : 0;

            var listos = (resultados?["included"] as JsonArray ?? []).OrderByDescending(Fama).Select(v => Pinta(v, true)).Where(a => a is not null).Select(a => a!).Take(4).ToArray();
            var casi = (resultados?["almostIncluded"] as JsonArray ?? []).OrderByDescending(Fama).Select(v => Pinta(v, false)).Where(a => a is not null).Select(a => a!).Take(4).ToArray();
            var respuesta = (listos, casi);
            lock (respuestas) { if (respuestas.Count > 60) respuestas.Clear(); respuestas[clave] = respuesta; }
            return respuesta;
        }
        catch (OperationCanceledException) { throw; }
        catch { return nada; }
        finally { turno.Release(); }
    }

    /// <summary>
    /// Qué hace un combo, en una frase y en el idioma de la persona, escrito por
    /// SU IA con los pasos que da Commander Spellbook. null si no hay IA, no se
    /// conocen los pasos o falla: el aviso ya ha salido sin la frase.
    /// </summary>
    internal static async Task<string?> Resumen(AmenazaPuente combo, bool propio, string idioma, CancellationToken ct)
    {
        string? descripcion;
        lock (pasos) pasos.TryGetValue(combo.Id ?? "", out descripcion);
        if (descripcion is null || Ia.Actual is null) return null;
        var pregunta = string.Join("\n",
            $"In ONE sentence of at most 170 characters, in {idioma}, tell a Magic: The Gathering player {(propio ? "how to carry out this combo they have" : "what this combo of their opponent does and the simplest way to stop it")}.",
            $"Cards: {string.Join(" + ", (combo.Piezas ?? []).Select(p => p.Nombre))}.",
            $"Result: {combo.Resultado}.",
            $"Steps: {(descripcion.Length > 700 ? descripcion[..700] : descripcion)}",
            "Write card names exactly as above, never translated. Answer with the sentence only, no preamble and no quotes.");
        try
        {
            var frase = (await Ia.Preguntar(pregunta, 500, ct)).Trim().Trim('"').Split('\n')[0].Trim();
            return frase.Length is > 0 and <= 260 ? frase : frase.Length > 260 ? frase[..260] : null;
        }
        catch { return null; }
    }
}
