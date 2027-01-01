using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>
/// Una carta con lo que necesita el consejo, en la misma forma que daba Scryfall
/// a nuestro servidor: coste «{1}{B}{B}», línea de tipo, texto de reglas en
/// inglés, fuerza y resistencia impresas, los colores de maná que da y sus
/// palabras clave.
/// </summary>
internal sealed record CartaArena(int Arena, string Nombre, string Coste, int Cmc, bool Tierra, string Tipo, string Texto,
    string? Fuerza, string? Resistencia, string[]? Produce, string[] Claves);

/// <summary>
/// LOS DATOS DE CADA CARTA, DEL PROPIO ORDENADOR (versión autónoma, 2026-12-31).
///
/// Antes los daba nuestro servidor, que los sacaba de Scryfall. La base de cartas
/// que instala Arena (ver BaseArena.cs) lo trae todo: el coste
/// (<c>OldSchoolManaText</c>, «o1oBoB»), los tipos, la fuerza y cada habilidad
/// con su texto en inglés, redactado como en Scryfall salvo los símbolos
/// («{oT}: Add {oG}»). Aquí se pasa a la forma de Scryfall, que es la que lee
/// MesaConsejo.cs. Sin red y sin esperar a nadie.
///
/// Lo que Scryfall daba hecho y aquí se deduce: los colores que produce (de las
/// habilidades «: Add …» y de los tipos de tierra básica) y las palabras clave
/// (las habilidades que son sólo una palabra clave).
/// </summary>
internal static class CartasLocales
{
    private static readonly Dictionary<int, CartaArena?> leidas = new();

    private static readonly Dictionary<string, string> BASICAS = new() { ["Plains"] = "W", ["Island"] = "U", ["Swamp"] = "B", ["Mountain"] = "R", ["Forest"] = "G" };
    private static readonly string[] CLAVES = ["Flying", "Reach", "Trample", "Menace", "First strike", "Double strike", "Deathtouch", "Lifelink", "Vigilance", "Defender", "Haste", "Hexproof", "Indestructible", "Flash", "Ward", "Prowess"];

    /// <summary>«o1oBoB» a «{1}{B}{B}»; «o(W/U)» a «{W/U}».</summary>
    internal static string Coste(string? arena) =>
        Regex.Replace(arena ?? "", @"o(\(([^)]*)\)|\d+|[A-Za-z])", m => "{" + (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value) + "}");

    /// <summary>El coste convertido: cada símbolo vale 1, los números lo que digan, X nada.</summary>
    internal static int Cmc(string coste)
    {
        var total = 0;
        foreach (Match m in Regex.Matches(coste.Split("//")[0], @"\{([^}]+)\}"))
        {
            var s = m.Groups[1].Value;
            if (int.TryParse(s, out var n)) total += n;
            else if (s is not ("X" or "Y" or "Z")) total += 1;
        }
        return total;
    }

    /// <summary>El texto de una habilidad como lo escribe Scryfall: sin etiquetas y con los símbolos sin la «o».</summary>
    private static string Limpiar(string texto) =>
        Regex.Replace(Regex.Replace(texto, @"<[^>]+>", ""), @"\{o([^}]*)\}", m => "{" + m.Groups[1].Value.Trim('(', ')') + "}");

    private static readonly Dictionary<int, bool> deTierraPorDetras = new();

