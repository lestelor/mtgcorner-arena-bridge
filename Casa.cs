using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;

namespace MtgCornerArenaBridge;

/// <summary>
/// LA CASA DEL PROGRAMA (2.1.0, 2027-01-01): lo que hay detrás de la ventana
/// que sale al abrirlo desde el menú Inicio o el escritorio.
///
/// El usuario, al probar la instalación: «he vuelto a entrar por el inicio al
/// programa y me vuelve a pedir el entrenador, debería guardar la primera
/// preferencia... y me vuelve a pedir la instalación. Y cuando lo arranco no
/// veo el programa. Si se abre desde inicio o desde el escritorio se debería
/// poder ver el programa con opciones para cambiar, como el entrenador, ver
/// los mazos guardados, o incluso lo de mejorar el mazo».
///
/// Así que abrir el programa ya no es repetir el asistente: la primera vez se
/// configura (Asistente.cs) y, desde entonces, sale SU VENTANA, con el
/// entrenador elegido de anfitrión: los mazos guardados (combos, copiar para
/// Arena, comprar en papel), guardar y copiar la colección, los mazos y los
/// comodines, cambiar de entrenador o de IA y las opciones. La ventana la
/// pinta Asistente.cs; aquí está lo que hace cada botón.
///
/// QUÉ VA EN LA COLUMNA DEL JUEGO Y QUÉ AQUÍ (el usuario, el mismo día: «para
/// jugar debe ser lo más básico que la gente pueda usar y en el programa se
/// pueden dejar cosas más de análisis o de mejora de mazos»): en la columna,
/// lo que se usa con la partida delante (el consejo, la mano, los avisos del
/// rival); aquí, lo que se mira con calma.
///
/// DOS PROCESOS. El de fondo (--residente) lleva la columna y los consejos;
/// esta ventana es otro, que se abre y se cierra. Lo que aquí se cambia se
/// escribe en ajustes.json y el de fondo lo recoge solo
/// (<see cref="VigilarAjustesDeFuera"/>): ninguno de los dos pisa al otro
/// porque cada uno relee el fichero antes de escribir.
/// </summary>
internal static partial class Program
{
    // ── abrir el programa ─────────────────────────────────────────────────

    /// <summary>La copia instalada del programa, si existe (la carpeta la recuerdan los ajustes).</summary>
    private static string? CopiaInstalada() =>
        carpetaInstalacion is { Length: > 0 } c && File.Exists(Path.Combine(c, NOMBRE_EXE)) ? Path.Combine(c, NOMBRE_EXE) : null;

    /// <summary>
    /// ¿Es este ejecutable el de un solo fichero que se publica? El de
    /// desarrollo lleva su .dll al lado y copiar sólo el .exe dejaría una
    /// instalación rota: ése ni se instala ni actualiza nada.
    /// </summary>
    private static bool SeBastaSolo() => Environment.ProcessPath is { } exe && !File.Exists(Path.ChangeExtension(exe, ".dll"));

