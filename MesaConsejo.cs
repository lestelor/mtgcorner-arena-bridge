using System.Text.RegularExpressions;

using EnMesa = MtgCornerArenaBridge.Contexto.EnMesa;

namespace MtgCornerArenaBridge;

/// <summary>
/// LAS CUENTAS DE LA MESA PARA EL CONSEJO, hechas aquí y no por la IA: qué maná
/// hay con sus colores, qué hechizos se pueden pagar de verdad y el combate ya
/// sumado. Es lib/mesaConsejo.ts de la web (commit anterior a f045f45) pasado a
/// C# tal cual para la versión autónoma: las mismas reglas y las mismas frases
/// en inglés para la IA. Ver allí el porqué de cada regla.
///
/// Todo puro, sin red. Las expresiones regulares, en cadenas @"…".
/// </summary>
internal static class MesaConsejo
{
    private static readonly Dictionary<string, string> BASICAS = new() { ["Plains"] = "W", ["Island"] = "U", ["Swamp"] = "B", ["Mountain"] = "R", ["Forest"] = "G" };
    private static readonly string[] COLORES_TODOS = ["W", "U", "B", "R", "G", "C"];
    private const RegexOptions I = RegexOptions.IgnoreCase;
    private const string BUSCA_TIPOS = @"search your library for (?:a|an|up to \w+) ((?:(?:Plains|Island|Swamp|Mountain|Forest)(?:,? (?:or )?)?)+) cards?";

    /// <summary>El nombre de lo que hay en la mesa: el de la carta; una ficha sin carta, «Spider token»; una tierra desconocida, sus subtipos.</summary>
    internal static string NombreEnMesa(EnMesa x, CartaArena? d) =>
        d?.Nombre ?? (x.Ficha is { Length: > 0 } ? $"{x.Ficha} token" : x.Tierra && x.Subtipos is { Length: > 0 } ? x.Subtipos : $"#{x.Grp}");

    private static bool EsTierra(CartaArena? d, EnMesa? x = null) => x?.Tierra == true || d?.Tierra == true;
    private static bool EsCriatura(CartaArena? d, EnMesa? x = null) =>
        d is not null ? Regex.IsMatch(d.Tipo.Split("//")[0], @"\bCreature\b") : x?.Fuerza != null;
    /// <summary>Lo que se puede jugar en el turno de otro: instantáneos y cartas con destello.</summary>
    internal static bool ADestiempo(CartaArena d) => Regex.IsMatch(d.Tipo, @"\bInstant\b") || Regex.IsMatch(d.Texto, @"(^|\n)Flash(\b|$)");

    // ── el maná ─────────────────────────────────────────────────────────

    /// <summary>Una tierra que busca otra (Evolving Wilds, Fabled Passage): qué da ESTE turno. null si no busca nada.</summary>
    private static (string[]? Colores, string Nota)? BuscaEsteTurno(CartaArena d, int tierrasDespues)
    {
        if (d.Produce is { Length: > 0 }) return null;
        var texto = d.Texto.Split(" // ")[0];
        if (!Regex.IsMatch(texto, "search your library for", I)) return null;
        var m = Regex.Match(texto, BUSCA_TIPOS, I);
        var tipos = m.Success ? Regex.Matches(m.Groups[1].Value, "Plains|Island|Swamp|Mountain|Forest").Select(x => x.Value).ToArray() : [];
        var colores = tipos.Length > 0 ? tipos.Select(t => BASICAS[t]).Distinct().ToArray() : ["W", "U", "B", "R", "G"];
        var girada = Regex.IsMatch(texto, "onto the battlefield tapped", I);
        var seEndereza = Regex.IsMatch(texto, "four or more lands, untap", I) && tierrasDespues >= 4;
        if (girada && !seEndereza) return (null, "sacrifice it to fetch a land that enters TAPPED: no mana from it this turn");
        return (colores, $"sacrifice it to fetch an untapped {string.Join("/", colores)} land");
    }