    /// <summary>
    /// De estas cartas, las que SE PUEDEN JUGAR COMO TIERRA por su otra cara (Malakir Rebirth, Hagra Mauling): en la
    /// base de Arena, LinkedFaceType 10 con una tierra detrás. Las que se transforman en tierra (tipo 2) no valen: no se
    /// juegan así desde la mano. El usuario, 2027-01-01: una mano con dos de éstas salía como «Tierras: 1».
    /// </summary>
    internal static HashSet<int> ValenDeTierra(IEnumerable<int> grps)
    {
        var pedidos = grps.Where(g => g > 0).Distinct().ToArray();
        lock (deTierraPorDetras)
        {
            var faltan = pedidos.Where(g => !deTierraPorDetras.ContainsKey(g)).ToArray();
            if (faltan.Length > 0)
                try
                {
                    var filas = BaseArena.Filas("select c.GrpId, o.Types, c.Types from Cards c left join Cards o on c.LinkedFaceType = 10 and o.GrpId = cast(c.LinkedFaceGrpIds as integer) "
                        + $"where c.GrpId in ({string.Join(",", faltan)})", 3);
                    foreach (var f in filas)
                        if (int.TryParse(f[0], out var g)) deTierraPorDetras[g] = (f[1] ?? "").Split(',').Contains("5") && !(f[2] ?? "").Split(',').Contains("5");
                }
                catch { /* sin base de cartas: ninguna, como antes */ }
            return pedidos.Where(g => deTierraPorDetras.GetValueOrDefault(g)).ToHashSet();
        }
    }

    private static HashSet<string>? nombresDeArena;