    private static bool MismaRuta(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>¿Es «yo» más nuevo que «otra»? Por versión y, a igual versión, por la fecha del fichero (copiar la conserva).</summary>
    private static bool MasNuevaQue(string yo, string otra)
    {
        try
        {
            static Version? V(string f) => Version.TryParse(FileVersionInfo.GetVersionInfo(f).FileVersion, out var v) ? v : null;
            var (mia, suya) = (V(yo), V(otra));
            if (mia is not null && suya is not null && mia != suya) return mia > suya;
            return File.GetLastWriteTimeUtc(yo) > File.GetLastWriteTimeUtc(otra).AddSeconds(2);
        }
        catch { return false; }
    }

    /// <summary>Cierra los demás procesos del programa: el de fondo tiene cogido el fichero que se va a sustituir.</summary>
    private static void CerrarLosDemas()
    {
        try
        {
            foreach (var p in Process.GetProcesses().Where(p => p.ProcessName.StartsWith("MtgCornerArena", StringComparison.OrdinalIgnoreCase)))
                using (p) if (p.Id != Environment.ProcessId) { try { p.Kill(); p.WaitForExit(3000); } catch { } }
        }
        catch { /* si no se puede enumerar, el que haya sigue */ }
    }

    /// <summary>Deja el programa de fondo en marcha, si no lo está ya.</summary>
    private static void LanzarDeFondo(string exe)
    {
        try
        {
            if (!HayResidente())
                Process.Start(new ProcessStartInfo(exe, "--residente") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { /* si no arranca ahora, arrancará con Windows */ }
    }

    /// <summary>
    /// ABRIR EL PROGRAMA (sin argumentos: el menú Inicio, el escritorio, la fila
    /// de la IA de la columna o una descarga nueva). Si ya hay una ventana, se
    /// trae al frente. Si está instalado, sale su ventana de siempre, y si lo
    /// que se ha abierto es una copia más nueva que la instalada (una descarga),
    /// antes la sustituye. Si no está instalado, el asistente de la primera vez,
    /// que acaba en la misma ventana.
    /// </summary>
    private static async Task<int> AbrirPrograma()
    {
        var instalado = CopiaInstalada();
        // ¿Es esto una copia más nueva que la instalada (una descarga)? Entonces manda ella, aunque haya una ventana de la vieja abierta.
        var masNueva = instalado is not null && Environment.ProcessPath is { } yo && SeBastaSolo() && !MismaRuta(yo, instalado) && MasNuevaQue(yo, instalado);
        if (!masNueva && Asistente.AlFrente()) return 0;
        FigurasDeDentro();
        if (instalado is not null)
        {
            if (masNueva)
            {
                CerrarLosDemas();
                instalado = Instalar(carpetaInstalacion!) ?? instalado;
                if (ArrancaSolo()) Inicio(true, lanzar: false, ejecutable: instalado);
            }
            LanzarDeFondo(instalado);
        }
        // Si el de fondo no está, la ventana también le contesta a la página.
        EncenderConexionWeb();
        var r = Asistente.Mostrar(tonoActual, ArrancaSolo(), FiguraDe, carpetaInstalacion ?? CarpetaPorDefecto, enCasa: instalado is not null);
        // Sin ventana (no debería pasar), la consola de siempre.
        if (r is null) { try { AllocConsole(); } catch { } return await Configurar(); }
        return 0;
    }

    /// <summary>
    /// EL FINAL DE LA PRIMERA VEZ: con lo elegido en el asistente, se instala
    /// en su carpeta, se guarda, se pone (o no) el arranque con Windows y el
    /// acceso del escritorio, y se deja el programa de fondo con lo nuevo.
    /// </summary>
    internal static void CasaTerminar(string tono, bool arranque, bool escritorio, bool conexionNueva, string carpeta)
    {
        if (TONOS.Contains(tono)) tonoActual = tono;
        if (conexionNueva) ModoDeSalida();
        modoConsejo ??= "turno";
        consejoActivo = modoConsejo != "no";
        CerrarLosDemas();
        var instalado = Instalar(carpeta);
        GuardarAjustes();
        // El arranque con Windows, a la copia instalada (o a ésta, si no se pudo instalar).
        Inicio(arranque, lanzar: false, ejecutable: instalado);
        if (escritorio && instalado is not null) AccesoEnInicio(instalado, EnlaceDeEscritorio);
        if ((instalado ?? Environment.ProcessPath) is { } exe) LanzarDeFondo(exe);
    }

    /// <summary>Con una conexión nueva: con un modelo gratis de OpenRouter, consejo sólo al pedirlo (su cupo es corto); con lo demás, cada turno.</summary>
    private static void ModoDeSalida()
    {
        if (Ia.Actual is { } c)
            modoConsejo = c.Tipo == "openrouter" && c.Modelo.EndsWith(":free", StringComparison.Ordinal) ? "pulsar" : "turno";
    }

    // ── los ajustes, entre los dos procesos ───────────────────────────────

    /// <summary>La fecha de ajustes.json tal como se vio por última vez en el programa de fondo; null en los demás modos (no vigilan).</summary>
    private static DateTime? fechaAjustesVista;

    private static DateTime? FechaDeAjustes()
    {
        try { return File.Exists(FicheroAjustes) ? File.GetLastWriteTimeUtc(FicheroAjustes) : null; }
        catch { return null; }
    }

    /// <summary>
    /// En el programa de fondo: si la ventana ha escrito en ajustes.json desde
    /// la última vez, se recoge lo que ella cambia (el entrenador, cuándo hay
    /// consejo, la carpeta). true si cambió algo que se ve.
    /// </summary>
    private static bool AbsorberAjustesDeFuera()
    {
        if (fechaAjustesVista is null) return false;
        var ahora = FechaDeAjustes();
        if (ahora is null || ahora == fechaAjustesVista) return false;
        fechaAjustesVista = ahora;
        var a = LeerAjustes();
        var cambio = false;
        if (a.Tono is { } t && TONOS.Contains(t) && t != tonoActual) { tonoActual = t; cambio = true; }
        if (a.ModoConsejo is { } m && m != modoConsejo) { modoConsejo = m; consejoActivo = m != "no"; cambio = true; }
        if (a.CarpetaInstalacion is { Length: > 0 } c) carpetaInstalacion = c;
        webLee = a.WebLee ?? webLee;
        return cambio;
    }

    /// <summary>El programa de fondo mira cada poco si la ventana ha cambiado algo, y lo aplica sin reiniciarse.</summary>
    private static async Task VigilarAjustesDeFuera()
    {
        fechaAjustesVista = FechaDeAjustes() ?? DateTime.MinValue;
        while (true)
        {
            await Task.Delay(2500);
            try
            {
                if (!AbsorberAjustesDeFuera()) continue;
                refrescarColumna?.Invoke();
                Columna.Refrescar();
            }
            catch { /* la siguiente vuelta */ }
        }
    }

    /// <summary>
    /// Desde la ventana: cambia UN ajuste. Antes relee el fichero, para no
    /// pisar lo que el de fondo haya apuntado entre tanto (las partidas, el
    /// entrenador cambiado desde un aviso).
    /// </summary>
    private static void CambiarAjuste(Action cambio)
    {
        var a = LeerAjustes();
        (primerUso, partidasVistas, opinionPreguntada, opinionVeces, opinionRespondida) =
            (a.PrimerUso, a.Partidas, a.OpinionPreguntada, a.OpinionVeces, a.OpinionRespondida);
        if (a.Tono is { } t && TONOS.Contains(t)) tonoActual = t;
        modoConsejo = a.ModoConsejo ?? (a.Consejo ? "turno" : modoConsejo);
        if (a.CarpetaInstalacion is { Length: > 0 } c) carpetaInstalacion = c;
        cambio();
        consejoActivo = modoConsejo is "turno" or "pulsar";
        GuardarAjustes();
    }

    /// <summary>El entrenador de ahora, releído (y cuándo hay consejo): pudieron cambiarse desde el juego.</summary>
    internal static string CasaTono()
    {
        var a = LeerAjustes();
        if (a.Tono is { } t && TONOS.Contains(t)) tonoActual = t;
        if (a.ModoConsejo is { } m) modoConsejo = m;
        return tonoActual;
    }

    internal static void CasaPonerTono(string tono)
    {
        if (TONOS.Contains(tono)) CambiarAjuste(() => tonoActual = tono);
    }

    /// <summary>Tras conectar otra IA desde la ventana: cuándo hay consejo, según lo conectado.</summary>
    internal static void CasaConexionNueva() => CambiarAjuste(ModoDeSalida);

    /// <summary>«Consejo: cada turno», «sólo al pedirlo» o «apagado», como lo dice la columna.</summary>
    internal static string CasaModoConsejo() => EtiquetaModoConsejo();

    internal static void CasaCambiarModo() =>
        CambiarAjuste(() => modoConsejo = modoConsejo switch { "turno" => "pulsar", "pulsar" => "no", _ => "turno" });

    internal static bool CasaArrancaSolo() => ArrancaSolo();

    internal static void CasaPonerArranque(bool poner) => Inicio(poner, lanzar: false, ejecutable: CopiaInstalada());

    private static string EnlaceDeEscritorio =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MTG Corner Arena Companion.lnk");

    internal static bool CasaEnEscritorio()
    {
        try { return File.Exists(EnlaceDeEscritorio); } catch { return false; }
    }

    /// <summary>El acceso directo del escritorio (el usuario, 2027-01-01: «también podría haber una opción de poner acceso directo en escritorio»).</summary>
    internal static void CasaPonerEnEscritorio(bool poner)
    {
        try
        {
            if (!poner) File.Delete(EnlaceDeEscritorio);
            else if ((CopiaInstalada() ?? Environment.ProcessPath) is { } exe) AccesoEnInicio(exe, EnlaceDeEscritorio);
        }
        catch { /* sin acceso directo */ }
    }

    internal static string CasaCarpeta() => carpetaInstalacion ?? "";

    internal static bool CasaConstructor => ConstructorEnLaWeb;

    /// <summary>Abre en el explorador la carpeta donde el programa guarda las listas.</summary>
    internal static void CasaAbrirCarpeta()
    {
        try
        {
            var carpeta = CarpetaDeListas();
            Directory.CreateDirectory(carpeta);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + carpeta + "\"") { UseShellExecute = true });
        }
        catch { /* sin explorador */ }
    }

    // ── los mazos guardados ───────────────────────────────────────────────

    // La lista de mazos (los de Arena y los propios), sus cartas y el copiarlos están en Mazos.cs.

    /// <summary>El nombre de la carta de papel: las rebalanceadas de Arena («A-Demilich») son la misma carta con otro texto.</summary>
    private static string NombreDePapel(CartaDeMazo c) =>
        c.Rebalanceada && c.Nombre.StartsWith("A-", StringComparison.Ordinal) ? c.Nombre[2..] : c.Nombre;

    /// <summary>Los combos ya preguntados en esta sesión de la ventana: a Commander Spellbook se le pregunta una vez por mazo.</summary>
    private static readonly Dictionary<string, (List<MazoLocal.ComboDelMazo> Listos, List<MazoLocal.ComboDelMazo> AUna)> combosDeCasa = new();

    /// <summary>Los combos que el mazo lleva enteros y los que tiene a una carta (Commander Spellbook); null si no se pudo preguntar.</summary>
    internal static async Task<(List<MazoLocal.ComboDelMazo> Listos, List<MazoLocal.ComboDelMazo> AUna)?> CasaCombos(int indice, CancellationToken ct)
    {
        if (MazoDeCasaEn(indice) is not { } m) return null;
        var clave = m.Nombre + "|" + string.Join(",", m.Cartas.Select(c => c.Nombre + "x" + c.N));
        lock (combosDeCasa) if (combosDeCasa.TryGetValue(clave, out var ya)) return ya;
        var nombres = await Task.Run(() => CartasDe(m).Select(NombreDePapel).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), ct);
        if (await MazoLocal.CombosDelMazo(nombres, CartasLocales.EstaEnArena, ct) is not { } hallados) return null;
        lock (combosDeCasa) combosDeCasa[clave] = hallados;
        return hallados;
    }