    /// <summary>Los colores que da una fuente de maná sin girar, o null si no cuenta.</summary>
    private static string[]? ColoresDeFuente(CartaArena? d, EnMesa x, bool turnoRival, int tierrasEnMesa)
    {
        if (x.Girada) return null;
        if (EsTierra(d, x))
        {
            if (d?.Produce is { Length: > 0 }) return d.Produce;
            if (d is not null && BuscaEsteTurno(d, tierrasEnMesa) is { } busca) return busca.Colores;
            var basicas = (x.Subtipos ?? "").Split(' ').Where(BASICAS.ContainsKey).Select(t => BASICAS[t]).ToArray();
            return basicas.Length > 0 ? basicas : COLORES_TODOS;
        }
        if (d?.Produce is not { Length: > 0 } || !Regex.IsMatch(d.Texto, @"\{T\}[^.:]*: Add", I)) return null;
        // Una criatura mareada no se gira. El programa siempre dice si lo está.
        if (EsCriatura(d, x)) return x.Mareada ? null : d.Produce;
        return Regex.IsMatch(d.Tipo, @"\bArtifact\b") ? d.Produce : null;
    }

    /// <summary>¿Entra girada esta tierra si se baja ahora? (rápidas, lentas, las de comprobar; pagar 2 vidas se da por pagado).</summary>
    internal static bool EntraGirada(CartaArena d, List<CartaArena> tierrasEnMesa)
    {
        var texto = d.Texto.Split(" // ")[0];
        var m = Regex.Match(texto, @"enters(?: the battlefield)? tapped([^.]*)\.", I);
        if (!m.Success) return false;
        var resto = m.Groups[1].Value.ToLowerInvariant();
        if (!resto.Contains("unless")) return !Regex.IsMatch(texto[..m.Index], @"if you don'?t,?\s*(it|this land)?\s*$", I);
        var otras = tierrasEnMesa.Count;
        if (resto.Contains("two or fewer other lands")) return otras > 2;
        if (resto.Contains("two or more other lands")) return otras < 2;
        var tipos = Regex.Matches(resto, @"\b(plains|island|swamp|mountain|forest)\b").Select(t => t.Groups[1].Value).ToArray();
        if (tipos.Length > 0) return !tierrasEnMesa.Any(t => tipos.Any(tipo => t.Tipo.ToLowerInvariant().Contains(tipo)));
        return false;
    }

    /// <summary>Lo que pide un coste: cada símbolo de color con los colores que lo pagan, y el genérico.</summary>
    internal static (List<string[]> Colores, int Generico) Requisitos(string coste)
    {
        var colores = new List<string[]>();
        var generico = 0;
        foreach (Match m in Regex.Matches(coste, @"\{([^}]+)\}"))
        {
            var s = m.Groups[1].Value;
            if (Regex.IsMatch(s, @"^\d+$")) { generico += int.Parse(s); continue; }
            if (Regex.IsMatch(s, "^[XYZ]$") || s.Contains('P')) continue;
            var opciones = s.Split('/').Where(p => Regex.IsMatch(p, "^[WUBRGC]$")).ToArray();
            if (opciones.Length > 0) colores.Add(opciones);
            else generico += 1;
        }
        return (colores, generico);
    }

    /// <summary>¿Se paga este coste con estas fuentes? Cada símbolo de color, a una fuente distinta que lo dé.</summary>
    internal static bool SePuedePagar(string coste, List<string[]> fuentes)
    {
        var (colores, generico) = Requisitos(coste);
        if (colores.Count + generico > fuentes.Count) return false;
        var orden = colores.OrderBy(c => c.Length).ToList();
        var usada = new bool[fuentes.Count];
        bool Asignar(int i)
        {
            if (i == orden.Count) return true;
            for (var f = 0; f < fuentes.Count; f++)
            {
                if (usada[f] || !fuentes[f].Any(c => orden[i].Contains(c))) continue;
                usada[f] = true;
                if (Asignar(i + 1)) return true;
                usada[f] = false;
            }
            return false;
        }
        return Asignar(0);
    }