    /// <summary>
    /// ¿Hay en Arena una carta con este nombre (en inglés)? Para no enseñar
    /// combos con piezas que en Arena no existen. Sin la base de cartas no se
    /// puede juzgar, y entonces no se descarta nada.
    /// </summary>
    internal static bool EstaEnArena(string nombre)
    {
        var todos = nombresDeArena;
        if (todos is null)
        {
            todos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in BaseArena.Filas("select distinct l.Loc from Cards c join Localizations_enUS l on l.LocId = c.TitleId", 1))
                    if (f[0] is { Length: > 0 } n) todos.Add(n);
            }
            catch { /* sin base: abajo */ }
            // Vacía (la base no estaba): no se guarda, y se vuelve a intentar la próxima vez.
            if (todos.Count > 0) nombresDeArena = todos;
        }
        return todos.Count == 0 || todos.Contains(nombre) || todos.Contains(nombre.Split(" // ")[0]);
    }

    /// <summary>Los datos de cada carta que la base conozca, por su número de Arena.</summary>
    internal static Dictionary<int, CartaArena> De(IEnumerable<int> grps)
    {
        var pedidos = grps.Where(g => g > 0).Distinct().ToArray();
        int[] faltan;
        lock (leidas) faltan = pedidos.Where(g => !leidas.ContainsKey(g)).ToArray();
        if (faltan.Length > 0) Leer(faltan);
        var salida = new Dictionary<int, CartaArena>();
        lock (leidas) foreach (var g in pedidos) if (leidas.TryGetValue(g, out var c) && c is not null) salida[g] = c;
        return salida;
    }

    private static void Leer(int[] grps)
    {
        // Los números van pegados en la consulta: son enteros nuestros, no texto de nadie.
        var lista = string.Join(",", grps);
        const string loc = "(select Loc from Localizations_enUS where LocId = {0} order by Formatted limit 1)";
        var cartas = BaseArena.Filas(
            "select c.GrpId, " + string.Format(loc, "c.TitleId") + ", c.OldSchoolManaText, c.Types, c.Power, c.Toughness, c.AbilityIds, " +
            string.Format(loc, "c.TypeTextId") + ", " + string.Format(loc, "c.SubtypeTextId") + ", c.IsToken, c.LinkedFaceGrpIds " +
            $"from Cards c where c.GrpId in ({lista})", 11);
        if (cartas.Count == 0) return;   // sin base: no se apunta nada, se reintenta la próxima vez

        // Los textos de las habilidades de todas, de una vez.
        var idsTexto = cartas.SelectMany(f => (f[6] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(p => p.Split(':')).Where(p => p.Length == 2 && int.TryParse(p[1], out _)).Select(p => p[1]).Distinct().ToArray();
        var textos = new Dictionary<string, string>();
        foreach (var tanda in idsTexto.Chunk(400))
            foreach (var f in BaseArena.Filas($"select LocId, Loc from Localizations_enUS where LocId in ({string.Join(",", tanda)}) order by Formatted desc", 2))
                if (f[0] is { } id && f[1] is { } t) textos[id] = t;   // se queda la de Formatted más bajo: texto llano

        // Las cartas de dos mitades (salas, partidas) traen los dos costes pegados: vale el de la primera mitad.
        var primeras = cartas.Where(f => (f[1] ?? "").Contains(" // ") && (f[10] ?? "").Contains(','))
            .ToDictionary(f => f[0]!, f => f[10]!.Split(',')[0].Trim());
        var costesMitad = new Dictionary<string, string>();
        if (primeras.Count > 0)
            foreach (var f in BaseArena.Filas($"select GrpId, OldSchoolManaText from Cards where GrpId in ({string.Join(",", primeras.Values.Where(v => int.TryParse(v, out _)))})", 2))
                if (f[0] is { } id) costesMitad[id] = f[1] ?? "";

        lock (leidas)
        {
            foreach (var g in grps) leidas[g] = null;
            foreach (var f in cartas)
            {
                if (!int.TryParse(f[0], out var grp) || f[1] is not { Length: > 0 } nombre) continue;
                var tipos = (f[3] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                var esTierra = tipos.Contains("5");
                var subtipos = f[8] is { Length: > 0 } s && s != "None" ? s : "";
                var tipo = ((f[7] ?? "") + (subtipos.Length > 0 ? " — " + subtipos : "")).Replace("Token ", "");
                var habilidades = (f[6] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Split(':')).Where(p => p.Length == 2 && textos.ContainsKey(p[1])).Select(p => Limpiar(textos[p[1]])).ToList();
                var texto = string.Join("\n", habilidades);
                var costeArena = primeras.TryGetValue(f[0]!, out var mitad) && costesMitad.TryGetValue(mitad, out var cm) ? cm : f[2];
                var coste = Coste(costeArena);

                // Lo que produce: las básicas por su tipo; las demás, por sus «: Add …».
                var produce = new List<string>();
                if (esTierra) foreach (var (t, c) in BASICAS) if (Regex.IsMatch(subtipos, $@"\b{t}\b")) produce.Add(c);
                foreach (var h in habilidades)
                    foreach (Match m in Regex.Matches(h, @": Add ([^.]*)\."))
                    {
                        var que = m.Groups[1].Value;
                        var simbolos = Regex.Matches(que, @"\{([WUBRGC])\}").Select(x => x.Groups[1].Value).ToList();
                        if (simbolos.Count > 0) produce.AddRange(simbolos);
                        else if (Regex.IsMatch(que, @"any (one )?(color|type)|chosen color|combination of colors", RegexOptions.IgnoreCase)) produce.AddRange(["W", "U", "B", "R", "G"]);
                    }

                // Las palabras clave: las habilidades que son sólo eso («Flying», «Ward {2}»).
                var claves = new List<string>();
                foreach (var h in habilidades)
                    foreach (var trozo in Regex.Replace(h, @"\([^)]*\)", "").Split(',', ';'))
                    {
                        var t = trozo.Trim();
                        var clave = CLAVES.FirstOrDefault(k => t.Equals(k, StringComparison.OrdinalIgnoreCase) || (k == "Ward" && t.StartsWith("Ward ", StringComparison.OrdinalIgnoreCase) && t.Length < 12));
                        if (clave is not null) claves.Add(clave);
                    }

                leidas[grp] = new CartaArena(grp, f[9] == "1" ? nombre + " token" : nombre, coste, Cmc(coste), esTierra, tipo, texto,
                    f[4] is { Length: > 0 } fu ? fu : null, f[5] is { Length: > 0 } re ? re : null,
                    produce.Count > 0 ? produce.Distinct().ToArray() : null, claves.Distinct().ToArray());
            }
        }
    }
}
