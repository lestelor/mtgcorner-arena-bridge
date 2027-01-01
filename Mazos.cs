using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>
/// LOS MAZOS DE LA VENTANA DEL PROGRAMA (2.1.0, cuarta tanda, 2027-01-01).
///
/// El usuario, con la ventana delante: «que cuando se selecciona un mazo
/// salgan las cartas ordenadas por grupos de tierras, encantamientos,
/// criaturas, etc., y que diga qué cartas pueden hacer combos o sinergias al
/// seleccionar una de las cartas y que salgan marcadas... ¿también puede haber
/// un creador de mazos incorporado?... la posibilidad de seleccionar varias
/// para copiar o de crear un mazo nuevo pegando cartas y luego lanzando el
/// creador de mazos. Sé imaginativo y que sea fácil de usar, muy fácil».
///
/// Aquí está lo que hay detrás de esas pantallas (las pinta AsistenteMazos.cs):
///
///  · DOS CLASES DE MAZO EN UNA SOLA LISTA: los que el programa ha visto
///    elegir en Arena (mazos-arena.json, por número de carta) y LOS PROPIOS
///    (mazos-propios.json, por nombre): los que se pegan como texto y los que
///    salen del creador. Un mazo propio puede llevar cartas que no están en
///    Arena (sólo de papel).
///  · EL MAZO ABIERTO: cada carta con su grupo (criaturas, tierras...), su
///    coste y su rareza, de la base de cartas de Arena; las sinergias entre
///    ellas, de las mismas reglas que los avisos en partida; el comandante y
///    el formato, deducidos cuando Arena no los dijo.
///  · EL CREADOR CON LA IA DE CADA UNO: se le manda a SU IA el mazo, sus
///    combos a una carta, sus sinergias, su colección y sus comodines, y se
///    comprueba lo que contesta (que la carta exista en Arena, que valga en
///    el formato, la identidad de color, las copias y los comodines). Ni una
///    llamada a una IA nuestra ni a nuestra web.
/// </summary>
internal static partial class Program
{
    private static string CarpetaDeDatos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge");

    // ── los formatos ──────────────────────────────────────────────────────

    /// <summary>Un formato de Arena: su clave (la de las legalidades de Scryfall), su nombre, cuántas cartas lleva, si es de una copia y si lleva comandante.</summary>
    internal sealed record FormatoDeMazo(string Id, string Nombre, int Cartas, bool Unica, bool Comandante);

    internal static readonly FormatoDeMazo[] FORMATOS_DE_MAZO =
    [
        new("standard", "Standard", 60, false, false), new("alchemy", "Alchemy", 60, false, false), new("pioneer", "Pioneer", 60, false, false),
        new("historic", "Historic", 60, false, false), new("timeless", "Timeless", 60, false, false),
        new("brawl", "Brawl", 100, true, true), new("standardbrawl", "Standard Brawl", 60, true, true),
    ];

    internal static FormatoDeMazo? FormatoPorId(string? id) => FORMATOS_DE_MAZO.FirstOrDefault(f => f.Id == id);
    internal static string CasaNombreDeFormato(string? id) => FormatoPorId(id)?.Nombre ?? "";

    // ── las cartas de Arena, por su nombre ────────────────────────────────

    private static Dictionary<string, (int Grp, string Nombre)>? cartasPorNombre;
    private static readonly object candadoNombres = new();
    /// <summary>Hasta cuándo no se vuelve a buscar la base del juego, si no estaba.</summary>
    private static DateTime sinBaseHasta = DateTime.MinValue;

    /// <summary>¿Se puede leer la base de cartas del juego? Sin MTG Arena en este ordenador, no.</summary>
    private static bool HayBaseDeCartas => CartaPorNombre("Forest") is not null;

    /// <summary>
    /// La carta que se llama así: por la base del juego o, SIN EL JUEGO EN ESTE
    /// ORDENADOR (el usuario, 2027-01-01: el creador «no ha creado nada» en un
    /// portátil sin Arena, porque todas las cartas se descartaban), por su ficha
    /// de Scryfall. Está en Arena la que vale en Timeless, que las admite todas.
    /// </summary>
    private static (int Grp, string Nombre)? Conocida(string nombre, Dictionary<string, MazoLocal.Ficha>? deFuera)
    {
        if (CartaPorNombre(nombre) is { } deArena) return deArena;
        if (deFuera is not null && deFuera.TryGetValue(nombre, out var ficha) && ficha.Legal?.Contains("timeless") == true) return (0, ficha.Nombre);
        return null;
    }

    /// <summary>Un nombre para comparar: en minúsculas y con el apóstrofo recto.</summary>
    internal static string ClaveDeNombre(string n) => n.Trim().Replace('\u2019', '\'').ToLowerInvariant();

    /// <summary>
    /// La carta de Arena que se llama así (en inglés), con su nombre bien
    /// escrito y la impresión preferida (la principal, sin rebalancear, la más
    /// nueva). Vale también la cara de delante de una carta de dos caras. null
    /// si en Arena no hay ninguna.
    /// </summary>
    private static (int Grp, string Nombre)? CartaPorNombre(string nombre)
    {
        Dictionary<string, (int Grp, string Nombre)> indice;
        lock (candadoNombres)
        {
            if (cartasPorNombre is null)
            {
                if (DateTime.UtcNow < sinBaseHasta) return null;
                var nuevo = new Dictionary<string, (int Grp, string Nombre)>();
                var peso = new Dictionary<string, int>();
                try
                {
                    foreach (var f in BaseArena.Filas("select c.GrpId, l.Loc, c.IsPrimaryCard, c.IsRebalanced from Cards c join Localizations_enUS l on l.LocId = c.TitleId where c.IsToken = 0", 4))
                    {
                        if (!int.TryParse(f[0], out var grp) || f[1] is not { Length: > 0 } bruto) continue;
                        var n = Regex.Replace(bruto, "<[^>]+>", "");
                        var p = (f[2] is "1" or "True" ? 2_000_000 : 0) + (f[3] is "1" or "True" ? 0 : 1_000_000) + grp;
                        foreach (var clave in new[] { ClaveDeNombre(n), ClaveDeNombre(n.Split(" // ")[0]) }.Distinct())
                            if (!peso.TryGetValue(clave, out var ya) || p > ya) { peso[clave] = p; nuevo[clave] = (grp, n); }
                    }
                }
                catch { /* sin base: abajo */ }
                // Vacío (Arena no está instalado o no se pudo leer): no se guarda, y se reintenta la próxima vez.
                if (nuevo.Count == 0) { sinBaseHasta = DateTime.UtcNow.AddSeconds(15); return null; }
                cartasPorNombre = nuevo;
            }
            indice = cartasPorNombre;
        }
        if (indice.TryGetValue(ClaveDeNombre(nombre), out var c)) return c;
        return indice.TryGetValue(ClaveDeNombre(nombre.Split(" // ")[0]), out c) ? c : null;
    }

    /// <summary>Lo que la base de Arena dice de una carta y no hace falta para el consejo: rareza, identidad, si es legendaria o básica, sus tipos y su edición.</summary>
    internal sealed record ExtraDeCarta(int Rareza, bool SoloDigital, bool Rebalanceada, string Identidad, bool Legendaria, bool Basica, string Tipos, string Set, string Numero);

    private static readonly Dictionary<int, ExtraDeCarta> extras = new();