    /// <summary>Los colores que puede traer una tierra que busca otra, en este mazo. null si no se sabe.</summary>
    private static string[]? ColoresQueBusca(CartaArena d, string[] coloresDelMazo)
    {
        var texto = d.Texto.Split(" // ")[0];
        if (Regex.IsMatch(texto, @"search your library for (?:a|an|up to \w+) basic land cards?", I))
            return coloresDelMazo.Length > 0 ? coloresDelMazo : null;
        var m = Regex.Match(texto, BUSCA_TIPOS, I);
        if (!m.Success) return null;
        var colores = Regex.Matches(m.Groups[1].Value, "Plains|Island|Swamp|Mountain|Forest").Select(t => BASICAS[t.Value]).Distinct().ToArray();
        return colores.Length > 0 ? colores : null;
    }

    /// <summary>Los colores del mazo: los de los comandantes si los hay, y si no, los de sus hechizos.</summary>
    private static string[] ColoresDelMazo(IEnumerable<int> mazo, int[] comandantes, Dictionary<int, CartaArena> datos)
    {
        var colores = new HashSet<string>();
        foreach (var g in comandantes.Length > 0 ? comandantes : mazo)
        {
            if (!datos.TryGetValue(g, out var d) || d.Tierra) continue;
            foreach (var opciones in Requisitos(d.Coste).Colores) foreach (var c in opciones) if ("WUBRG".Contains(c)) colores.Add(c);
        }
        return new[] { "W", "U", "B", "R", "G" }.Where(colores.Contains).ToArray();
    }

    private static bool EsRampa(CartaArena d) => !d.Tierra && (
        Regex.IsMatch(d.Texto, @"search your library for [^.]*\bland cards?[^.]*(?:onto|into) the battlefield", I)
        || (d.Produce is { Length: > 0 } && Regex.IsMatch(d.Texto, @"\{T\}[^.:]*: Add", I)));

    internal sealed record ColoresMano(string[] Dan, string[] SinColor, (string Nombre, string[] Colores)[] Busca, string[] Rampa);

    /// <summary>PARA EL MULLIGAN: qué colores dan las tierras de la mano, qué hechizos no pagan por color y qué es rampa.</summary>
    internal static ColoresMano ColoresDeLaMano(int[] mano, Dictionary<int, CartaArena> datos, IEnumerable<int> mazo, int[] comandantes)
    {
        var delMazo = ColoresDelMazo(mazo, comandantes, datos);
        var busca = new List<(string, string[])>();
        var fuentes = new List<string[]>();
        foreach (var g in mano)
        {
            if (!datos.TryGetValue(g, out var d) || !d.Tierra) continue;
            if (d.Produce is { Length: > 0 }) { fuentes.Add(d.Produce); continue; }
            var trae = ColoresQueBusca(d, delMazo);
            if (trae is not null) busca.Add((d.Nombre, trae));
            fuentes.Add(trae ?? COLORES_TODOS);
        }
        bool NoSePaga(CartaArena d) => Requisitos(d.Coste).Colores.Any(opciones => !fuentes.Any(f => f.Any(c => opciones.Contains(c))));
        var sinColor = mano.Where(g => datos.TryGetValue(g, out var d) && !d.Tierra && NoSePaga(d)).Select(g => datos[g].Nombre)
            .Concat(comandantes.Where(g => datos.TryGetValue(g, out var d) && NoSePaga(d)).Select(g => $"{datos[g].Nombre} (commander)")).Distinct().ToArray();
        var rampa = mano.Where(g => datos.TryGetValue(g, out var d) && EsRampa(d)).Select(g => datos[g].Nombre).Distinct().ToArray();
        return new ColoresMano(fuentes.Select(f => string.Join("/", f)).ToArray(), sinColor, busca.ToArray(), rampa);
    }