    /// <summary>«Mejorarlo en la web»: como la fila de la columna (ver AbrirConstructor), con el mazo elegido aquí.</summary>
    internal static async Task<bool> CasaMejorar(int indice)
    {
        if (MazoDeCasaEn(indice) is not { } m) return false;
        var extra = Extra(m.Cartas.Select(c => c.Grp));
        var formato = FormatoDe(m, extra);
        // Las que no tienen número de Arena (mazos hechos aquí sin el juego instalado) van por su nombre.
        var paquete = await PaqueteParaElConstructor(m.Nombre, m.Cartas.Where(c => c.Grp > 0).Select(c => (c.Grp, c.N)).ToArray(),
            m.Cartas.Where(c => c.Grp <= 0).Select(c => (c.Nombre, c.N)).ToArray(), formato.Length > 0 ? formato : null, ComandanteDe(m, extra));
        var json = paquete.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var (_, copiado) = GuardarYCopiar("MTG Corner Arena.json", json, abrirCarpeta: false);
        if (!copiado) return false;
        Abrir(PaginaDelConstructor(m.Nombre));
        return true;
    }

    // ── comprar el mazo en papel ──────────────────────────────────────────
    //
    // El usuario (2027-01-01): «haz lo de los botones de compra en el
    // programa». Los mismos enlaces de «comprar la lista entera» que arma la
    // web (lib/affiliates.ts y lib/mazo.ts de mtgcorner.com), con su
    // identificador de afiliado: así es como se sostiene el programa, que es
    // gratis. No pasan por nuestra web: van directos a la tienda.

