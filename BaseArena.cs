using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MtgCornerArenaBridge;

/// <summary>
/// LA BASE DE DATOS DE CARTAS DE ARENA, la que trae su instalación
/// (<c>MTGA_Data/Downloads/Raw/Raw_CardDatabase_&lt;hash&gt;.mtga</c>, un SQLite).
///
/// Para los nombres de las cartas que nadie más conoce todavía: las de Alchemy
/// recién salidas (las «Y26» del draft de Reality Fracture del 2026-10-19) no
/// están ni en 17lands, ni en Scryfall con su número de Arena, ni en nuestro
/// índice, y la columna del draft las enseñaba como «sin datos». Arena sí las
/// tiene todas: <c>Cards(GrpId, TitleId, …)</c> y el nombre en
/// <c>Localizations_enUS(LocId, Loc)</c> por su TitleId.
///
/// Con el SQLITE QUE TRAE WINDOWS (<c>winsqlite3.dll</c>, en System32 desde
/// Windows 10): ninguna librería más en el ejecutable. Se abre SÓLO PARA LEER y
/// como inmutable (<c>immutable=1</c>), sin bloqueos: Arena puede estar usándola.
/// Si algo falla, no hay nombre y la fila sigue como antes.
/// </summary>
internal static class BaseArena
{
    private const string Sqlite = "winsqlite3.dll";
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_open_v2(byte[] nombre, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_close(IntPtr db);
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)] private static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr stmt, IntPtr cola);
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_column_int(IntPtr stmt, int col);
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall)] private static extern IntPtr sqlite3_column_text16(IntPtr stmt, int col);
    [DllImport(Sqlite, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_finalize(IntPtr stmt);

    private const int SQLITE_OPEN_READONLY = 0x1, SQLITE_OPEN_URI = 0x40, SQLITE_ROW = 100;

    /// <summary>Los nombres ya leídos, por GrpId: la base no cambia mientras dura la sesión.</summary>
    private static readonly Dictionary<int, string> nombres = new();

    /// <summary>
    /// Dónde está la base: la carpeta de datos de Arena sale de la primera línea
    /// de su registro («Mono path[0] = 'D:/Games/…/MTGA_Data/Managed'»), y si no,
    /// del proceso del juego. De los ficheros de la base, el más reciente.
    /// </summary>
    private static string? Fichero()
    {
        string? datos = null;
        try
        {
            var registro = LogArena.FicherosPorDefecto(LogArena.Carpeta()).LastOrDefault(File.Exists);
            if (registro is not null)
            {
                using var fs = new FileStream(registro, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                var primera = sr.ReadLine() ?? "";
                var i = primera.IndexOf("'", StringComparison.Ordinal);
                var j = primera.IndexOf("/Managed'", StringComparison.Ordinal);
                if (i >= 0 && j > i) datos = primera[(i + 1)..j];
            }
        }
        catch { /* se prueba con el proceso */ }
        if (datos is null || !Directory.Exists(datos))
        {
            try
            {
                var exe = Process.GetProcessesByName("MTGA").FirstOrDefault()?.MainModule?.FileName;
                if (exe is not null) datos = Path.Combine(Path.GetDirectoryName(exe)!, "MTGA_Data");
            }
            catch { return null; }
        }
        if (datos is null) return null;
        var raw = Path.Combine(datos, "Downloads", "Raw");
        if (!Directory.Exists(raw)) return null;
        return new DirectoryInfo(raw).GetFiles("Raw_CardDatabase_*.mtga").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }

    /// <summary>Una carta de la base, para mandar su nombre a la web (ver <see cref="Todas"/>).</summary>
    internal sealed record CartaBase(int Grp, string Nombre, string? Set, string? Numero);

    /// <summary>
    /// TODAS LAS CARTAS PRIMARIAS DE LA BASE (sin fichas), con su nombre en
    /// inglés, su edición y su número EN ARENA (1.26.3, 2026-10-28).
    ///
    /// Para que la web sepa qué carta es cada número cuando Scryfall no lo dice
    /// o lo dice mal: el índice de la web sale del arena_id de Scryfall, que no
    /// tenía las cartas de Reality Fracture y ponía Plains donde Arena tiene una
    /// Island (las básicas de KTK). Ver Program.MandarNombres y
    /// /api/mtga-device/nombres. La firma (nombre del fichero y fecha) dice si
    /// la base ha cambiado desde la última vez: sólo entonces se manda.
    /// </summary>
    internal static (string Firma, List<CartaBase> Cartas)? Todas()
    {
        try
        {
            var fichero = Fichero();
            if (fichero is null) return null;
            var firma = $"{Path.GetFileName(fichero)}|{File.GetLastWriteTimeUtc(fichero).Ticks}";
            var uri = new Uri(fichero).AbsoluteUri + "?mode=ro&immutable=1";
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(uri + "\0"), out var db, SQLITE_OPEN_READONLY | SQLITE_OPEN_URI, IntPtr.Zero) != 0) { sqlite3_close(db); return null; }
            var cartas = new List<CartaBase>();
            try
            {
                const string sql = "select c.GrpId, min(l.Loc), c.ExpansionCode, c.CollectorNumber from Cards c " +
                                   "join Localizations_enUS l on l.LocId = c.TitleId " +
                                   "where c.IsPrimaryCard = 1 and c.IsToken = 0 group by c.GrpId";
                if (sqlite3_prepare16_v2(db, sql, -1, out var stmt, IntPtr.Zero) != 0) return null;
                try
                {
                    string? Texto(int col) => Marshal.PtrToStringUni(sqlite3_column_text16(stmt, col));
                    while (sqlite3_step(stmt) == SQLITE_ROW)
                    {
                        var nombre = Texto(1);
                        if (nombre is { Length: > 0 }) cartas.Add(new CartaBase(sqlite3_column_int(stmt, 0), nombre, Texto(2), Texto(3)));
                    }
                }
                finally { sqlite3_finalize(stmt); }
            }
            finally { sqlite3_close(db); }
            return cartas.Count > 0 ? (firma, cartas) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Una consulta cualquiera a la base, con cada fila como textos (nulos
    /// incluidos). Para la versión autónoma (CartasLocales.cs), que saca de aquí
    /// coste, tipo, texto y fuerza de cada carta en vez de pedírselos a una web.
    /// Vacío si no hay base o algo falla.
    /// </summary>
    /// <summary>
    /// El texto de una pregunta de Arena («Discard a card.», «Sacrifice a
    /// creature.») por su número, en inglés, tal como lo guarda el juego. Sin
    /// las llaves de los plurales de algunas («Discard {2, plural, …}»), que no
    /// se dejan leer: de ésas, lo que va delante. null si no está.
    /// </summary>
    internal static string? TextoDePrompt(int id)
    {
        var texto = Filas($"select l.Loc from Prompts p join Localizations_enUS l on l.LocId = p.LocId where p.Id = {id} order by l.Formatted limit 1", 1).FirstOrDefault()?[0];
        if (texto is not { Length: > 0 }) return null;
        var llave = texto.IndexOf('{');
        if (llave >= 0) texto = texto[..llave].TrimEnd() + "…";
        return texto.Length > 1 ? texto : null;
    }

    private static Dictionary<int, string>? subtipos;

    /// <summary>
    /// El nombre en inglés de un subtipo por su número en el juego (25,
    /// «Elemental»). Así dice Arena qué tipo de criatura se eligió al bajar una
    /// Cavern of Souls (ver Contexto.TipoElegido). null si no está.
    /// </summary>
    internal static string? Subtipo(int valor)
    {
        if (subtipos is null)
        {
            var leidos = new Dictionary<int, string>();
            foreach (var f in Filas("select e.Value, l.Loc from Enums e join Localizations_enUS l on l.LocId = e.LocId where e.Type = 'SubType' order by l.Formatted desc", 2))
                if (int.TryParse(f[0], out var v) && f[1] is { Length: > 0 } nombre) leidos[v] = nombre;
            // Sin base (Arena a medio actualizar) no se guarda el vacío: se vuelve a intentar a la siguiente.
            if (leidos.Count == 0) return null;
            subtipos = leidos;
        }
        return subtipos.TryGetValue(valor, out var s) ? s : null;
    }

    internal static List<string?[]> Filas(string sql, int columnas)
    {
        var filas = new List<string?[]>();
        try
        {
            var fichero = Fichero();
            if (fichero is null) return filas;
            var uri = new Uri(fichero).AbsoluteUri + "?mode=ro&immutable=1";
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(uri + "\0"), out var db, SQLITE_OPEN_READONLY | SQLITE_OPEN_URI, IntPtr.Zero) != 0) { sqlite3_close(db); return filas; }
            try
            {
                if (sqlite3_prepare16_v2(db, sql, -1, out var stmt, IntPtr.Zero) != 0) return filas;
                try
                {
                    while (sqlite3_step(stmt) == SQLITE_ROW)
                    {
                        var fila = new string?[columnas];
                        for (var i = 0; i < columnas; i++) fila[i] = Marshal.PtrToStringUni(sqlite3_column_text16(stmt, i));
                        filas.Add(fila);
                    }
                }
                finally { sqlite3_finalize(stmt); }
            }
            finally { sqlite3_close(db); }
        }
        catch { /* sin SQLite de Windows o sin base */ }
        return filas;
    }

    /// <summary>El nombre en inglés de cada GrpId que la base conozca.</summary>
    internal static IReadOnlyDictionary<int, string> Nombres(IEnumerable<int> grps)
    {
        var pedidos = grps.Distinct().ToArray();
        var salida = new Dictionary<int, string>();
        int[] faltan;
        lock (nombres)
        {
            foreach (var g in pedidos) if (nombres.TryGetValue(g, out var n)) salida[g] = n;
            faltan = pedidos.Where(g => !nombres.ContainsKey(g)).ToArray();
        }
        if (faltan.Length == 0) return salida;
        try
        {
            var fichero = Fichero();
            if (fichero is null) return salida;
            var uri = new Uri(fichero).AbsoluteUri + "?mode=ro&immutable=1";
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(uri + "\0"), out var db, SQLITE_OPEN_READONLY | SQLITE_OPEN_URI, IntPtr.Zero) != 0) { sqlite3_close(db); return salida; }
            try
            {
                // Los números van pegados en la consulta: son enteros nuestros, no texto de nadie.
                var sql = "select c.GrpId, min(l.Loc) from Cards c join Localizations_enUS l on l.LocId = c.TitleId " +
                          $"where c.GrpId in ({string.Join(",", faltan)}) group by c.GrpId";
                if (sqlite3_prepare16_v2(db, sql, -1, out var stmt, IntPtr.Zero) != 0) return salida;
                try
                {
                    while (sqlite3_step(stmt) == SQLITE_ROW)
                    {
                        var g = sqlite3_column_int(stmt, 0);
                        var n = Marshal.PtrToStringUni(sqlite3_column_text16(stmt, 1));
                        // Arena guarda algunos nombres con marcas de formato («<nobr>Soul-Guide</nobr> Lantern»): fuera, o no casan con Scryfall ni con las tiendas.
                        if (n is { Length: > 0 }) salida[g] = System.Text.RegularExpressions.Regex.Replace(n, "<[^>]+>", "");
                    }
                }
                finally { sqlite3_finalize(stmt); }
            }
            finally { sqlite3_close(db); }
            lock (nombres) foreach (var g in faltan) if (salida.TryGetValue(g, out var n)) nombres[g] = n;
        }
        catch { /* sin SQLite de Windows o sin base: sin nombres */ }
        return salida;
    }
}