    private static Dictionary<int, ExtraDeCarta> Extra(IEnumerable<int> grps)
    {
        var pedidos = grps.Where(g => g > 0).Distinct().ToArray();
        int[] faltan;
        lock (extras) faltan = pedidos.Where(g => !extras.ContainsKey(g)).ToArray();
        // Los números van pegados en la consulta: son enteros nuestros, no texto de nadie.
        foreach (var tanda in faltan.Chunk(500))
            foreach (var f in BaseArena.Filas($"select GrpId, Rarity, IsDigitalOnly, IsRebalanced, ColorIdentity, Supertypes, Types, ExpansionCode, CollectorNumber from Cards where GrpId in ({string.Join(",", tanda)})", 9))
            {
                if (!int.TryParse(f[0], out var grp)) continue;
                var super = (f[5] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var identidad = string.Concat((f[4] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(x => x switch { "1" => "W", "2" => "U", "3" => "B", "4" => "R", "5" => "G", _ => "" }));
                var e = new ExtraDeCarta(int.TryParse(f[1], out var r) ? r : 0, f[2] is "1" or "True", f[3] is "1" or "True", identidad,
                    super.Contains("2"), super.Contains("1"), "," + (f[6] ?? "").Replace(" ", "") + ",", f[7] ?? "", f[8] ?? "");
                lock (extras) extras[grp] = e;
            }
        var salida = new Dictionary<int, ExtraDeCarta>();
        lock (extras) foreach (var g in pedidos) if (extras.TryGetValue(g, out var e)) salida[g] = e;
        return salida;
    }

    // ── los mazos propios ─────────────────────────────────────────────────

    internal sealed record CartaPropia(string Nombre, int N);
    /// <summary>Un mazo del programa (pegado o hecho con la IA): por nombre de carta, con su formato y su comandante si los tiene.</summary>
    // Idea: lo que se le dirá al creador al mejorarlo (el mazo de un rival: «complétalo como el mazo conocido al que más se parece»).
    internal sealed record MazoPropio(string Nombre, string? Formato, string? Comandante, CartaPropia[] Cartas, string? Creado, string? Idea = null);

    private static string FicheroPropios => Path.Combine(CarpetaDeDatos, "mazos-propios.json");
    private static string FicheroNotas => Path.Combine(CarpetaDeDatos, "mazos-notas.json");

    private static List<MazoPropio> LeerPropios()
    {
        try
        {
            return JsonSerializer.Deserialize<List<MazoPropio>>(File.ReadAllText(FicheroPropios), JsonOpciones)?
                .Where(m => m is { Nombre.Length: > 0, Cartas: not null }).ToList() ?? [];
        }
        catch { return []; }
    }

    private static bool GuardarPropios(List<MazoPropio> mazos)
    {
        try
        {
            Directory.CreateDirectory(CarpetaDeDatos);
            File.WriteAllText(FicheroPropios, JsonSerializer.Serialize(mazos, JsonOpciones));
            return true;
        }
        catch { return false; }
    }

    /// <summary>El formato que la persona le puso a un mazo de Arena (Arena no lo dice): nombre del mazo → formato.</summary>
    private static Dictionary<string, string> LeerNotas()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FicheroNotas), JsonOpciones) ?? new(); }
        catch { return new(); }
    }

    // ── la lista de la ventana: los propios y los de Arena ────────────────

    /// <summary>Un mazo de la lista de la ventana: su nombre, cuántas cartas, si es propio, su formato (vacío si no se sabe) y la carta que le pone cara.</summary>
    internal sealed record MazoDeCasa(string Nombre, int Cartas, bool Propio, string Formato, string? Cara);

    /// <summary>Un mazo con sus cartas por nombre y por número de Arena (0 si la carta no está en Arena).</summary>
    private sealed record MazoUnido(string Nombre, bool Propio, (int Grp, string Nombre, int N)[] Cartas, string? Formato, string? Comandante);

    /// <summary>La foto de los mazos que enseña la ventana: los índices de sus botones van contra ella.</summary>
    private static List<MazoUnido> mazosDeCasa = [];

    /// <summary>
    /// Los mazos de la ventana, releídos: primero los propios (el más nuevo
    /// arriba) y luego los que el programa ha visto elegir en Arena (el de
    /// fondo puede haber apuntado otro), el más reciente primero.
    /// </summary>
    internal static IReadOnlyList<MazoDeCasa> CasaMazos()
    {
        mazosVistos = null;
        var lista = MazosJuntos(MazosVistos().ToList());
        mazosDeCasa = lista;
        var extra = Extra(lista.SelectMany(m => m.Cartas).Select(c => c.Grp));
        return lista.Select(m => new MazoDeCasa(m.Nombre, m.Cartas.Sum(c => c.N), m.Propio, FormatoDe(m, extra), CaraDe(m, extra))).ToList();
    }

    /// <summary>
    /// Los vistos en Arena, leídos del fichero sin tocar la lista que llevan el
    /// residente y la ventana: se pide desde otro hilo (ConexionWeb.cs).
    /// </summary>
    private static List<MazoRecordado> MazosVistosDelDisco()
    {
        List<MazoRecordado>? vistos = null;
        try { vistos = JsonSerializer.Deserialize<List<MazoRecordado>>(File.ReadAllText(FicheroMazosVistos), JsonOpciones)?.Where(v => v is { Nombre.Length: > 0, Cartas.Length: > 0 }).ToList(); }
        catch { /* sin fichero todavía */ }
        vistos ??= [];
        if (LeerMazoRecordado() is { } r && !vistos.Any(v => v.Nombre == r.Nombre)) vistos.Add(r);
        return vistos;
    }

    /// <summary>Los propios y, detrás, los de Arena, con sus cartas por nombre.</summary>
    private static List<MazoUnido> MazosJuntos(List<MazoRecordado> deArena)
    {
        var lista = new List<MazoUnido>();
        try
        {
            foreach (var p in LeerPropios())
                lista.Add(new MazoUnido(p.Nombre, true, p.Cartas.Where(c => c is { Nombre.Length: > 0, N: > 0 })
                    .Select(c => (CartaPorNombre(c.Nombre)?.Grp ?? 0, c.Nombre, c.N)).ToArray(), p.Formato, p.Comandante));
            var notas = LeerNotas();
            var nombres = BaseArena.Nombres(deArena.SelectMany(m => m.Cartas).Select(c => c.Grp).Where(g => g > 0));
            foreach (var m in deArena)
            {
                var cartas = m.Cartas.Where(c => c.Grp > 0 && nombres.ContainsKey(c.Grp)).Select(c => (c.Grp, nombres[c.Grp], c.N)).ToArray();
                if (cartas.Length > 0) lista.Add(new MazoUnido(m.Nombre, false, cartas, notas.GetValueOrDefault(m.Nombre), null));
            }
        }
        catch { /* con lo que haya */ }
        return lista;
    }

    private static MazoUnido? MazoDeCasaEn(int indice) => indice >= 0 && indice < mazosDeCasa.Count ? mazosDeCasa[indice] : null;

    /// <summary>El índice en la lista de la ventana del mazo que se llama así (-1 si no está).</summary>
    internal static int CasaIndiceDe(string nombre) => mazosDeCasa.FindIndex(m => m.Nombre == nombre);

    private static bool EsDeUnaCopia(MazoUnido m, Dictionary<int, ExtraDeCarta> extra) =>
        m.Cartas.All(c => c.N == 1 || BASICAS.Contains(c.Nombre) || (extra.TryGetValue(c.Grp, out var e) && e.Basica));

    /// <summary>
    /// El comandante: el que se puso al pegar el mazo o, en uno de Arena de 60
    /// o 100 cartas a una copia, la criatura o planeswalker legendario cuya
    /// identidad de color cubre la del mazo entero. Arena escribe la zona de
    /// mando detrás del mazo, así que se mira primero la última carta.
    /// </summary>
    private static string? ComandanteDe(MazoUnido m, Dictionary<int, ExtraDeCarta> extra)
    {
        if (m.Comandante is { Length: > 0 }) return m.Comandante;
        if (m.Propio) return null;
        var total = m.Cartas.Sum(c => c.N);
        if (total is not ((>= 59 and <= 61) or (>= 99 and <= 101)) || !EsDeUnaCopia(m, extra)) return null;
        var identidad = new HashSet<char>(m.Cartas.SelectMany(c => extra.TryGetValue(c.Grp, out var e) ? e.Identidad : ""));
        bool Vale((int Grp, string Nombre, int N) c) =>
            extra.TryGetValue(c.Grp, out var e) && e.Legendaria && (e.Tipos.Contains(",2,") || e.Tipos.Contains(",8,")) && identidad.All(e.Identidad.Contains);
        if (m.Cartas.Length > 0 && Vale(m.Cartas[^1])) return m.Cartas[^1].Nombre;
        var candidatos = m.Cartas.Where(Vale).ToList();
        return candidatos.Count > 0 ? candidatos[^1].Nombre : null;
    }

    /// <summary>El formato apuntado o, con comandante, el Brawl que le toca por tamaño. Vacío si no se sabe (se afina al llegar las fichas de Scryfall).</summary>
    private static string FormatoDe(MazoUnido m, Dictionary<int, ExtraDeCarta> extra)
    {
        if (FormatoPorId(m.Formato) is { } f) return f.Id;
        if (ComandanteDe(m, extra) is null) return "";
        return m.Cartas.Sum(c => c.N) >= 90 ? "brawl" : "standardbrawl";
    }

    /// <summary>La carta cuya ilustración le pone cara al mazo: su comandante o, si no lo lleva, su carta más llamativa (legendaria, rara, con más copias).</summary>
    private static string? CaraDe(MazoUnido m, Dictionary<int, ExtraDeCarta> extra)
    {
        if (ComandanteDe(m, extra) is { } c) return c;
        return m.Cartas.Where(x => !BASICAS.Contains(x.Nombre) && !(extra.TryGetValue(x.Grp, out var e) && e.Tipos.Contains(",5,")))
            .OrderByDescending(x => extra.TryGetValue(x.Grp, out var e) ? (e.Legendaria ? 10 : 0) + e.Rareza : 0).ThenByDescending(x => x.N)
            .Select(x => x.Nombre).FirstOrDefault();
    }

    // ── el mazo abierto ───────────────────────────────────────────────────

    /// <summary>Una carta del mazo abierto: cuántas, su grupo («criaturas», «tierras»...), su coste, su rareza y si existe en Arena.</summary>
    internal sealed record CartaVista(int N, string Nombre, int Grp, string Grupo, string Coste, int Cmc, int Rareza, bool EnArena, bool SoloDigital, string Identidad);

    /// <summary>Un mazo abierto en la ventana: sus cartas agrupables y, por cada carta, con cuáles hace sinergia y por qué regla.</summary>
    internal sealed record MazoAbierto(int Indice, string Nombre, bool Propio, string Formato, string? Comandante, List<CartaVista> Cartas,
        Dictionary<string, List<(string Regla, string Con)>> Sinergias, int Total);

    /// <summary>Los grupos de la lista de un mazo, en el orden en que se enseñan.</summary>
    internal static readonly string[] GRUPOS_DE_MAZO = ["comandante", "criaturas", "planeswalkers", "batallas", "instantaneos", "conjuros", "artefactos", "encantamientos", "tierras", "otras"];

    /// <summary>El grupo de una carta por su línea de tipo (en inglés): una criatura artefacto va con las criaturas.</summary>
    private static string GrupoDe(string tipo)
    {
        var t = tipo.Split('\u2014')[0];
        if (t.Contains("Creature", StringComparison.Ordinal)) return "criaturas";
        if (t.Contains("Land", StringComparison.Ordinal)) return "tierras";
        if (t.Contains("Planeswalker", StringComparison.Ordinal)) return "planeswalkers";
        if (t.Contains("Battle", StringComparison.Ordinal)) return "batallas";
        if (t.Contains("Instant", StringComparison.Ordinal)) return "instantaneos";
        if (t.Contains("Sorcery", StringComparison.Ordinal)) return "conjuros";
        if (t.Contains("Artifact", StringComparison.Ordinal)) return "artefactos";
        if (t.Contains("Enchantment", StringComparison.Ordinal)) return "encantamientos";
        return "otras";
    }

    /// <summary>Abre un mazo de la lista: sus cartas con su grupo y su coste (de la base de Arena) y las sinergias entre ellas. Sin red.</summary>
    internal static MazoAbierto? CasaAbrir(int indice)
    {
        if (MazoDeCasaEn(indice) is not { } m) return null;
        var grps = m.Cartas.Select(c => c.Grp).Where(g => g > 0).Distinct().ToArray();
        Dictionary<int, CartaArena> datos;
        try { datos = CartasLocales.De(grps); } catch { datos = new(); }
        var extra = Extra(grps);
        var comandante = ComandanteDe(m, extra);
        var cartas = m.Cartas.GroupBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var c = g.First();
            datos.TryGetValue(c.Grp, out var d);
            extra.TryGetValue(c.Grp, out var e);
            var grupo = comandante is not null && string.Equals(c.Nombre, comandante, StringComparison.OrdinalIgnoreCase) ? "comandante" : d is null ? "otras" : GrupoDe(d.Tipo);
            return new CartaVista(g.Sum(x => x.N), c.Nombre, c.Grp, grupo, d?.Coste ?? "", d?.Cmc ?? 0, e?.Rareza ?? 0, c.Grp > 0, e is { SoloDigital: true, Rebalanceada: false }, e?.Identidad ?? "");
        }).ToList();
        Dictionary<string, List<(string Regla, string Con)>> sinergias;
        try { sinergias = AmenazasLocales.DelMazo(datos.Values); } catch { sinergias = new(StringComparer.OrdinalIgnoreCase); }
        return new MazoAbierto(indice, m.Nombre, m.Propio, FormatoDe(m, extra), comandante, cartas, sinergias, cartas.Sum(c => c.N));
    }

    /// <summary>
    /// Con las fichas de Scryfall ya llegadas: las cartas que Arena no conoce
    /// (las de papel de un mazo pegado) cogen de ahí su grupo y su coste, y si
    /// el mazo aún no tiene formato se le pone el más estrecho en el que valen
    /// todas sus cartas.
    /// </summary>
    internal static MazoAbierto CasaConFichas(MazoAbierto m, Dictionary<string, MazoLocal.Ficha> fichas)
    {
        // Sin la base del juego, que una carta esté en Arena lo dice Scryfall: la que vale en Timeless.
        var sinBase = !HayBaseDeCartas;
        var cartas = m.Cartas.Select(c => c.Grp > 0 || !fichas.TryGetValue(c.Nombre, out var f) || f.Tipo is null ? c
            : c with { Grupo = c.Grupo == "comandante" ? c.Grupo : GrupoDe(f.Tipo), Coste = f.Coste ?? "", Cmc = CartasLocales.Cmc(f.Coste ?? ""), Identidad = f.Identidad ?? "", EnArena = sinBase && f.Legal?.Contains("timeless") == true }).ToList();
        var formato = m.Formato;
        if (formato.Length == 0)
        {
            var sinBasicas = m.Cartas.Where(c => !BASICAS.Contains(c.Nombre)).ToList();
            var conFicha = sinBasicas.Select(c => fichas.GetValueOrDefault(c.Nombre)).Where(f => f?.Legal is not null).ToList();
            if (conFicha.Count > 0 && conFicha.Count >= sinBasicas.Count * 0.9)
                formato = new[] { "standard", "pioneer", "alchemy", "historic", "timeless" }.FirstOrDefault(id => conFicha.All(f => f!.Legal!.Contains(id))) ?? "";
        }
        return m with { Cartas = cartas, Formato = formato };
    }

    /// <summary>El nombre de una regla de sinergia en el idioma del programa.</summary>
    internal static string CasaRegla(string regla) => NombreRegla(regla);

    /// <summary>Cambia el formato de un mazo: en el propio, dentro de él; en uno de Arena, en las notas del programa.</summary>
    internal static void CasaPonerFormato(int indice, string formato)
    {
        if (MazoDeCasaEn(indice) is not { } m || FormatoPorId(formato) is null) return;
        try
        {
            if (m.Propio)
            {
                var propios = LeerPropios();
                var i = propios.FindIndex(p => p.Nombre == m.Nombre);
                if (i >= 0) { propios[i] = propios[i] with { Formato = formato }; GuardarPropios(propios); }
            }
            else
            {
                var notas = LeerNotas();
                notas[m.Nombre] = formato;
                Directory.CreateDirectory(CarpetaDeDatos);
                File.WriteAllText(FicheroNotas, JsonSerializer.Serialize(notas, JsonOpciones));
            }
            mazosDeCasa[indice] = m with { Formato = formato };
        }
        catch { /* se queda para esta sesión */ }
    }

    /// <summary>Borra un mazo propio (los de Arena no: son los del juego).</summary>
    internal static bool CasaBorrarMazo(int indice)
    {
        if (MazoDeCasaEn(indice) is not { Propio: true } m) return false;
        var propios = LeerPropios();
        return propios.RemoveAll(p => p.Nombre == m.Nombre) > 0 && GuardarPropios(propios);
    }

    // ── pegar un mazo ─────────────────────────────────────────────────────

    /// <summary>«4 Lightning Bolt (STA) 42», «4x Lightning Bolt», «Lightning Bolt»: cuántas (1 si no lo dice), el nombre y, si viene, la edición.</summary>
    private static readonly Regex LineaDeLista = new(@"^\s*(?:(\d{1,3})\s*[xX]?\s+)?(.+?)(?:\s+\(([A-Za-z0-9_]{2,8})\)(?:\s+\S+)?)?\s*$", RegexOptions.Compiled);

    /// <summary>Lo que salió de guardar un mazo pegado: su índice en la lista (-1 si no se guardó), cuántas cartas, las líneas que no se reconocieron y si aquello era una idea y no una lista.</summary>
    internal sealed record MazoNuevo(int Indice, int Cartas, List<string> Desconocidas, bool EsIdea);

    /// <summary>
    /// UN MAZO NUEVO A PARTIR DE UN TEXTO PEGADO: la lista como la exporta
    /// Arena (con sus «Commander» y «Deck»), como la de cualquier web («4x
    /// Carta») o un nombre por línea. Las cartas que Arena no conoce se
    /// preguntan a Scryfall: si existen, entran como cartas de papel. El
    /// banquillo no entra. Si no hay ni una carta reconocible, no es una lista:
    /// es una idea para el creador (y entonces no se pregunta nada a nadie).
    /// </summary>
    internal static async Task<MazoNuevo> CasaNuevoMazo(string nombre, string texto, CancellationToken ct)
    {
        string? titulo = null, comandante = null;
        var zona = "deck";
        var cartas = new List<(string Nombre, int N)>();
        var dudosas = new List<(string Nombre, int N, bool ConCuenta, bool Comandante)>();
        foreach (var bruta in texto.Split('\n').Take(600))
        {
            var linea = bruta.Trim();
            if (linea.Length == 0) continue;
            if (linea.StartsWith("//", StringComparison.Ordinal) || linea.StartsWith('#')) { titulo ??= linea.TrimStart('/', '#', ' ').Trim(); continue; }
            var baja = linea.ToLowerInvariant().TrimEnd(':');
            if (baja is "deck" or "commander" or "companion" or "sideboard" or "maybeboard" or "about" or "mainboard" or "main") { zona = baja is "mainboard" or "main" ? "deck" : baja; continue; }
            if (zona == "about") { if (baja.StartsWith("name ", StringComparison.Ordinal)) titulo = linea[5..].Trim(); continue; }
            if (zona is "sideboard" or "maybeboard" or "companion") continue;
            if (LineaDeLista.Match(linea) is not { Success: true } m) continue;
            var n = int.TryParse(m.Groups[1].Value, out var cuenta) ? Math.Clamp(cuenta, 1, 99) : 1;
            var carta = m.Groups[2].Value.Trim();
            if (carta.Length is < 2 or > 80) continue;
            if (CartaPorNombre(carta) is { } conocida)
            {
                cartas.Add((conocida.Nombre, n));
                if (zona == "commander") comandante ??= conocida.Nombre;
            }
            else dudosas.Add((carta, n, m.Groups[1].Success, zona == "commander"));
        }

        var desconocidas = new List<string>();
        // Lo que Arena no conoce: sólo si aquello ya parece una lista (hay cartas reconocidas o las líneas traen su número).
        if (dudosas.Count > 0 && (cartas.Count > 0 || dudosas.All(d => d.ConCuenta)) && dudosas.Count <= 150)
        {
            Dictionary<string, MazoLocal.Ficha> fichas;
            try { fichas = await MazoLocal.PorNombre(dudosas.Select(d => d.Nombre), ct); }
            catch (OperationCanceledException) { throw; }
            catch { fichas = new(); }
            foreach (var d in dudosas)
                if (fichas.TryGetValue(d.Nombre, out var f))
                {
                    cartas.Add((f.Nombre, d.N));
                    if (d.Comandante) comandante ??= f.Nombre;
                }
                else desconocidas.Add(d.Nombre);
        }
        else desconocidas.AddRange(dudosas.Select(d => d.Nombre));

        if (cartas.Count == 0) return new MazoNuevo(-1, 0, desconocidas.Take(8).ToList(), EsIdea: texto.Trim().Length >= 8);

        var juntas = cartas.GroupBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).Select(g => new CartaPropia(g.First().Nombre, g.Sum(x => x.N))).ToArray();
        var indice = GuardarMazoPropio(nombre.Trim().Length > 0 ? nombre.Trim() : titulo ?? "", null, comandante, juntas);
        return new MazoNuevo(indice, juntas.Sum(c => c.N), desconocidas.Take(8).ToList(), false);
    }

    /// <summary>Guarda un mazo propio con un nombre que no pise a otro, arriba del todo. Devuelve su índice en la lista de la ventana (-1 si no se pudo).</summary>
    /// <summary>
    /// EL MAZO DE UN RIVAL, GUARDADO COMO PROPIO (el usuario, 2027-01-01: «al
    /// finalizar, una opción de: ¿te gusta el mazo del contrario? ¿quieres saber
    /// cuál es? Y que se pueda copiar, el mazo previsible de los conocidos más
    /// parecidos»). Son sólo las cartas que enseñó, una de cada; con él va la
    /// idea que el creador usará al mejorarlo. Devuelve el nombre con el que
    /// quedó guardado, o null si no se pudo.
    /// </summary>
    internal static string? GuardarMazoDelRival(string nombre, string? formato, string? comandante, string[] cartas)
    {
        var lista = cartas.Distinct(StringComparer.OrdinalIgnoreCase).Select(n => new CartaPropia(n, 1)).ToList();
        if (comandante is { Length: > 0 } && !lista.Any(c => c.Nombre.Equals(comandante, StringComparison.OrdinalIgnoreCase))) lista.Insert(0, new CartaPropia(comandante, 1));
        return MazoDeCasaEn(GuardarMazoPropio(nombre, formato, comandante, lista.ToArray(), Textos.T("rival_mazo_idea")))?.Nombre;
    }

    /// <summary>La idea con la que se guardó un mazo propio, para el creador; null si no lleva.</summary>
    internal static string? CasaIdeaDe(int indice) =>
        MazoDeCasaEn(indice) is { Propio: true } m ? LeerPropios().FirstOrDefault(p => p.Nombre == m.Nombre)?.Idea : null;

    private static int GuardarMazoPropio(string nombre, string? formato, string? comandante, CartaPropia[] cartas, string? idea = null)
    {
        var propios = LeerPropios();
        var libre = NombreLibre(nombre, propios);
        propios.Insert(0, new MazoPropio(libre, formato, comandante, cartas, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), idea));
        if (!GuardarPropios(propios)) return -1;
        CasaMazos();
        return CasaIndiceDe(libre);
    }

    /// <summary>El nombre pedido, limpio y sin pisar el de otro mazo: si ya lo hay, con un número detrás («Vampiros», «Vampiros (2)»).</summary>
    private static string NombreLibre(string nombre, List<MazoPropio> propios, string? salvo = null)
    {
        var ocupados = propios.Select(p => p.Nombre).Concat(MazosVistos().Select(v => v.Nombre)).Where(n => n != salvo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var limpio = Regex.Replace(nombre, @"\s+", " ").Trim();
        if (limpio.Length > 60) limpio = limpio[..60].Trim();
        if (limpio.Length == 0) limpio = Textos.T("nuevo_sin_nombre");
        if (!ocupados.Contains(limpio)) return limpio;
        // De «Vampiros (2)» sale «Vampiros (3)», no «Vampiros (2) (2)».
        var raiz = Regex.Replace(limpio, @"\s\(\d{1,3}\)$", "");
        var libre = limpio;
        for (var i = 2; ocupados.Contains(libre) && i < 500; i++) libre = $"{raiz} ({i})";
        return libre;
    }

    /// <summary>Le cambia el nombre a un mazo del programa (los de Arena se llaman como en el juego). En blanco, se queda el que tenía. Devuelve su índice, o -1 si no se pudo.</summary>
    internal static int CasaRenombrar(int indice, string nombre)
    {
        if (MazoDeCasaEn(indice) is not { Propio: true } m) return -1;
        var propios = LeerPropios();
        var i = propios.FindIndex(p => p.Nombre == m.Nombre);
        if (i < 0) return -1;
        var nuevo = nombre.Trim().Length == 0 ? m.Nombre : NombreLibre(nombre, propios, salvo: m.Nombre);
        if (nuevo == m.Nombre) return indice;
        propios[i] = propios[i] with { Nombre = nuevo };
        if (!GuardarPropios(propios)) return -1;
        CasaMazos();
        return CasaIndiceDe(nuevo);
    }

    // ── copiar y comprar, el mazo entero o las cartas elegidas ────────────

    /// <summary>Una carta de un mazo con lo que hace falta para escribirla en una lista o comprarla.</summary>
    private sealed record CartaDeMazo(int N, string Nombre, string Set, string Numero, bool SoloDigital, bool Rebalanceada);

    private static List<CartaDeMazo> CartasDe(MazoUnido m)
    {
        var extra = Extra(m.Cartas.Select(c => c.Grp));
        return m.Cartas.GroupBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var c = g.First();
            extra.TryGetValue(c.Grp, out var e);
            return new CartaDeMazo(g.Sum(x => x.N), c.Nombre, e?.Set ?? "", e?.Numero ?? "", e?.SoloDigital ?? false, e?.Rebalanceada ?? false);
        }).OrderBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Las cartas de las que se habla: el mazo entero o, con <paramref name="soloEstas"/>, las elegidas (las que no son del mazo, las que le faltan para un combo, a una copia).</summary>
    private static List<CartaDeMazo> CartasElegidas(MazoUnido m, IReadOnlyCollection<string>? soloEstas)
    {
        var todas = CartasDe(m);
        if (soloEstas is null) return todas;
        var claves = soloEstas.Select(ClaveDeNombre).ToHashSet();
        var salida = todas.Where(c => claves.Contains(ClaveDeNombre(c.Nombre))).ToList();
        foreach (var n in soloEstas.Where(n => !todas.Any(c => ClaveDeNombre(c.Nombre) == ClaveDeNombre(n))))
        {
            if (CartaPorNombre(n) is { } carta && Extra([carta.Grp]).TryGetValue(carta.Grp, out var e))
                salida.Add(new CartaDeMazo(1, carta.Nombre, e.Set, e.Numero, e.SoloDigital, e.Rebalanceada));
            else salida.Add(new CartaDeMazo(1, n, "", "", false, false));
        }
        return salida;
    }

    /// <summary>
    /// El mazo (o las cartas elegidas) al portapapeles, en el formato de
    /// importar de Arena. El mazo entero con comandante lleva su «Commander»
    /// aparte, que es como Arena lo importa en Brawl.
    /// </summary>
    internal static bool CasaCopiarCartas(int indice, IReadOnlyCollection<string>? soloEstas)
    {
        if (MazoDeCasaEn(indice) is not { } m) return false;
        static string Linea(CartaDeMazo c) => $"{c.N} {c.Nombre}" + (c.Set.Length > 0 ? $" ({c.Set})" + (c.Numero.Length > 0 ? " " + c.Numero : "") : "");
        var cartas = CartasElegidas(m, soloEstas);
        if (cartas.Count == 0) return false;
        var nl = Environment.NewLine;
        var comandante = soloEstas is null ? ComandanteDe(m, Extra(m.Cartas.Select(c => c.Grp))) : null;
        var elComandante = comandante is null ? null : cartas.FirstOrDefault(c => string.Equals(c.Nombre, comandante, StringComparison.OrdinalIgnoreCase));
        var texto = elComandante is not null
            ? "Commander" + nl + Linea(elComandante) + nl + nl + "Deck" + nl + string.Join(nl, cartas.Where(c => c != elComandante).Select(Linea))
            : (soloEstas is null ? "Deck" + nl : "") + string.Join(nl, cartas.Select(Linea));
        return AlPortapapeles(texto);
    }

    // ── las ilustraciones y las fotos de las cartas ───────────────────────

    private static JsonObject? direccionesDeImagen;
    private static readonly object candadoImagenes = new();
    private static string FicheroDeImagenes => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MtgCornerArenaBridge", "imagenes.json");

    /// <summary>Las direcciones ya sabidas de la ilustración y la foto de cada carta: así, la segunda vez, no se pregunta a Scryfall (y sin red salen las que ya están en disco).</summary>
    private static JsonObject DireccionesDeImagen()
    {
        if (direccionesDeImagen is not null) return direccionesDeImagen;
        try { direccionesDeImagen = JsonNode.Parse(File.ReadAllText(FicheroDeImagenes)) as JsonObject; } catch { /* sin fichero todavía */ }
        return direccionesDeImagen ??= new JsonObject();
    }

    private static void ApuntarImagenes(IEnumerable<KeyValuePair<string, MazoLocal.Ficha>> fichas)
    {
        var cambio = false;
        lock (candadoImagenes)
        {
            var todas = DireccionesDeImagen();
            if (todas.Count > 6000) { todas.Clear(); cambio = true; }
            foreach (var (nombre, f) in fichas)
            {
                if (f.Arte is null && f.Imagen is null) continue;
                var clave = ClaveDeNombre(nombre);
                if (todas.ContainsKey(clave)) continue;
                todas[clave] = new JsonArray(f.Arte, f.Imagen);
                cambio = true;
            }
            if (!cambio) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FicheroDeImagenes)!);
                File.WriteAllText(FicheroDeImagenes, todas.ToJsonString());
            }
            catch { /* sin guardar: vale para esta sesión */ }
        }
    }

    /// <summary>
    /// La ilustración recortada (o la foto entera) de unas cartas, ya en
    /// disco: avisa de cada una según llega. Las direcciones que no se saben
    /// se piden a Scryfall todas de una vez; las imágenes están en su almacén,
    /// que no tiene límite, y se bajan de cuatro en cuatro.
    /// </summary>
    internal static async Task CasaImagenes(IReadOnlyCollection<string> nombres, bool entera, Action<string, string> alLlegar, CancellationToken ct)
    {
        var direcciones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sinDireccion = new List<string>();
        lock (candadoImagenes)
        {
            var todas = DireccionesDeImagen();
            foreach (var n in nombres)
                if ((todas[ClaveDeNombre(n)] as JsonArray)?[entera ? 1 : 0]?.ToString() is { Length: > 0 } u) direcciones[n] = u;
                else sinDireccion.Add(n);
        }
        if (sinDireccion.Count > 0)
        {
            var fichas = await MazoLocal.PorNombre(sinDireccion, ct);
            ApuntarImagenes(fichas);
            foreach (var n in sinDireccion)
                if (fichas.TryGetValue(n, out var f) && (entera ? f.Imagen : f.Arte) is { Length: > 0 } u) direcciones[n] = u;
        }
        using var turno = new SemaphoreSlim(4);
        await Task.WhenAll(direcciones.Select(async p =>
        {
            await turno.WaitAsync(ct);
            try { if (await BajarImagen(p.Value) is { } fichero) alLlegar(p.Key, fichero); }
            catch { /* esa se queda sin imagen */ }
            finally { turno.Release(); }
        }));
    }

    /// <summary>Las fichas de Scryfall de las cartas de un mazo (precio, página, legalidad), de una o dos preguntas; de paso se apuntan sus imágenes.</summary>
    internal static async Task<Dictionary<string, MazoLocal.Ficha>> CasaFichas(IReadOnlyCollection<string> nombres, CancellationToken ct)
    {
        var fichas = await MazoLocal.PorNombre(nombres, ct);
        ApuntarImagenes(fichas);
        return fichas;
    }

    // ── abrir la ventana en un mazo, desde la columna del juego ───────────

    private static string FicheroAbrirMazo => Path.Combine(CarpetaDeDatos, "abrir-mazo.txt");

    /// <summary>
    /// «MEJORAR» EN LA COLUMNA ABRE EL PROGRAMA EN ESE MAZO (el usuario,
    /// 2027-01-01: «se puede quedar lo de mejorar pero que entonces lance el
    /// exe con la sección de mejorar en lugar de hacerlo en el juego»). El
    /// nombre del mazo no viaja por la línea de órdenes (lleva comillas y de
    /// todo): se deja en un fichero y la ventana lo recoge.
    /// </summary>
    private static void AbrirProgramaEnMazo(string mazo, string? carta = null)
    {
        // Primera línea, el mazo; segunda, la carta que se quiere ver en él (si se pulsó una).
        try { Directory.CreateDirectory(CarpetaDeDatos); File.WriteAllText(FicheroAbrirMazo, mazo + "\n" + (carta ?? "")); } catch { /* se abrirá en el inicio */ }
        try { if ((CopiaInstalada() ?? Environment.ProcessPath) is { } exe) Process.Start(new ProcessStartInfo(exe, "--abrir-mazo") { UseShellExecute = true }); }
        catch { /* sin ventana */ }
    }

    /// <summary>El mazo (y la carta, si se pulsó una) que la columna pidió abrir hace un momento, y se olvida; null si no hay recado o es viejo.</summary>
    internal static (string Mazo, string? Carta)? CasaMazoPedido()
    {
        try
        {
            if (!File.Exists(FicheroAbrirMazo)) return null;
            var reciente = DateTime.UtcNow - File.GetLastWriteTimeUtc(FicheroAbrirMazo) < TimeSpan.FromSeconds(45);
            var lineas = File.ReadAllText(FicheroAbrirMazo).Split('\n');
            File.Delete(FicheroAbrirMazo);
            var mazo = lineas[0].Trim();
            if (!reciente || mazo.Length == 0) return null;
            return (mazo, lineas.Length > 1 && lineas[1].Trim().Length > 0 ? lineas[1].Trim() : null);
        }
        catch { return null; }
    }

    // ── lo guardado de Arena ──────────────────────────────────────────────

    /// <summary>Cuándo se guardó por última vez cada lista de Arena en la carpeta del programa («coleccion», «mazos», «comodines»); null si aún no.</summary>
    internal static DateTime? CasaGuardadoEl(string que)
    {
        try
        {
            var fichero = Path.Combine(CarpetaDeListas(), que switch { "coleccion" => "MTG Arena collection.txt", "mazos" => "MTG Arena decks.txt", _ => "MTG Arena wildcards.txt" });
            return File.Exists(fichero) ? File.GetLastWriteTime(fichero) : null;
        }
        catch { return null; }
    }

    /// <summary>Los cuatro comodines (comunes, infrecuentes, raras, míticas), del registro de Arena; null si no están.</summary>
    internal static int[]? CasaComodines()
    {
        if (ComodinesDelRegistro() is not { } c) return null;
        int N(string k) => c[k]?.GetValue<int>() ?? 0;
        return [N("comunes"), N("infrecuentes"), N("raras"), N("miticas")];
    }

    // ── el creador de mazos, con la IA de cada uno ────────────────────────

    /// <summary>Un cambio propuesto: la carta que sale, la que entra, por qué, la rareza de la que entra (2 común … 5 mítica) y si ya se tiene.</summary>
    internal sealed record CambioDeMazo(string Sale, string Entra, string PorQue, int Rareza, bool LaTengo);

    /// <summary>
    /// Lo que salió del creador. Con <c>MazoNuevo</c> &gt;= 0 ya hay un mazo
    /// nuevo guardado (se pidió uno entero); si no, son <c>Cambios</c> para
    /// elegir. <c>Dicho</c> es el resumen de la IA (o, si no fue bien, por qué).
    /// </summary>
    internal sealed record Propuesta(bool Bien, string Dicho, List<CambioDeMazo> Cambios, int MazoNuevo, List<string> Descartadas, bool ConColeccion);

    /// <summary>
    /// La colección de la persona, por nombre de carta (hasta cuatro de cada
    /// una): de la memoria de Arena si está abierto y se deja leer sin pedir
    /// permiso de administrador; si no, de la última que se guardó en la
    /// carpeta del programa. null si no hay ninguna de las dos.
    /// </summary>
    private static async Task<Dictionary<string, int>?> ColeccionDeCasa()
    {
        try
        {
            var leida = await Task.Run(() => LectorArena.LeerColeccion(out _));
            if (leida is { Length: > 0 })
            {
                var porGrp = leida.GroupBy(c => c.ArenaId).ToDictionary(g => g.Key, g => g.Max(c => c.Cantidad));
                var nombres = BaseArena.Nombres(porGrp.Keys.Where(g => g > 0));
                var tengo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var (grp, n) in porGrp)
                    if (nombres.TryGetValue(grp, out var nombre)) tengo[nombre] = Math.Min(4, tengo.GetValueOrDefault(nombre) + n);
                if (tengo.Count > 0) return tengo;
            }
        }
        catch { /* a la guardada */ }
        try
        {
            var fichero = Path.Combine(CarpetaDeListas(), "MTG Arena collection.txt");
            if (File.Exists(fichero))
            {
                var tengo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var linea in File.ReadLines(fichero))
                    if (LineaDeLista.Match(linea) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n))
                    {
                        var carta = m.Groups[2].Value.Trim();
                        tengo[carta] = Math.Min(4, tengo.GetValueOrDefault(carta) + n);
                    }
                if (tengo.Count > 0) return tengo;
            }
        }
        catch { /* sin colección */ }
        return null;
    }

    private static readonly Dictionary<char, string> BASICA_DE = new() { ['W'] = "Plains", ['U'] = "Island", ['B'] = "Swamp", ['R'] = "Mountain", ['G'] = "Forest" };

    /// <summary>El JSON de la respuesta de una IA, aunque venga envuelto en texto o entre marcas de código.</summary>
    private static JsonNode? JsonDeRespuesta(string respuesta)
    {
        var desde = respuesta.IndexOf('{');
        var hasta = respuesta.LastIndexOf('}');
        if (desde < 0 || hasta <= desde) return null;
        try { return JsonNode.Parse(respuesta[desde..(hasta + 1)], null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch { return null; }
    }

    /// <summary>
    /// PIDE A LA IA DE LA PERSONA QUE MEJORE UN MAZO (o que monte uno entero,
    /// si el mazo está a medias o sólo hay una idea) Y COMPRUEBA LO QUE
    /// CONTESTA. Lo primero que se le pide mirar son los combos a una carta y
    /// las sinergias (el usuario: «que lo que más cuente sea los combos o
    /// sinergias»). Sólo se dan por buenas las cartas que existen en Arena,
    /// valen en el formato (Scryfall), caben en la identidad del comandante y,
    /// si no se quieren gastar comodines, ya se tienen.
    /// </summary>
    /// <param name="tope">Cuántos comodines deja gastar de cada tipo, de comunes a míticos. Sin decirlo, los que haya; si no se sabe cuántos hay, sin tope.</param>
    internal static async Task<Propuesta> CasaProponer(int indice, string formatoId, string idea, bool conComodines, Action<string> progreso, CancellationToken ct,
        Action<string>? razonar = null, string? nombre = null, int[]? tope = null)
    {
        static Propuesta Mal(string porque) => new(false, porque, [], -1, [], false);
        if (Ia.Actual is null) return Mal(Textos.T("creador_sin_ia"));
        var formato = FormatoPorId(formatoId) ?? FORMATOS_DE_MAZO.First(f => f.Id == "historic");
        var mazo = indice >= 0 ? CasaAbrir(indice) : null;
        var unido = MazoDeCasaEn(indice);
        var conBase = HayBaseDeCartas;
        if (!conBase && mazo is not null)
        {
            try { mazo = CasaConFichas(mazo, await MazoLocal.PorNombre(mazo.Cartas.Select(c => c.Nombre), ct)); }
            catch (OperationCanceledException) { throw; }
            catch { /* sin fichas: con los nombres */ }
        }
        var crear = mazo is null || mazo.Total < formato.Cartas * 0.6;
        idea = Regex.Replace(idea ?? "", @"\s+", " ").Trim();
        if (idea.Length > 400) idea = idea[..400];

        progreso(Textos.T("creador_leyendo"));
        var tengo = await ColeccionDeCasa();
        var suyos = tope ?? CasaComodines();
        var comodines = suyos ?? [999, 999, 999, 999];

        var casi = new List<MazoLocal.ComboDelMazo>();
        if (mazo is not null && !crear)
            try { if (await CasaCombos(indice, ct) is { } c) casi = c.AUna; }
            catch (OperationCanceledException) { throw; }
            catch { /* sin combos */ }

        var datos = mazo is null ? new Dictionary<int, CartaArena>() : CartasLocales.De(mazo.Cartas.Select(c => c.Grp));
        var enMazo = (mazo?.Cartas.Select(c => ClaveDeNombre(c.Nombre)) ?? []).ToHashSet();

        // La identidad en la que hay que quedarse: la del comandante, o los colores que ya lleva el mazo.
        string? identidad = null;
        if (formato.Comandante && mazo?.Comandante is { } com && CartaPorNombre(com) is { } cc && Extra([cc.Grp]).TryGetValue(cc.Grp, out var ec)) identidad = ec.Identidad;
        else if (formato.Comandante && !conBase && mazo?.Cartas.FirstOrDefault(c => c.Grupo == "comandante")?.Identidad is { Length: > 0 } suIdentidad) identidad = suIdentidad;
        else if (!formato.Comandante && mazo is not null && !crear) identidad = string.Concat(mazo.Cartas.Where(c => c.Grupo != "tierras").SelectMany(c => c.Identidad).Distinct());

        // Lo que tiene y puede entrar: de su colección, en esos colores y que no esté ya en el mazo.
        var mias = new List<(string Nombre, ExtraDeCarta E, int Grp)>();
        if (tengo is not null)
        {
            var conCarta = tengo.Keys.Select(n => (Nombre: n, Carta: CartaPorNombre(n))).Where(x => x.Carta is not null).ToList();
            var extra = Extra(conCarta.Select(x => x.Carta!.Value.Grp));
            foreach (var x in conCarta)
            {
                var grp = x.Carta!.Value.Grp;
                if (!extra.TryGetValue(grp, out var e) || e.Basica) continue;
                if (identidad is not null && !e.Identidad.All(identidad.Contains)) continue;
                if (enMazo.Contains(ClaveDeNombre(x.Nombre))) continue;
                mias.Add((x.Nombre, e, grp));
            }
        }
        // En los formatos que rotan, las más nuevas primero (son las que siguen valiendo); en los demás, las más raras.
        var rota = formato.Id is "standard" or "alchemy" or "standardbrawl";
        var bolsa = (rota ? mias.OrderByDescending(x => x.Grp) : mias.OrderByDescending(x => x.E.Rareza).ThenByDescending(x => x.Grp)).Take(crear ? 900 : 600).ToList();

        var reglas = formato.Comandante
            ? $"{formato.Nombre}: exactly {formato.Cartas} cards INCLUDING the commander, one copy of each card except basic lands, every card within the commander's colour identity."
            : $"{formato.Nombre}: {formato.Cartas} cards, up to 4 copies of each card except basic lands.";
        var p = new StringBuilder();
        p.AppendLine("You are an expert Magic: The Gathering deck builder for MTG Arena.");
        p.AppendLine($"FORMAT: {reglas} Only cards that exist on MTG Arena and are legal in {formato.Nombre}.");
        if (mazo?.Comandante is { } comandante && formato.Comandante) p.AppendLine($"COMMANDER: {comandante} (colour identity: {(identidad is { Length: > 0 } ? identidad : "colourless")}).");
        if (idea.Length > 0) p.AppendLine($"WHAT THE PLAYER WANTS: {idea}");
        else if (mazo is not { Cartas.Count: > 0 })
            p.AppendLine("THE PLAYER HAS NO PREFERENCE: you choose the colours and the strategy. Pick the strongest deck for this format that "
                + (tengo is null ? "can be built with widely played cards." : "the cards the player owns can support."));
        if (!crear)
        {
            p.AppendLine("TASK: improve the deck below with a few swaps. PRIORITIES, in this order: 1) complete the combos the deck is one card away from, 2) add cards that synergise with what the deck already does and cut the cards that do not, 3) fix the mana curve and the land count.");
            p.AppendLine($"DECK «{mazo!.Nombre}» ({mazo.Total} cards; count, name, mana cost, type):");
            foreach (var c in mazo.Cartas.OrderBy(c => Array.IndexOf(GRUPOS_DE_MAZO, c.Grupo)).ThenBy(c => c.Cmc))
                p.AppendLine($"{c.N} {c.Nombre}" + (datos.TryGetValue(c.Grp, out var d) ? $" | {d.Coste} | {d.Tipo.Split('\u2014')[0].Trim()}" : ""));
            if (casi.Count > 0)
            {
                p.AppendLine("COMBOS THE DECK IS ONE CARD AWAY FROM (source: Commander Spellbook):");
                foreach (var c in casi.Take(10)) p.AppendLine($"- missing \"{c.Falta}\" to go with {string.Join(" + ", c.Piezas.Where(x => x != c.Falta))}: {c.Resultado}");
            }
            var porRegla = mazo.Sinergias.SelectMany(s => s.Value.Select(v => (v.Regla, Carta: s.Key))).GroupBy(x => x.Regla).ToList();
            if (porRegla.Count > 0)
            {
                p.AppendLine("SYNERGIES ALREADY IN THE DECK:");
                foreach (var g in porRegla.Take(6)) p.AppendLine($"- {g.Key}: {string.Join(", ", g.Select(x => x.Carta).Distinct().Take(8))}");
            }
        }
        else
        {
            p.AppendLine("TASK: build a complete, playable deck with a sensible mana curve and the right number of lands (basic lands included in the list).");
            if (mazo is { Cartas.Count: > 0 })
            {
                p.AppendLine("CARDS THAT MUST BE IN THE DECK (the player's starting point):");
                foreach (var c in mazo.Cartas) p.AppendLine($"{c.N} {c.Nombre}");
            }
        }
        if (tengo is null) p.AppendLine("THE PLAYER'S COLLECTION IS UNKNOWN: use any card that exists on MTG Arena.");
        else
        {
            p.AppendLine(crear ? "CARDS THE PLAYER OWNS (build mostly from these; basic lands are unlimited):" : "CARDS THE PLAYER OWNS AND ARE NOT IN THE DECK (pick from these first):");
            p.AppendLine(string.Join("; ", bolsa.Select(x => x.Nombre)));
            p.AppendLine(conComodines && suyos is null
                ? "The player may craft some cards that are not owned, but it is not known how many wildcards there are: prefer owned cards and craft only where it clearly matters."
                : conComodines
                ? $"WILDCARDS the player can spend on cards not owned: {comodines[3]} mythic, {comodines[2]} rare, {comodines[1]} uncommon, {comodines[0]} common. Spend them only where it clearly matters."
                : "The player will NOT spend wildcards: use ONLY owned cards and basic lands.");
        }
        p.AppendLine("Card names in English, exactly as printed. Do not invent cards.");
        var lengua = IdiomaEnIngles();
        if (crear)
            p.AppendLine("ANSWER WITH JSON ONLY, no markdown, in this shape: {\"summary\": \"<two sentences in " + lengua + " on how the deck wins>\", \"commander\": \"<commander name, or empty>\", \"deck\": [{\"n\": 1, \"card\": \"<name>\"}]}");
        else
            p.AppendLine("Propose at most 10 swaps. Each swap removes ONE card that is in the deck and adds ONE card that is not in it. Never remove the commander. ANSWER WITH JSON ONLY, no markdown, in this shape: {\"summary\": \"<two sentences in " + lengua + ">\", \"changes\": [{\"out\": \"<card to remove>\", \"in\": \"<card to add>\", \"why\": \"<one short sentence in " + lengua + ">\"}]}");

        var descartadas = new List<string>();
        var cambios = new List<CambioDeMazo>();
        var resumen = "";
        var pregunta = p.ToString();

        // Hasta dos vueltas: si casi todo lo propuesto no vale, se le dice qué falló y se le pide otra vez.
        for (var vuelta = 0; vuelta < 2; vuelta++)
        {
            progreso(Textos.T("creador_preguntando"));
            // razonar: lo que el modelo va pensando, según llega, para enseñarlo en la ventana.
            if (vuelta > 0) razonar?.Invoke("\n\n");
            var respuesta = await Ia.Preguntar(pregunta, crear ? 7000 : 3500, ct, () => progreso(Textos.T("creador_pensando")), razonar);
            if (JsonDeRespuesta(respuesta) is not { } json) { if (vuelta == 0 && cambios.Count == 0) { pregunta = p + "Your previous answer was not valid JSON. Answer with the JSON object only."; continue; } break; }
            if (json["summary"]?.ToString() is { Length: > 0 } r) resumen = r.Trim();
            progreso(Textos.T("creador_comprobando"));

            if (crear) return await MontarMazoEntero(json, mazo, unido, formato, idea, nombre, resumen, tengo, conComodines, comodines, ct);

            // Sin la base del juego, las que entran se reconocen por su ficha de Scryfall.
            Dictionary<string, MazoLocal.Ficha>? deFuera = null;
            if (!conBase)
            {
                var entran = (json["changes"] as JsonArray ?? []).Select(cambio => cambio?["in"]?.ToString().Trim() ?? "").Where(t => t.Length > 0).ToList();
                deFuera = await MazoLocal.PorNombre(entran, ct);
                if (deFuera.Count == 0 && entran.Count > 0) return Mal(Textos.T("creador_sin_base"));
            }

            // Cada cambio: la que sale tiene que estar, la que entra tiene que existir en Arena, no estar ya y caber en los colores.
            var candidatos = new List<(string Sale, (int Grp, string Nombre) Entra, string PorQue)>();
            foreach (var x in json["changes"] as JsonArray ?? [])
            {
                var sale = x?["out"]?.ToString().Trim() ?? "";
                var entra = x?["in"]?.ToString().Trim() ?? "";
                if (entra.Length == 0 || sale.Length == 0) continue;
                if (Conocida(entra, deFuera) is not { } carta) { descartadas.Add($"{entra} ({Textos.T("creador_no_arena")})"); continue; }
                var laQueSale = mazo!.Cartas.FirstOrDefault(c => ClaveDeNombre(c.Nombre) == ClaveDeNombre(sale) || ClaveDeNombre(c.Nombre.Split(" // ")[0]) == ClaveDeNombre(sale.Split(" // ")[0]));
                if (laQueSale is null || laQueSale.Grupo == "comandante") continue;
                if (enMazo.Contains(ClaveDeNombre(carta.Nombre)) && formato.Unica) continue;
                if (cambios.Any(c => c.Entra == carta.Nombre || c.Sale == laQueSale.Nombre) || candidatos.Any(c => c.Entra.Nombre == carta.Nombre || c.Sale == laQueSale.Nombre)) continue;
                if (identidad is not null && formato.Comandante && Extra([carta.Grp]).TryGetValue(carta.Grp, out var e) && !e.Identidad.All(identidad.Contains))
                { descartadas.Add($"{carta.Nombre} ({Textos.T("creador_no_color")})"); continue; }
                if (identidad is not null && formato.Comandante && carta.Grp == 0 && deFuera?.GetValueOrDefault(entra)?.Identidad is { } susColores && !susColores.All(identidad.Contains))
                { descartadas.Add($"{carta.Nombre} ({Textos.T("creador_no_color")})"); continue; }
                candidatos.Add((laQueSale.Nombre, carta, x?["why"]?.ToString().Trim() ?? ""));
            }

            // Que valga en el formato: lo dice Scryfall. Si no contesta, no se juzga.
            Dictionary<string, MazoLocal.Ficha> fichas;
            try { fichas = await MazoLocal.PorNombre(candidatos.Select(c => c.Entra.Nombre), ct); }
            catch (OperationCanceledException) { throw; }
            catch { fichas = new(); }
            var gasto = new int[6];
            foreach (var c in cambios.Where(c => !c.LaTengo)) gasto[Math.Clamp(c.Rareza, 0, 5)]++;
            foreach (var c in candidatos)
            {
                if (fichas.TryGetValue(c.Entra.Nombre, out var f) && f.Legal is not null && !f.Legal.Contains(formato.Id))
                { descartadas.Add($"{c.Entra.Nombre} ({Textos.T("creador_no_formato", formato.Nombre)})"); continue; }
                var rareza = Extra([c.Entra.Grp]).TryGetValue(c.Entra.Grp, out var e) ? Math.Clamp(e.Rareza, 2, 5) : 2;
                var laTengo = tengo is null || tengo.GetValueOrDefault(c.Entra.Nombre) > 0;
                if (!laTengo)
                {
                    if (!conComodines) { descartadas.Add($"{c.Entra.Nombre} ({Textos.T("creador_no_tienes")})"); continue; }
                    if (gasto[rareza] >= comodines[rareza - 2]) { descartadas.Add($"{c.Entra.Nombre} ({Textos.T("creador_sin_comodin")})"); continue; }
                    gasto[rareza]++;
                }
                cambios.Add(new CambioDeMazo(c.Sale, c.Entra.Nombre, c.PorQue.Length > 160 ? c.PorQue[..160] + "\u2026" : c.PorQue, rareza, laTengo));
            }
            if (cambios.Count >= 3 || descartadas.Count < 2) break;
            pregunta = p + "YOUR PREVIOUS ANSWER HAD PROBLEMS. These cards cannot be used: " + string.Join("; ", descartadas.TakeLast(12)) + ". Propose different swaps, following every rule above.";
        }
        if (cambios.Count == 0) return new Propuesta(false, Textos.T("creador_nada") + (descartadas.Count > 0 ? " " + Textos.T("creador_descartadas", string.Join(", ", descartadas.Take(5))) : ""), [], -1, descartadas, tengo is not null);
        return new Propuesta(true, resumen, cambios, -1, descartadas.Distinct().ToList(), tengo is not null);
    }

    /// <summary>
    /// Con un mazo entero contestado por la IA: se queda lo que vale (existe en
    /// Arena, es legal, cabe en los colores, se tiene o hay comodín), se ajusta
    /// al tamaño del formato con tierras básicas y se guarda como mazo propio.
    /// </summary>
    private static async Task<Propuesta> MontarMazoEntero(JsonNode json, MazoAbierto? semilla, MazoUnido? unido, FormatoDeMazo formato, string idea, string? nombrePuesto, string resumen,
        Dictionary<string, int>? tengo, bool conComodines, int[] comodines, CancellationToken ct)
    {
        var descartadas = new List<string>();
        // Sin la base del juego, cada carta se reconoce por su ficha de Scryfall (ver Conocida).
        Dictionary<string, MazoLocal.Ficha>? deFuera = null;
        if (!HayBaseDeCartas)
        {
            var dichas = (json["deck"] as JsonArray ?? []).Select(linea => linea?["card"]?.ToString().Trim() ?? "")
                .Append(json["commander"]?.ToString().Trim() ?? "").Append(semilla?.Comandante ?? "").Where(t => t.Length > 0).ToList();
            deFuera = await MazoLocal.PorNombre(dichas, ct);
            if (deFuera.Count == 0 && dichas.Count > 0) return new Propuesta(false, Textos.T("creador_sin_base"), [], -1, [], tengo is not null);
        }
        MazoLocal.Ficha? FichaDeFuera(string carta) => deFuera?.GetValueOrDefault(carta) ?? deFuera?.Values.FirstOrDefault(f => f.Nombre == carta);
        var pedidas = new List<((int Grp, string Nombre) Carta, int N)>();
        foreach (var x in json["deck"] as JsonArray ?? [])
        {
            var nombre = x?["card"]?.ToString().Trim() ?? "";
            if (nombre.Length == 0) continue;
            var n = x?["n"] is JsonValue v && v.TryGetValue<int>(out var cuenta) ? Math.Clamp(cuenta, 1, 60) : 1;
            if (Conocida(nombre, deFuera) is not { } carta) { descartadas.Add($"{nombre} ({Textos.T("creador_no_arena")})"); continue; }
            var i = pedidas.FindIndex(c => c.Carta.Nombre == carta.Nombre);
            if (i >= 0) pedidas[i] = (carta, pedidas[i].N + n); else pedidas.Add((carta, n));
        }
        if (pedidas.Count < 10)
            return new Propuesta(false, Textos.T("creador_nada") + (descartadas.Count > 0 ? " " + Textos.T("creador_descartadas", string.Join(", ", descartadas.Take(5))) : ""), [], -1, descartadas, tengo is not null);

        var extra = Extra(pedidas.Select(c => c.Carta.Grp));
        string? comandante = null;
        if (formato.Comandante)
        {
            var dicho = json["commander"]?.ToString().Trim() ?? "";
            comandante = semilla?.Comandante ?? unido?.Comandante ?? (dicho.Length > 0 ? Conocida(dicho, deFuera)?.Nombre : null);
            if (comandante is not null && !pedidas.Any(c => c.Carta.Nombre == comandante) && Conocida(comandante, deFuera) is { } cm) { pedidas.Insert(0, (cm, 1)); extra = Extra(pedidas.Select(c => c.Carta.Grp)); }
        }
        var identidad = comandante is not null && CartaPorNombre(comandante) is { } cc && extra.TryGetValue(cc.Grp, out var ec) ? ec.Identidad
            : comandante is not null ? FichaDeFuera(comandante)?.Identidad : null;

        Dictionary<string, MazoLocal.Ficha> fichas;
        try { fichas = await MazoLocal.PorNombre(pedidas.Select(c => c.Carta.Nombre), ct); }
        catch (OperationCanceledException) { throw; }
        catch { fichas = new(); }

        var gasto = new int[6];
        var lista = new List<(string Nombre, int N, bool Tierra, bool Basica, string Identidad)>();
        foreach (var (carta, pedida) in pedidas)
        {
            extra.TryGetValue(carta.Grp, out var e);
            var suFicha = carta.Grp == 0 ? FichaDeFuera(carta.Nombre) : null;
            var susColores = e?.Identidad ?? suFicha?.Identidad;
            var basica = e?.Basica == true || BASICAS.Contains(carta.Nombre);
            var n = basica ? pedida : formato.Unica ? 1 : Math.Min(pedida, 4);
            if (!basica)
            {
                if (identidad is not null && susColores is not null && !susColores.All(identidad.Contains)) { descartadas.Add($"{carta.Nombre} ({Textos.T("creador_no_color")})"); continue; }
                if (fichas.TryGetValue(carta.Nombre, out var f) && f.Legal is not null && !f.Legal.Contains(formato.Id)) { descartadas.Add($"{carta.Nombre} ({Textos.T("creador_no_formato", formato.Nombre)})"); continue; }
                var faltan = tengo is null ? 0 : Math.Max(0, n - tengo.GetValueOrDefault(carta.Nombre));
                if (faltan > 0)
                {
                    var rareza = Math.Clamp(e?.Rareza ?? 2, 2, 5);
                    var puedo = conComodines ? Math.Max(0, comodines[rareza - 2] - gasto[rareza]) : 0;
                    var compro = Math.Min(faltan, puedo);
                    gasto[rareza] += compro;
                    n -= faltan - compro;
                    if (n <= 0) { descartadas.Add($"{carta.Nombre} ({Textos.T(conComodines ? "creador_sin_comodin" : "creador_no_tienes")})"); continue; }
                }
            }
            var esTierra = e?.Tipos.Contains(",5,") == true || suFicha?.Tipo?.Split(" // ")[0].Contains("Land") == true;
            lista.Add((carta.Nombre, n, esTierra, basica, susColores ?? ""));
        }

        // Al tamaño del formato: lo que sobra sale de las básicas y luego del final; lo que falta se rellena con básicas de sus colores.
        var total = lista.Sum(c => c.N);
        for (var i = lista.Count - 1; i >= 0 && total > formato.Cartas; i--)
        {
            if (!lista[i].Basica) continue;
            var quito = Math.Min(lista[i].N - 1, total - formato.Cartas);
            if (quito > 0) { lista[i] = lista[i] with { N = lista[i].N - quito }; total -= quito; }
        }
        for (var i = lista.Count - 1; i >= 0 && total > formato.Cartas; i--)
        {
            if (lista[i].Nombre == comandante || lista[i].Tierra) continue;
            total -= lista[i].N;
            lista.RemoveAt(i);
        }
        if (total < formato.Cartas)
        {
            var colores = (identidad ?? string.Concat(lista.Where(c => !c.Tierra).SelectMany(c => c.Identidad).Distinct())).Where(BASICA_DE.ContainsKey).ToArray();
            if (colores.Length > 0)
            {
                var pesos = colores.ToDictionary(c => c, c => 1 + lista.Where(x => !x.Tierra).Sum(x => x.Identidad.Contains(c) ? x.N : 0));
                var faltan = formato.Cartas - total;
                var suma = pesos.Values.Sum();
                var repartidas = 0;
                foreach (var (color, k) in colores.Select((c, k) => (c, k)))
                {
                    var n = k == colores.Length - 1 ? faltan - repartidas : (int)Math.Round((double)faltan * pesos[color] / suma);
                    n = Math.Clamp(n, 0, faltan - repartidas);
                    repartidas += n;
                    if (n == 0) continue;
                    var i = lista.FindIndex(x => x.Nombre == BASICA_DE[color]);
                    if (i >= 0) lista[i] = lista[i] with { N = lista[i].N + n }; else lista.Add((BASICA_DE[color], n, true, true, color.ToString()));
                }
            }
        }

        // El nombre del mazo nuevo: el que le ha puesto la persona; si no, el del que se partía o, de una idea, sus primeras palabras. Al acabar se puede cambiar.
        var titulo = nombrePuesto?.Trim() is { Length: > 0 } puesto ? puesto : semilla is not null ? semilla.Nombre : idea.Length > 0 ? (idea.Length > 40 ? idea[..40].TrimEnd() + "\u2026" : idea) : comandante is { Length: > 0 } ? comandante : Textos.T("nuevo_sin_nombre");
        var indice = GuardarMazoPropio(titulo, formato.Id, comandante, lista.Select(c => new CartaPropia(c.Nombre, c.N)).ToArray());
        if (indice < 0) return new Propuesta(false, Textos.T("casa_no_pude"), [], -1, descartadas, tengo is not null);
        return new Propuesta(true, resumen, [], indice, descartadas.Distinct().ToList(), tengo is not null);
    }

    /// <summary>Guarda como mazo nuevo el mazo con los cambios aceptados. Devuelve su índice en la lista (-1 si no se pudo).</summary>
    internal static int CasaAplicarCambios(int indice, IReadOnlyList<CambioDeMazo> aceptados)
    {
        if (MazoDeCasaEn(indice) is not { } m || aceptados.Count == 0) return -1;
        var extra = Extra(m.Cartas.Select(c => c.Grp));
        var cartas = m.Cartas.GroupBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).Select(g => (Nombre: g.First().Nombre, N: g.Sum(x => x.N))).ToList();
        foreach (var c in aceptados)
        {
            var i = cartas.FindIndex(x => string.Equals(x.Nombre, c.Sale, StringComparison.OrdinalIgnoreCase));
            if (i < 0) continue;
            if (cartas[i].N > 1) cartas[i] = (cartas[i].Nombre, cartas[i].N - 1); else cartas.RemoveAt(i);
            var j = cartas.FindIndex(x => string.Equals(x.Nombre, c.Entra, StringComparison.OrdinalIgnoreCase));
            if (j >= 0) cartas[j] = (cartas[j].Nombre, cartas[j].N + 1); else cartas.Add((c.Entra, 1));
        }
        var formato = FormatoDe(m, extra);
        return GuardarMazoPropio(m.Nombre, formato.Length > 0 ? formato : null, ComandanteDe(m, extra), cartas.Select(c => new CartaPropia(c.Nombre, c.N)).ToArray());
    }

    /// <summary>
    /// Taller: <c>--probar-creador índice [formato] [idea...]</c> le pide a la IA
    /// conectada que mejore ese mazo y escribe lo que quedó tras comprobarlo.
    /// Con índice -1 y una idea, monta un mazo entero (y lo guarda como propio).
    /// </summary>
    private static async Task<int> ProbarCreador(string[] args)
    {
        var mazos = CasaMazos();
        var indice = args.Length > 0 && int.TryParse(args[0], out var n) ? n : 0;
        var formato = args.ElementAtOrDefault(1) ?? (indice >= 0 && indice < mazos.Count ? mazos[indice].Formato : "");
        if (FormatoPorId(formato) is null) formato = "historic";
        var idea = string.Join(" ", args.Skip(2));
        Console.WriteLine($"deck: {(indice >= 0 && indice < mazos.Count ? mazos[indice].Nombre : "(none)")} | format: {formato} | idea: {idea}");
        using var tope = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        try
        {
            // Lo que el modelo va pensando (lo que la ventana enseña mientras espera): cuánto llegó y su principio.
            var razonado = new System.Text.StringBuilder();
            var p = await CasaProponer(indice, formato, idea, true, t => Console.WriteLine("  … " + t), tope.Token, t => razonado.Append(t));
            var visto = Regex.Replace(razonado.ToString(), @"\s+", " ").Trim();
            Console.WriteLine($"reasoning shown: {visto.Length} chars{(visto.Length > 0 ? ": " + (visto.Length > 300 ? visto[..300] + "…" : visto) : "")}");
            Console.WriteLine($"ok: {p.Bien} | collection known: {p.ConColeccion} | new deck index: {p.MazoNuevo}");
            Console.WriteLine("said: " + p.Dicho);
            foreach (var c in p.Cambios) Console.WriteLine($"  - {c.Sale}  ->  + {c.Entra} [rarity {c.Rareza}, owned {c.LaTengo}] {c.PorQue}");
            foreach (var d in p.Descartadas) Console.WriteLine("  dropped: " + d);
            if (p.MazoNuevo >= 0 && CasaAbrir(p.MazoNuevo) is { } nuevo)
                foreach (var g in GRUPOS_DE_MAZO)
                    if (nuevo.Cartas.Where(c => c.Grupo == g).ToList() is { Count: > 0 } grupo) Console.WriteLine($"  {g} ({grupo.Sum(c => c.N)}): {string.Join("; ", grupo.Select(c => c.N + " " + c.Nombre))}");
            return p.Bien ? 0 : 1;
        }
        catch (ErrorIa e) { Console.WriteLine("AI error: " + e.Codigo + " " + e.Detalle); return 1; }
    }

    /// <summary>Taller: <c>--probar-abrir índice [carta]</c> escribe el mazo por grupos, su comandante y formato deducidos, y las sinergias de una carta. Sin red.</summary>
    private static int ProbarAbrir(string[] args)
    {
        var mazos = CasaMazos();
        foreach (var (m, i) in mazos.Select((m, i) => (m, i))) Console.WriteLine($"  {i,2}. {(m.Propio ? "own  " : "arena")} {m.Nombre} ({m.Cartas}) format «{m.Formato}» face «{m.Cara}»");
        var indice = args.Length > 0 && int.TryParse(args[0], out var n) ? n : 0;
        if (CasaAbrir(indice) is not { } a) return 1;
        Console.WriteLine($"open «{a.Nombre}»: {a.Total} cards, commander «{a.Comandante}», format «{a.Formato}», {a.Sinergias.Count} cards with synergies");
        foreach (var g in GRUPOS_DE_MAZO)
            if (a.Cartas.Where(c => c.Grupo == g).OrderBy(c => c.Cmc).ToList() is { Count: > 0 } grupo)
                Console.WriteLine($"  {g} ({grupo.Sum(c => c.N)}): {string.Join("; ", grupo.Take(6).Select(c => $"{c.N} {c.Nombre} {c.Coste}"))}{(grupo.Count > 6 ? "; …" : "")}");
        var carta = string.Join(" ", args.Skip(1));
        foreach (var s in a.Sinergias.Where(s => carta.Length == 0 || s.Key.Contains(carta, StringComparison.OrdinalIgnoreCase)).Take(carta.Length == 0 ? 4 : 20))
            Console.WriteLine($"  {s.Key}: {string.Join("; ", s.Value.GroupBy(v => v.Regla).Select(g => g.Key + " → " + string.Join(", ", g.Select(v => v.Con).Take(5))))}");
        return 0;
    }
}