    internal sealed record Jugable(string Nombre, string Coste, string? ConTierra, bool Comandante = false);
    internal sealed record ManaDelTurno(string[] Fuentes, string[] TierrasMano, int Total, List<Jugable> Jugables);

    /// <summary>EL MANÁ DE ESTE TURNO Y LO QUE SE PUEDE LANZAR CON ÉL, colores incluidos. Cada hechizo se mira solo.</summary>
    internal static ManaDelTurno Mana(int[] mano, EnMesa[] mia, Dictionary<int, CartaArena> datos, bool turnoRival, (int Grp, string Impuesto)[] desdeMando)
    {
        var tierrasEnMesa = mia.Where(x => datos.TryGetValue(x.Grp, out var d) && EsTierra(d, x)).Select(x => datos[x.Grp]).ToList();
        var fuentes = new List<string[]>();
        var fuentesTexto = new List<string>();
        foreach (var x in mia)
        {
            datos.TryGetValue(x.Grp, out var d);
            var colores = ColoresDeFuente(d, x, turnoRival, tierrasEnMesa.Count);
            if (colores is null) continue;
            fuentes.Add(colores);
            fuentesTexto.Add($"{d?.Nombre ?? "#" + x.Grp} ({string.Join("/", colores)})");
        }

        var tierrasMano = new List<(CartaArena D, string[]? Colores, string? Nota)>();
        if (!turnoRival)
            foreach (var d in mano.Where(g => datos.TryGetValue(g, out var c) && c.Tierra).Select(g => datos[g]).GroupBy(c => c.Nombre).Select(g => g.Last()))
            {
                if (EntraGirada(d, tierrasEnMesa)) { tierrasMano.Add((d, null, "enters tapped")); continue; }
                if (BuscaEsteTurno(d, tierrasEnMesa.Count + 1) is { } busca) { tierrasMano.Add((d, busca.Colores, busca.Nota)); continue; }
                tierrasMano.Add((d, d.Produce is { Length: > 0 } ? d.Produce : COLORES_TODOS, null));
            }

        var jugables = new List<Jugable>();
        void Probar(CartaArena d, string coste, bool comandante)
        {
            if (SePuedePagar(coste, fuentes)) { jugables.Add(new Jugable(d.Nombre, coste, null, comandante)); return; }
            foreach (var t in tierrasMano)
                if (t.Colores is not null && SePuedePagar(coste, [.. fuentes, t.Colores])) { jugables.Add(new Jugable(d.Nombre, coste, t.D.Nombre, comandante)); return; }
        }
        var vistos = new HashSet<string>();
        foreach (var g in mano)
        {
            if (!datos.TryGetValue(g, out var d) || d.Tierra || (turnoRival && !ADestiempo(d)) || !vistos.Add(d.Nombre)) continue;
            Probar(d, d.Coste, false);
        }
        foreach (var (grp, impuesto) in desdeMando)
        {
            if (!datos.TryGetValue(grp, out var d) || d.Tierra || (turnoRival && !ADestiempo(d))) continue;
            Probar(d, d.Coste + impuesto, true);
        }

        return new ManaDelTurno(fuentesTexto.ToArray(),
            tierrasMano.Select(t => $"{t.D.Nombre} ({t.Nota ?? (t.Colores is not null ? string.Join("/", t.Colores) : "enters tapped")})").ToArray(),
            fuentes.Count + (tierrasMano.Any(t => t.Colores is not null) ? 1 : 0), jugables);
    }

    // ── el combate ──────────────────────────────────────────────────────

    private static readonly string[] CLAVES_COMBATE = ["Flying", "Reach", "Trample", "Menace", "First strike", "Double strike", "Deathtouch", "Lifelink", "Vigilance", "Defender", "Haste", "Hexproof", "Indestructible"];

    internal sealed record Criatura(int? Id, string Nombre, int Fuerza, int Resistencia, bool Girada, bool Mareada, string[] Claves, string[] Pegado, bool NoAtaca, bool NoBloquea);

    /// <summary>Las criaturas de un lado con lo que importa para el combate. Lo pegado se busca en toda la mesa.</summary>
    internal static List<Criatura> CriaturasDe(EnMesa[] lado, EnMesa[] toda, Dictionary<int, CartaArena> datos)
    {
        var pegadoA = new Dictionary<int, List<CartaArena>>();
        foreach (var x in toda)
        {
            if (x.En is not { } en || !datos.TryGetValue(x.Grp, out var d)) continue;
            if (!pegadoA.TryGetValue(en, out var l)) pegadoA[en] = l = [];
            l.Add(d);
        }
        static int Numero(string? v) => v is not null && Regex.IsMatch(v, @"^-?\d+$") ? int.Parse(v) : 0;

        var salida = new List<Criatura>();
        foreach (var x in lado)
        {
            datos.TryGetValue(x.Grp, out var d);
            if (EsTierra(d, x) || !EsCriatura(d, x)) continue;
            var pegado = x.Id != 0 && pegadoA.TryGetValue(x.Id, out var p) ? p : [];
            var claves = new HashSet<string>((d?.Claves ?? []).Where(CLAVES_COMBATE.Contains));
            // Frase a frase, y sin las que llevan condición.
            foreach (var frase in pegado.SelectMany(a => Regex.Split(a.Texto, @"(?<=\.)\s+|\n")))
            {
                if (Regex.IsMatch(frase, "as long as|until end of turn", I)) continue;
                foreach (var k in CLAVES_COMBATE)
                    if (Regex.IsMatch(frase, $@"(enchanted|equipped) creature [^.]*\b{k}\b", I)) claves.Add(k);
            }
            var fuerzaImpresa = Numero(d?.Fuerza);
            if (d is not null && Regex.IsMatch(d.Texto, @"has flying as long as it'?s modified", I) && (pegado.Count > 0 || (x.Fuerza ?? fuerzaImpresa) > fuerzaImpresa)) claves.Add("Flying");
            var texto = d?.Texto ?? "";
            bool Atado(string re) => pegado.Any(a => Regex.IsMatch(a.Texto, re, I));
            salida.Add(new Criatura(x.Id != 0 ? x.Id : null, NombreEnMesa(x, d), x.Fuerza ?? fuerzaImpresa, x.Resistencia ?? Numero(d?.Resistencia),
                x.Girada, x.Mareada, claves.ToArray(), pegado.Select(a => a.Nombre).ToArray(),
                claves.Contains("Defender") || Regex.IsMatch(texto, @"\bcan'?t attack\b", I) || Atado(@"enchanted creature can'?t attack"),
                Regex.IsMatch(texto, @"\bcan'?t block\b", I) || Atado(@"enchanted creature can'?t (attack or )?block")));
        }
        return salida;
    }

    private static bool Vuela(Criatura c) => c.Claves.Contains("Flying");
    private static bool ParaVoladores(Criatura c) => c.Claves.Contains("Flying") || c.Claves.Contains("Reach");
    private static int Golpe(Criatura c) => Math.Max(0, c.Fuerza) * (c.Claves.Contains("Double strike") ? 2 : 1);

    internal static string DescribirCriatura(Criatura c)
    {
        var extras = c.Claves.Select(k => k.ToLowerInvariant())
            .Append(c.Pegado.Length > 0 ? $"with {string.Join(", ", c.Pegado)} attached" : "")
            .Append(c.Girada ? "TAPPED" : "").Append(c.Mareada ? "summoning sick" : "").Where(e => e.Length > 0).ToArray();
        return $"{c.Nombre} {c.Fuerza}/{c.Resistencia}{(extras.Length > 0 ? $" ({string.Join(", ", extras)})" : "")}";
    }

    internal sealed record Combate(List<string> Lineas, Program.LetalConsejo? Letal, Program.PeligroConsejo? Peligro);

    /// <summary>EL COMBATE YA SUMADO, en frases para la IA, y los datos sueltos del letal y del peligro para el aviso.</summary>
    internal static Combate CuentasDeCombate(List<Criatura> mias, List<Criatura> suyas, int? vidaYo, int? vidaRival, bool turnoRival)
    {
        var lineas = new List<string>();
        Program.LetalConsejo? letal = null;
        Program.PeligroConsejo? peligro = null;
        static string Lista(List<Criatura> cs) => cs.Count > 0 ? string.Join("; ", cs.Select(DescribirCriatura)) : "none";

        if (turnoRival)
        {
            var atacan = suyas.Where(c => !c.Girada && !c.NoAtaca && (!c.Mareada || c.Claves.Contains("Haste"))).ToList();
            var bloquean = mias.Where(c => !c.Girada && !c.NoBloquea).ToList();
            var suma = atacan.Sum(Golpe);
            lineas.Add($"Opponent's creatures that can attack this turn: {Lista(atacan)}. Total power {suma}, {atacan.Where(Vuela).Sum(Golpe)} of it flying.");
            lineas.Add($"The player's untapped creatures that can block: {Lista(bloquean)}.");
            if (vidaYo is { } v) lineas.Add(suma >= v
                ? $"DANGER: the player is at {v} life and could die this turn if nothing is blocked ({suma} power)."
                : $"The player is at {v} life; an unblocked attack would leave them at {v - suma}.");
            if (vidaYo is { } v2 && suma > 0 && suma >= v2) peligro = new Program.PeligroConsejo(suma, v2);
            return new Combate(lineas, letal, peligro);
        }

        var atacantes = mias.Where(c => !c.Girada && !c.NoAtaca && (!c.Mareada || c.Claves.Contains("Haste"))).ToList();
        var bloqueadores = suyas.Where(c => !c.Girada && !c.NoBloquea).ToList();
        var total = atacantes.Sum(Golpe);
        var aereo = atacantes.Where(Vuela).Sum(Golpe);
        var paranAire = bloqueadores.Count(ParaVoladores);
        lineas.Add($"The player's creatures that can attack now: {Lista(atacantes)}. Total power {total}, {aereo} of it flying.");
        lineas.Add($"Opponent's untapped creatures that could block: {Lista(bloqueadores)}. {paranAire} of them can block fliers.");
        if (vidaRival is { } vr && total > 0)
        {
            if (total >= vr && bloqueadores.Count == 0)
            {
                lineas.Add($"LETHAL ON BOARD: the opponent is at {vr} and has no untapped blockers; attacking with everything deals {total}.");
                letal = new Program.LetalConsejo("mesa", total, vr);
            }
            else if (aereo >= vr && paranAire == 0)
            {
                lineas.Add($"LETHAL IN THE AIR: the opponent is at {vr} and nothing of theirs can block fliers; the flying attackers deal {aereo}.");
                letal = new Program.LetalConsejo("aire", aereo, vr);
            }
            else lineas.Add($"The opponent is at {vr}. Unblocked, the attack deals {total}{(total >= vr ? " (enough, if it gets through)" : $"; {vr - total} short of lethal")}. Any pump or aura that adds power this turn counts toward that gap.");
        }
        var amenaza = suyas.Where(c => !c.NoAtaca).Sum(Golpe);
        if (vidaYo is { } vy && amenaza > 0)
        {
            lineas.Add(amenaza >= vy
                ? $"DANGER: the opponent's creatures add up to {amenaza} power and the player is at {vy}: they threaten lethal next turn, keep enough blockers back."
                : $"The opponent's creatures add up to {amenaza} power; the player is at {vy}.");
            if (amenaza >= vy) peligro = new Program.PeligroConsejo(amenaza, vy);
        }
        return new Combate(lineas, letal, peligro);
    }
}