    private static readonly HashSet<string> BASICAS = new(StringComparer.OrdinalIgnoreCase)
    {
        "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes",
        "Snow-Covered Plains", "Snow-Covered Island", "Snow-Covered Swamp", "Snow-Covered Mountain", "Snow-Covered Forest", "Snow-Covered Wastes",
    };
    /// <summary>La referencia de afiliado de Mana Pool: la misma que lleva cada enlace suyo en mtgcorner.com.</summary>
    private const string MANAPOOL_REF = "mtgcorner";

    /// <summary>
    /// Lo que hay que comprar: sin tierras básicas (las tiene todo el mundo) ni
    /// cartas que sólo existen en Arena (no hay papel que comprar). Devuelve
    /// también cuántas copias se quedan fuera por ser sólo de Arena.
    /// </summary>
    /// <param name="soloEstas">Con cartas elegidas en la ventana, sólo ésas (también las que al mazo le faltan para un combo).</param>
    private static (List<(int N, string Nombre)> Lista, int SoloArena) ListaDeCompra(MazoUnido m, IReadOnlyCollection<string>? soloEstas = null)
    {
        var lista = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var soloArena = 0;
        foreach (var c in CartasElegidas(m, soloEstas))
        {
            var nombre = NombreDePapel(c);
            if (BASICAS.Contains(nombre)) continue;
            if (c.SoloDigital && !c.Rebalanceada) { soloArena += c.N; continue; }
            lista[nombre] = lista.GetValueOrDefault(nombre) + c.N;
        }
        return (lista.Select(p => (p.Value, p.Key)).ToList(), soloArena);
    }

    /// <summary>Lo que va a la compra (el mazo entero o las cartas elegidas) y cuántas copias se quedan fuera por ser sólo de Arena.</summary>
    internal static (List<(int N, string Nombre)> Lista, int SoloArena) CasaCompra(int indice, IReadOnlyCollection<string>? soloEstas = null)
    {
        if (MazoDeCasaEn(indice) is not { } m) return ([], 0);
        try { return ListaDeCompra(m, soloEstas); }
        catch { return ([], 0); }
    }

    // ── los mazos recomendados, de mtgcorner.com ──────────────────────────

    /// <summary>Un mazo de los que más ganan. Su lista viene como la exporta Arena y se puede guardar en el programa.</summary>
    internal sealed record MazoGanador(string Nombre, string? Colores, double? Victorias, double? Cuota, string? Cara, string? Fuente, string? Enlace, string? Lista);
    /// <summary>Un mazo popular de Moxfield: SÓLO su nombre, su autor y su enlace.</summary>
    internal sealed record MazoDeMoxfield(string Nombre, string? Autor, int? Gustan, string Enlace, string? Cara);
    internal sealed record Recomendados(List<MazoGanador> Ganadores, List<MazoDeMoxfield> Moxfield);

    private static readonly HttpClient httpRecomendados = CrearClienteDeRecomendados();
    private static HttpClient CrearClienteDeRecomendados()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaCompanion/{VersionPublica} (+https://mtgcorner.com)");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return c;
    }

