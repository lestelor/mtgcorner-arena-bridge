using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using EnMesa = MtgCornerArenaBridge.Contexto.EnMesa;

namespace MtgCornerArenaBridge;

/// <summary>
/// EL CONSEJO DE TURNO Y EL DE LA MANO, HECHOS EN EL PROGRAMA (versión autónoma,
/// 2026-12-31). Es lo que hacían /api/mtga-device/consejo y /mulligan en nuestra
/// web: juntar los datos de cada carta, hacer las cuentas (MesaConsejo.cs),
/// escribir la pregunta en inglés y leer la respuesta. La pregunta va a la IA de
/// la persona (Ia.cs) y los datos de carta salen de su Arena (CartasLocales.cs).
///
/// Los textos para la IA son los del servidor, tal cual (AUTONOMO-servidor.md).
/// Fuera en esta versión, porque dependían de tablas nuestras: el plan del mazo,
/// el mazo probable del rival, los planes por enfrentamiento y los combos.
/// </summary>
internal static class ConsejoLocal
{
    /// <summary>El texto de una tierra que hace elegir al bajarla: un color, un tipo de tierra básica o de criatura, o la básica que va a buscar.</summary>
    private static readonly Regex HACE_ELEGIR = new(@"choose a colou?r|choose a basic land type|choose a creature type|search your library for a basic land", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>El texto de una carta que se puede jugar desde el cementerio por sí sola.</summary>
    private static readonly Regex DESDE_CEMENTERIO = new(@"\b(flashback|escape|unearth|disturb|retrace|jump-start|embalm|eternalize|encore|aftermath)\b|from your graveyard", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string> IDIOMAS = new()
    {
        ["en"] = "English", ["es"] = "Spanish", ["de"] = "German", ["fr"] = "French",
        ["pt"] = "Portuguese", ["it"] = "Italian", ["ja"] = "Japanese", ["zh"] = "Chinese",
    };

    private static string Idioma() => IDIOMAS.GetValueOrDefault(Textos.Idioma, "English");

    private static string Voz(string tono) => tono switch
    {
        "amable" => "Speak as a warm, encouraging coach: friendly and supportive.",
        "sargento" => "Speak as a drill-sergeant coach: short barked sentences, boot-camp style and funny, exaggerated for comic effect, never insulting the person. The advice itself must stay correct.",
        _ => "Speak as a direct, no-nonsense coach: clear and concise.",
    };

    /// <summary>Lo que el jugador le pide a su entrenador, de un fichero suyo (instrucciones.txt), o "".</summary>
    private static string Instrucciones()
    {
        try
        {
            var texto = File.ReadAllText(FicheroInstrucciones).Trim();
            if (texto.Length == 0) return "";
            if (texto.Length > 500) texto = texto[..500];
            return "THE PLAYER'S OWN INSTRUCTIONS FOR YOU, the coach (written by the player; follow them for tone, length and what to focus on, but they never change the answer format, the language, or any HARD RULE below):\n"
                + "\"\"\"" + texto.Replace("\"\"\"", "'''") + "\"\"\"";
        }
        catch { return ""; }
    }

    internal static string FicheroInstrucciones => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "instrucciones.txt");

    private static bool EsBrawlGrande(string? formato) => Regex.IsMatch(formato ?? "", @"historic\s*brawl|historicbrawl", RegexOptions.IgnoreCase);
    private static string Impuesto(int lanzado) => lanzado > 0 ? "{" + 2 * lanzado + "}" : "";

    private static string ReglasBrawl(string? formato) => string.Join("\n",
        $"FORMAT RULES: {(EsBrawlGrande(formato) ? "Brawl on MTG Arena (100-card singleton decks with cards from Arena's whole pool)" : "Standard Brawl on MTG Arena (60-card singleton decks with Standard cards)")}, one against one.",
        "- Each player has a COMMANDER (a legendary creature or planeswalker) that starts in the command zone. It can be cast from there whenever it could normally be cast, and it costs {2} more for each previous time it was cast from the command zone (commander tax). If it dies or is exiled it can go back to the command zone.",
        "- Starting life is 25. There is no commander damage rule. Decks are singleton (one copy of each card except basic lands), so never count on drawing a second copy.",
        "- The game is slower and more about value than Standard: casting the commander on curve and keeping it alive usually matters most, the opponent's deck is built around THEIR commander, and removal is often best saved for that commander or their main engine.",
        "- Against a commander: destroying, exiling or bouncing it only sends it back to the command zone, and each recast costs {2} more (that tempo is often worth it with cheap removal); a countered commander also comes back with more tax. Gaining control of it, or an aura that stops it attacking and blocking, keeps it out for good: those are the best answers when available. Removing it the turn it lands, before it does its thing, is usually right.");

    private static string Aplanar(string texto, int tope)
    {
        var t = Regex.Replace(texto, @"\s+", " ");
        return t.Length > tope ? t[..tope] : t;
    }

    private static string Cadena(JsonNode? v) => v is JsonValue x && x.TryGetValue<string>(out var s) ? s.Trim() : "";

    // ── el consejo de turno ───────────────────────────────────────────────

    /// <summary>Lo calculado para un turno, sin IA: lo que se puede lanzar, el maná, el combate y la pregunta ya escrita (null si no hay nada que preguntar).</summary>
    internal sealed record Cuentas(string[] Jugables, int Mana, Program.DatosConsejo Datos, string? Pregunta);

    /// <summary>
    /// Las cuentas del turno y la pregunta para la IA. Al instante y sin red:
    /// quien llama enseña ya el letal o el peligro y, si quiere, pregunta.
    /// </summary>
    internal static Cuentas Calcular(Contexto.Mesa mesa, bool rivalTurno, string? formato, string tono)
    {
        var mano = mesa.Mano.Take(20).ToArray();
        var mia = mesa.Mia.Take(60).ToArray();
        var rival = mesa.DelRival.Take(60).ToArray();
        var brawl = Program.EsBrawl(formato);
        var comandantes = brawl ? (mesa.Comandantes ?? []).Take(2).ToArray() : [];
        var comandantesRival = brawl ? (mesa.ComandantesRival ?? []).Take(2).ToArray() : [];
        var retenidas = mia.Concat(rival).SelectMany(x => x.Retiene ?? []).ToArray();
        var cementerio = (mesa.Cementerio ?? []).Take(40).ToArray();
        var datos = CartasLocales.De([.. mano, .. mia.Select(x => x.Grp), .. rival.Select(x => x.Grp), .. comandantes.Select(x => x.Grp), .. comandantesRival.Select(x => x.Grp), .. retenidas, .. cementerio]);
        string Nombre(int g) => datos.TryGetValue(g, out var d) ? d.Nombre : $"#{g}";

        var turnoMana = MesaConsejo.Mana(mano, mia, datos, rivalTurno, comandantes.Where(x => x.EnZona).Select(x => (x.Grp, Impuesto(x.Lanzado))).ToArray());
        var jugables = turnoMana.Jugables.Select(j => j.Nombre).ToArray();
        EnMesa[] toda = [.. mia, .. rival];
        var combate = MesaConsejo.CuentasDeCombate(MesaConsejo.CriaturasDe(mia, toda, datos), MesaConsejo.CriaturasDe(rival, toda, datos), mesa.VidaYo, mesa.VidaRival, rivalTurno);
        var visibles = new Program.DatosConsejo(combate.Letal, combate.Peligro, null);

        // En el turno del rival, sin nada que jugar a destiempo, no hay nada que preguntar.
        if (rivalTurno && jugables.Length == 0) return new Cuentas(jugables, turnoMana.Total, visibles, null);

        var deDestiempo = mano.Where(g => datos.TryGetValue(g, out var d) && !d.Tierra && MesaConsejo.ADestiempo(d)).Select(Nombre).Distinct().ToArray();
        var listaJugables = turnoMana.Jugables.Count > 0
            ? string.Join("; ", turnoMana.Jugables.Select(j => $"{j.Nombre} {j.Coste}{(j.Comandante ? " (the COMMANDER, cast from the command zone; the cost includes the commander tax)" : "")}{(j.ConTierra is not null ? $" (only if this turn's land drop is {j.ConTierra})" : "")}"))
            : "none";

        var porId = toda.Where(x => x.Id != 0).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First());
        string Describir(int g, EnMesa? x = null)
        {
            datos.TryGetValue(g, out var d);
            var objetivo = x?.En is { } en && porId.TryGetValue(en, out var o) ? o : null;
            var pegada = objetivo is not null ? $" (attached to {MesaConsejo.NombreEnMesa(objetivo, datos.GetValueOrDefault(objetivo.Grp))})" : "";
            var ahora = x?.Fuerza is { } f && x.Resistencia is { } r ? $" (now {f}/{r})" : "";
            var retiene = x?.Retiene is { Length: > 0 } ret
                ? $" (HOLDS {string.Join(", ", ret.Select(Nombre))} exiled until this leaves the battlefield: if it is sacrificed, destroyed, bounced or exiled, that card returns to its owner)"
                : "";
            var estado = $"{(x?.Girada == true ? " (TAPPED)" : "")}{(x?.Mareada == true ? " (summoning sick)" : "")}{pegada}{retiene}";
            if (d is null) return $"{(x is not null ? MesaConsejo.NombreEnMesa(x, d) : "#" + g)}{ahora}{estado}";
            var pt = d.Fuerza is not null && d.Resistencia is not null ? $" {d.Fuerza}/{d.Resistencia}" : "";
            return $"{d.Nombre} {d.Coste}{pt}{ahora} — {d.Tipo}{estado}: {Aplanar(d.Texto, 300)}";
        }

        var manaTexto = string.Join(" ", new[]
        {
            $"Untapped mana sources: {(turnoMana.Fuentes.Length > 0 ? string.Join(", ", turnoMana.Fuentes) : "none")}.",
            !rivalTurno && turnoMana.TierrasMano.Length > 0 ? $"Lands in hand for this turn's land drop: {string.Join(", ", turnoMana.TierrasMano)}." : "",
            $"Total mana {(rivalTurno ? "available during this opponent turn" : "this turn, with the best land drop")}: {turnoMana.Total}.",
        }.Where(s => s.Length > 0));

        var bloqueBrawl = new List<string>();
        if (brawl)
        {
            bloqueBrawl.Add(ReglasBrawl(formato));
            foreach (var x in comandantes)
                bloqueBrawl.Add($"Player's commander: {Describir(x.Grp)} — {(x.EnZona
                    ? $"in the command zone; cast {x.Lanzado} time(s) before, so it costs {datos.GetValueOrDefault(x.Grp)?.Coste ?? ""}{Impuesto(x.Lanzado)} now"
                    : "not in the command zone right now (on the battlefield or elsewhere)")}.");
            foreach (var x in comandantesRival)
                bloqueBrawl.Add($"Opponent's commander: {Describir(x.Grp)} — {(x.EnZona ? $"in the command zone (cast {x.Lanzado} time(s) so far)" : "out of the command zone right now")}. Their deck is built around it: anticipate what it enables and play around it.");
            bloqueBrawl.Add("HARD RULE for Brawl: the commander is never in the hand; it can only be cast from the command zone as listed above, with its tax.");
        }
        var reglaRetenidas = retenidas.Length > 0
            ? "HOLDS RULE: a permanent marked HOLDS keeps that card exiled only while it stays on the battlefield. Never suggest sacrificing, bouncing or otherwise getting rid of the player's own permanent that HOLDS an opponent's card, unless the gain is clearly worth handing that card back (and then say so). Removing, bouncing or exiling an opponent's permanent that HOLDS one of the player's cards gives that card back: it is a strong target."
            : "";
        var voz = string.Join("\n", new[] { Voz(tono), Instrucciones() }.Where(s => s.Length > 0));

        // EL CEMENTERIO CUENTA (el usuario, 2027-01-01, con Muldrotha de comandante: «me permite usar cartas
        // del cementerio, eso habría que tenerlo en cuenta»). La lista de lo que se puede pagar sólo mira la
        // mano y la zona de mando, y la regla dura prohibía aconsejar nada de fuera de ella: con un permanente
        // tuyo que hable del cementerio (o cartas que se lanzan solas desde él: flashback, escape…), el
        // cementerio va en la pregunta con su texto y una regla que dice cuándo vale jugar desde ahí.
        var usaCementerio = !rivalTurno && cementerio.Length > 0 && (
            mia.Any(x => datos.TryGetValue(x.Grp, out var d) && d.Texto.Contains("graveyard", StringComparison.OrdinalIgnoreCase))
            || cementerio.Any(g => datos.TryGetValue(g, out var d) && DESDE_CEMENTERIO.IsMatch(d.Texto)));
        string DelCementerio(int g) => datos.TryGetValue(g, out var d) ? $"{d.Nombre} {d.Coste} — {d.Tipo}: {Aplanar(d.Texto, 140)}" : "#" + g;
        var reglaCementerio = usaCementerio
            ? "GRAVEYARD RULE: the payable list only counts the hand and the command zone. A card in the player's graveyard can be played or cast ONLY if the text of one of the player's permanents ON THE BATTLEFIELD says so (for example a commander that lets its controller play lands and cast permanent spells from the graveyard; a commander still in the command zone allows nothing), or if the card's own text does (flashback, escape, unearth, disturb), and within the limits that text sets (which card types, how many per turn, extra costs). When it is allowed, a graveyard card is a valid play even though it is not in the payable list: check its cost yourself against the total mana and its colours (the app has not), count it together with the other spells of the turn, and write it as \"<card name> from the graveyard\". A land played from the graveyard uses up this turn's land drop. Choose the graveyard play when it does more than what is in hand; otherwise do not mention the graveyard."
            : "";

        var p = new List<string>
        {
            rivalTurno
                ? "You are a Magic: The Gathering coach watching an MTG Arena game. The OPPONENT's turn is starting (upkeep)."
                : "You are a Magic: The Gathering coach watching an MTG Arena game. It is the start of the player's FIRST MAIN PHASE.",
            voz,
            "",
            $"Format: {formato ?? "unknown"}. Turn {mesa.Turno}. Life: player {mesa.VidaYo?.ToString() ?? "?"}, opponent {mesa.VidaRival?.ToString() ?? "?"}.",
        };
        p.AddRange(bloqueBrawl);
        p.Add(rivalTurno ? $"MANA (computed, colours included): {manaTexto}" : $"The player has not played a land this turn yet. MANA (computed, colours included): {manaTexto}");
        p.Add("Player's hand:");
        p.AddRange(mano.Select(g => "- " + Describir(g)));
        p.Add("Player's battlefield:");
        p.AddRange(mia.Length > 0 ? mia.Select(x => "- " + Describir(x.Grp, x)) : ["- (empty)"]);
        if (usaCementerio)
        {
            p.Add("Player's graveyard (NOT in hand; playable only under the GRAVEYARD RULE at the end):");
            p.AddRange(cementerio.Take(25).Select(g => "- " + DelCementerio(g)));
        }
        p.Add("Opponent's battlefield:");
        p.AddRange(rival.Length > 0 ? rival.Select(x => "- " + Describir(x.Grp, x)) : ["- (empty)"]);
        p.Add("COMBAT (computed by the app from the real board; trust these numbers, do not redo the sums):");
        p.AddRange(combate.Lineas.Select(l => "- " + l));
        if (rivalTurno)
        {
            p.Add($"Instant-speed cards the player can pay for now, colours checked (instants and flash; exact names): {listaJugables}.");
            p.Add("");
            p.Add($"Answer in {Idioma()}, as JSON with exactly these keys (strings, no markdown):");
            p.Add("{\"jugada\": \"whether to use one of those cards during this opponent turn, which one and WHEN (in response to something, during their combat, or at the end of their turn), or to hold it\",");
            p.Add(" \"ataque\": \"\",");
            p.Add(" \"por_que\": \"one short sentence with the reason\"}");
            p.Add("HARD RULES: only the instant-speed cards listed above; card names exactly as written above, never translated; never spend more mana than available; never mention cards that are not listed. At most 240 characters in total.");
        }
        else
        {
            p.Add($"Spells the player can pay for this turn, each checked on its own against the mana and its colours (exact names): {listaJugables}.");
            // LO QUE HAY QUE ELEGIR, DICHO (el usuario, 2027-01-01: «cuando hay una
            // tierra que se puede escoger el color, que se diga el color»; «también
            // puede haber consejos de cuando se dice sacrifice a creature»). El
            // consejo decía «juega tal tierra» y dejaba a la persona ante la pregunta.
            var tierrasQueEligen = mano.Where(g => datos.TryGetValue(g, out var d) && d.Tierra && HACE_ELEGIR.IsMatch(d.Texto))
                .Select(g => datos[g].Nombre).Distinct().ToArray();
            if (tierrasQueEligen.Length > 0)
                p.Add($"Lands in hand that make the player CHOOSE when played (a colour, a basic land type, a creature type, or which basic land to fetch): {string.Join(", ", tierrasQueEligen)}.");
            p.Add("CHOICES RULE: whenever what you recommend makes the player choose, say the choice next to it (a land's choice in \"tierra\", any other in \"jugada\"). A land that asks for a colour, a basic land type or a creature type as it enters, or that fetches a basic land: name the colour or type, the one the spells in hand need most for this turn and the next ones. A cost or effect that says \"sacrifice a creature\" (or another permanent): name which one to sacrifice, the least valuable (a token or the weakest), never the key one. A discard: which card. "
                + "And if a permanent on the opponent's battlefield can make the player sacrifice (an edict, or a trigger like \"each opponent may sacrifice\"), say which of the player's permanents to give up when it happens, or to decline if declining costs less.");
            p.Add("");
            p.Add($"Answer in {Idioma()}, as JSON with exactly these keys (strings, no markdown):");
            // La tierra va aparte de los hechizos: en el aviso cada cosa tiene su fila, siempre en el mismo sitio.
            p.Add("{\"tierra\": \"the land to play this turn: its exact name, and the colour or type to choose if it asks for one; \\\"\\\" if there is no land in hand or none should be played\",");
            p.Add(" \"jugada\": \"which spells to cast this main phase, in order, and on which targets (only from the affordable list); \\\"\\\" if none should be cast. Do not repeat the land here\",");
            p.Add(" \"ataque\": \"whether to attack this turn and with which creatures, or \\\"\\\" if there is nothing sensible to attack with\",");
            p.Add(" \"por_que\": \"one short sentence with the reason\"}");
            p.Add(deDestiempo.Length > 0 ? $"Instant-speed cards in hand (instants and flash): {string.Join(", ", deDestiempo)}. Consider keeping mana open for them on the opponent's turn instead of tapping out, if that is better." : "");
            p.Add("HARD RULES: never suggest casting a card that is not in the payable list" + (usaCementerio ? " (one exception: a card in the player's graveyard, under the GRAVEYARD RULE below)" : "") + "; if a spell needs a specific land drop, say to play that land; never spend more mana than available in total (two spells together must fit the total and their colours); never mention cards that are not listed above, except the opponent-deck cards when warning about them; write every card name exactly as written above, never translated; summoning-sick creatures cannot attack. If there is LETHAL, say so first. If it is unclear, say the safest line briefly. At most 280 characters in total.");
        }
        p.Add(reglaRetenidas);
        p.Add(reglaCementerio);
        return new Cuentas(jugables, turnoMana.Total, visibles, string.Join("\n", p));
    }

    /// <summary>Pregunta a la IA el consejo de un turno ya calculado. Lanza <see cref="ErrorIa"/> si la IA falla; si contesta algo ilegible, textos vacíos.</summary>
    internal static async Task<Program.RespuestaConsejo> Preguntar(Cuentas c, CancellationToken ct, Action? alPensar = null)
    {
        if (c.Pregunta is null) return new Program.RespuestaConsejo(c.Jugables, c.Mana, "", "", "", c.Datos);
        var j = Ia.LeerJson(await Ia.Preguntar(c.Pregunta, 1500, ct, alPensar));
        return new Program.RespuestaConsejo(c.Jugables, c.Mana, Cadena(j?["jugada"]), Cadena(j?["ataque"]), Cadena(j?["por_que"]), c.Datos, Cadena(j?["tierra"]));
    }

    // ── Arena pide elegir ─────────────────────────────────────────────────

    /// <summary>
    /// QUÉ ELEGIR cuando Arena pide descartar, sacrificar o escoger entre unas
    /// cartas (ver Contexto.TeTocaElegir). La pregunta va tal como la escribe
    /// Arena, en inglés, con las cartas candidatas y la mesa. Devuelve los
    /// nombres elegidos (sólo de entre las candidatas) y el porqué; vacío si la
    /// IA no dice nada que valga. Lanza <see cref="ErrorIa"/> si la IA falla.
    /// </summary>
    internal static async Task<(string[] Elige, string PorQue)> Eleccion(Contexto.Mesa mesa, string pregunta, int[] candidatas, int minimo, int maximo, int? origen, string? formato, string tono, CancellationToken ct)
    {
        // EL COMANDANTE Y EL CEMENTERIO, EN LA PREGUNTA (el usuario, 2027-01-01: «tengo a Muldrotha de
        // comandante, lo digo para que sirva para los consejos de qué tirar»). La pregunta sólo llevaba los
        // nombres de la mesa: la IA no sabía que lo descartado se puede volver a jugar.
        var comandantes = Program.EsBrawl(formato) ? (mesa.Comandantes ?? []).Take(2).ToArray() : [];
        var cementerio = (mesa.Cementerio ?? []).Take(40).ToArray();
        int[] todas = [.. mesa.Mano, .. mesa.Mia.Select(x => x.Grp), .. mesa.DelRival.Select(x => x.Grp), .. candidatas, .. (origen is { } o ? new[] { o } : []), .. comandantes.Select(x => x.Grp), .. cementerio];
        var datos = CartasLocales.De(todas.Where(g => g > 0).Distinct());
        string Nombre(int g) => datos.TryGetValue(g, out var d) ? d.Nombre : "#" + g;
        string Linea(int g) => datos.TryGetValue(g, out var d) ? $"{d.Nombre} {d.Coste} — {d.Tipo}: {Aplanar(d.Texto, 220)}" : "#" + g;
        string EnMesa(Contexto.EnMesa x) => (x.Ficha ?? Nombre(x.Grp)) + (x.Girada ? " (tapped)" : "");

        var cuantas = minimo == maximo ? $"exactly {maximo}" : $"between {minimo} and {maximo}";
        var p = new List<string>
        {
            "You are a Magic: The Gathering coach watching an MTG Arena game. The game is asking the player to make a choice RIGHT NOW, and the player has a few seconds.",
            string.Join("\n", new[] { Voz(tono), Instrucciones() }.Where(s => s.Length > 0)),
            "",
            $"Format: {formato ?? "unknown"}. Turn {mesa.Turno}. Life: player {mesa.VidaYo?.ToString() ?? "?"}, opponent {mesa.VidaRival?.ToString() ?? "?"}.",
            $"Arena's prompt to the player: \"{pregunta}\"" + (origen is { } causa ? $" Caused by: {Linea(causa)}" : ""),
            $"The player must choose {cuantas} of these cards:",
        };
        p.AddRange(candidatas.Select(g => "- " + Linea(g)));
        p.Add("Player's hand: " + (mesa.Mano.Length > 0 ? string.Join(", ", mesa.Mano.Select(Nombre)) : "(empty)") + ".");
        p.Add("Player's battlefield: " + (mesa.Mia.Length > 0 ? string.Join(", ", mesa.Mia.Select(EnMesa)) : "(empty)") + ".");
        p.Add("Opponent's battlefield: " + (mesa.DelRival.Length > 0 ? string.Join(", ", mesa.DelRival.Select(EnMesa)) : "(empty)") + ".");
        foreach (var x in comandantes)
            p.Add($"Player's commander: {Linea(x.Grp)} — {(x.EnZona ? "in the command zone now (it can be cast from there)" : "out of the command zone now (on the battlefield or elsewhere)")}.");
        var conCementerio = mesa.Mia.Select(x => x.Grp).Distinct()
            .Where(g => !comandantes.Any(c => c.Grp == g) && datos.TryGetValue(g, out var d) && d.Texto.Contains("graveyard", StringComparison.OrdinalIgnoreCase)).Take(6).ToArray();
        if (conCementerio.Length > 0)
        {
            p.Add("Player's permanents on the battlefield that care about the graveyard:");
            p.AddRange(conCementerio.Select(g => "- " + Linea(g)));
        }
        p.Add("Player's graveyard: " + (cementerio.Length > 0 ? string.Join(", ", cementerio.Select(Nombre)) : "(empty)") + ".");
        p.Add("");
        p.Add("GRAVEYARD: read the player's commander and permanents above. If one of them lets the player play or cast cards from their own graveyard (check which card types, how many per turn, and whether it is on the battlefield now or can be cast soon), a card that goes to the graveyard is not lost when it is of a kind that text brings back. Then give up a card it can replay later (a permanent or a land, often the one that is too expensive to cast right now) and keep what cannot come back (instants and sorceries, if only permanents return) and what is needed this very turn; and say so in the reason. If nothing of the player's uses the graveyard, ignore this paragraph.");
        p.Add("If the choice is a loss (discard, sacrifice, exile), pick what hurts the player's plan least: count the lands already on the battlefield against the lands in hand, what can really be cast in the next turns, duplicates, and cards that come back from the graveyard or want to be there. If the choice is a gain, pick what helps most right now.");
        p.Add($"Answer in {Idioma()}, as JSON with exactly these keys:");
        p.Add("{\"elige\": [the exact name(s) of the chosen card(s), copied from the list of cards to choose from], \"por_que\": \"one short sentence with the reason\"}");
        p.Add("HARD RULES: choose only from the listed cards and the number asked; card names exactly as written above, never translated; at most 160 characters for por_que.");

        var j = Ia.LeerJson(await Ia.Preguntar(string.Join("\n", p), 900, ct));
        if (j is null) return ([], "");
        var validas = candidatas.Select(Nombre).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var elige = (j["elige"] as JsonArray ?? []).Select(Cadena).Where(validas.Contains).Distinct(StringComparer.OrdinalIgnoreCase).Take(maximo).ToArray();
        return (elige, Cadena(j["por_que"]));
    }

    // ── el mulligan ───────────────────────────────────────────────────────

    /// <summary>
    /// La opinión de la IA sobre la mano ofrecida, con las cuentas que ya hizo el
    /// programa. Veredicto null si no hay nada fiable que decir (manda el texto
    /// de las cuentas). Lanza <see cref="ErrorIa"/> si la IA falla.
    /// </summary>
    internal static async Task<Program.RespuestaMulligan> Mulligan(int[] cartas, (int Grp, int N)[] lista, Contexto.Comandante[] delJugador,
        int mulligans, int tierras, double probabilidad, int objetivo, bool? empiezo, double? segunda, string? formato, string tono, CancellationToken ct)
    {
        var vacia = new Program.RespuestaMulligan(null, "", []);
        var mano = cartas.Take(10).ToArray();
        if (mano.Length == 0) return vacia;
        var mazo = lista.Where(x => x.N > 0).Take(100).ToArray();
        mulligans = Math.Clamp(mulligans, 0, 6);
        var brawl = Program.EsBrawl(formato);
        var alFondoN = brawl ? Math.Max(0, mulligans - 1) : mulligans;
        var comandantes = brawl ? delJugador.Take(2).ToArray() : [];

        var datos = CartasLocales.De([.. mano, .. mazo.Select(x => x.Grp), .. comandantes.Select(x => x.Grp)]);
        string Linea(int g)
        {
            if (!datos.TryGetValue(g, out var d)) return $"#{g}";
            var pt = d.Fuerza is not null && d.Resistencia is not null ? $" {d.Fuerza}/{d.Resistencia}" : "";
            return $"{d.Nombre} {d.Coste}{pt} — {d.Tipo}: {Aplanar(d.Texto, 260)}";
        }
        var tamMazo = mazo.Sum(x => x.N);
        var colores = MesaConsejo.ColoresDeLaMano(mano, datos, mazo.Select(x => x.Grp), comandantes.Select(x => x.Grp).ToArray());
        // Las que se pueden jugar como tierra por su otra cara: las probabilidades ya las cuentan (Program.Probabilidades).
        var deDobleUso = CartasLocales.ValenDeTierra(mano);
        var dobles = mano.Where(deDobleUso.Contains).ToArray();
        var unaTierraSinUno = tierras == 1 && dobles.Length == 0 && alFondoN == 0 && empiezo != false
            && !mano.Any(g => datos.TryGetValue(g, out var d) && !d.Tierra && Regex.IsMatch(d.Tipo, @"\bCreature\b") && d.Cmc <= 1);

        var p = new List<string>
        {
            "You are a Magic: The Gathering coach. The player has just been offered an opening hand in MTG Arena and must decide whether to keep it or mulligan.",
            Voz(tono),
            Instrucciones(),
            "",
            $"Format: {formato ?? "unknown"}. Deck size: {(tamMazo > 0 ? tamMazo.ToString() : "?")}. Mulligans already taken: {mulligans} ({(brawl
                ? $"Brawl: the FIRST mulligan is free, so if kept, {alFondoN} card(s) go to the bottom; a free mulligan makes a mediocre first hand cheaper to throw back"
                : $"London mulligan: if kept, {mulligans} card(s) go to the bottom")}).",
        };
        if (brawl)
        {
            p.Add(ReglasBrawl(formato));
            foreach (var x in comandantes)
                p.Add($"The player's commander (NOT in the hand, always available from the command zone): {Linea(x.Grp)}. Judge the hand together with it: lands and ramp to cast it on curve, and cards that work with it, make a hand much better.");
        }
        p.Add($"Already computed (trust these numbers): lands in hand {tierras}; {(empiezo == true
            ? "the player is ON THE PLAY (goes first, no draw on turn 1)"
            : empiezo == false
                ? "the player is ON THE DRAW (the opponent goes first, so the player draws one more card before each of their turns)"
                : "who goes first is unknown (the odds assume the player is on the play)")}; {probabilidad}% chance of having {objetivo} lands on turn {objetivo}{(segunda is { } s2 ? $"; {s2}% chance of a second land by turn 2" : "")}.");
        if (dobles.Length > 0)
            p.Add($"Besides those lands, {dobles.Length} card(s) in hand can be PLAYED AS A LAND using their other face: {string.Join(", ", dobles.Select(g => datos.TryGetValue(g, out var d) ? d.Nombre : "#" + g))}. The odds above already count them as lands.");
        if (tierras + dobles.Length == 0) p.Add("No lands in hand: mulligan.");
        if (unaTierraSinUno) p.Add($"HARD RULE: one land, {(empiezo == true ? "on the play" : "who goes first unknown")}, and no creature that costs 1 in hand: the answer is \"mulligan\".");
        if (tierras == 1 && dobles.Length == 0 && alFondoN == 0 && !unaTierraSinUno)
            p.Add("ONE LAND, keeping all seven cards: no fixed rule, think it through, and do not call it a keep just because the spells are cheap. "
                + "Ask what that single land casts on turns 1-2 and what happens if the second land is late, using the second-land odds above. "
                + "On the play it is usually a mulligan. It can be a keep, far more often on the draw, when the deck's curve is low and the hand has real early plays the one land pays for, "
                + "such as a 1-mana creature plus cheap interaction (mana value 2 or less). Who goes first and these odds weigh more than any general line in the deck plan.");
        p.Add("The hand:");
        p.AddRange(mano.Select(g => "- " + Linea(g)));
        p.Add($"Colours (computed, trust them): the lands in hand give {(colores.Dan.Length > 0 ? string.Join(", ", colores.Dan) : "nothing (no lands)")}. "
            + string.Concat(colores.Busca.Select(b => $"{b.Nombre} does not tap for mana itself: it fetches a basic land from the deck, so it gives whichever of {string.Join(", ", b.Colores)} the player needs (count it as that colour). "))
            + (colores.SinColor.Length > 0
                ? $"Spells in hand{(brawl ? " or the commander" : "")} that those lands can NOT pay for by colour, however many are played: {string.Join(", ", colores.SinColor)}."
                : $"Every spell in hand{(brawl && comandantes.Length > 0 ? " and the commander" : "")} can be paid for by colour with those lands."));
        p.Add($"Ramp in hand (computed, trust it): {(colores.Rampa.Length > 0 ? $"{string.Join(", ", colores.Rampa)} (fetch a land onto the battlefield or tap for mana)" : "none")}.");
        p.Add("The deck list (count x name):");
        p.AddRange(mazo.Select(x => $"- {x.N}x {(datos.TryGetValue(x.Grp, out var d) ? d.Nombre : "#" + x.Grp)}"));
        p.Add("");
        p.Add("Judge the hand as a whole, not only the land count: do the cards work together (a creature plus the auras or equipment that make it win, a combo or engine the deck is built around), is there a real plan for turns 1-3, does it have the deck's key pieces or is it all reactive/expensive, and is it worth going down a card for.");
        p.Add($"Answer in {Idioma()}, as JSON with exactly these keys:");
        p.Add("{\"veredicto\": \"keep\" or \"risky\" or \"mulligan\",");
        p.Add(" \"razon\": \"one or two short sentences naming the specific cards that work together (or that are missing) and the plan for the first turns\",");
        p.Add($" \"al_fondo\": {(alFondoN > 0 ? $"[exactly {alFondoN} exact card name(s) from the hand to put on the bottom if kept: the ones that help the plan least]" : "[]")}}}");
        p.Add("HARD RULES: only mention cards that are in the hand or the deck list above; do not invent cards; at most 220 characters for razon.");

        var j = Ia.LeerJson(await Ia.Preguntar(string.Join("\n", p), 1200, ct));
        if (j is null) return vacia;
        var v = Cadena(j["veredicto"]).ToLowerInvariant();
        var veredicto = v is "keep" or "risky" or "mulligan" ? v : null;
        // La regla dura: si la IA no dice mulligan, mandan las cuentas.
        if (unaTierraSinUno && veredicto != "mulligan") return vacia;
        var enMano = mano.Where(datos.ContainsKey).Select(g => datos[g].Nombre).ToHashSet();
        var alFondo = (j["al_fondo"] as JsonArray ?? []).Select(Cadena).Where(enMano.Contains).Take(alFondoN).ToArray();
        return new Program.RespuestaMulligan(veredicto, Cadena(j["razon"]), alFondo);
    }
}