    /// <summary>
    /// MANDA UNA SUGERENCIA A MTGCORNER.COM («¿Qué mejorarías?», AsistenteSugerencias.cs). Es lo único de la persona que
    /// sale hacia nuestra web, y sólo cuando pulsa Enviar: el texto, el correo si lo pone, la versión y el idioma.
    /// </summary>
    internal static async Task<bool> CasaEnviarSugerencia(string texto, string? correo, CancellationToken ct)
    {
        try
        {
            var cuerpo = new JsonObject { ["texto"] = texto, ["version"] = VersionPublica, ["idioma"] = Textos.Idioma };
            if (correo is not null) cuerpo["correo"] = correo;
            using var contenido = new StringContent(cuerpo.ToJsonString(), Encoding.UTF8, "application/json");
            using var r = await httpRecomendados.PostAsync(Sitio + "/api/companion/sugerencias", contenido, ct);
            return r.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>
    /// LOS MAZOS RECOMENDADOS DE UN FORMATO, pedidos a mtgcorner.com (el
    /// usuario, 2027-01-01: «mazos más recomendados por tipo de juego, algo
    /// similar a lo de la web», «usando los de Moxfield y los que más ganan»).
    ///
    /// Es lo único que el programa le pide por su cuenta a nuestra web, y no le manda nada
    /// tuyo: sólo el nombre del formato. Contesta
    /// <c>GET /api/companion/recomendados?formato=standard</c> con
    /// <c>{ ganadores: [{ nombre, colores, victorias, cuota, cara, fuente, enlace, lista }], moxfield: [{ nombre, autor, gustan, enlace, cara }] }</c>
    /// (el contrato entero está en AUTONOMO.md). Si la web no contesta, o aún
    /// no tiene esa dirección, devuelve null y la pantalla se queda con lo que
    /// sabe hacer sola.
    ///
    /// MOXFIELD: su permiso es para ENLAZAR Y ATRIBUIR. De sus mazos sólo se
    /// enseña el nombre, el autor y el enlace a moxfield.com; ni se importan,
    /// ni se guardan, ni se le pasan al creador. Y su clave de acceso vive en
    /// el servidor de la web: nunca en este programa, que es público.
    /// </summary>
    internal static async Task<Recomendados?> CasaRecomendados(string formato, CancellationToken ct)
    {
        try
        {
            string json;
            // Taller: un fichero en lugar de la web (MTGCORNER_RECOMENDADOS), para ver la pantalla con datos.
            if (Environment.GetEnvironmentVariable("MTGCORNER_RECOMENDADOS") is { Length: > 0 } fichero) json = await File.ReadAllTextAsync(fichero, ct);
            else
            {
                using var r = await httpRecomendados.GetAsync("https://mtgcorner.com/api/companion/recomendados?formato=" + Uri.EscapeDataString(formato), ct);
                if (!r.IsSuccessStatusCode) return null;
                json = await r.Content.ReadAsStringAsync(ct);
            }
            if (JsonNode.Parse(json) is not JsonObject raiz) return null;
            static string? Cadena(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
            static double? Numero(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
            static bool Segura(string? url) => url is not null && url.StartsWith("https://", StringComparison.Ordinal) && url.Length < 400;
            var ganadores = new List<MazoGanador>();
            foreach (var n in (raiz["ganadores"] as JsonArray) ?? new JsonArray())
            {
                if (Cadena(n?["nombre"]) is not { } nombre) continue;
                var enlace = Cadena(n?["enlace"]);
                var lista = Cadena(n?["lista"]);
                if (lista is null && !Segura(enlace)) continue;
                ganadores.Add(new MazoGanador(nombre, Cadena(n?["colores"]), Numero(n?["victorias"]), Numero(n?["cuota"]), Cadena(n?["cara"]), Cadena(n?["fuente"]), Segura(enlace) ? enlace : null, lista));
            }
            var moxfield = new List<MazoDeMoxfield>();
            foreach (var n in (raiz["moxfield"] as JsonArray) ?? new JsonArray())
            {
                var enlace = Cadena(n?["enlace"]);
                // Sólo enlaces a moxfield.com: esta lista es para llevar allí, nada más.
                if (Cadena(n?["nombre"]) is not { } nombre || enlace is null || enlace.Length > 400
                    || !(enlace.StartsWith("https://moxfield.com/", StringComparison.Ordinal) || enlace.StartsWith("https://www.moxfield.com/", StringComparison.Ordinal))) continue;
                moxfield.Add(new MazoDeMoxfield(nombre, Cadena(n?["autor"]), Numero(n?["gustan"]) is { } gustan ? (int)gustan : null, enlace, Cadena(n?["cara"])));
            }
            return ganadores.Count + moxfield.Count > 0 ? new Recomendados(ganadores.Take(12).ToList(), moxfield.Take(12).ToList()) : null;
        }
        catch { return null; }
    }

    /// <summary>Abre en el navegador un enlace seguro (los de los mazos recomendados y el de nuestra web).</summary>
    internal static void CasaAbrirEnlace(string url)
    {
        if (url.StartsWith("https://", StringComparison.Ordinal)) Abrir(url);
    }

    /// <summary>El logotipo de una tienda («tcg», «ck», «mp»), ya en disco: van dentro del programa, como las figuras de los entrenadores.</summary>
    internal static string? CasaLogo(string tienda)
    {
        try
        {
            var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MtgCornerArenaBridge", "tiendas");
            var destino = Path.Combine(carpeta, $"tienda-{tienda}.png");
            if (File.Exists(destino)) return destino;
            using var recurso = Assembly.GetExecutingAssembly().GetManifestResourceStream($"tienda-{tienda}.png");
            if (recurso is null) return null;
            Directory.CreateDirectory(carpeta);
            using (var salida = File.Create(destino)) recurso.CopyTo(salida);
            return destino;
        }
        catch { return null; }
    }

    /// <summary>El enlace de la lista entera en una tienda: «tcg» (TCGplayer), «ck» (Card Kingdom) o «mp» (Mana Pool).</summary>
    private static string? EnlaceDeCompra(List<(int N, string Nombre)> lista, string tienda)
    {
        if (lista.Count == 0) return null;
        switch (tienda)
        {
            case "tcg":
            {
                var destino = "https://www.tcgplayer.com/massentry?productline=Magic&c=" + Uri.EscapeDataString(string.Join("||", lista.Select(c => $"{c.N} {c.Nombre}")));
                return "https://partner.tcgplayer.com/c/7369753/1780961/21018?u=" + Uri.EscapeDataString(destino);
            }
            case "ck":
                // Su constructor de mazos, con la cara de delante de las cartas de dos caras.
                return "https://www.cardkingdom.com/builder?c=" + Uri.EscapeDataString(string.Join("\r\n", lista.Select(c => $"{c.N} {c.Nombre.Split(" // ")[0].Trim()}")))
                    + "&partner=mtgcorner&utm_source=mtgcorner&utm_medium=affiliate&utm_campaign=mtgcorner&partner_args=companion";
            case "mp":
            {
                var texto = Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", lista.Select(c => $"{c.N} {c.Nombre}"))));
                return "https://manapool.com/add-deck?deck=" + Uri.EscapeDataString(texto) + "&ref=" + Uri.EscapeDataString(MANAPOOL_REF) + "&tap_s=10690391-9bb35d&tm_tipo=mazo";
            }
        }
        return null;
    }

    /// <summary>
    /// Abre una dirección que puede ser muy larga (un mazo de cien cartas pasa
    /// de los dos mil caracteres que Windows admite al abrir una dirección): se
    /// escribe una página mínima que salta a ella y se abre esa página.
    /// </summary>
    private static void AbrirLargo(string url)
    {
        if (url.Length < 1900) { Abrir(url); return; }
        try
        {
            var carpeta = Path.Combine(Path.GetTempPath(), "MtgCorner");
            Directory.CreateDirectory(carpeta);
            var fichero = Path.Combine(carpeta, "tienda.html");
            var enJs = JsonValue.Create(url)!.ToJsonString();
            var enHtml = System.Net.WebUtility.HtmlEncode(url);
            File.WriteAllText(fichero,
                "<!doctype html><meta charset=\"utf-8\"><title>MTG Corner Arena Companion</title>" +
                $"<script>location.replace({enJs})</script><p><a href=\"{enHtml}\">MTG Corner Arena Companion</a></p>", Encoding.UTF8);
            Abrir(fichero);
        }
        catch { Abrir(url); }
    }

    /// <summary>
    /// LA TIENDA CON UNA CARTA, con nuestra campaña (el usuario, 2027-01-01:
    /// «al darle a ver la carta, en lugar de ir a Scryfall, ¿por qué no vamos a
    /// la tienda más barata o a una por defecto con nuestro nombre de
    /// campaña?»). Cuál es la más barata no se sabe aquí (el precio que hay es
    /// el de TCGplayer, de Scryfall), así que se ofrecen las tres y la de salida
    /// es TCGplayer. Son los mismos enlaces de búsqueda que usa la web para una
    /// carta suelta (lib/cartas.ts y lib/affiliates.ts en su repositorio); Mana
    /// Pool, con su lista de una carta.
    /// </summary>
    internal static string? EnlaceDeCarta(string nombre, string tienda)
    {
        var buscar = Uri.EscapeDataString(nombre.Split(" // ")[0].Trim());
        return tienda switch
        {
            "tcg" => "https://partner.tcgplayer.com/c/7369753/3913679/21018?u=" + Uri.EscapeDataString($"https://www.tcgplayer.com/search/magic/product?productLineName=magic&q={buscar}&view=grid"),
            "ck" => $"https://www.cardkingdom.com/catalog/search?search=header&filter%5Bname%5D={buscar}&partner=mtgcorner&utm_source=mtgcorner&utm_medium=affiliate&utm_campaign=mtgcorner&partner_args=companion",
            "mp" => EnlaceDeCompra([(1, nombre)], "mp"),
            _ => null,
        };
    }

    internal static bool CasaComprarCarta(string nombre, string tienda)
    {
        try
        {
            if (EnlaceDeCarta(nombre, tienda) is not { } url) return false;
            AbrirLargo(url);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Abre la tienda con la lista del mazo (o con las cartas elegidas). false si no hay nada que comprar.</summary>
    internal static bool CasaComprar(int indice, string tienda, IReadOnlyCollection<string>? soloEstas = null)
    {
        if (MazoDeCasaEn(indice) is not { } m) return false;
        try
        {
            if (EnlaceDeCompra(ListaDeCompra(m, soloEstas).Lista, tienda) is not { } url) return false;
            AbrirLargo(url);
            return true;
        }
        catch { return false; }
    }

    // ── guardar y copiar de Arena ─────────────────────────────────────────

    /// <summary>Lo que salió de «guardar y copiar»: una fila por cosa (su nombre y lo que se guardó, o por qué no), si se guardó algo y si hay copia en el portapapeles.</summary>
    internal sealed record ListasGuardadas(List<(string Etiqueta, string Valor)> Filas, bool Algo, bool Copiado);

    private static bool EscribirLista(string nombre, string texto)
    {
        try
        {
            var carpeta = CarpetaDeListas();
            Directory.CreateDirectory(carpeta);
            File.WriteAllText(Path.Combine(carpeta, nombre), texto);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// LA COLECCIÓN, LOS MAZOS Y LOS COMODINES DE ARENA, AL PROGRAMA Y AL
    /// PORTAPAPELES. El usuario (2027-01-01): «en lo de copiar como texto,
    /// debería decir copiar y se guarda en el programa, y también decir que hay
    /// una copia como texto en el portapapeles... además deben copiarse los
    /// comodines que tenemos, que también se guardan en el programa».
    ///
    /// «que» es «coleccion», «mazos», «comodines» o «todo». Cada cosa va a su
    /// fichero en la carpeta de las listas (dentro de la del programa), con los
    /// nombres en inglés como los escribe Arena, y el texto de lo pedido, al
    /// portapapeles. La colección se lee de la memoria de Arena (sólo lectura):
    /// tiene que estar abierto. Nada sale del ordenador.
    /// </summary>
    private static async Task<ListasGuardadas> GuardarListas(string que)
    {
        var filas = new List<(string, string)>();
        var textos = new List<string>();
        var nl = Environment.NewLine;
        var varias = que == "todo";

        if (que is "comodines" or "todo")
        {
            if (ComodinesDelRegistro() is { } c)
            {
                int N(string k) => c[k]?.GetValue<int>() ?? 0;
                var texto = $"// MTG Arena wildcards{nl}Common: {N("comunes")}{nl}Uncommon: {N("infrecuentes")}{nl}Rare: {N("raras")}{nl}Mythic: {N("miticas")}";
                EscribirLista("MTG Arena wildcards.txt", texto);
                textos.Add(texto);
                filas.Add((Textos.T("guardar_l_comodines"), Textos.T("guardar_comodines", N("comunes"), N("infrecuentes"), N("raras"), N("miticas"))));
            }
            else filas.Add((Textos.T("guardar_l_comodines"), Textos.T("guardar_comodines_no")));
        }

        if (que is "coleccion" or "todo")
        {
            var coleccion = await Task.Run(() => LectorArena.LeerColeccion(out _));
            // Con Arena abierto como administrador hay que pedir permiso para leerlo.
            if (coleccion is null && LectorArena.ArenaSinPermiso()) coleccion = await LectorArena.LeerConPermiso();
            var cuantas = (coleccion ?? []).GroupBy(x => x.ArenaId).ToDictionary(g => g.Key, g => g.Max(x => x.Cantidad));
            var lineas = cuantas.Count > 0 ? await Task.Run(() => LineasDeCartas(cuantas)) : [];
            if (lineas.Count == 0) filas.Add((Textos.T("guardar_l_coleccion"), Textos.T("guardar_coleccion_no")));
            else
            {
                var texto = string.Join(nl, lineas);
                EscribirLista("MTG Arena collection.txt", texto);
                textos.Add(varias ? "// MTG Arena collection" + nl + texto : texto);
                filas.Add((Textos.T("guardar_l_coleccion"), Textos.T("guardar_coleccion", lineas.Count, cuantas.Values.Sum())));
            }
        }

        if (que is "mazos" or "todo")
        {
            // El que se lleva ahora (sólo lo sabe el programa de fondo) y los que se han visto elegir.
            var mazos = new List<(string Nombre, (int Grp, int N)[] Cartas)>();
            if (Contexto.Mazo is { Length: > 0 } actual && Contexto.CartasMazo.Length > 0) mazos.Add((actual, Contexto.CartasMazo));
            foreach (var v in MazosVistos().Where(v => !mazos.Any(x => x.Nombre == v.Nombre))) mazos.Add((v.Nombre, v.Cartas.Select(x => (x.Grp, x.N)).ToArray()));
            var bloques = await Task.Run(() => mazos.Select(x =>
            {
                var lineas = LineasDeCartas(x.Cartas.GroupBy(y => y.Grp).ToDictionary(g => g.Key, g => g.Sum(y => y.N)));
                return lineas.Count == 0 ? null : $"// {x.Nombre}{nl}Deck{nl}{string.Join(nl, lineas)}";
            }).Where(b => b is not null).ToList());
            // Y los hechos o pegados en el programa, que no necesitan Arena para existir.
            foreach (var p in LeerPropios().Where(p => !mazos.Any(x => x.Nombre == p.Nombre)))
            {
                var cartas = p.Cartas.Where(c => c is { Nombre.Length: > 0, N: > 0 } && !c.Nombre.Equals(p.Comandante, StringComparison.OrdinalIgnoreCase)).ToList();
                if (cartas.Count == 0) continue;
                var mando = p.Comandante is { Length: > 0 } jefe ? $"Commander{nl}1 {jefe}{nl}{nl}" : "";
                bloques.Add($"// {p.Nombre}{nl}{mando}Deck{nl}{string.Join(nl, cartas.Select(c => $"{c.N} {c.Nombre}"))}");
            }
            if (bloques.Count == 0) filas.Add((Textos.T("guardar_l_mazos"), Textos.T("guardar_mazos_no")));
            else
            {
                var texto = string.Join(nl + nl, bloques);
                EscribirLista("MTG Arena decks.txt", texto);
                textos.Add(texto);
                filas.Add((Textos.T("guardar_l_mazos"), Textos.T("guardar_mazos", bloques.Count)));
            }
        }

        var copiado = textos.Count > 0 && AlPortapapeles(string.Join(nl + nl, textos));
        return new ListasGuardadas(filas, textos.Count > 0, copiado);
    }

    /// <summary>Desde la ventana: guarda y copia, y lo cuenta en una frase para el bocadillo del entrenador.</summary>
    internal static async Task<string> CasaGuardar(string que)
    {
        // El de fondo puede haber visto mazos nuevos desde que se abrió la ventana.
        mazosVistos = null;
        var r = await GuardarListas(que);
        var frases = r.Filas.Select(f => f.Etiqueta + ": " + f.Valor.TrimEnd('.') + ".").ToList();
        if (r.Algo) frases.Add(Textos.T("guardar_l_guardado") + ": " + Textos.T("guardar_en_programa") + (r.Copiado ? " " + Textos.T("guardar_portapapeles") : ""));
        return string.Join(" ", frases);
    }

    /// <summary>
    /// Desde la columna del juego (la fila «Copiar de Arena» y sus tres
    /// botones): lo mismo, contado en un aviso con cada cosa en su fila.
    /// </summary>
    private static async Task CopiarDeArena(string que)
    {
        if (que is "coleccion" or "todo") Superposicion.MostrarSinEsperar(Textos.T("col_copiar"), Textos.T("col_leyendo_coleccion"), 30, avatar: FiguraEntrenador());
        var r = await GuardarListas(que);
        var filas = r.Filas.Select(f => f.Etiqueta.ToUpperInvariant() + "\t" + f.Valor).ToList();
        if (r.Algo) filas.Add(Textos.T("guardar_l_guardado").ToUpperInvariant() + "\t" + Textos.T("guardar_en_programa") + (r.Copiado ? " " + Textos.T("guardar_portapapeles") : ""));
        Superposicion.MostrarSinEsperar(Textos.T("col_copiar"), string.Join("\n", filas), 18, importante: r.Algo, avatar: FiguraEntrenador());
    }

    /// <summary>
    /// Taller: <c>--probar-casa [índice]</c> escribe en la consola lo que vería
    /// la ventana (los mazos guardados, los comodines, la compra del mazo
    /// elegido y el tamaño de sus enlaces) sin abrir nada ni tocar el
    /// portapapeles. Con «combos» detrás del índice, pregunta también sus combos.
    /// </summary>
    private static async Task<int> ProbarCasa(string[] args)
    {
        var mazos = CasaMazos();
        Console.WriteLine($"installed copy: {CopiaInstalada() ?? "none"} | self-contained exe: {SeBastaSolo()} | desktop shortcut: {CasaEnEscritorio()} | starts with Windows: {ArrancaSolo()}");
        Console.WriteLine($"coach: {CasaTono()} | advice: {modoConsejo ?? "-"} | lists folder: {CarpetaDeListas()}");
        Console.WriteLine($"wildcards: {ComodinesDelRegistro()?.ToJsonString() ?? "not in the log"}");
        Console.WriteLine($"saved decks: {mazos.Count}");
        foreach (var (m, i) in mazos.Select((m, i) => (m, i)).Take(40))
            Console.WriteLine($"  {i,2}. {m.Nombre} ({m.Cartas} cards{(m.Propio ? ", own" : "")}{(m.Formato.Length > 0 ? ", " + m.Formato : "")}{(m.Cara is null ? "" : ", face: " + m.Cara)})");
        var indice = args.Length > 0 && int.TryParse(args[0], out var n) ? n : 0;
        if (MazoDeCasaEn(indice) is not { } mazo) return 0;
        var (lista, soloArena) = ListaDeCompra(mazo);
        Console.WriteLine($"deck {indice} «{mazo.Nombre}»: to buy {lista.Sum(c => c.N)} cards in {lista.Count} lines, {soloArena} Arena-only left out");
        foreach (var c in lista.Take(5)) Console.WriteLine($"    {c.N} {c.Nombre}");
        foreach (var tienda in new[] { "tcg", "ck", "mp" })
        {
            var url = EnlaceDeCompra(lista, tienda) ?? "";
            // Sin la referencia de afiliado a la vista: sólo dónde va y cuánto mide.
            Console.WriteLine($"    {tienda}: {url.Length} chars, {(url.Length >= 1900 ? "through the redirect page" : "opened directly")} | {url[..Math.Min(url.Length, 70)]}…");
        }
        if (args.Contains("combos"))
        {
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var c = await CasaCombos(indice, tope.Token);
            Console.WriteLine(c is null ? "combos: not available" : $"combos: {c.Value.Listos.Count} complete, {c.Value.AUna.Count} one card away");
            foreach (var x in (c?.Listos ?? []).Take(3)) Console.WriteLine($"    complete: {string.Join(" + ", x.Piezas)} → {x.Resultado}");
            foreach (var x in (c?.AUna ?? []).Take(3)) Console.WriteLine($"    missing {x.Falta}: {string.Join(" + ", x.Piezas)} → {x.Resultado}");
        }
        return 0;
    }
}
