using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>
/// LO QUE HACE ESTE PROGRAMA: confirmar quién eres en mtgcorner.com, leer de
/// MTG Arena tu colección, tus mazos y tus comodines, y mandarlo a tu cuenta
/// para que elijas en el navegador qué se guarda. No deja ningún fichero en tu
/// ordenador ni al acabar bien ni si algo falla, y sólo LEE.
///
/// UN ÚNICO EJECUTABLE. Hasta el 2026-09-15 esto venía en un zip con otro
/// programa al lado, mtga-tracker-daemon, que era quien leía la memoria: se
/// arrancaba, se le buscaba un puerto libre y se le hablaba por HTTP. Casi todos
/// los fallos reales salieron de ahí — el zip abierto sin extraer, una consola
/// anterior sin cerrar — así que su código vive ahora dentro (vendor/, GPLv3) y
/// se lee aquí mismo. Ver <see cref="LectorArena"/>.
///
/// DOS FUENTES DISTINTAS, a propósito:
///   · la colección sólo existe en la memoria de Arena, así que hay que leerla
///     con Arena abierto;
///   · los mazos y los comodines están en el Player.log, que se lee siempre,
///     incluso con Arena cerrado. Ver <see cref="LogArena"/>.
///
/// EL ORDEN IMPORTA: primero se confirma la sesión y SÓLO DESPUÉS se toca Arena.
/// Sin sesión confirmada no se lee nada — no hay motivo para sacar datos del
/// juego que no se van a poder guardar.
/// </summary>
internal static partial class Program
{
    /// <summary>
    /// La web. Se puede apuntar a otra con la variable de entorno
    /// `MTGCORNER_SITIO` para probar contra un servidor de desarrollo sin
    /// tocar el código; sin ella, la de siempre.
    /// </summary>
    private static readonly string Sitio =
        Environment.GetEnvironmentVariable("MTGCORNER_SITIO") is { Length: > 0 } otro ? otro.TrimEnd('/') : "https://mtgcorner.com";
    /// <summary>
    /// La LISTA de releases, no `/releases/latest`.
    ///
    /// `/releases/latest` devuelve el más reciente por fecha, y ése es siempre
    /// el de la etiqueta móvil `latest`, cuyo `tag_name` es literalmente
    /// "latest": no es una versión y no hay nada que comparar. Los releases
    /// versionados son los `vX.Y.Z`, así que se piden los últimos y se busca el
    /// número más alto entre ellos.
    /// </summary>
    private const string ReleasesApi = "https://api.github.com/repos/lestelor/mtgcorner-arena-bridge/releases?per_page=20";
    private static readonly string PaginaDescarga = Sitio + "/importar-arena";

    /// <summary>
    /// POR DÓNDE PREGUNTA EL PROGRAMA A LA WEB (nombre de una carta, cartas
    /// parecidas). Las mismas rutas existen en <c>/api/puente/…</c>, pero el
    /// cortafuegos de Vercel (modo Challenge) devuelve un 429 «Security
    /// Checkpoint» a todo lo que no es un navegador, y al programa sólo se le
    /// abrió paso por el prefijo <c>/api/mtga-device/…</c>, donde ya vincula el
    /// ordenador. Visto el 2026-09-24: con la 1.11.1 la columna nunca ofrecía
    /// «Cartas similares a…» porque el nombre no llegaba. Lo que se abre EN EL
    /// NAVEGADOR (<c>Abrir(...)</c>) sigue yendo por <c>/api/puente</c>: el
    /// navegador sí pasa el desafío.
    /// </summary>
    private const string PuertaDevice = "/api/mtga-device";
    private static readonly JsonSerializerOptions JsonOpciones = new(JsonSerializerDefaults.Web);

    /// <summary>La versión de este ejecutable (&lt;Version&gt; del .csproj).</summary>
    /// <summary>La versión, para quien se identifica ante otros servicios (AmenazasLocales).</summary>
    internal static string VersionPublica => VersionPropia;
    private static string VersionPropia =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    /// <summary>Una versión más nueva publicada en GitHub, con su fichero.</summary>
    /// <param name="Version">La etiqueta `vX.Y.Z` del release, ya en número.</param>
    /// <param name="Url">El .exe de ese release.</param>
    /// <param name="Sha256">La huella que publica GitHub, si la trae. Es lo que
    /// permite comprobar que lo descargado es exactamente lo publicado.</param>
    private sealed record Novedad(Version Version, string Url, string? Sha256)
    {
        public string Numero => $"{Version.Major}.{Version.Minor}.{Version.Build}";
    }

    /// <summary>
    /// ¿HAY UNA VERSIÓN MÁS NUEVA? Se pregunta una vez al arrancar.
    ///
    /// Es la razón de que ahora se publique con versión: antes el release era
    /// siempre "latest" con el mismo nombre de fichero, así que nadie podía
    /// saber si el .exe de ahí fuera ya lo tenías y se volvía a descargar por si
    /// acaso.
    ///
    /// NO ESTORBA: tres segundos de espera como mucho, cualquier fallo se traga
    /// —sin red, GitHub caído, un límite de peticiones— y si la versión coincide
    /// no escribe nada. Nunca impide usar el programa.
    /// </summary>
    /// <summary>Si la última comprobación LLEGÓ a saber cuál es la última versión. Sin esto, «no hay novedad» y «no se pudo mirar» se confundían: con el límite de peticiones de GitHub agotado, la fila de la columna decía «tienes la última» (el usuario, 2026-09-27, con la 1.14.5 y la 1.14.6 publicada).</summary>
    private static bool ultimaComprobacionOk;

    private static async Task<Novedad?> BuscarVersionNueva()
    {
        ultimaComprobacionOk = false;
        // PRIMERO SIN LA API: la página /releases/latest redirige a la etiqueta
        // de la última versión, y esa redirección no tiene límite de
        // peticiones (la API son 60 por hora y por IP sin token, y se agotan).
        try
        {
            using var sinSaltos = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4) };
            sinSaltos.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaBridge/{VersionPropia}");
            using var r = await sinSaltos.GetAsync("https://github.com/lestelor/mtgcorner-arena-bridge/releases/latest");
            var destino = r.Headers.Location?.ToString() ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(destino, @"/tag/v?(\d+\.\d+\.\d+)$");
            if (m.Success && Version.TryParse(m.Groups[1].Value, out var ultimaWeb))
            {
                ultimaComprobacionOk = true;
                if (!Version.TryParse(VersionPropia, out var mia) || ultimaWeb <= mia) return null;
                var numero = $"{ultimaWeb.Major}.{ultimaWeb.Minor}.{ultimaWeb.Build}";
                var url = $"https://github.com/lestelor/mtgcorner-arena-bridge/releases/download/v{numero}/MtgCornerArenaBridge-{numero}.exe";
                string? sha = null;
                try
                {
                    using var conSaltos = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
                    conSaltos.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaBridge/{VersionPropia}");
                    var huellas = await conSaltos.GetStringAsync($"https://github.com/lestelor/mtgcorner-arena-bridge/releases/download/v{numero}/SHA256.txt");
                    var h = System.Text.RegularExpressions.Regex.Match(huellas, @"\b([0-9a-fA-F]{64})\b");
                    if (h.Success) sha = h.Groups[1].Value;
                }
                catch { /* sin huella se avisa y se deja la página, como siempre */ }
                return new Novedad(ultimaWeb, url, sha);
            }
        }
        catch { /* se prueba con la API */ }
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            // GitHub rechaza las peticiones sin User-Agent.
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaBridge/{VersionPropia}");
            var json = await http.GetStringAsync(ReleasesApi);
            if (JsonNode.Parse(json) is not JsonArray releases) return null;
            ultimaComprobacionOk = true;

            Version? ultima = null;
            JsonNode? mejor = null;
            foreach (var r in releases)
            {
                var etiqueta = r?["tag_name"]?.GetValue<string>();
                // Se salta "latest" y cualquier otra etiqueta que no sea un
                // número de versión.
                if (etiqueta is null || !Version.TryParse(etiqueta.TrimStart('v', 'V'), out var v)) continue;
                if (r?["draft"]?.GetValue<bool>() == true || r?["prerelease"]?.GetValue<bool>() == true) continue;
                if (ultima is null || v > ultima) { ultima = v; mejor = r; }
            }
            if (ultima is null || !Version.TryParse(VersionPropia, out var mia) || ultima <= mia) return null;

            // El .exe de ESE release, no el de la etiqueta móvil: así lo que se
            // descarga es exactamente la versión con la que se ha comparado.
            foreach (var a in (mejor?["assets"] as JsonArray) ?? new JsonArray())
            {
                var nombre = a?["name"]?.GetValue<string>() ?? "";
                if (!nombre.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                var url = a?["browser_download_url"]?.GetValue<string>();
                if (url is null) continue;
                // `digest` llega como "sha256:abc…" cuando GitHub lo publica.
                var digest = a?["digest"]?.GetValue<string>();
                var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    ? digest[7..] : null;
                return new Novedad(ultima, url, sha);
            }
            // Release sin fichero (raro): al menos se puede avisar.
            return new Novedad(ultima, PaginaDescarga, null);
        }
        catch { /* sin red o GitHub de morros: no es asunto de este programa */ }
        return null;
    }

    /// <summary>
    /// LA ACTUALIZACIÓN, PREGUNTANDO PRIMERO.
    ///
    /// Antes esto sólo avisaba, y avisar deja el trabajo hecho a medias: había
    /// que ir a la web, descargar, encontrar el fichero viejo y reemplazarlo a
    /// mano. Ahora se baja, se comprueba y se relanza solo.
    ///
    /// CÓMO SE REEMPLAZA UN .EXE EN MARCHA. Windows no deja escribir encima del
    /// ejecutable de un proceso vivo, pero sí deja RENOMBRARLO: el fichero
    /// abierto sigue siendo el mismo, sólo cambia su nombre. Así que el actual
    /// pasa a `.old`, el nuevo ocupa su sitio, se lanza y este proceso se va. El
    /// `.old` lo borra el siguiente arranque (<see cref="LimpiarViejo"/>), que es
    /// cuando ya no lo tiene nadie abierto. Sin programa auxiliar, que es justo
    /// lo que hace que un actualizador dé problemas.
    ///
    /// LO QUE SE COMPRUEBA ANTES DE EJECUTAR NADA: que venga de la API de GitHub
    /// por HTTPS y que su sha256 sea el que el propio release publica. Este
    /// programa no va firmado, así que la huella es la única garantía de que lo
    /// descargado es lo publicado, y por eso si no cuadra NO se instala.
    ///
    /// DE REGALO, UN AVISO MENOS: lo que baja un navegador queda marcado como
    /// «de internet» y Windows enseña el cartel de SmartScreen al abrirlo. Lo
    /// que baja este programa, no.
    ///
    /// Devuelve true si se ha lanzado la versión nueva: entonces aquí ya no hay
    /// nada más que hacer y este proceso se cierra.
    /// </summary>
    private static async Task<bool> Actualizar(Novedad novedad, bool silencioso)
    {
        // El .exe de este proceso. En un publicado de un solo fichero,
        // ProcessPath es el .exe de verdad (Assembly.Location viene vacío).
        var propio = Environment.ProcessPath;
        var puedeSolo = propio is not null
            && novedad.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && novedad.Sha256 is not null;

        if (!puedeSolo)
        {
            // Sin huella que comprobar o sin saber dónde está uno mismo, se
            // avisa y se deja la página, que es lo que se hacía hasta ahora.
            Textos.Linea("version_nueva", novedad.Numero, VersionPropia, PaginaDescarga);
            Console.WriteLine();
            return false;
        }

        if (!await Preguntar(novedad, silencioso)) return false;

        try
        {
            Textos.Linea("actualizando");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"MtgCornerArenaBridge/{VersionPropia}");
            var datos = await http.GetByteArrayAsync(novedad.Url);

            var huella = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(datos)).ToLowerInvariant();
            if (!string.Equals(huella, novedad.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Textos.Linea("actualizar_huella");
                Textos.Linea("version_nueva", novedad.Numero, VersionPropia, PaginaDescarga);
                Console.WriteLine();
                return false;
            }

            var viejo = propio + ".old";
            if (File.Exists(viejo)) File.Delete(viejo);
            File.Move(propio!, viejo);           // permitido aunque esté en marcha
            await File.WriteAllBytesAsync(propio!, datos);

            Process.Start(new ProcessStartInfo(propio!) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            // Lo más probable: el .exe está en una carpeta donde no se puede
            // escribir. Se deshace lo que se pueda y se sigue con la versión de
            // ahora, que funciona igual.
            try
            {
                var viejo = propio + ".old";
                if (File.Exists(viejo) && !File.Exists(propio!)) File.Move(viejo, propio!);
            }
            catch { /* ya se dice abajo que hay que hacerlo a mano */ }
            Textos.Linea("actualizar_fallo", ex.Message);
            Textos.Linea("version_nueva", novedad.Numero, VersionPropia, PaginaDescarga);
            Console.WriteLine();
            return false;
        }
    }

    /// <summary>
    /// ¿La instalo? Por consola cuando hay alguien mirándola, y con un cuadro de
    /// Windows cuando no lo hay.
    ///
    /// EL CUADRO ES PARA CUANDO NO HAY VENTANA QUE MIRAR: el modo de fondo
    /// (<c>--silencioso</c>) y cualquier arranque con la entrada redirigida, que
    /// es como queda si se deja programado. Una línea de consola ahí no la lee
    /// nadie.
    ///
    /// POR CONSOLA HAY MEDIO MINUTO Y SE SIGUE SIN ACTUALIZAR: quien lo ha
    /// lanzado puede haberse ido a por café, y la pregunta no puede dejar el
    /// programa colgado para siempre. Enter o cualquier tecla que no sea N
    /// acepta, porque la respuesta que casi siempre se quiere es sí y la letra
    /// del sí cambia con el idioma.
    /// </summary>
    private static async Task<bool> Preguntar(Novedad novedad, bool silencioso)
    {
        // Sin ventana que leer no vale preguntar por consola: ni con la bandera
        // del modo de fondo ni cuando la entrada viene de un script o de una
        // tarea programada, que es como se deja esto corriendo solo antes de
        // que exista el modo residente.
        if (silencioso || Console.IsInputRedirected) return Dialogo(novedad);

        try
        {
            Textos.Linea("actualizar_pregunta", novedad.Numero, VersionPropia);
            Textos.Linea("actualizar_teclas");
            for (var i = 0; i < 300; i++)
            {
                if (Console.KeyAvailable)
                {
                    var k = Console.ReadKey(true);
                    Console.WriteLine();
                    return k.Key != ConsoleKey.N && k.Key != ConsoleKey.Escape;
                }
                await Task.Delay(100);
            }
            Console.WriteLine();
            return false;
        }
        catch
        {
            // La consola dijo que sí la había y luego no dejó leer teclas. El
            // cuadro de Windows es lo que queda, y sigue siendo una pregunta.
            return Dialogo(novedad);
        }
    }

    /// <summary>
    /// La misma pregunta, en un cuadro de Windows: «Aceptar» instala.
    ///
    /// Es un MessageBox y no una notificación del sistema a propósito. Una
    /// notificación depende de que el usuario las tenga encendidas, se apila
    /// con las demás y se va sola; esto sale delante, espera, y tiene los dos
    /// botones que hacen falta.
    /// </summary>
    private static bool Dialogo(Novedad novedad)
    {
        const uint OkCancelar = 0x1, Info = 0x40, AlFrente = 0x10000, Encima = 0x40000;
        const int Aceptar = 1;
        return MessageBoxW(IntPtr.Zero,
            Textos.T("actualizar_pregunta", novedad.Numero, VersionPropia),
            Textos.T("titulo"), OkCancelar | Info | AlFrente | Encima) == Aceptar;
    }

    /// <summary>
    /// El ejecutable que la actualización anterior dejó renombrado. Se borra en
    /// el siguiente arranque, que es cuando ya no lo tiene abierto nadie. Si no
    /// se deja (un antivirus mirándolo), no pasa nada: se intentará otra vez.
    /// </summary>
    private static void LimpiarViejo()
    {
        try
        {
            var viejo = Environment.ProcessPath + ".old";
            if (File.Exists(viejo)) File.Delete(viejo);
        }
        catch { /* el fichero sobra, no molesta */ }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int proceso);
    [DllImport("kernel32.dll")] private static extern bool AllocConsole();

    private static async Task<int> Main(string[] args)
    {
        // Sin consola propia desde la 2.1.0 (WinExe): si se lanza desde una, los talleres escriben en ella.
        try { AttachConsole(-1); } catch { /* sin consola de quien lo lanza */ }
        try { Console.OutputEncoding = Encoding.UTF8; } catch { /* sin consola: nada que codificar */ }
        // Lo primero que se lee en la ventana: qué versión es ésta (pedido del
        // usuario el 2026-09-26, para saber qué tiene sin buscar el fichero).
        Console.WriteLine($"MTG Corner Arena Companion v{VersionPropia}");
        // --version: SÓLO la línea de arriba, y fuera. Antes de nada más, a
        // propósito: sin esto un argumento desconocido seguía el camino normal,
        // que registra el enlace mtgcorner:// y el arranque con Windows a ESTE
        // fichero y cierra el residente que hubiera. Pasó el 2026-10-08 al
        // comprobar un release descargado: el puente del usuario quedó cerrado y
        // su arranque apuntando a un fichero temporal que luego se borró.
        if (args.Length > 0 && args[0] is "--version" or "-v") return 0;
        // La copia con permiso de administrador que lanza «Leer ahora» (ver
        // LectorArena.LeerConPermiso): lee la colección, la deja en el fichero y
        // se va. También antes de nada más, por lo mismo que --version: no debe
        // registrar el enlace ni el arranque, ni tocar el residente.
        if (args.Length > 1 && args[0] == "--leer-coleccion-a") return LectorArena.EscribirColeccionEn(args[1]);
        Columna.Version = VersionPropia;
        // Primera suposición: el idioma de Windows, que es lo único que se sabe
        // antes de hablar con nadie. En cuanto se confirma en el navegador, la
        // web dice en qué idioma se está jugando y manda ése. Ver Textos.cs.
        Textos.EscogerElDeWindows(IdiomaDeWindows());

        // LA VERSIÓN AUTÓNOMA (rama autonomo, 2026-12-31; ver AUTONOMO.md y
        // Autonomo.cs): sin nuestra web, con la IA de la persona. Es lo que hace
        // este programa ahora. Lo de antes (vincular, importar, los paneles de la
        // web) sigue en el código detrás de --clasico, pero la web ya no contesta.
        if (!args.Contains("--clasico")) return await MainAutonomo(args);

        // EL ENLACE mtgcorner:// apunta a ESTE ejecutable, esté hoy donde esté
        // (ver Protocolo.cs). Y si es el enlace quien nos abre, sólo «importar»
        // hace algo: es el flujo normal de abajo. Lo demás se ignora, que
        // cualquier web puede poner un enlace así.
        // Salvo en los modos de taller (--probar-…) y --licencia: con el build de
        // pruebas se registraba el enlace a ESA copia, y la web dejaba de abrir
        // el programa de verdad hasta que éste se volvía a abrir (2026-10-09).
        if (!(args.Length > 0 && (args[0].StartsWith("--probar", StringComparison.Ordinal) || args[0] == "--licencia")))
            Protocolo.Registrar();
        var accion = Protocolo.Accion(args);
        if (accion is not null && accion != "importar") return 0;

        // Modos que no conectan con nada: comprobar el recorte del registro,
        // probar la lectura de la colección y volcar la licencia.
        if (args.Length > 0 && args[0] == "--probar-log") return ProbarLog(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-coleccion") return ProbarColeccion();
        if (args.Length > 0 && args[0] == "--probar-offsets") return ProbarOffsets.Ejecutar();
        // La lectura con permiso de administrador, sola: sale el aviso de Windows.
        if (args.Length > 0 && args[0] == "--probar-permiso")
        {
            Console.WriteLine("Arena as administrator and this program not: " + LectorArena.ArenaSinPermiso());
            var conPermiso = await LectorArena.LeerConPermiso();
            Console.WriteLine(conPermiso is null ? "Couldn't read it with permission." : $"Read with permission: {conPermiso.Length} cards, {conPermiso.Sum(c => c.Cantidad)} copies.");
            return conPermiso is null ? 1 : 0;
        }
        if (args.Length > 0 && args[0] == "--licencia") return EscribirLicencia();
        // Poner o quitar el arranque con Windows. Son dos líneas en el registro
        // del usuario y no conectan con nada, como los de prueba de arriba.
        if (args.Length > 0 && args[0] == "--arrancar-solo") return Inicio(true);
        if (args.Length > 0 && args[0] == "--no-arrancar-solo") return Inicio(false);
        // Y el modo de fondo, que es donde vive todo lo demás de este programa
        // sin que nadie tenga que lanzarlo.
        if (args.Contains("--residente")) return await Residente();
        // Ver el aviso que se pinta encima de Arena sin tener que importar
        // nada. Con Arena abierto sale sobre su ventana; sin él, en la esquina
        // de la pantalla.
        if (args.Length > 0 && args[0] == "--probar-superposicion")
        {
            Superposicion.Mostrar(Textos.T("sup_titulo"), Textos.T("sup_guardado", 5343), 8);
            return 0;
        }
        // Ver la columna de iconos sobre Arena sin arrancar el residente. Los
        // iconos sólo dicen por consola cuál se ha pulsado.
        if (args.Length > 0 && args[0] == "--probar-columna")
        {
            Columna.SiempreVisible = true;
            Columna.ForzarAbierta = args.Contains("--abierta");
            Columna.BajarImagenCarta = BajarImagen;
            Columna.Iniciar((a, d) => { Console.WriteLine($"pulsado: {a} {d}"); return Task.CompletedTask; }, ArrancaSolo);
            // --novedad: como si hubiera versión nueva (su fila, sola y destacada).
            if (args.Contains("--novedad")) Columna.Destacar("version");
            // --contexto: con las filas que pone el juego, para verlas sin jugar.
            if (args.Contains("--contexto"))
            {
                Columna.FilasDeContexto(
                    (Columna.Accion.Mejorar, "Mono-White Auras (2)", Textos.T("col_mejorar", "Mono-White Auras (2)")),
                    (Columna.Accion.UltimoConsejo, "ultimoconsejo", Textos.T("col_ultimo_consejo", 6)),
                    (Columna.Accion.MazoRival, "mazorival", Textos.T("col_mazo_rival", "Orzhov Lifegain")),
                    (Columna.Accion.Similares, "58437", "Plains"),
                    (Columna.Accion.Similares, "92081", Textos.T("col_carta_rival", "Starscape Cleric")),
                    (Columna.Accion.SinergiaRival, "sinrival:0", Textos.T("col_sinergia_rival", "cementerio, con un nombre larguísimo para ver el visor")),
                    (Columna.Accion.Resumen, "resumen", Textos.T("col_resumen")));
                Columna.Destacar("resumen");
                // --mazo: las cartas del último mazo del registro, como en el residente.
                if (args.Contains("--mazo"))
                {
                    var vinculoMazo = Vinculo.Leer();
                    using var httpMazo = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
                    if (vinculoMazo is not null) httpMazo.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoMazo.Token);
                    // El registro de ahora (el último de la lista), abierto sin estorbar a Arena, que lo está escribiendo.
                    var registro = LogArena.FicherosPorDefecto(LogArena.Carpeta()).LastOrDefault(File.Exists);
                    string? linea = null;
                    if (registro is not null)
                    {
                        using var fs = new FileStream(registro, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var sr = new StreamReader(fs);
                        for (var l = sr.ReadLine(); l is not null; l = sr.ReadLine())
                            // La línea con la lista: la de la petición (la respuesta, «<== EventSetDeckV3(…)», no la lleva).
                            if ((l.Contains("EventSetDeckV3", StringComparison.Ordinal) || l.Contains("DeckUpsertDeckV3", StringComparison.Ordinal)) && l.Contains("MainDeck", StringComparison.Ordinal)) linea = l;
                    }
                    var deLinea = linea is null ? [] : Contexto.CartasDe(linea);
                    var resp = await httpMazo.GetAsync($"{PuertaDevice}/cartas?ids={string.Join(",", deLinea.Select(c => c.Grp))}");
                    var dm = await resp.Content.ReadFromJsonAsync<RespuestaCartasMazo>(JsonOpciones);
                    var lista = new List<Columna.CartaMazo>();
                    foreach (var c in dm?.Cartas ?? [])
                        lista.Add(new Columna.CartaMazo(c.Arena, deLinea.First(x => x.Grp == c.Arena).N, c.Nombre ?? "?", c.Coste ?? "", c.Cmc, c.Tierra, await BajarImagen(c.Arte), CartaEntera(c.Arte)));
                    Columna.CartasDelMazo(lista);
                    Console.WriteLine($"mazo de prueba: {lista.Count} cartas");
                }
                // --aviso: un aviso con miniaturas, como el de una sinergia del rival.
                if (args.Contains("--aviso"))
                {
                    var urls = new[]
                    {
                        "https://cards.scryfall.io/normal/front/1/9/19775c18-4cc0-49d3-86e4-0841768cbf4d.jpg",
                        "https://cards.scryfall.io/normal/front/8/3/83f20a32-9f5d-4a68-8995-549e57554da2.jpg",
                        "https://cards.scryfall.io/normal/front/9/6/96b6b2e1-c3e6-464c-8a13-b15deb34e862.jpg",
                    };
                    var ficheros = await Task.WhenAll(urls.Select(BajarImagen));
                    Console.WriteLine($"aviso de prueba: {ficheros.Count(f => f is not null)} miniaturas bajadas");
                    Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_sinergia_rival", NombreRegla("cementerio"), "Kiora, the Rising Tide + Bringer of the Last Gift"), 12,
                        ficheros.Where(f => f is not null).Select(f => f!).ToArray(), fijo: true);
                }
            }
            // --draft=N: el sobre N (desde 1) del draft del registro de ahora, como
            // en el residente; sin número, el 18 (con los colores ya pesando).
            if (args.FirstOrDefault(a => a.StartsWith("--draft", StringComparison.Ordinal)) is { } argDraft)
            {
                var vinculoDr = Vinculo.Leer();
                using var httpDr = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
                if (vinculoDr is not null) httpDr.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoDr.Token);
                var registroDr = LogArena.FicherosPorDefecto(LogArena.Carpeta()).LastOrDefault(File.Exists);
                var estadoDr = new Contexto.EstadoDraft();
                var sobresDr = new List<Contexto.SobreDraft>();
                if (registroDr is not null)
                {
                    using var fs = new FileStream(registroDr, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    for (var l = sr.ReadLine(); l is not null; l = sr.ReadLine())
                    {
                        var antes = estadoDr.Sobre;
                        Contexto.LineaDeDraft(l, estadoDr);
                        if (estadoDr.Sobre is { } s && !ReferenceEquals(s, antes)) sobresDr.Add(s);
                    }
                }
                var nDr = argDraft.Contains('=') && int.TryParse(argDraft[(argDraft.IndexOf('=') + 1)..], out var nPedido) ? nPedido : 18;
                if (sobresDr.Count == 0) Console.WriteLine("No hay ningún draft en el registro.");
                else
                {
                    var sobreDr = sobresDr[Math.Clamp(nDr - 1, 0, sobresDr.Count - 1)];
                    await Draft.Mostrar(httpDr, sobreDr, BajarImagen, deTaller: true);
                    Console.WriteLine($"draft de prueba: sobre {sobreDr.Sobre}, elección {sobreDr.Eleccion}");
                }
            }
            // --mazodraft: el mazo sugerido del último draft del registro, con su
            // ventana, su fila y el aviso del plan, como al acabar el draft.
            if (args.Contains("--mazodraft"))
            {
                var vinculoMd = Vinculo.Leer();
                using var httpMd = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
                if (vinculoMd is not null) httpMd.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoMd.Token);
                var estadoMd = new Contexto.EstadoDraft();
                Contexto.PoolDraft? poolMd = null;
                if (LogArena.FicherosPorDefecto(LogArena.Carpeta()).LastOrDefault(File.Exists) is { } registroMd)
                {
                    using var fs = new FileStream(registroMd, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    for (var l = sr.ReadLine(); l is not null; l = sr.ReadLine())
                    {
                        Contexto.LineaDeDraft(l, estadoMd);
                        if (estadoMd.Terminado is { } t) poolMd = t;
                    }
                }
                if (poolMd is null) Console.WriteLine("No hay ningún draft acabado en el registro.");
                else
                {
                    // El entrenador, como en el residente: el plan sale con su figura.
                    Superposicion.Entrenador = DatosEntrenador;
                    await PrecargarEntrenadores();
                    await Draft.MostrarMazo(httpMd, poolMd, BajarImagen, () => tonoActual,
                        (t, x) => Superposicion.MostrarSinEsperar(t, x, 30, importante: true, avatar: FiguraEntrenador()));
                    Console.WriteLine($"mazo de prueba: {poolMd.Cartas.Length} elegidas de {poolMd.Edicion}");
                }
            }
            Console.WriteLine("Columna sobre Arena durante 40 s…");
            await Task.Delay(TimeSpan.FromSeconds(40));
            Columna.Cerrar();
            return 0;
        }
        // Preguntar a la web cómo se llama una carta EXACTAMENTE como lo hace el
        // residente (mismo cliente, mismas cabeceras, mismo token), y contar qué
        // vuelve: estado, tipo de contenido y el cuerpo. Para cuando la columna
        // no ofrece nada y hay que saber si es la web o el cortafuegos.
        if (args.Length > 0 && args[0] == "--probar-nombre")
        {
            var v = Vinculo.Leer();
            using var h = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(1) };
            h.DefaultRequestHeaders.Add("X-Bridge-Version", VersionPropia);
            if (v is not null) h.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", v.Token);
            var grpPrueba = args.Length > 1 ? args[1] : "58437";
            try
            {
                var r = await h.GetAsync($"{PuertaDevice}/carta/{grpPrueba}");
                var cuerpo = await r.Content.ReadAsStringAsync();
                Console.WriteLine($"HTTP {(int)r.StatusCode} | {r.Content.Headers.ContentType} | vínculo={(v is null ? "no" : "sí")}");
                Console.WriteLine(cuerpo.Length > 300 ? cuerpo[..300] + "…" : cuerpo);
            }
            catch (Exception ex) { Console.WriteLine("EXCEPCIÓN: " + ex.GetType().Name + ": " + ex.Message); }
            return 0;
        }
        // Preguntar por las amenazas de una mesa dada por NOMBRES, como lo haría
        // el residente con los arena_id de la mesa del rival, y enseñar lo que
        // vuelve: sirve para comprobar la puerta y el formato sin una partida.
        if (args.Length > 0 && args[0] == "--probar-amenazas")
        {
            using var h = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(1) };
            h.DefaultRequestHeaders.Add("X-Bridge-Version", VersionPropia);
            // Con nombres («Thassa's Oracle,Demonic Consultation») o, si el primer
            // argumento son arena_ids separados por comas, con `ids=` y `vistas=`
            // como manda el residente. Y el aviso con miniaturas, como en partida.
            var nombresMesa = args.Length > 1 ? string.Join(",", args.Skip(1)) : "Thassa's Oracle,Demonic Consultation";
            var porIds = args.Length > 1 && args[1].All(ch => char.IsDigit(ch) || ch == ',');
            try
            {
                var consulta = porIds
                    ? $"{PuertaDevice}/amenazas?ids={Uri.EscapeDataString(args[1])}&vistas={Uri.EscapeDataString(args[1])}&idioma={Textos.Idioma}&formato=standard"
                    : $"{PuertaDevice}/amenazas?nombres={Uri.EscapeDataString(nombresMesa)}&idioma={Textos.Idioma}";
                var r = await h.GetFromJsonAsync<RespuestaAmenazas>(consulta, JsonOpciones);
                foreach (var c in r?.Listos ?? []) Console.WriteLine($"LISTO  {c.Resultado} | {string.Join(" + ", (c.Piezas ?? []).Select(p => p.Nombre + (p.EnMesa ? " (en mesa)" : "")))} | {c.Url}");
                foreach (var c in (r?.Casi ?? []).Take(3)) Console.WriteLine($"CASI   {c.Resultado} | {string.Join(" + ", (c.Piezas ?? []).Select(p => p.Nombre + (p.EnMesa ? " (en mesa)" : "")))}");
                foreach (var g in r?.Sinergias ?? []) Console.WriteLine($"SINERGIA {g.Regla} | {string.Join(" + ", (g.Cartas ?? []).Select(c => c.Nombre + " [" + c.Papel + (c.EnMesa ? ", en mesa" : "") + "]"))}");
                Console.WriteLine($"({(r?.Listos ?? []).Length} listos, {(r?.Casi ?? []).Length} casi, {(r?.Sinergias ?? []).Length} sinergias)");
                if ((r?.Sinergias ?? []).FirstOrDefault(g => g.Cartas is { Length: >= 2 }) is { } g2)
                {
                    var cartasSin = (g2.Cartas ?? []).OrderByDescending(c => c.EnMesa).Take(4).ToArray();
                    var minis = await Task.WhenAll(cartasSin.Select(c => BajarImagen(c.Imagen)));
                    Console.WriteLine($"miniaturas bajadas: {minis.Count(f => f is not null)} de {cartasSin.Length}");
                    Superposicion.Mostrar(Textos.T("sup_titulo"), Textos.T("sup_sinergia_rival", NombreRegla(g2.Regla), string.Join(" + ", cartasSin.Select(c => c.Nombre))), 8,
                        minis.Where(f => f is not null).Select(f => f!).ToArray(), fijo: true);
                }
            }
            catch (Exception ex) { Console.WriteLine("EXCEPCIÓN: " + ex.Message); }
            return 0;
        }
        // Ver el panel de cartas encima de Arena sin jugar: con el arena_id que
        // se le pase, o el de una carta cualquiera de la partida de pruebas.
        if (args.Length > 0 && args[0] == "--probar-version")
        {
            var nov = await BuscarVersionNueva();
            Console.WriteLine($"propia={VersionPropia} comprobado={ultimaComprobacionOk} novedad={(nov is null ? "-" : nov.Numero + " " + nov.Url + " sha=" + (nov.Sha256 ?? "-"))}");
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-estadisticas")
        {
            // El panel de Stats con una respuesta guardada de /estadisticas, 15 s.
            var d = JsonSerializer.Deserialize<RespuestaEstadisticas>(File.ReadAllText(args[1]), JsonOpciones)!;
            PanelCartas.SiempreVisible = true;
            PanelCartas.AlAbrir = AbrirDelPanel;
            await EnsenarEstadisticas(d);
            await Task.Delay(TimeSpan.FromSeconds(15));
            PanelCartas.Cerrar();
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-importacion")
        {
            // El diálogo de importar con una respuesta guardada de /importacion,
            // 40 s; guardar no sube nada: espera dos segundos y dice qué se eligió.
            var d = JsonSerializer.Deserialize<RespuestaRevision>(File.ReadAllText(args[1]), JsonOpciones)!;
            PanelCartas.SiempreVisible = true;
            var rot = d.Rotulos!;
            var mazosPrueba = (d.Mazos ?? []).Select(m => new PanelCartas.MazoImp(m.ArenaId!, m.Nombre!, m.Estado ?? "nuevo", m.Etiqueta ?? "", m.Detalle ?? "", m.Marcado)).ToArray();
            var falla = args.Contains("--falla");
            PanelCartas.MostrarTexto(rot.Titulo ?? Textos.T("imp_titulo"), [], "", conImportacion: new PanelCartas.Importacion(
                rot.Intro ?? "", rot.Recientes ?? "", rot.Todos ?? "", rot.Ninguno ?? "", d.Coleccion, d.ColeccionTexto, mazosPrueba,
                Guardar: async (elegidos, coleccion) =>
                {
                    await Task.Delay(2000);
                    Console.WriteLine($"guardar: coleccion={coleccion} mazos={string.Join(",", elegidos)}");
                    return !falla;
                },
                AbrirWeb: () => Console.WriteLine("abrir la web")));
            await Task.Delay(TimeSpan.FromSeconds(40));
            PanelCartas.Cerrar();
            return 0;
        }
        // --probar-pila [--tono=X]: varios avisos a la vez (2026-10-04). El consejo
        // arriba con la figura; la alerta y el informativo, bocadillos de seguida
        // debajo; al irse el consejo (14 s), la alerta hereda la figura.
        if (args.Length > 0 && args[0] == "--probar-pila")
        {
            if (args.FirstOrDefault(a => a.StartsWith("--tono=")) is { } tonoP && TONOS.Contains(tonoP[7..])) tonoActual = tonoP[7..];
            await PrecargarEntrenadores();
            Superposicion.Entrenador = DatosEntrenador;
            ConectarCambioDeEntrenador();
            Superposicion.MostrarSinEsperar(Textos.T("consejo_titulo", 4), "Play Plains, then cast Skyward Spider: you need a creature to hang your auras on, and it has ward 2.", 14, importante: true);
            await Task.Delay(1200);
            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_amenaza", "Kiora, the Rising Tide + Bringer of the Last Gift", "reanimate everything"), 30, fijo: true);
            await Task.Delay(1200);
            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_subiendo"), 10);
            await Task.Delay(20000);
            return 0;
        }
        // --probar-carrera [ms]: dos consejos casi a la vez (2026-10-11), como dos
        // respuestas de la web que llegan juntas: el segundo sustituye al primero,
        // con sus cuentas (el mazo del rival), mientras aún nacen. Antes las cuentas
        // nacían huérfanas, desplazadas a la derecha y medio fuera de Arena.
        if (args.Length > 0 && args[0] == "--probar-carrera")
        {
            var msC = args.Length > 1 && int.TryParse(args[1], out var m) ? m : 30;
            await PrecargarEntrenadores();
            Superposicion.Entrenador = DatosEntrenador;
            MostrarConsejo(Textos.T("consejo_titulo_rival", 2), "Keep mana open for your instant.", Textos.T("cons_rival_colores", "Izzet Prowess"));
            await Task.Delay(msC);
            MostrarConsejo(Textos.T("consejo_titulo", 3), "Play Plains, then cast Skyward Spider.", "");
            await Task.Delay(15000);
            return 0;
        }
        // --probar-mesa [registro]: repasa un registro de Arena (por defecto el
        // Player-prev.log) y escribe la mesa de cada aviso de fase con lo que
        // manda el consejo: instancia, fuerza/resistencia de ahora, mareo, a qué
        // va pegada y las fichas. Sin ventanas (2026-10-07). Con --consejo, las
        // cuatro últimas mesas de la última partida se mandan a la web (la de
        // MTGCORNER_SITIO, p. ej. http://localhost:3000) y se escribe la respuesta.
        if (args.Length > 0 && args[0] == "--probar-mesa")
        {
            var registroM = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Path.Combine(LogArena.Carpeta(), "Player-prev.log");
            var ultimas = new List<(Contexto.Mesa Mesa, bool Rival)>();
            void Apuntar(Contexto.Mesa m, bool rival)
            {
                // Una partida nueva (el turno vuelve atrás): fuera las de la anterior.
                if (ultimas.Count > 0 && m.Turno < ultimas[^1].Mesa.Turno - 2) ultimas.Clear();
                ultimas.Add((m, rival));
            }
            string Carta(Contexto.EnMesa c) => $"{(c.Ficha is { } f ? f + "*" : c.Grp.ToString())}#{c.Id}"
                + (c.Fuerza is { } fu ? $" {fu}/{c.Resistencia}" : "") + (c.Girada ? " g" : "") + (c.Mareada ? " m" : "") + (c.En is { } en ? $" ->#{en}" : "")
                + (c.Retiene is { Length: > 0 } ret ? $" retiene[{string.Join(",", ret)}]" : "");
            // Brawl: los comandantes, «grp (zona de mando, lanzado N)» o «grp (fuera)».
            static string Mandos(Contexto.Comandante[]? cs) => cs is { Length: > 0 } ? string.Join(", ", cs.Select(c => $"{c.Grp} ({(c.EnZona ? "zona de mando" : "fuera")}, lanzado {c.Lanzado})")) : "-";
            void Escribir(string que, Contexto.Mesa m) => Console.WriteLine(
                $"{que} T{m.Turno} vidas {m.VidaYo}/{m.VidaRival} mano=[{string.Join(",", m.Mano)}]\n  mía:   {string.Join(" | ", m.Mia.Where(c => !c.Tierra).Select(Carta))} (+{m.Mia.Count(c => c.Tierra)} tierras, {m.Mia.Count(c => c.Tierra && !c.Girada)} sin girar)\n  rival: {string.Join(" | ", m.DelRival.Where(c => !c.Tierra).Select(Carta))} (+{m.DelRival.Count(c => c.Tierra)} tierras)\n  comandante: {Mandos(m.Comandantes)} · del rival: {Mandos(m.ComandantesRival)}");
            // Los permanentes que eligieron un tipo al entrar (Cavern of Souls): cuál.
            void Elegidos(Contexto.Mesa m)
            {
                var e = m.Mia.Concat(m.DelRival).Where(c => c.Elegido is not null).Select(c => $"{c.Grp}#{c.Id} {c.Elegido}").ToArray();
                if (e.Length > 0) Console.WriteLine("  tipo elegido: " + string.Join(" | ", e));
            }
            Contexto.MiFasePrincipal += m => { Escribir("FASE PRINCIPAL", m); Elegidos(m); Apuntar(m, false); };
            Contexto.TurnoDelRival += m => { Escribir("TURNO RIVAL", m); Elegidos(m); Apuntar(m, true); };
            Contexto.Repasar(registroM);
            Console.WriteLine($"vistas del rival al final: [{string.Join(",", Contexto.VistasRival)}]  formato={Contexto.Formato}");
            if (!args.Contains("--consejo")) return 0;
            var vinculoM = Vinculo.Leer();
            using var httpM = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            if (vinculoM is not null) httpM.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoM.Token);
            foreach (var (m, rival) in ultimas.TakeLast(4))
            {
                var r = await httpM.PostAsJsonAsync($"{PuertaDevice}/consejo", CuerpoConsejo(m, rival), JsonOpciones);
                var crudo = await r.Content.ReadAsStringAsync();
                Console.WriteLine($"\n=== {(rival ? "TURNO RIVAL" : "FASE PRINCIPAL")} T{m.Turno} → {(int)r.StatusCode}\n{crudo}");
                // Y la línea de lo calculado, como saldría debajo del consejo.
                try { if (JsonSerializer.Deserialize<RespuestaConsejo>(crudo, JsonOpciones) is { } dm && LineaCalculada(dm.Datos, rival) is { Length: > 0 } lc) Console.WriteLine("  LÍNEA: " + lc.Replace("\n", " | ")); }
                catch { /* sólo es el taller */ }
            }
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-consejo")
        {
            // Una mesa de ejemplo con cartas de Mono-White Auras: turno 3, dos
            // Llanuras sin girar y un rival con una criatura.
            var vinculoC = Vinculo.Leer();
            using var httpC = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            if (vinculoC is not null) httpC.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoC.Token);
            var mesaC = new Contexto.Mesa(3, [58437, 92081, 51307, 91549, 92073],
                [new(58437, false, true), new(58437, false, true), new(92089, false, false)], [new(93838, false, false)], 20, 18);
            Console.WriteLine($"competitivo «Qualifier_Weekend»: {EventoCompetitivo("Qualifier_Weekend")} · «Ladder»: {EventoCompetitivo("Ladder")} · «ArenaDirect_MSH_Play»: {EventoCompetitivo("ArenaDirect_MSH_Play")} · «DirectGameLimited»: {EventoCompetitivo("DirectGameLimited")}");
            // --tono=sargento (o amable, directo): la figura y la voz de ese entrenador.
            if (args.FirstOrDefault(a => a.StartsWith("--tono=")) is { } tonoArg && TONOS.Contains(tonoArg[7..])) tonoActual = tonoArg[7..];
            await PrecargarEntrenadores();
            Superposicion.Entrenador = DatosEntrenador;
            await ConsejoTurno(httpC, mesaC);
            await Task.Delay(TimeSpan.FromSeconds(args.Contains("--sin-ventana") ? 1 : 26));
            return 0;
        }
        // --probar-nombres: lee la base de cartas de Arena y dice cuántas cartas
        // mandaría a la web (ver MandarNombres). Con --enviar las manda de verdad,
        // al sitio de MTGCORNER_SITIO si está puesto, aunque ya se hubieran mandado.
        if (args.Length > 0 && args[0] == "--probar-nombres")
        {
            var todas = BaseArena.Todas();
            if (todas is null) { Console.WriteLine("No se ha podido leer la base de cartas de Arena."); return 1; }
            Console.WriteLine($"base {todas.Value.Firma}: {todas.Value.Cartas.Count} cartas primarias");
            foreach (var c in todas.Value.Cartas.Where(c => c.Grp is 58441 or 58453 or 6873)) Console.WriteLine($"  {c.Grp}: {c.Nombre} [{c.Set} {c.Numero}]");
            if (args.Contains("--enviar"))
            {
                var vinculoN = Vinculo.Leer();
                if (vinculoN is null) { Console.WriteLine("Sin vincular: no hay token para mandar."); return 1; }
                using var httpN = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
                httpN.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoN.Token);
                Console.WriteLine(await MandarNombres(httpN, forzar: true));
            }
            return 0;
        }
        if (args.Length > 0 && (args[0] == "--probar-rastreador" || args[0] == "--probar-mulligan"))
        {
            // El mazo del último registro, como en el residente, y luego el
            // rastreador (con unas cuantas cartas «ya vistas») o los consejos de
            // tres manos de ejemplo.
            var vinculoP = Vinculo.Leer();
            using var httpP = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            if (vinculoP is not null) httpP.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoP.Token);
            var registroP = LogArena.FicherosPorDefecto(LogArena.Carpeta()).LastOrDefault(File.Exists);
            string? lineaP = null;
            if (registroP is not null)
            {
                using var fs = new FileStream(registroP, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                for (var l = sr.ReadLine(); l is not null; l = sr.ReadLine())
                    if ((l.Contains("EventSetDeckV3", StringComparison.Ordinal) || l.Contains("DeckUpsertDeckV3", StringComparison.Ordinal)) && l.Contains("MainDeck", StringComparison.Ordinal)) lineaP = l;
            }
            var mazoP = lineaP is null ? [] : Contexto.CartasDe(lineaP);
            var dp = await (await httpP.GetAsync($"{PuertaDevice}/cartas?ids={string.Join(",", mazoP.Select(c => c.Grp))}")).Content.ReadFromJsonAsync<RespuestaCartasMazo>(JsonOpciones);
            var listaP = new List<Columna.CartaMazo>();
            foreach (var c in dp?.Cartas ?? []) listaP.Add(new Columna.CartaMazo(c.Arena, mazoP.First(x => x.Grp == c.Arena).N, c.Nombre ?? "?", c.Coste ?? "", c.Cmc, c.Tierra, await BajarImagen(c.Arte), CartaEntera(c.Arte)));
            cartasDelMazoActual = listaP;
            Console.WriteLine($"mazo de prueba: {listaP.Count} cartas distintas, {mazoP.Sum(c => c.N)} en total");
            if (args[0] == "--probar-mulligan")
            {
                var tierraP = listaP.Where(c => c.Tierra).Select(c => c.Grp).FirstOrDefault();
                var hechizos = listaP.Where(c => !c.Tierra).OrderBy(c => c.Cmc).Select(c => c.Grp).ToArray();
                int[] Mano(int t) => [.. Enumerable.Repeat(tierraP, t), .. Enumerable.Range(0, 7 - t).Select(i => hechizos[i % hechizos.Length])];
                // Con quién empieza (1.26.3): empiezas, empieza el rival, sin saberlo.
                foreach (var (t, m, e) in new (int, int, bool?)[] { (2, 0, true), (1, 0, true), (1, 0, false), (3, 0, false), (5, 0, null), (2, 1, true) })
                    Console.WriteLine($"{t} tierras, {m} mulligans, {(e is null ? "sin saber quien empieza" : e.Value ? "empiezas" : "empieza el rival")}: {TextoMulligan(Mano(t), t, m, mazoP, "prueba", e)}");
                // --ia: también la respuesta de la IA para la mano de 2 tierras, y para la de 1 empezando tú y robando primero.
                if (args.Contains("--ia"))
                {
                    var rIa = await httpP.PostAsJsonAsync($"{PuertaDevice}/mulligan", new { idioma = Textos.Idioma, formato = "standard", mano = Mano(2), mazo = mazoP.Select(c => new { grp = c.Grp, n = c.N }), mulligans = 0, tierras = 2, probabilidad = 54, objetivo = 3 }, JsonOpciones);
                    Console.WriteLine($"IA (2 tierras): {await rIa.Content.ReadAsStringAsync()}");
                    foreach (var e in new[] { true, false })
                    {
                        var (p1, o1, s1) = Probabilidades(Mano(1), 1, mazoP, e);
                        var r1 = await httpP.PostAsJsonAsync($"{PuertaDevice}/mulligan", new { idioma = Textos.Idioma, formato = "standard", mano = Mano(1), mazo = mazoP.Select(c => new { grp = c.Grp, n = c.N }), nombreMazo = args.SkipWhile(a => a != "--mazo").Skip(1).FirstOrDefault(), mulligans = 0, tierras = 1, probabilidad = Math.Round(p1 * 100), objetivo = o1, empiezo = e, segunda = s1 is { } x ? Math.Round(x * 100) : (double?)null }, JsonOpciones);
                        Console.WriteLine($"IA (1 tierra, {(e ? "empiezas" : "empieza el rival")}): {await r1.Content.ReadAsStringAsync()}");
                    }
                }
                // --sin-ventana: sólo la consola (para probar con una partida en marcha).
                if (args.Contains("--sin-ventana")) return 0;
                await PrecargarEntrenadores();
                Superposicion.Entrenador = DatosEntrenador;
                Superposicion.MostrarSinEsperar(Textos.T("mul_titulo"), TextoMulligan(Mano(2), 2, 1, mazoP, "prueba"), 15, importante: true);
                await Task.Delay(TimeSpan.FromSeconds(16));
                return 0;
            }
            // Unas cuantas ya fuera de la biblioteca: una de cada una de las cinco primeras y dos tierras.
            var fueraP = new Dictionary<int, int>();
            foreach (var c in listaP.Where(c => !c.Tierra).Take(5)) fueraP[c.Grp] = Math.Min(c.N, c.Grp % 2 == 0 ? 1 : c.N);
            foreach (var c in listaP.Where(c => c.Tierra).Take(1)) fueraP[c.Grp] = 2;
            var tamP = mazoP.Sum(c => c.N) - fueraP.Values.Sum();
            Columna.SiempreVisible = true;
            Columna.ForzarAbierta = true;
            Columna.Iniciar((a, d) => { Console.WriteLine($"pulsado: {a} {d}"); return Task.CompletedTask; }, ArrancaSolo);
            await Task.Delay(500);
            Columna.FilasDeContexto((Columna.Accion.Mano, "mano", Textos.T("col_mano", "Quédatela")));
            Columna.Destacar("mano");
            Columna.Rastreo(listaP.Select(c => c with { N = c.N - fueraP.GetValueOrDefault(c.Grp) }).ToArray(), tamP);
            Console.WriteLine($"rastreador de prueba en la columna: biblioteca {tamP}, 25 s");
            await Task.Delay(TimeSpan.FromSeconds(25));
            Columna.Cerrar();
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-resumen")
        {
            // El panel de texto con un resumen guardado (JSON de /resumen), 10 s,
            // visible aunque Arena no esté delante.
            var d = JsonSerializer.Deserialize<RespuestaResumen>(File.ReadAllText(args[1]), JsonOpciones)!;
            PanelCartas.SiempreVisible = true;
            // Una partida inventada, para que salga la curva de vidas en la prueba.
            var turnosPrueba = new List<Contexto.Turno>();
            int[] vy = [20, 20, 20, 18, 18, 14, 14, 9, 9, 3], vr = [20, 20, 17, 17, 12, 12, 12, 8, 8, 8];
            for (var i = 0; i < vy.Length; i++) turnosPrueba.Add(new Contexto.Turno { N = i + 1, Activo = i % 2 == 0 ? "yo" : "rival", VidaYo = vy[i], VidaRival = vr[i] });
            partidaPendiente = new Contexto.Partida("standard", "Mono-White Auras", false, "Concede", turnosPrueba, []);
            await EnsenarResumen(d);
            await Task.Delay(TimeSpan.FromSeconds(10));
            PanelCartas.Cerrar();
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-panel")
        {
            var vinculoPanel = Vinculo.Leer();
            using var httpPanel = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            if (vinculoPanel is not null) httpPanel.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoPanel.Token);
            PanelCartas.SiempreVisible = true;
            var cual = args.Length > 1 ? args[1] : "91550";
            Console.WriteLine($"Panel de similares de {cual}...");
            // --zoom: la carta de la cabecera, grande, sin tener que poner el ratón encima.
            PanelCartas.ZoomDePrueba = args.Contains("--zoom");
            // --copias: copias inventadas (una de cada dos cartas), para ver las marcas sin la web.
            copiasDePrueba = args.Contains("--copias");
            Console.WriteLine(await PanelRelacionadas(httpPanel, cual, args.Length > 2 && !args[2].StartsWith("--") ? args[2] : "similares") ? "ensenado" : "no se pudo");
            await Task.Delay(TimeSpan.FromSeconds(40));
            PanelCartas.Cerrar();
            return 0;
        }
        // TALLER DEL DRAFT: los sobres de un registro, valorados como en la columna,
        // por consola y sin ventanas (se puede con Arena abierto y jugando). Con
        // cada sobre, la carta que se cogió de verdad, para comparar.
        if (args.Length > 0 && args[0] == "--probar-draft")
        {
            var vinculoD = Vinculo.Leer();
            using var httpD = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            if (vinculoD is not null) httpD.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoD.Token);
            var registroD = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : LogArena.FicherosPorDefecto(LogArena.Carpeta()).LastOrDefault(File.Exists);
            if (registroD is null || !File.Exists(registroD)) { Console.WriteLine("Sin registro."); return 1; }
            var estadoD = new Contexto.EstadoDraft();
            var sobresD = new List<Contexto.SobreDraft>();
            using (var fs = new FileStream(registroD, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs))
                for (var l = sr.ReadLine(); l is not null; l = sr.ReadLine())
                {
                    var antes = estadoD.Sobre;
                    Contexto.LineaDeDraft(l, estadoD);
                    if (estadoD.Sobre is { } s && !ReferenceEquals(s, antes) && (sobresD.Count == 0 || sobresD[^1].Eleccion != s.Eleccion || sobresD[^1].Sobre != s.Sobre)) sobresD.Add(s);
                }
            Console.WriteLine($"{registroD}: {sobresD.Count} sobres");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (var i = 0; i < sobresD.Count; i++)
            {
                var s = sobresD[i];
                var datosD = await Draft.Datos(httpD, s.Edicion, s.Evento);
                if (datosD is null) { Console.WriteLine($"{s.Edicion}: sin datos de la web"); continue; }
                var (cartasD, coloresD) = Draft.Valorar(s, datosD);
                var deArenaD = BaseArena.Nombres(cartasD.Where(c => c.Datos is null).Select(c => c.Grp));
                // Lo que se cogió: lo que el sobre siguiente lleva de más.
                var cogida = i + 1 < sobresD.Count ? sobresD[i + 1].Elegidas.Except(s.Elegidas).Cast<int?>().FirstOrDefault() : null;
                Console.WriteLine($"\nSobre {s.Sobre} · elección {s.Eleccion} · llevas {s.Elegidas.Length} · tus colores {(coloresD.Length > 0 ? coloresD : "-")}");
                foreach (var v in cartasD)
                    Console.WriteLine($"  {(v.Nota is double n ? n.ToString("0.0", inv) : " - ")}  {(v.Datos?.Gih is double g ? (g * 100).ToString("0.0", inv) + "%" : "     -")}  {v.Datos?.Nombre ?? (deArenaD.TryGetValue(v.Grp, out var na) ? na + " [Arena]" : "#" + v.Grp)}{(v.Datos?.Color is { Length: > 0 } col ? " (" + col + ")" : "")}{(v.Grp == cogida ? "   <- cogiste" : "")}");
                // --consejo: lo que dice el entrenador, en unas cuantas elecciones (la
                // IA cuesta; --consejo=todas, en las 45).
                var conConsejo = args.FirstOrDefault(a => a.StartsWith("--consejo", StringComparison.Ordinal));
                if (conConsejo is not null && (conConsejo == "--consejo=todas" || new[] { 1, 2, 6, 10, 16, 18, 24, 31, 38 }.Contains(i + 1)))
                {
                    var candidatasD = cartasD.Where(c => c.Nota is not null).Take(4).Select(c => c.Grp).ToArray();
                    var cons = candidatasD.Length >= 2 ? await Draft.Consejo(httpD, s, candidatasD, coloresD, tonoActual) : null;
                    var nombreCons = cartasD.FirstOrDefault(c => c.Grp == cons?.Eleccion)?.Datos?.Nombre;
                    Console.WriteLine(nombreCons is null ? "  ENTRENADOR: (sin respuesta)" : $"  ENTRENADOR: {nombreCons}{(cons!.Eleccion == candidatasD[0] ? "" : "  [distinta de la nota]")} — {cons.PorQue}");
                }
            }
            // --mazo: el mazo sugerido con lo elegido, y el plan del entrenador
            // (lo que sale al acabar el draft, por consola).
            if (args.Contains("--mazo"))
            {
                var pool = estadoD.Terminado ?? (sobresD.Count > 0 ? new Contexto.PoolDraft(sobresD[^1].Evento, sobresD[^1].Edicion, sobresD[^1].Elegidas) : null);
                if (pool is null) { Console.WriteLine("\nSin draft acabado."); return 1; }
                var datosM = await Draft.Datos(httpD, pool.Edicion, pool.Evento);
                var mazoM = datosM is null ? null : Draft.Construir(pool.Cartas, datosM);
                Console.WriteLine($"\nMAZO con {pool.Cartas.Length} elegidas ({(estadoD.Terminado is null ? "draft sin acabar" : "draft acabado")}):");
                if (mazoM is null) { Console.WriteLine("  (no sale: sin datos o menos de 15 jugables)"); return 1; }
                Console.WriteLine($"  {mazoM.Colores} · {string.Join(" + ", mazoM.Tierras.Select(t => $"{t.N} {t.Color}"))} · {mazoM.Cartas.Count(c => c.EsCriatura)} criaturas");
                foreach (var c in mazoM.Cartas) Console.WriteLine($"  {(c.EsCriatura ? "C" : " ")} {c.Nombre} ({c.Color})");
                var fueraM = pool.Cartas.Where(g => !mazoM.Cartas.Any(c => c.Arena == g)).ToArray();
                var nombresFuera = datosM!.Cartas?.Where(c => fueraM.Contains(c.Arena)).Select(c => c.Nombre).ToList() ?? [];
                Console.WriteLine($"  banquillo ({fueraM.Length}): {string.Join(", ", nombresFuera)}");
                Console.WriteLine($"\nPLAN: {await Draft.Plan(httpD, pool, mazoM, tonoActual) ?? "(sin respuesta)"}");
            }
            return 0;
        }
        // TALLER DEL EDITOR DE INSTRUCCIONES (EditorInstrucciones.cs): lo abre con
        // un texto de muestra y escribe lo que devuelve. Sin la web: no lee ni guarda.
        // TALLER DE LA OPINIÓN: la pregunta del entrenador con las rarezas, como al
        // ganar una partida (o como desde el botón, con --boton). Sin tocar los ajustes.
        if (args.Length > 0 && args[0] == "--probar-opinion")
        {
            sinGuardarAjustes = true;
            if (LeerAjustes().Tono is { } tonoO && TONOS.Contains(tonoO)) tonoActual = tonoO;
            if (args.FirstOrDefault(a => a.StartsWith("--tono=")) is { } tonoArgO && TONOS.Contains(tonoArgO[7..])) tonoActual = tonoArgO[7..];
            var vinculoO = Vinculo.Leer();
            using var httpO = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            httpO.DefaultRequestHeaders.Add("X-Bridge-Version", VersionPropia);
            if (vinculoO is not null) httpO.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoO.Token);
            await PrecargarEntrenadores();
            Superposicion.Entrenador = DatosEntrenador;
            Superposicion.CambiarEntrenador = () => { };
            Superposicion.SiguienteEntrenador = () => Textos.T("tono_" + TONOS[(Array.IndexOf(TONOS, tonoActual) + 1) % TONOS.Length]);
            Superposicion.Hablar = () => { };
            PreguntarOpinion(httpO, args.Contains("--boton") ? "boton" : "partida");
            await Task.Delay(TimeSpan.FromSeconds(60));
            return 0;
        }
        // TALLER DEL SALUDO: el del entrenador al abrir Arena, con su bocadillo
        // (pulsarlo abre el editor, que lee y guarda en la cuenta de verdad).
        // --tono=amable|directo|sargento para ver otro; sin él, el que tengas.
        if (args.Length > 0 && args[0] == "--probar-saludo")
        {
            var ajustesS = LeerAjustes();
            if (ajustesS.Tono is { } tonoS && TONOS.Contains(tonoS)) tonoActual = tonoS;
            if (args.FirstOrDefault(a => a.StartsWith("--tono=")) is { } tonoArgS && TONOS.Contains(tonoArgS[7..])) tonoActual = tonoArgS[7..];
            var vinculoS = Vinculo.Leer();
            using var httpS = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
            if (vinculoS is not null) httpS.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoS.Token);
            await PrecargarEntrenadores();
            Superposicion.Entrenador = DatosEntrenador;
            // El botón de cambiar, para que se vea como en el residente; aquí no
            // cambia nada (pulsarlo en el residente sí guarda el entrenador elegido).
            Superposicion.CambiarEntrenador = () => { };
            Superposicion.SiguienteEntrenador = () => Textos.T("tono_" + TONOS[(Array.IndexOf(TONOS, tonoActual) + 1) % TONOS.Length]);
            Superposicion.Hablar = () => _ = Task.Run(() => EditarInstrucciones(httpS));
            MostrarSaludo();
            await Task.Delay(TimeSpan.FromSeconds(40));
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-instrucciones")
        {
            if (args.Length > 1 && args[1].StartsWith("--idioma=")) Textos.Escoger(args[1]["--idioma=".Length..]);
            // El entrenador, como en el residente: su aviso sale con su figura.
            Superposicion.Entrenador = DatosEntrenador;
            await PrecargarEntrenadores();
            // --web: el recorrido de la fila de la columna, leyendo y guardando en la cuenta de verdad.
            if (args.Contains("--web"))
            {
                var vinculoI = Vinculo.Leer();
                using var httpI = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(2) };
                if (vinculoI is not null) httpI.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculoI.Token);
                await EditarInstrucciones(httpI);
                await Task.Delay(TimeSpan.FromSeconds(14));
                return 0;
            }
            var devuelto = await EditorInstrucciones.Editar("Soy nuevo en Limitado.\nExplícame las habilidades raras.", 500);
            Console.WriteLine(devuelto is null ? "(cancelado)" : $"GUARDAR ({devuelto.Length}): {devuelto}");
            if (devuelto is not null)
            {
                AvisoInstrucciones(true, devuelto.Trim().Length == 0);
                await Task.Delay(TimeSpan.FromSeconds(14));
            }
            return 0;
        }
        // Ver qué saca el vigía del registro (Contexto.cs) con Arena en marcha:
        // mazo actual, carta bajo el ratón, si hay partida. Sesenta segundos.
        if (args.Length > 0 && args[0] == "--probar-contexto")
        {
            Contexto.Cambio += () => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  mazo={Contexto.Mazo ?? "-"}  tu carta={Contexto.Carta?.ToString() ?? "-"}  carta rival={Contexto.CartaRival?.ToString() ?? "-"}  colores={(Contexto.MisColores.Length > 0 ? Contexto.MisColores : "-")}  mesa rival=[{string.Join(",", Contexto.MesaRival)}]  formato={Contexto.Formato ?? "-"}{(Contexto.Edicion is { } ed ? "/" + ed : "")}  partida={Contexto.EnPartida}");
            Contexto.PartidaAcabada += () =>
            {
                Console.WriteLine($"PARTIDA ACABADA: gané={Contexto.UltimaPartida?.Gane} razón={Contexto.UltimaPartida?.Razon} turnos={Contexto.UltimaPartida?.Turnos.Count}");
                foreach (var m in Contexto.UltimaPartida?.Manos ?? [])
                    Console.WriteLine($"  mano ofrecida [{string.Join(",", m.Cartas)}] → {(m.Aceptada is true ? "aceptada" : m.Aceptada is false ? "mulligan" : "?")}");
                foreach (var t in Contexto.UltimaPartida?.Turnos ?? [])
                    Console.WriteLine($"  T{t.N} {t.Activo}  vida {t.VidaYo?.ToString() ?? "?"}/{t.VidaRival?.ToString() ?? "?"}  mano=[{string.Join(",", t.ManoYo)}]  yo=[{string.Join(",", t.JugadasYo)}] rival=[{string.Join(",", t.JugadasRival)}]  daño a mí {t.DanoAYo} al rival {t.DanoARival}");
            };
            // La biblioteca (rastreador) y las manos ofrecidas (consejo de mulligan).
            Contexto.BibliotecaCambio += () => Console.WriteLine($"BIBLIOTECA {Contexto.BibliotecaTam}  fuera=[{string.Join(",", Contexto.FueraDeBiblioteca.Select(kv => $"{kv.Key}x{kv.Value}"))}]");
            Contexto.ManoNueva += (cartas, tierras, mulligans) => Console.WriteLine($"MANO OFRECIDA [{string.Join(",", cartas)}] tierras={tierras} mulligans={mulligans}");
            Contexto.TurnoDelRival += m => Console.WriteLine($"TURNO DEL RIVAL T{m.Turno} mano=[{string.Join(",", m.Mano)}] mía=[{string.Join(",", m.Mia.Select(c => c.Grp + (c.Girada ? "g" : "")))}]");
            Contexto.MiFasePrincipal += m => Console.WriteLine($"FASE PRINCIPAL T{m.Turno} mano=[{string.Join(",", m.Mano)}] mía=[{string.Join(",", m.Mia.Select(c => c.Grp + (c.Girada ? "g" : "")))}] rival=[{string.Join(",", m.DelRival.Select(c => c.Grp + (c.Girada ? "g" : "")))}] vidas {m.VidaYo}/{m.VidaRival}");
            // Con un segundo argumento se vigila otro fichero (un Player-prev.log
            // con partidas acabadas, para probar la cronología sin jugar una).
            Contexto.Iniciar(args.Length > 1 ? args[1] : Path.Combine(LogArena.Carpeta(), "Player.log"));
            Console.WriteLine("Vigilando el registro durante 60 s…");
            await Task.Delay(TimeSpan.FromSeconds(60));
            // Al final, las vidas con que quedó el último turno (llegan DESPUÉS
            // del fin de partida, ver turnoFinal) y el marcador de la sesión.
            if (Contexto.UltimaPartida?.Turnos is { Count: > 0 } ts) Console.WriteLine($"VIDAS FINALES: yo {ts[^1].VidaYo?.ToString() ?? "?"} / rival {ts[^1].VidaRival?.ToString() ?? "?"}");
            var (vic, der) = Contexto.MarcadorDelRegistro(args.Length > 1 ? args[1] : Path.Combine(LogArena.Carpeta(), "Player.log"));
            Console.WriteLine($"MARCADOR DEL REGISTRO ENTERO: {vic} – {der}");
            return 0;
        }

        // SIN NADIE MIRANDO LA CONSOLA. Es la bandera con la que arrancará el
        // modo de fondo, y de momento sólo cambia una cosa: lo que se preguntaría
        // por consola se pregunta con un cuadro de Windows, que es lo único que
        // se ve cuando no hay ventana.
        var silencioso = args.Contains("--silencioso");

        Textos.Linea("titulo");
        Console.WriteLine("==================================");
        Console.WriteLine();

        // Lo que dejó la actualización anterior, cuando ya no lo tiene abierto
        // nadie.
        LimpiarViejo();

        // ANTES DE NADA, LA VERSIÓN. Si hay una más nueva se ofrece instalarla
        // aquí mismo, y si se acepta este proceso se va: sigue el que se acaba
        // de lanzar, que ya es la versión nueva. Si no hay novedad, no se nota
        // que esto ha pasado.
        var novedad = await BuscarVersionNueva();
        if (novedad is not null && await Actualizar(novedad, silencioso)) return 0;

        // 10 s bastaba de sobra para iniciar/confirmar/consultar el vínculo,
        // pero la ÚLTIMA llamada —guardar— puede tardar de verdad: mtgcorner.com
        // traduce cada carta contra Scryfall en lotes, y una colección real son
        // miles. Con 10 s este cliente cortaba la petición antes de que el
        // servidor pudiera terminar.
        using var http = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(4) };
        // QUÉ VERSIÓN ES ESTA, en cada petición. Con ella la web puede decir
        // «este ordenador tiene la 1.4.0 y hay la 1.5.0» sabiéndolo de verdad,
        // en vez de adivinarlo por lo que recuerde el navegador. Se guarda en
        // el dispositivo vinculado (ver /api/mtga-import).
        http.DefaultRequestHeaders.Add("X-Bridge-Version", VersionPropia);

        // ── 1. Quién eres ─────────────────────────────────────────────────
        //
        // La PRIMERA vez, confirmado en tu navegador y nunca aquí. Las demás,
        // con el token que quedó guardado de esa vez (ver Vinculo.cs): sin
        // pestaña, sin esperas y sin nada que teclear. Ese es justo el paso que
        // impedía que este programa pudiera quedarse de fondo.
        var vinculo = Vinculo.Leer();
        string? token = vinculo?.Token;
        string? codigo = null;
        if (token is null)
        {
            (token, codigo) = await Vincular(http);
            if (token is null && codigo is null) return Esperar(1);
        }
        else
        {
            // El idioma en el que se vinculó, que sin navegador ya no hay quien
            // lo diga. Si el fichero es de una versión anterior y no lo trae, se
            // queda el de Windows, que es lo que había antes de esto.
            Textos.Escoger(vinculo!.Idioma);
            Textos.Linea("ya_vinculado");
            Console.WriteLine();
        }
        if (token is not null)
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        // ── 2. La colección, de la memoria de Arena ────────────────────────
        var coleccion = await LeerColeccion();
        Console.WriteLine();

        // ── 3. Mazos y comodines, del Player.log ───────────────────────────
        var carpeta = LogArena.Carpeta();
        Textos.Linea("leyendo_log");
        var log = LogArena.Leer(LogArena.FicherosPorDefecto(carpeta));
        if (!log.HayLog)
        {
            Textos.Linea("sin_log", carpeta);
            Textos.Linea("sin_log_2");
        }
        else if (!log.HayDetalle)
        {
            Textos.Linea("sin_detalle_1");
            Textos.Linea("sin_detalle_2");
            Textos.Linea("sin_detalle_3");
        }
        else
        {
            Textos.Linea("log_encontrado", log.InicioSesion, log.Ediciones);
        }

        if (coleccion is null && log.Fragmentos is null)
        {
            Console.WriteLine();
            Textos.Linea("nada_que_guardar");
            return Esperar(1);
        }

        // ── 4. A tu cuenta, con el mismo código ya confirmado ──────────────
        Console.WriteLine();
        Console.WriteLine(coleccion is null
            ? Textos.T("enviando")
            : Textos.T("enviando_con_cartas", coleccion.Length));
        var (respuesta, estado, errorRed) = await SubirImportacion(http, codigo, coleccion, log.Fragmentos);
        if (errorRed is not null)
        {
            Textos.Linea("sin_conexion_guardar", errorRed);
            return Esperar(1);
        }
        if (estado != 200)
        {
            // UN TOKEN QUE YA NO VALE responde 401: revocado desde la web, o de
            // una cuenta que ya no existe. Se borra el vínculo aquí mismo, que
            // si no este programa repetiría el mismo rechazo para siempre; sin
            // fichero, la próxima ejecución vuelve a vincular sola.
            if (estado == 401 && token is not null)
            {
                Vinculo.Borrar();
                Console.WriteLine();
                Textos.Linea("vinculo_caducado");
                return Esperar(1);
            }
            Textos.Linea("rechazado", estado);
            return Esperar(1);
        }

        // ── 5. Tú eliges en el navegador qué se guarda ─────────────────────
        // Un log trae TODOS los mazos de la cuenta de Arena, y uno que ya exista
        // en MTG Corner con el mismo nombre se reescribiría entero. Por eso el
        // servidor lo deja pendiente y nada se guarda hasta que marcas qué
        // quieres en /importar-arena?revisar=<id>.
        if (respuesta?.Pendiente is string pendiente)
        {
            var revisar = $"{Sitio}{RutaImportar()}?revisar={Uri.EscapeDataString(pendiente)}";
            var deColeccion = respuesta.Coleccion > 0 ? Textos.T("y_coleccion", respuesta.Coleccion) : "";
            Console.WriteLine();
            Textos.Linea("leidos_mazos", respuesta.Mazos ?? 0, deColeccion);
            Textos.Linea("abriendo_revision");
            Textos.Linea("si_no_abre", revisar);
            Textos.Linea("nada_hasta_confirmar");

            /**
             * LA OFERTA DEL MODO DE FONDO VA AQUÍ, ANTES DEL NAVEGADOR.
             *
             * Estaba después, y por eso no la veía nadie: abrir el navegador se
             * lleva el foco, y la pregunta se imprimía en una ventana que ya
             * estaba detrás. Se comprobó en una ejecución real: la consola pasó
             * de «nada se guarda hasta que confirmes» a la cuenta atrás sin que
             * la pregunta llegara a leerse.
             *
             * Aquí todavía está delante y acaba de leerse lo que hizo el
             * programa, que es el momento en que «¿lo dejo funcionando solo?»
             * significa algo.
             */
            await OfrecerArranqueSolo();
            DejarResidenteEnMarcha();

            try { Process.Start(new ProcessStartInfo(revisar) { UseShellExecute = true }); }
            catch { /* la URL de arriba basta si esto falla */ }
            // Y encima de Arena, para quien esté jugando y no mirando esta
            // ventana (ver Superposicion.cs).
            Superposicion.Mostrar(Textos.T("sup_titulo"), Textos.T("sup_pendiente", respuesta.Mazos ?? 0));
            return Esperar(0);
        }

        // Un servidor anterior al paso de revisión guarda directamente y
        // devuelve el resumen de lo guardado.
        var mazos = (respuesta?.MazosGuardados ?? []).Where(n => n != "Arena").ToArray();
        Console.WriteLine();
        Textos.Linea("hecho");
        if (coleccion is not null) Textos.Linea("hecho_coleccion");
        if (mazos.Length > 0) Textos.Linea("hecho_mazos", mazos.Length, string.Join(", ", mazos.Take(6)) + (mazos.Length > 6 ? ", …" : ""));
        if (respuesta?.ComodinesGuardados == true) Textos.Linea("hecho_comodines");
        if (respuesta?.SinTraducir > 0) Textos.Linea("hecho_sin_traducir", respuesta.SinTraducir);
        Superposicion.Mostrar(Textos.T("sup_titulo"), Textos.T("sup_guardado", respuesta?.CartasGuardadas ?? 0));
        await OfrecerArranqueSolo();
        DejarResidenteEnMarcha();
        return Esperar(0);
    }

    /// <summary>
    /// LA SUBIDA, EN UN SOLO SITIO. La usan el modo normal y el residente, que
    /// hacen cosas muy distintas con el resultado (consola y navegador el uno,
    /// silencio y aviso sobre el juego el otro) pero mandan exactamente lo
    /// mismo.
    ///
    /// Siempre con <c>Revisar: true</c>: nada se guarda sin que la persona diga
    /// qué mazos quiere. Un log trae TODOS los de la cuenta de Arena, y los que
    /// ya existan en la web con el mismo nombre se reescribirían enteros.
    ///
    /// Devuelve el código de estado y, si hubo un fallo de red, su mensaje. No
    /// escribe nada por consola: quien llama decide cómo contarlo.
    /// </summary>
    private static async Task<(RespuestaImportar? Respuesta, int Estado, string? Error)> SubirImportacion(
        HttpClient http, string? codigo, CartaColeccion[]? coleccion, string? fragmentos)
    {
        var cuerpo = new PeticionImportar(codigo, null, [], coleccion, [], fragmentos, Revisar: true);
        try
        {
            var resp = await http.PostAsJsonAsync("/api/mtga-import", cuerpo, JsonOpciones);
            if (!resp.IsSuccessStatusCode) return (null, (int)resp.StatusCode, null);
            return (await resp.Content.ReadFromJsonAsync<RespuestaImportar>(JsonOpciones), 200, null);
        }
        catch (Exception ex)
        {
            return (null, 0, ex.Message);
        }
    }

    /// <summary>
    /// Una pregunta de sí o no por consola, con el mismo medio minuto de plazo
    /// que la de actualizar: quien lanzó esto puede haberse ido, y ninguna
    /// pregunta puede dejar el programa colgado. Sin consola interactiva
    /// contesta que no, que es lo que no cambia nada.
    /// </summary>
    private static async Task<bool> PreguntarSiNo(string clave)
    {
        try
        {
            if (Console.IsInputRedirected) return false;
            Console.WriteLine();
            Textos.Linea(clave);
            Textos.Linea("residente_teclas");
            for (var i = 0; i < 300; i++)
            {
                if (Console.KeyAvailable)
                {
                    var k = Console.ReadKey(true);
                    Console.WriteLine();
                    return k.Key != ConsoleKey.N && k.Key != ConsoleKey.Escape;
                }
                await Task.Delay(100);
            }
            Console.WriteLine();
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// SE OFRECE AL FINAL, NO AL PRINCIPIO, y sólo si no está ya puesto.
    ///
    /// Al terminar una importación se acaba de ver para qué sirve el programa,
    /// que es el momento en que «¿lo dejo funcionando solo?» significa algo.
    /// Preguntarlo al arrancar, antes de haber hecho nada, es pedir permiso
    /// para instalarse.
    /// </summary>
    private static async Task OfrecerArranqueSolo()
    {
        if (ArrancaSolo()) return;
        // `lanzar: false`: el residente lo pone en marcha DejarResidenteEnMarcha,
        // que es quien sabe que la subida de esta ejecución ya está hecha.
        if (await PreguntarSiNo("residente_ofrecer")) Inicio(true, lanzar: false);
    }

    /// <summary>
    /// EL MODO RESIDENTE: se queda de fondo y sincroniza SOLO, cuando abres
    /// Arena. Es lo que esta herramienta prometía desde el principio y no podía
    /// cumplir mientras cada ejecución pidiera confirmar en el navegador; con el
    /// ordenador ya vinculado (ver Vinculo.cs) sube con su token y no pregunta
    /// nada.
    ///
    /// EL CICLO, Y POR QUÉ SON DOS SUBIDAS:
    ///   · Al ABRIR Arena, en cuanto la colección está cargada en memoria: es el
    ///     único momento en que se puede leer la colección entera.
    ///   · Al CERRARLO, del log: los mazos que hayas tocado durante la sesión se
    ///     escriben ahí, y a media partida todavía no están.
    ///
    /// NO ABRE EL NAVEGADOR NUNCA. Lo leído se queda pendiente en tu cuenta y la
    /// web avisa cuando entras. Una pestaña nueva cada vez que abres el juego es
    /// exactamente lo que hace que un programa así se desinstale.
    ///
    /// SIN VENTANA: se esconde la consola. Arrancado desde el registro de
    /// Windows saldría una ventana negra en cada inicio de sesión.
    ///
    /// NO TERMINA NUNCA por su cuenta, salvo si el vínculo deja de valer: ahí no
    /// hay nada que hacer sin una persona delante.
    /// </summary>
    private static async Task<int> Residente()
    {
        try { ShowWindow(GetConsoleWindow(), 0); } catch { /* SW_HIDE; sin consola, mejor */ }

        // UNO SOLO. Windows lo lanza al iniciar sesión, y desde la 1.10.0 también
        // se lanza al momento al aceptar el arranque automático: sin esto habría
        // dos procesos subiendo lo mismo y pintando dos columnas.
        using var unico = new Mutex(true, @"Local\MtgCornerArenaBridgeResidente", out var primero);
        if (!primero) return 0;

        var vinculo = Vinculo.Leer();
        if (vinculo is null) return 1;   // sin vincular no hay a quién subir
        Textos.Escoger(vinculo.Idioma);

        using var http = new HttpClient { BaseAddress = new Uri(Sitio), Timeout = TimeSpan.FromMinutes(4) };
        http.DefaultRequestHeaders.Add("X-Bridge-Version", VersionPropia);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vinculo.Token);

        // Las subidas, de una en una: la del ciclo y la que pide el icono
        // «Importar ahora» pueden coincidir.
        var subiendo = new SemaphoreSlim(1, 1);
        async Task<bool> Subir(CartaColeccion[]? col, string? frag, bool avisar = true, Action<Subida>? alTerminar = null, bool abrirNavegador = false)
        {
            await subiendo.WaitAsync();
            try { return await SubirDeFondo(http, col, frag, avisar, alTerminar, abrirNavegador); }
            finally { subiendo.Release(); }
        }
        // La misma subida, sin aviso, para la partida recién acabada (ver SubirTrasPartida).
        subirSinAviso = frag => Subir(null, frag, avisar: false);
        // La colección leída con permiso de administrador (ver AvisarSinPermiso):
        // se sube sola y se dice cómo fue. Si quedan mazos por elegir, lo avisa
        // la propia subida.
        void SubirConPermiso(CartaColeccion[] col) => _ = Subir(col, null, alTerminar: fin =>
        {
            if (fin == Subida.AlDia) Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_coleccion_subida", col.Length), 8, ranura: "permiso");
            else if (fin == Subida.Fallo) Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_fallo"), 10, ranura: "permiso");
        });

        // LA COLUMNA DE ICONOS SOBRE EL JUEGO (ver Columna.cs): lo que hace cada uno.
        Columna.Iniciar(async (accion, dato) =>
        {
            switch (accion)
            {
                case Columna.Accion.Importar:
                    /**
                     * CON RESPUESTA EN PANTALLA, siempre. Antes sólo salía el aviso
                     * cuando había mazos que revisar: si todo estaba ya al día el
                     * icono parecía no hacer nada («no sale nada en pantalla», el
                     * usuario, 2026-09-24). Ahora dice que está subiendo y luego
                     * cómo ha ido: pendiente de tu OK, al día, o que falló.
                     */
                    Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_subiendo"), 30);
                    // Pulsado a mano: si hay mazos que revisar, se ABRE la página de
                    // revisión (el aviso decía «esperan en el navegador» y nada lo
                    // abría; el usuario, 2026-09-26).
                    // Arena como administrador: los mazos se suben igual, y la
                    // colección se ofrece leerla con permiso (ver AvisarSinPermiso).
                    var colImportar = LectorArena.LeerColeccion(out _);
                    if (colImportar is null && LectorArena.ArenaSinPermiso()) AvisarSinPermiso(SubirConPermiso);
                    await Subir(colImportar, LogArena.Leer(LogArena.FicherosPorDefecto(LogArena.Carpeta())).Fragmentos,
                        abrirNavegador: true,
                        alTerminar: fin =>
                        {
                            switch (fin)
                            {
                                case Subida.AlDia: Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_al_dia")); break;
                                case Subida.Nada: Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_sin_datos")); break;
                                case Subida.Fallo: Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_fallo")); break;
                                // Pendiente: SubirDeFondo ya ha puesto su aviso.
                            }
                        });
                    break;
                case Columna.Accion.Coleccion:
                    Abrir(Sitio + RutaWeb("coleccion"));
                    break;
                case Columna.Accion.Inicio:
                    Abrir(Sitio + RutaWeb("inicio"));
                    break;
                case Columna.Accion.Constructor:
                    Abrir(Sitio + RutaWeb("constructor"));
                    break;
                case Columna.Accion.Arranque:
                    // Sin lanzar otro residente: éste ya lo es.
                    Inicio(!ArrancaSolo(), lanzar: false);
                    Columna.Refrescar();
                    break;
                // Las filas que pone el juego (ver más abajo): abren la web en el
                // sitio exacto, que es quien sabe traducir nombre de mazo → mazo
                // tuyo y arena_id → carta (rutas /api/puente/*).
                // «Mejorar» abre su desplegable en la propia columna; la primera
                // fila, el creador de mazos inteligente, lleva a la web como antes.
                case Columna.Accion.Mejorar:
                case Columna.Accion.Creador:
                    if (dato is not null) Abrir($"{Sitio}/api/puente/mazo?nombre={Uri.EscapeDataString(dato)}&idioma={Textos.Idioma}");
                    break;
                // El plan del entrenador de ese mazo, AQUÍ, en el panel (el usuario,
                // 2026-10-11: «la idea es que en el exe se viese el plan»). Para
                // editarlo, el enlace del final lleva a la web.
                case Columna.Accion.PlanMazo:
                    if (dato is not null)
                    {
                        Columna.EnCurso(dato);
                        try { await PanelPlanMazo(http, dato); }
                        finally { Columna.EnCurso(null); }
                    }
                    break;
                // SIMILARES, COMBOS Y SINERGIAS: la misma ventana, cada fila en su
                // pestaña (ver PanelRelacionadas.cs). Sale en seguida y lo que
                // falte se carga dentro; si ni la ventana puede salir, la web.
                case Columna.Accion.Similares:
                case Columna.Accion.Combos:
                case Columna.Accion.Sinergias:
                    if (dato is not null)
                    {
                        var pestana = accion == Columna.Accion.Similares ? "similares" : accion == Columna.Accion.Combos ? "combos" : "sinergias";
                        Columna.EnCurso(dato);
                        bool hecho;
                        try { hecho = await PanelRelacionadas(http, dato, pestana); }
                        finally { Columna.EnCurso(null); }
                        if (!hecho)
                        {
                            var (cara, otraCara) = Caras(dato);
                            Abrir($"{Sitio}/api/puente/carta/{cara}?abrir={pestana}&idioma={Textos.Idioma}{otraCara}");
                        }
                    }
                    break;
                case Columna.Accion.Mano:
                    if (manoAviso is { } maPulsada) Superposicion.MostrarSinEsperar(Textos.T("mul_titulo"), maPulsada.Texto, 20, importante: true, avatar: FiguraEntrenador());
                    break;
                case Columna.Accion.UltimoConsejo:
                    if (ultimoConsejo is { } ucp) MostrarConsejo(ucp.Titulo, ucp.Texto, ucp.Calculado);
                    break;
                case Columna.Accion.MazoRival:
                    // El entrenador lo repite, con lo que hace ese mazo.
                    if (mazoRivalPartida is { } mrp)
                        Superposicion.MostrarSinEsperar(Textos.T("mazo_rival_titulo"),
                            Textos.T(mrp.PorLista ? "cons_rival_lista" : "cons_rival_colores", mrp.Nombre) + (mrp.Plan is { Length: > 0 } pl ? "\n" + pl : ""),
                            20, importante: true, avatar: FiguraEntrenador(), ranura: Superposicion.RANURA_CUENTAS);
                    break;
                case Columna.Accion.Consejo:
                    // Encender o apagar el consejo de cada turno (experimental).
                    consejoActivo = !consejoActivo;
                    GuardarAjustes();
                    // La fila de partida lleva el rótulo dentro: se rehace.
                    refrescarColumna?.Invoke();
                    Columna.Refrescar();
                    Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T(consejoActivo ? "consejo_activado" : "consejo_desactivado"), 10);
                    break;
                case Columna.Accion.Estadisticas:
                    Columna.EnCurso("estadisticas");
                    try { await PanelEstadisticas(http); }
                    finally { Columna.EnCurso(null); }
                    break;
                case Columna.Accion.Resumen:
                    Columna.Olvidar("resumen");
                    Columna.EnCurso("resumen");
                    try { await PanelResumen(http); }
                    finally { Columna.EnCurso(null); }
                    break;
                case Columna.Accion.SinergiaRival:
                    if (dato is not null && int.TryParse(dato.Replace("sinrival:", ""), out var indiceSin))
                    {
                        Columna.EnCurso(dato);
                        try { await PanelSinergiaRival(indiceSin); }
                        finally { Columna.EnCurso(null); }
                    }
                    break;
                case Columna.Accion.Version:
                    // ¿Es la última? Se pregunta a GitHub; si hay otra, se abre la
                    // página de descarga.
                    Columna.Olvidar("version");
                    Columna.EnCurso("version");
                    try
                    {
                        var novedad = await BuscarVersionNueva();
                        if (novedad is null) Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T(ultimaComprobacionOk ? "sup_version_ultima" : "sup_version_error", VersionPropia));
                        else
                        {
                            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_version_nueva", novedad.Numero, VersionPropia), 8);
                            // Con la versión encontrada: la página puede ir unos minutos
                            // por detrás de GitHub y decir «ya la tienes» (el usuario,
                            // 2026-10-10: «tengo que hacer reload para que salga descargar»).
                            Abrir($"{PaginaDescarga}?v={Uri.EscapeDataString(novedad.Numero)}");
                        }
                    }
                    finally { Columna.EnCurso(null); }
                    break;
                case Columna.Accion.Amenaza:
                    if (dato is not null && int.TryParse(dato.Replace("amenaza:", ""), out var indiceAmenaza))
                    {
                        Columna.EnCurso(dato);
                        try { await PanelAmenaza(indiceAmenaza); }
                        finally { Columna.EnCurso(null); }
                    }
                    break;
                case Columna.Accion.MazoDraft:
                    Draft.AbrirMazo(AvisoDraft);
                    break;
                case Columna.Accion.ConsejoDraft:
                    // Su fila: el porqué entero, otra vez, con la figura del entrenador.
                    if (Draft.UltimoConsejo is { } cd) AvisoDraft(cd.Titulo, cd.Texto);
                    break;
                case Columna.Accion.Entrenador:
                    await EditarInstrucciones(http);
                    break;
                case Columna.Accion.Opinion:
                    PreguntarOpinion(http, "boton");
                    break;
                case Columna.Accion.Salir:
                    Columna.Cerrar();
                    Environment.Exit(0);
                    break;
            }
        }, ArrancaSolo);

        /**
         * LO QUE PASA EN EL JUEGO, EN LA COLUMNA (ver Contexto.cs): el mazo que
         * acabas de guardar o de llevar a la cola, y la carta que señalas en la
         * mesa. El programa sólo conoce el arena_id de la carta; el nombre se le
         * pide a la web una vez y se recuerda, y mientras llega la fila dice
         * «esta carta».
         */
        var nombres = new Dictionary<int, string>();
        var pidiendo = new HashSet<int>();
        // Cuándo se puede volver a preguntar por una carta cuya consulta FALLÓ
        // (red, cortafuegos, la web caída). Sin esto, un tropiezo la marcaba
        // «desconocida» para toda la sesión y la columna se quedaba muda.
        var reintentar = new Dictionary<int, DateTime>();
        void ActualizarColumna()
        {
            var filas = new List<(Columna.Accion, string, string)>();
            // La mano ofrecida, mientras decides (ver ConsejoMulligan).
            if (manoAviso is { } ma && Contexto.EnPartida && DateTime.UtcNow < ma.Hasta) filas.Add((Columna.Accion.Mano, "mano", ma.Corto));
            // El mazo del rival, toda la partida (ver mazoRivalPartida).
            // El último consejo, para recuperarlo si se cerró (ver ultimoConsejo).
            if (Contexto.EnPartida && ultimoConsejo is { } uc) filas.Add((Columna.Accion.UltimoConsejo, "ultimoconsejo", Textos.T("col_ultimo_consejo", uc.Turno)));
            if (Contexto.EnPartida && mazoRivalPartida is { } mr) filas.Add((Columna.Accion.MazoRival, "mazorival", Textos.T("col_mazo_rival", mr.Nombre)));
            // «Mejorar el mazo», fuera de partida: jugando no hace falta (el usuario,
            // 2026-10-10), y su sitio lo ocupa la biblioteca.
            if ((Contexto.Mazo ?? mazoRecordado?.Nombre) is { } mazo && !Contexto.EnPartida) filas.Add((Columna.Accion.Mejorar, mazo, Textos.T("col_mejorar", mazo)));
            if (Contexto.Carta is { } grp)
            {
                /**
                 * SIN NOMBRE NO SE OFRECE NADA.
                 *
                 * Decía «Similares a esta carta» mientras llegaba el nombre —o
                 * para siempre, si la carta no se podía resolver—, y eso no
                 * sirve: «no me queda claro cuál es la carta seleccionada»
                 * (el usuario, 2026-09-24). Ahora la fila aparece cuando se
                 * sabe cómo se llama, un instante después, y si no hay manera
                 * de saberlo no aparece: mejor una fila menos que una fila que
                 * no se sabe a qué lleva.
                 */
                string? nombre;
                lock (nombres) nombres.TryGetValue(grp, out nombre);
                if (nombre is null) { _ = NombrarCarta(grp, Contexto.CartaOtraCara); }
                else if (nombre.Length == 0) { /* preguntada y de verdad desconocida (404) */ }
                // El dato lleva las DOS caras si la carta está transformada
                // («96052:96051»): sólo la frontal existe en Scryfall.
                else
                {
                    // El dato lleva las DOS caras si la carta está transformada
                    // («96052:96051»): sólo la frontal existe en Scryfall.
                    var cual = Contexto.CartaOtraCara is { } otra ? $"{grp}:{otra}" : grp.ToString();
                    // UNA fila con su nombre: parecidas, combos y sinergias van en sus botones (ver Columna).
                    filas.Add((Columna.Accion.Similares, cual, nombre));
                    // Y POR ADELANTADO: similares, combos y sinergias de esa carta,
                    // con sus imágenes, antes de que nadie pulse nada (ver Precalentar).
                    _ = Precalentar(http, cual);
                }
            }
            // Las amenazas del rival, primero: si tiene un combo montado es lo
            // más urgente que puede decir la columna.
            lock (Amenazas)
            {
                for (var i = SinergiasRival.Count - 1; i >= 0; i--)
                    filas.Insert(0, (Columna.Accion.SinergiaRival, $"sinrival:{i}", Textos.T("col_sinergia_rival", NombreRegla(SinergiasRival[i].Regla))));
                for (var i = 0; i < Amenazas.Count; i++)
                {
                    var (combo, lista) = Amenazas[i];
                    filas.Insert(0, (Columna.Accion.Amenaza, $"amenaza:{i}",
                        Textos.T(lista ? "col_amenaza" : "col_amenaza_casi", combo.Resultado ?? "")));
                }
            }
            // Lo que mira el rival, dicho como tal: es lo único que el registro
            // sabe del ratón (ver Contexto.cs). Pulsarlo abre sus parecidas.
            if (Contexto.CartaRival is { } grpRival && grpRival != Contexto.Carta)
            {
                string? nombreRival;
                lock (nombres) nombres.TryGetValue(grpRival, out nombreRival);
                if (nombreRival is null) { _ = NombrarCarta(grpRival, Contexto.CartaRivalOtraCara); }
                else if (nombreRival.Length > 0)
                {
                    var cual = Contexto.CartaRivalOtraCara is { } otra ? $"{grpRival}:{otra}" : grpRival.ToString();
                    // Parecidas, combos y sinergias de la carta del rival, en TUS
                    // colores (Similares ya manda `colores=`), y precalentadas.
                    filas.Add((Columna.Accion.Similares, cual, Textos.T("col_carta_rival", nombreRival)));
                    _ = Precalentar(http, cual);
                }
            }
            // Al acabar una partida, el resumen por IA se queda ofrecido hasta que
            // empieza la siguiente.
            if (partidaPendiente is not null && !Contexto.EnPartida) filas.Add((Columna.Accion.Resumen, "resumen", Textos.T("col_resumen")));
            // MODO COMPACTO: en partida, sólo lo del momento; al acabar vuelven las de siempre.
            // EL INTERRUPTOR DEL CONSEJO, TAMBIÉN EN PARTIDA: con partida la columna sólo
            // enseña las filas del momento, y es justo cuando se quiere encender o apagar.
            if (Contexto.EnPartida) filas.Add((Columna.Accion.Consejo, "consejo", Textos.T(consejoActivo ? "col_consejo_si" : "col_consejo_no")));
            Columna.SoloContexto(Contexto.EnPartida && filas.Count > 0);
            Columna.FilasDeContexto(filas.ToArray());
        }
        async Task NombrarCarta(int grp, int? otraCara)
        {
            lock (pidiendo)
            {
                if (pidiendo.Contains(grp)) return;
                // Falló hace poco: se espera antes de volver a molestar.
                if (reintentar.TryGetValue(grp, out var cuando) && cuando > DateTime.UtcNow) return;
                pidiendo.Add(grp);
            }
            try
            {
                // /api/mtga-device/…, no /api/puente/…: el cortafuegos de Vercel
                // sólo deja pasar al programa por ese prefijo (ver PuertaDevice).
                using var r = await http.GetAsync($"{PuertaDevice}/carta/{grp}{Caras(otraCara)}");
                if (r.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    /**
                     * SÓLO EL 404 ES «DESCONOCIDA»: la web miró y no existe (una
                     * ficha, un emblema, una carta demasiado nueva). Eso sí se
                     * recuerda para toda la sesión, que si no se preguntaría
                     * por ella cada segundo.
                     *
                     * CUALQUIER OTRO FALLO ES «AHORA NO SE PUEDE»: sin red, la web
                     * caída o —lo que pasó el 2026-09-24— el cortafuegos de
                     * Vercel devolviendo un 429 de desafío a todo lo que no es
                     * un navegador. Antes esto también marcaba la carta como
                     * desconocida y la columna se quedaba sin filas hasta
                     * reiniciar; ahora se vuelve a intentar al minuto.
                     */
                    lock (nombres) nombres[grp] = "";
                }
                else if (r.IsSuccessStatusCode)
                {
                    var c = await r.Content.ReadFromJsonAsync<CartaPuente>(JsonOpciones);
                    if (c?.Nombre is { Length: > 0 } n)
                    {
                        lock (nombres) nombres[grp] = n;
                        // Y su miniatura, para la fila de la columna (ver Columna.Miniatura).
                        if (c.Imagen is { Length: > 0 } urlMini)
                        {
                            var fMini = await BajarImagen(urlMini);
                            if (fMini is not null) Columna.Miniatura(grp.ToString(), fMini);
                        }
                    }
                    else { lock (pidiendo) reintentar[grp] = DateTime.UtcNow.AddMinutes(1); }
                }
                else
                {
                    lock (pidiendo) reintentar[grp] = DateTime.UtcNow.AddMinutes(1);
                }
            }
            catch
            {
                lock (pidiendo) reintentar[grp] = DateTime.UtcNow.AddMinutes(1);
            }
            finally
            {
                lock (pidiendo) pidiendo.Remove(grp);
                if (Contexto.Carta == grp || Contexto.CartaRival == grp) ActualizarColumna();
            }
        }
        httpResidente = http;
        // Los nombres de las cartas a la web, si la base de Arena ha cambiado (ver
        // MandarNombres). Un minuto después de arrancar y en segundo plano: no es
        // urgente y no puede retrasar nada de lo que se ve.
        _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromMinutes(1)); await MandarNombres(http); });
        refrescarColumna = ActualizarColumna;
        // Un clic en el juego cierra la ventana de cartas, estadísticas o resumen que haya.
        Columna.AlPulsarFuera = PanelCartas.CerrarPorClicFuera;
        // El último mazo de construido, para que «Mejorar mazo» salga desde el
        // principio (ver MazoRecordado); se guarda el nuevo cada vez que Arena lo diga.
        mazoRecordado = LeerMazoRecordado();
        Contexto.Cambio += RecordarMazo;
        Contexto.Cambio += ActualizarColumna;
        // Las cartas del mazo de ahora, para el desplegable «Mejorar» (ver CargarCartasMazo).
        Contexto.Cambio += () => _ = CargarCartasMazo(http);
        // Y ya, por si Arena tarda en decir nada: la fila y su desplegable con el recordado.
        ActualizarColumna();
        _ = CargarCartasMazo(http);
        // Y con el ratón encima de una de ellas, sus similares, combos y sinergias,
        // para que al pulsarla la ventana salga ya llena.
        Columna.AlSenalarCarta = grp => _ = Precalentar(http, grp);
        // Las cartas del mazo en grande, al pasar el ratón por el desplegable.
        Columna.BajarImagenCarta = BajarImagen;
        // El rastreador sigue a la biblioteca y aparece y desaparece con la partida;
        // el consejo de mulligan, con cada mano ofrecida; y al acabar, la mano al historial.
        Contexto.BibliotecaCambio += ActualizarRastreador;
        Contexto.Cambio += ActualizarRastreador;
        Contexto.ManoNueva += ConsejoMulligan;
        // BRAWL (1.26.1): con la primera mano, el plan del comandante rival; se
        // enseña al empezar el primer turno, con el mulligan ya decidido.
        Contexto.ManoNueva += (_, _, mulligans) => { if (mulligans == 0) _ = PrepararComandanteRival(http); };
        Contexto.MiFasePrincipal += _ => MostrarComandanteRival();
        Contexto.TurnoDelRival += _ => MostrarComandanteRival();
        Contexto.PartidaAcabada += () => Interlocked.Exchange(ref comandanteRivalTexto, null);
        // La columna plegada o clavada en el draft, como la dejaste (1.26.2): antes
        // del primer sobre, que es cuando decide si se abre.
        Columna.DraftPlegada = LeerAjustes().DraftPlegada ?? true;
        draftPlegadaLeida = true;
        Columna.AlPlegarDraft = _ => GuardarAjustes();
        // El draft: cada sobre, valorado, en la columna (ver Draft.cs); y si al
        // arrancar ya hay uno a medias, ése.
        Contexto.DraftCambio += s => _ = Draft.Mostrar(http, s, BajarImagen, tono: () => tonoActual, avisar: AvisoDraft);
        if (Contexto.Draft is { } draftYa) _ = Draft.Mostrar(http, draftYa, BajarImagen, tono: () => tonoActual, avisar: AvisoDraft);
        // Y al acabar, el mazo sugerido (ver Draft.MostrarMazo).
        Contexto.DraftTerminado += p => _ = Draft.MostrarMazo(http, p, BajarImagen, tono: () => tonoActual, avisar: AvisoDraft);
        // El consejo de cada turno, si está encendido (ver ConsejoTurno).
        var ajustes = LeerAjustes();
        consejoActivo = ajustes.Consejo;
        if (ajustes.Tono is { } tonoGuardado && TONOS.Contains(tonoGuardado)) tonoActual = tonoGuardado;
        (primerUso, partidasVistas, opinionPreguntada, opinionVeces, opinionRespondida) =
            (ajustes.PrimerUso, ajustes.Partidas, ajustes.OpinionPreguntada, ajustes.OpinionVeces, ajustes.OpinionRespondida);
        if (primerUso is null) { primerUso = DateTime.UtcNow; GuardarAjustes(); }
        _ = PrecargarEntrenadores();
        Superposicion.Entrenador = DatosEntrenador;
        ConectarCambioDeEntrenador();
        // El bocadillo de sus avisos: hablarle es darle instrucciones (fuera del hilo del aviso).
        Superposicion.Hablar = () => _ = Task.Run(() => EditarInstrucciones(http));
        // La opinión del programa, en un buen momento (ver PreguntarOpinion): al
        // ganar una partida, con el resumen ya fuera; al acabar un draft, con el
        // plan del mazo ya leído.
        Contexto.PartidaAcabada += () =>
        {
            partidasVistas++;
            GuardarAjustes();
            if (Contexto.UltimaPartida?.Gane == true && !EventoCompetitivo(Contexto.Evento) && TocaPreguntarOpinion())
                _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(8)); if (!Contexto.EnPartida) PreguntarOpinion(http, "partida"); });
        };
        Contexto.DraftTerminado += p =>
        {
            if (!EventoCompetitivo(p.Evento) && TocaPreguntarOpinion())
                _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(45)); if (!Contexto.EnPartida) PreguntarOpinion(http, "draft"); });
        };
        Columna.ConsejoActivo = () => consejoActivo;
        Contexto.MiFasePrincipal += mesa => { if (consejoActivo) _ = ConsejoTurno(http, mesa); };
        // El mazo del rival se avisa una vez por partida: al acabar, a cero.
        Contexto.PartidaAcabada += () => { mazoRivalAvisado = null; mazoRivalPorLista = false; mazoRivalPartida = null; ultimoConsejo = null; refrescarColumna?.Invoke(); };
        // Y su ficha a la web, para que el plan del mazo aprenda de la partida.
        Contexto.PartidaAcabada += () => _ = MandarFicha(http);
        // Los avisos de combos y sinergias del rival, fuera: ya no avisan de nada.
        Contexto.PartidaAcabada += Superposicion.CerrarAvisosDePartida;
        // Y al empezar el del rival, lo que puedas jugar a destiempo (instantáneos, destello).
        Contexto.TurnoDelRival += mesa => { if (consejoActivo) _ = ConsejoTurno(http, mesa, rival: true); };
        // Empieza tu primer turno: la fila de la mano ya no hace falta.
        Contexto.MiFasePrincipal += _ => { Interlocked.Increment(ref manoEnCurso); if (manoAviso is not null) { manoAviso = null; Columna.Olvidar("mano"); refrescarColumna?.Invoke(); } };
        Contexto.PartidaAcabada += ApuntarMano;
        Contexto.Cambio += () => VigilarAmenazas(http, ActualizarColumna);
        // Y los tuyos (1.26.4), con el contorno verde.
        Contexto.Cambio += () => VigilarMisCombos(http);
        _ = Task.Run(async () => { try { if (await BuscarVersionNueva() is not null) Columna.Destacar("version"); } catch { /* sin red */ } });
        Contexto.Cambio += () => { if (Contexto.EnPartida && partidaPendiente is not null) { partidaPendiente = null; Columna.Olvidar("resumen"); } };
        Contexto.PartidaAcabada += () =>
        {
            partidaPendiente = Contexto.UltimaPartida;
            partidaPorSubir = true;
            // El marcador de la sesión: victorias y derrotas desde que se abrió Arena.
            if (Contexto.UltimaPartida?.Gane == true) victoriasSesion++;
            else if (Contexto.UltimaPartida?.Gane == false) derrotasSesion++;
            Columna.Marcador(victoriasSesion, derrotasSesion);
            // Y una línea por partida en partidas.log (junto a dispositivo.json):
            // el 2026-09-27 el marcador no cuadraba con lo jugado y no había con
            // qué mirarlo. Sin cartas ni nombres: resultado, motivo y marcador.
            try
            {
                var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge");
                Directory.CreateDirectory(carpeta);
                var p = Contexto.UltimaPartida;
                File.AppendAllText(Path.Combine(carpeta, "partidas.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  gané={p?.Gane?.ToString() ?? "?"}  razón={p?.Razon ?? "?"}  turnos={p?.Turnos.Count}  formato={p?.Formato ?? "?"}  marcador={victoriasSesion}-{derrotasSesion}\r\n");
            }
            catch { /* sin disco: da igual */ }
            Columna.Destacar("resumen");
            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_resumen"), 8);
            ActualizarColumna();
        };
        // EL MARCADOR ARRANCA CON LA SESIÓN ENTERA de Arena, no con lo que caiga
        // en la cola del registro: leído una vez, aparte (ver MarcadorDelRegistro).
        // Si Arena vuelve a empezar el registro, a cero.
        var rutaRegistro = Path.Combine(LogArena.Carpeta(), "Player.log");
        (victoriasSesion, derrotasSesion) = Contexto.MarcadorDelRegistro(rutaRegistro);
        Columna.Marcador(victoriasSesion, derrotasSesion);
        Contexto.RegistroReiniciado += () => { victoriasSesion = derrotasSesion = 0; Columna.Marcador(0, 0); };
        Contexto.Iniciar(rutaRegistro);

        // Lo acaba de lanzar una ejecución normal, que ya ha subido: la primera
        // vuelta no sube nada y se pone a vigilar directamente.
        var recienSubido = Environment.GetCommandLineArgs().Contains("--recien-subido");

        while (true)
        {
            while (!LectorArena.ArenaAbierto()) await Task.Delay(TimeSpan.FromSeconds(20));
            // Arena acaba de abrirse (o ya lo estaba al arrancar): el entrenador saluda.
            _ = Saludar();

            if (!recienSubido)
            {
                // Arena tarda en dejar la colección lista; se reintenta en vez de
                // adivinar un plazo. Si no sale, se sube igual lo del log.
                var coleccion = await EsperarColeccion(SubirConPermiso);
                var primera = LogArena.Leer(LogArena.FicherosPorDefecto(LogArena.Carpeta()));
                if (!await Subir(coleccion, primera.Fragmentos)) return 1;
            }
            recienSubido = false;

            var log = LogArena.Leer(LogArena.FicherosPorDefecto(LogArena.Carpeta()));

            /**
             * DURANTE LA PARTIDA SE VIGILA EL REGISTRO. Cada minuto se relee; si
             * los mazos han cambiado (la huella de los fragmentos es otra: se
             * guardó o se editó un mazo, se llevó otro a la cola) se sube, como
             * mucho una vez cada diez minutos, y SIN aviso encima del juego: a
             * media partida nadie quiere un recuadro. El aviso se guarda para
             * cuando se cierra Arena. Antes sólo se subía al abrir y al cerrar,
             * y un mazo guardado a las nueve no llegaba a la web hasta que se
             * cerraba el juego a la una.
             */
            var huella = Huella(log.Fragmentos);
            var ultimaSubida = DateTime.UtcNow;
            var avisoPendiente = false;
            while (LectorArena.ArenaAbierto())
            {
                await Task.Delay(TimeSpan.FromSeconds(60));
                if (!LectorArena.ArenaAbierto()) break;
                var ahora = LogArena.Leer(LogArena.FicherosPorDefecto(LogArena.Carpeta()));
                var h = Huella(ahora.Fragmentos);
                // Una partida recién acabada no espera a los diez minutos.
                if (partidaPorSubir && h != huella && ahora.Fragmentos is not null)
                {
                    if (await SubirTrasPartida(ahora.Fragmentos)) { huella = h; ultimaSubida = DateTime.UtcNow; avisoPendiente = true; }
                    continue;
                }
                // Ya lo subió Stats al abrirse: nada que hacer.
                if (h == huellaSubida) { huella = h; continue; }
                if (h == huella || ahora.Fragmentos is null || DateTime.UtcNow - ultimaSubida < TimeSpan.FromMinutes(10)) continue;
                if (!await Subir(null, ahora.Fragmentos, avisar: false)) return 1;
                huella = h;
                ultimaSubida = DateTime.UtcNow;
                avisoPendiente = true;
            }

            // Al cerrar: lo que quede por subir; y si ya se subió todo en
            // partida, sólo el aviso que se aguantó.
            var alCerrar = LogArena.Leer(LogArena.FicherosPorDefecto(LogArena.Carpeta()));
            if (alCerrar.Fragmentos is not null && Huella(alCerrar.Fragmentos) != huella)
            {
                if (!await Subir(null, alCerrar.Fragmentos)) return 1;
            }
            else if (avisoPendiente)
            {
                Superposicion.Mostrar(Textos.T("sup_titulo"), Textos.T("sup_actualizado"));
            }
        }
    }

    /// <summary>La huella de los fragmentos del registro: igual huella, nada nuevo que subir.</summary>
    private static string Huella(string? fragmentos) =>
        fragmentos is null ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fragmentos)));

    /// <summary>
    /// «96052:96051» → la cara señalada y, como parámetro, la otra. Una carta
    /// transformada tiene un número por cara y sólo la frontal existe fuera de
    /// Arena, así que se mandan las dos y la web se queda con la que encuentre.
    /// </summary>
    private static (string Cara, string Otra) Caras(string dato)
    {
        var corte = dato.IndexOf(':');
        return corte < 0 ? (dato, "") : (dato[..corte], $"&otra={dato[(corte + 1)..]}");
    }

    /// <summary>La otra cara como parámetro suelto, para la consulta del nombre.</summary>
    private static string Caras(int? otra) => otra is { } o ? $"?otra={o}" : "";

    /// <summary>
    /// EL PANEL DE CARTAS PARECIDAS, ENCIMA DE ARENA.
    ///
    /// La web hace el trabajo —qué se parece a qué, con qué imagen y a dónde
    /// lleva cada carta— en `/api/puente/similares`, y aquí sólo se bajan las
    /// ilustraciones y se pintan. Las imágenes se guardan en %TEMP%: señalar
    /// dos veces la misma carta no las vuelve a bajar, y borrarlas no rompe
    /// nada.
    ///
    /// Mientras tanto se avisa, que bajar ocho cartas tarda un segundo largo y
    /// un icono que no contesta parece roto. Devuelve si se llegó a enseñar;
    /// quien llama decide qué hacer si no.
    /// </summary>
    /// <summary>
    /// LO QUE YA ESTÁ PEDIDO, para no pedirlo dos veces. Similares y combos por
    /// carta (su dato «grp» o «grp:otra»), y qué se está calentando ahora.
    /// </summary>
    private static readonly Dictionary<string, RespuestaSimilares> SimilaresListos = new();
    private static readonly Dictionary<string, RespuestaCombos> CombosListos = new();
    private static readonly HashSet<string> Calentando = new();

    /// <summary>
    /// POR ADELANTADO. Medido el 2026-09-24: la primera consulta de similares de
    /// una carta tarda 2–3 s (la web tiene que preguntar a Scryfall), la misma
    /// en caché 0,1 s, y bajar las ocho imágenes 0,2 s. Como la columna sabe
    /// cuál es tu carta en cuanto la juegas —segundos antes de que pulses
    /// nada—, se piden entonces similares y combos y se dejan las imágenes en
    /// disco: al pulsar, el panel sale al momento. Y de paso queda caliente la
    /// caché de la web para el siguiente que pregunte por esa carta. Sólo para
    /// TU carta: la que mira el rival cambia con cada movimiento de su ratón.
    /// </summary>
    private static async Task Precalentar(HttpClient http, string arena)
    {
        lock (Calentando) { if (!Calentando.Add(arena)) return; }
        // Con el formato con que se abrirá la ventana, para que al pulsar ya esté.
        var juego = JuegoCon(PanelCartas.FormatoInicial(Contexto.Formato));
        try
        {
            await Task.WhenAll(
                Task.Run(async () =>
                {
                    var d = await Similares(http, arena, juego);
                    if (d?.Cartas is { } c) await Task.WhenAll(c.Select(x => BajarImagen(x.Imagen)));
                }),
                Task.Run(async () =>
                {
                    var d = await Combos(http, arena, juego);
                    if (d?.Combos is { } cs) await Task.WhenAll(cs.SelectMany(x => x.Piezas ?? []).Select(p => BajarImagen(p.Imagen)));
                }),
                Task.Run(async () =>
                {
                    var d = await Sinergias(http, arena, juego);
                    if (d?.Grupos is { } gs) await Task.WhenAll(gs.SelectMany(x => x.Cartas ?? []).Select(c => BajarImagen(c.Imagen)));
                }));
        }
        catch { /* si no se pudo calentar, al pulsar se pide como siempre */ }
        finally { lock (Calentando) Calentando.Remove(arena); }
    }

    /// <summary>
    /// Los colores que juegas, como parámetro: las parecidas que se aconsejan
    /// —también las de la carta del rival— tienen que ser jugables con tus
    /// tierras. Va en la clave de la caché porque cambia según se ven cartas.
    /// </summary>
    private static string Colores() => Contexto.MisColores.Length > 0 ? $"&colores={Contexto.MisColores}" : "";

    /// <summary>
    /// LO QUE SE ESTÁ JUGANDO, como parámetros: el formato del mazo de la cola
    /// («standard», «alchemy», «brawl»…) y, en Limitado, la edición del evento.
    /// Con esto las parecidas, los combos y las amenazas son del juego que hay,
    /// no de todo Magic (pedido del usuario el 2026-09-26).
    /// </summary>
    private static string Juego() => JuegoCon(Contexto.Formato);

    /// <summary>Lo mismo, con el formato elegido en la ventana (null: todos) en vez del de la partida.</summary>
    private static string JuegoCon(string? formato)
    {
        var p = "";
        if (formato is { Length: > 0 } f) p += $"&formato={Uri.EscapeDataString(f)}";
        if (Contexto.Edicion is { Length: > 0 } e) p += $"&edicion={Uri.EscapeDataString(e)}";
        return p;
    }

    private static async Task<RespuestaSimilares?> Similares(HttpClient http, string arena, string juego)
    {
        var clave = arena + Colores() + juego;
        lock (SimilaresListos) { if (SimilaresListos.TryGetValue(clave, out var ya)) return ya; }
        var (cara, otra) = Caras(arena);
        var d = await http.GetFromJsonAsync<RespuestaSimilares>(
            $"{PuertaDevice}/similares?arena={Uri.EscapeDataString(cara)}&idioma={Textos.Idioma}{otra}{Colores()}{juego}", JsonOpciones);
        if (d is not null) lock (SimilaresListos) SimilaresListos[clave] = d;
        return d;
    }

    private static async Task<RespuestaCombos?> Combos(HttpClient http, string arena, string juego)
    {
        var clave = arena + juego;
        lock (CombosListos) { if (CombosListos.TryGetValue(clave, out var ya)) return ya; }
        var (cara, otra) = Caras(arena);
        var d = await http.GetFromJsonAsync<RespuestaCombos>(
            $"{PuertaDevice}/combos?arena={Uri.EscapeDataString(cara)}&idioma={Textos.Idioma}{otra}{juego}", JsonOpciones);
        if (d is not null) lock (CombosListos) CombosListos[clave] = d;
        return d;
    }

    private static readonly Dictionary<string, RespuestaSinergias> SinergiasListas = new();

    private static async Task<RespuestaSinergias?> Sinergias(HttpClient http, string arena, string juego)
    {
        // Con el formato: la web sólo da cartas legales en él (desde la 1.23.0).
        var clave = arena + juego;
        lock (SinergiasListas) { if (SinergiasListas.TryGetValue(clave, out var ya)) return ya; }
        var (cara, otra) = Caras(arena);
        var d = await http.GetFromJsonAsync<RespuestaSinergias>(
            $"{PuertaDevice}/sinergias?arena={Uri.EscapeDataString(cara)}&idioma={Textos.Idioma}{otra}{juego}", JsonOpciones);
        if (d is not null) lock (SinergiasListas) SinergiasListas[clave] = d;
        return d;
    }

    /// <summary>
    /// EL RESUMEN DE LA PARTIDA, POR IA. Al acabar una partida, el vigía deja su
    /// cronología en Contexto.UltimaPartida; se manda a la web con el token del
    /// programa y lo que vuelve —por qué se ganó o perdió, qué no había que
    /// hacer, qué hacer la próxima vez— se enseña como texto encima del juego.
    /// Pedido del usuario el 2026-09-26: «críticas constructivas para aprender».
    /// </summary>
    private static Contexto.Partida? partidaPendiente;
    private static int victoriasSesion, derrotasSesion;
    /// <summary>El resumen ya pedido de ESA partida: al reabrir el panel se enseña sin otra consulta (pedido del usuario el 2026-09-26).</summary>
    /// <summary>Los resúmenes ya pedidos de la partida pendiente, uno por tono del entrenador; se vacía con cada partida.</summary>
    private static readonly Dictionary<string, RespuestaResumen> resumenesListos = new();
    private static Contexto.Partida? partidaDeResumenes;
    private static readonly string[] TONOS = ["amable", "directo", "sargento"];
    private static string tonoActual = "directo";
    private static HttpClient? httpResidente;

    /// <summary>Las notas del entrenador por turno («T8: …») de una sección: los errores (calaveras de la curva) o los aciertos (copas).</summary>
    private static Dictionary<int, string> NotasPorTurno(RespuestaResumen d, string clave = "errores")
    {
        var notas = new Dictionary<int, string>();
        foreach (var s in d.Secciones ?? [])
        {
            if (s.Clave != clave) continue;
            foreach (var parrafo in s.Parrafos ?? [])
            {
                var m = System.Text.RegularExpressions.Regex.Match(parrafo, @"^\s*T\s*(\d+)\s*[:.\-–]");
                if (m.Success && int.TryParse(m.Groups[1].Value, out var t) && !notas.ContainsKey(t)) notas[t] = parrafo;
            }
        }
        return notas;
    }

    /// <summary>Una fecha ISO de Moxfield («2026-09-12T…») como «12 sept 2026» en el idioma del programa; null si no hay o no se entiende.</summary>
    private static string? FechaCorta(string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso) || !DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var f)) return null;
        // Los meses, de Textos y no de .NET: el exe va con InvariantGlobalization
        // (pesa menos) y ahí todas las culturas escriben «May» (visto el 2026-09-27).
        var local = f.ToLocalTime();
        var meses = Textos.T("fecha_meses").Split(',');
        var mes = meses.Length == 12 ? meses[local.Month - 1].Trim() : local.Month.ToString();
        return Textos.T("fecha_corta", local.Day, mes, local.Year, local.Month);
    }

    private static async Task EnsenarResumen(RespuestaResumen d)
    {
        var secciones = (d.Secciones ?? [])
            .Where(s => s.Parrafos is { Length: > 0 })
            .Select(s => new PanelCartas.SeccionTexto(
                Textos.T(s.Clave switch { "como_fue" => "res_como_fue", "arranque" => "res_arranque", "motivo" => "res_motivo", "aciertos" => "res_aciertos", "errores" => "res_errores", "consejos" => "res_consejos", _ => "col_resumen" }),
                s.Parrafos!, s.Clave is "errores" or "consejos" or "aciertos"))
            .ToArray();
        if (secciones.Length == 0) secciones = [new PanelCartas.SeccionTexto(Textos.T("col_resumen"), [d.Texto ?? ""], false)];
        // Los mazos que pudo llevar el rival: enlaces a la página de cartas con ese mazo.
        var mazos = (d.MazosRival ?? []).Where(m => m.Nombre is { Length: > 0 } && m.Ruta is { Length: > 0 }).ToArray();
        var logosMazos = await Task.WhenAll(mazos.Select(m => BajarImagen(m.Logo)));
        var avatares = await Task.WhenAll(mazos.Select(m => BajarImagen(m.Avatar)));
        // Cada mazo: su nombre, y aparte de dónde viene («MTG Corner · Meta»,
        // «MTG Corner · Comunidad», «Moxfield») y cuántas cartas coinciden, que el
        // panel pinta en la fila de arriba (el usuario, 2026-09-27).
        var enlaces = mazos.Select((m, i) => new PanelCartas.Enlace(
                m.Nombre!, m.Ruta!, logosMazos[i], m.Autor, avatares[i], FechaCorta(m.Fecha),
                Origen: m.Tipo == "moxfield" ? "Moxfield" : "MTG Corner · " + Textos.T(m.Tipo == "meta" ? "res_origen_meta" : "res_origen_gente"),
                Coinciden: Textos.T("res_mazo_en_comun", m.Coincidencias),
                Nivel: m.Coincidencias,
                Cartas: string.Join("\n", (m.Cartas ?? []).Where(c => c is { Length: > 0 })),
                RotuloCartas: Textos.T("res_mazo_cuales"))).ToArray();
        // Lo que se copia: los títulos y sus párrafos, en plano; y los mazos, con su enlace.
        var plano = string.Join("\r\n\r\n", secciones.Select(s => s.Titulo + "\r\n" + string.Join("\r\n", s.Parrafos.Select(p => s.Lista ? "• " + p : p))));
        if (enlaces.Length > 0)
            plano += "\r\n\r\n" + Textos.T("res_mazo_rival") + "\r\n" + string.Join("\r\n", enlaces.Select(e => $"• {e.Texto} ({e.Origen} · {e.Coinciden}) — " + (e.Ruta.StartsWith("http") ? e.Ruta : Sitio + e.Ruta)));
        // Dónde comprar: las miniaturas se bajan antes de abrir el panel.
        var candidatas = (d.Compras ?? []).Where(c => c.Nombre is { Length: > 0 } && c.Ruta is { Length: > 0 }).Take(3).ToArray();
        var bajadas = await Task.WhenAll(candidatas.Select(async c => (Compra: c, Fichero: await BajarImagen(c.Imagen), Logo: await BajarImagen(c.Logo))));
        var compras = bajadas.Where(b => b.Fichero is not null)
            .Select(b => new PanelCartas.Compra(b.Compra.Nombre!, b.Fichero!, b.Compra.Ruta,
                b.Compra.Precio is { Length: > 0 } precio ? (b.Compra.Tienda is { Length: > 0 } tienda ? $"{precio} · {tienda}" : precio) : Textos.T("res_compras_ver"),
                b.Logo))
            .ToArray();
        if (compras.Length > 0)
            plano += "\r\n\r\n" + Textos.T("res_compras") + "\r\n" + string.Join("\r\n", compras.Select(c => "• " + c.Nombre + " — " + c.Etiqueta + " — " + Sitio + c.Ruta));
        // LO DIVERTIDO: titular y nota arriba, la jugada de la partida, el gráfico
        // de vidas y el tono del entrenador con su avatar (ideas del 2026-09-27).
        var turnos = partidaPendiente?.Turnos ?? [];
        var ficheroJugada = d.Jugada?.Imagen is { Length: > 0 } ? await BajarImagen(d.Jugada.Imagen) : null;
        var avataresTono = await Task.WhenAll(TONOS.Select(t => BajarImagen($"{Sitio}{PuertaDevice}/logo/entrenador-{t}.png")));
        var extras = new PanelCartas.ResumenExtras(
            d.Titular, d.Nota,
            d.Jugada?.Nombre, ficheroJugada, d.Jugada?.Bando, d.Jugada?.Turno, d.Jugada?.Frase,
            turnos.Select(t => t.VidaYo).ToArray(), turnos.Select(t => t.VidaRival).ToArray(),
            TONOS, TONOS.Select(t => Textos.T("tono_" + t)).ToArray(), avataresTono, tonoActual,
            t =>
            {
                if (t == tonoActual || httpResidente is null) return;
                tonoActual = t;
                // Y se recuerda: es también la figura y la voz de los consejos.
                GuardarAjustes();
                _ = Task.Run(async () =>
                {
                    Columna.EnCurso("resumen");
                    try { await PanelResumen(httpResidente); }
                    finally { Columna.EnCurso(null); }
                });
            },
            Textos.T("res_jugada"), Textos.T("res_vidas"), Textos.T("res_tu"), Textos.T("res_rival"), Textos.T("res_tono"),
            NotasPorTurno(d), NotasPorTurno(d, "aciertos"), Textos.T("res_vidas_final"));
        if (d.Titular is { Length: > 0 }) plano = d.Titular + (d.Nota is { } n ? $" — {n}/10" : "") + "\r\n\r\n" + plano;
        PanelCartas.AlAbrir = AbrirDelPanel;
        PanelCartas.MostrarTexto(Textos.T("col_resumen"), secciones, plano, enlaces, Textos.T("res_mazo_rival"), compras, Textos.T("res_compras"), extras);
    }

    /// <summary>
    /// «STATS»: el Overview de la web encima del juego (ver PanelEstadisticas.cs).
    ///
    /// ANTES DE PEDIR, LO QUE FALTE POR SUBIR: si acaba de terminar una partida
    /// y aún no ha llegado a la web, se sube primero, para que el marcador que
    /// sale ya la cuente.
    /// </summary>
    /// <summary>La lista de cartas que ya tiene la columna, para no volver a pedirla con cada cambio del juego.</summary>
    private static string firmaCartasMazo = "";

    /// <summary>
    /// EL ÚLTIMO MAZO DE CONSTRUIDO, RECORDADO ENTRE SESIONES (el usuario,
    /// 2026-10-10: «la primera vez que entra no sale "Mejorar mazo"; ¿podría
    /// recordar el último elegido?»). Arena sólo dice qué mazo llevas cuando lo
    /// eliges o lo guardas, así que tras abrir el juego la fila no salía hasta
    /// entonces. Ahora sale con el último, y en cuanto Arena diga otro, manda ése.
    ///
    /// SÓLO PARA ESA FILA Y SU DESPLEGABLE. No entra en Contexto: el consejo, el
    /// plan del mazo y el rastreador siguen usando sólo lo que dice Arena. Si no,
    /// tras reiniciar y jugar un draft, el consejo creería que juegas tu mazo de
    /// siempre (y entrenaría su plan con el draft). Los de limitado no se recuerdan.
    /// </summary>
    internal sealed record MazoRecordado(string Nombre, CartaRecordada[] Cartas);
    internal sealed record CartaRecordada(int Grp, int N);
    private static MazoRecordado? mazoRecordado;
    private static string FicheroMazoRecordado => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "ultimo-mazo.json");

    private static MazoRecordado? LeerMazoRecordado()
    {
        try { return JsonSerializer.Deserialize<MazoRecordado>(File.ReadAllText(FicheroMazoRecordado), JsonOpciones) is { Nombre.Length: > 0, Cartas.Length: > 0 } m ? m : null; }
        catch { return null; }
    }

    /// <summary>Con cada cambio del contexto: si Arena dice un mazo de construido distinto del recordado, se guarda.</summary>
    private static void RecordarMazo()
    {
        if (Contexto.Mazo is not { Length: > 0 } nombre || Contexto.CartasMazo.Length == 0) return;
        if (Contexto.Edicion is not null || Contexto.Formato is { } f && (f.StartsWith("draft", StringComparison.OrdinalIgnoreCase) || f.StartsWith("sealed", StringComparison.OrdinalIgnoreCase))) return;
        var cartas = Contexto.CartasMazo.Select(c => new CartaRecordada(c.Grp, c.N)).ToArray();
        RecordarEntreLosVistos(nombre, cartas);
        if (mazoRecordado is { } m && m.Nombre == nombre && m.Cartas.SequenceEqual(cartas)) return;
        mazoRecordado = new MazoRecordado(nombre, cartas);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FicheroMazoRecordado)!);
            File.WriteAllText(FicheroMazoRecordado, JsonSerializer.Serialize(mazoRecordado, JsonOpciones));
        }
        catch { /* sin guardar: vale para esta sesión */ }
    }

    /// <summary>
    /// LAS LISTAS DE LOS MAZOS QUE SE HAN VISTO ELEGIR EN ARENA (1.26.0,
    /// 2026-10-24), para Stats. El usuario: «si el deck no está en MTG Corner, no
    /// sale la curva de maná… ¿no se puede leer de Arena?». Arena sólo dice la
    /// lista del mazo que eliges o guardas, así que se apuntan las que pasan, las
    /// 40 últimas y la más reciente primero, y Stats las manda a la web. Las de
    /// limitado no, como el recordado de arriba.
    /// </summary>
    private static List<MazoRecordado>? mazosVistos;
    private static string FicheroMazosVistos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "mazos-arena.json");

    private static List<MazoRecordado> MazosVistos()
    {
        if (mazosVistos is not null) return mazosVistos;
        try { mazosVistos = JsonSerializer.Deserialize<List<MazoRecordado>>(File.ReadAllText(FicheroMazosVistos), JsonOpciones)?.Where(v => v is { Nombre.Length: > 0, Cartas.Length: > 0 }).ToList(); }
        catch { /* sin fichero todavía */ }
        mazosVistos ??= [];
        // El último que se recordaba antes de que existiera esta lista también cuenta.
        if (LeerMazoRecordado() is { } r && !mazosVistos.Any(v => v.Nombre == r.Nombre)) mazosVistos.Add(r);
        return mazosVistos;
    }

    private static void RecordarEntreLosVistos(string nombre, CartaRecordada[] cartas)
    {
        var vistos = MazosVistos();
        if (vistos.Count > 0 && vistos[0].Nombre == nombre && vistos[0].Cartas.SequenceEqual(cartas)) return;
        vistos.RemoveAll(v => v.Nombre == nombre);
        vistos.Insert(0, new MazoRecordado(nombre, cartas));
        if (vistos.Count > 40) vistos.RemoveRange(40, vistos.Count - 40);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FicheroMazosVistos)!);
            File.WriteAllText(FicheroMazosVistos, JsonSerializer.Serialize(vistos, JsonOpciones));
        }
        catch { /* sin guardar: vale para esta sesión */ }
    }

    /// <summary>Lo que Stats manda a la web: el mazo que Arena tiene puesto (aunque sea de limitado) y los vistos.</summary>
    private static object[] ListasParaStats()
    {
        var listas = new List<object>();
        if (Contexto.Mazo is { Length: > 0 } actual && Contexto.CartasMazo.Length > 0)
            listas.Add(new { nombre = actual, cartas = Contexto.CartasMazo.Select(c => new { grp = c.Grp, n = c.N }) });
        foreach (var v in MazosVistos().Where(v => v.Nombre != Contexto.Mazo))
            listas.Add(new { nombre = v.Nombre, cartas = v.Cartas.Select(c => new { grp = c.Grp, n = c.N }) });
        return listas.ToArray();
    }
    /// <summary>Las cartas del mazo de ahora con nombre, coste e ilustración: las usan el rastreador y el consejo de mulligan.</summary>
    private static List<Columna.CartaMazo> cartasDelMazoActual = [];

    /// <summary>
    /// EL RASTREADOR EN PARTIDA, DENTRO DE LA COLUMNA (ver Columna.Rastreo):
    /// cada carta del mazo con las que quedan —las del mazo menos las tuyas que
    /// ya han salido de la biblioteca— y el tamaño de la biblioteca. Fuera de
    /// partida, nada.
    /// </summary>
    private static void ActualizarRastreador()
    {
        var mazo = Contexto.CartasMazo;
        var datos = cartasDelMazoActual;
        if (!Contexto.EnPartida || mazo.Length == 0 || datos.Count == 0) { Columna.Rastreo([], 0); return; }
        var porGrp = datos.GroupBy(c => c.Grp).ToDictionary(g => g.Key, g => g.First());
        var fuera = Contexto.FueraDeBiblioteca;
        Columna.Rastreo(mazo.Where(c => porGrp.ContainsKey(c.Grp))
            .Select(c => porGrp[c.Grp] with { N = c.N - fuera.GetValueOrDefault(c.Grp) }).ToArray(), Contexto.BibliotecaTam);
    }

    // ── EL CONSEJO DE CADA TURNO, EXPERIMENTAL (pedido el 2026-10-03) ────
    //
    // «Recomendar en cada tirada lo que hay que hacer… como experimental».
    // Apagado de salida; se enciende desde la columna y se recuerda en
    // ajustes.json. Al empezar tu primera fase principal se manda la mesa a la
    // web (/api/mtga-device/consejo), que calcula qué cabe con tu maná y pide a
    // la IA la jugada; sale en un aviso. NUNCA pulsa nada por ti, y NO se pide
    // en eventos competitivos (Arena Open, clasificatorios, campeonatos), donde
    // la ayuda externa durante la partida está prohibida.

    private static volatile bool consejoActivo;

    /// <summary>Lo que se recuerda entre sesiones: el consejo de cada turno y el entrenador elegido en el resumen.</summary>
    /// <summary>
    /// Lo que se recuerda entre sesiones: el consejo de turno, el entrenador y,
    /// desde la 1.25.0, lo de la opinión (ver PreguntarOpinion): desde cuándo se
    /// usa, cuántas partidas lleva, cuándo y cuántas veces se preguntó y si ya
    /// contestó.
    /// </summary>
    internal sealed record Ajustes(bool Consejo, string? Tono = null, DateTime? PrimerUso = null, int Partidas = 0,
        DateTime? OpinionPreguntada = null, int OpinionVeces = 0, bool OpinionRespondida = false,
        // 1.26.2: la columna plegada durante el draft (ver Columna.DraftPlegada).
        // Sin valor (nunca se tocó la chincheta), plegada: es lo de salida.
        bool? DraftPlegada = null,
        // Versión autónoma: cuándo se pide consejo a la IA («turno», «pulsar» o «no»; ver Autonomo.cs).
        string? ModoConsejo = null,
        // Versión autónoma 2.1: la carpeta donde se instaló el programa y donde guarda las listas (ver Autonomo.Instalar).
        string? CarpetaInstalacion = null,
        // 2.2: si la página de mtgcorner.com puede leer los mazos en este ordenador. Sin valor, sí (ver ConexionWeb.cs).
        bool? WebLee = null);
    private static DateTime? primerUso, opinionPreguntada;
    private static int partidasVistas, opinionVeces;
    private static bool opinionRespondida;
    private static string FicheroAjustes => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "ajustes.json");

    private static Ajustes LeerAjustes()
    {
        try { return JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(FicheroAjustes), JsonOpciones) ?? new Ajustes(false); }
        catch { return new Ajustes(false); }
    }

    // ── LOS NOMBRES DE LAS CARTAS DE ARENA, A LA WEB (1.26.3, 2026-10-28) ──
    //
    // La web traduce los números de Arena con un índice que sale de Scryfall, y
    // Scryfall a veces no los tiene (Reality Fracture entera, recién salida) o
    // los tiene mal (el 58441 es una Island en Arena y Plains en Scryfall). La
    // base de cartas de Arena sí lo sabe todo: cuando cambia —una edición
    // nueva—, se manda el nombre de cada número a /api/mtga-device/nombres. La
    // web sólo los usa para rellenar huecos. Una vez por base: la firma de la
    // última mandada se apunta en nombres-enviados.txt.

    private static string FicheroNombresEnviados => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "nombres-enviados.txt");

    /// <summary>
    /// Manda los nombres si la base de Arena ha cambiado desde la última vez (o
    /// siempre, con <paramref name="forzar"/>). Por tandas de 2.500. Si una tanda
    /// falla, no se apunta nada y se reintenta en el próximo arranque. Devuelve
    /// lo que pasó, para el modo de taller; en el residente no se enseña.
    /// </summary>
    internal static async Task<string> MandarNombres(HttpClient http, bool forzar = false)
    {
        try
        {
            var todas = BaseArena.Todas();
            if (todas is null) return "sin base de Arena";
            var (firma, cartas) = todas.Value;
            if (!forzar && File.Exists(FicheroNombresEnviados) && File.ReadAllText(FicheroNombresEnviados).Trim() == firma) return "ya mandados para esta base";
            int recibidas = 0, nuevas = 0;
            foreach (var tanda in cartas.Chunk(2500))
            {
                using var r = await http.PostAsJsonAsync($"{PuertaDevice}/nombres",
                    new { nombres = tanda.Select(c => new { grp = c.Grp, nombre = c.Nombre, set = c.Set, numero = c.Numero }) }, JsonOpciones);
                if (!r.IsSuccessStatusCode) return $"la web contestó {(int)r.StatusCode}: se reintenta en el próximo arranque";
                var d = await r.Content.ReadFromJsonAsync<RespuestaNombres>(JsonOpciones);
                recibidas += d?.Recibidas ?? 0;
                nuevas += d?.Nuevas ?? 0;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FicheroNombresEnviados)!);
            File.WriteAllText(FicheroNombresEnviados, firma);
            return $"mandadas {recibidas}, nuevas en la web {nuevas}";
        }
        catch (Exception e) { return $"fallo: {e.Message}"; }
    }

    internal sealed record RespuestaNombres(
        [property: System.Text.Json.Serialization.JsonPropertyName("recibidas")] int Recibidas,
        [property: System.Text.Json.Serialization.JsonPropertyName("nuevas")] int Nuevas);

    /// <summary>Los talleres que tocan la opinión no escriben ajustes: probar no puede dejar apuntado que ya contestaste.</summary>
    private static bool sinGuardarAjustes;
    /// <summary>Ya se leyó de ajustes.json si la columna va plegada en el draft (ver GuardarAjustes).</summary>
    private static bool draftPlegadaLeida;

    private static void GuardarAjustes()
    {
        if (sinGuardarAjustes) return;
        // En el programa autónomo de fondo: antes, lo que la ventana haya cambiado entre tanto (Casa.cs).
        AbsorberAjustesDeFuera();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FicheroAjustes)!);
            // La de la columna, la de esta sesión si ya se leyó; si no (otro modo de
            // arranque), la que hubiera: guardar otra cosa no puede soltarla.
            bool? plegada = draftPlegadaLeida ? Columna.DraftPlegada : LeerAjustes().DraftPlegada;
            File.WriteAllText(FicheroAjustes, JsonSerializer.Serialize(new Ajustes(consejoActivo, tonoActual, primerUso, partidasVistas,
                opinionPreguntada, opinionVeces, opinionRespondida, plegada, modoConsejo, carpetaInstalacion, webLee ?? LeerAjustes().WebLee), JsonOpciones));
            // Lo escrito aquí no es un cambio «de fuera».
            if (fechaAjustesVista is not null) fechaAjustesVista = FechaDeAjustes() ?? fechaAjustesVista;
        }
        catch { /* sin guardar, vale para esta sesión */ }
    }

    /// <summary>
    /// ¿Es un evento competitivo? Ahí no se aconseja: lo prohíben sus reglas.
    /// Las Arena Direct (sellado con cajas de sobres físicas de premio) se
    /// llaman «ArenaDirect_MSH_Play» y similares (visto en el Player.log el
    /// 2026-10-03); ojo, «arenadirect» y no «direct» a secas: «DirectGame…»
    /// es el desafío directo contra un amigo, y ahí sí se aconseja.
    /// </summary>
    internal static bool EventoCompetitivo(string? evento) =>
        evento is { Length: > 0 } e && new[] { "qualifier", "championship", "arenaopen", "arena_open", "playin", "arenadirect" }.Any(x => e.Contains(x, StringComparison.OrdinalIgnoreCase));

    internal sealed record RespuestaConsejo(
        [property: System.Text.Json.Serialization.JsonPropertyName("jugables")] string[]? Jugables,
        [property: System.Text.Json.Serialization.JsonPropertyName("mana")] int Mana,
        [property: System.Text.Json.Serialization.JsonPropertyName("jugada")] string? Jugada,
        [property: System.Text.Json.Serialization.JsonPropertyName("ataque")] string? Ataque,
        [property: System.Text.Json.Serialization.JsonPropertyName("por_que")] string? PorQue,
        [property: System.Text.Json.Serialization.JsonPropertyName("datos")] DatosConsejo? Datos = null,
        // 2.1: la tierra que toca jugar, aparte de los hechizos, para darle su fila en el aviso.
        [property: System.Text.Json.Serialization.JsonPropertyName("tierra")] string? Tierra = null);

    /// <summary>
    /// LO QUE LA WEB HA CALCULADO, SUELTO (desde el 1.22.0, 2026-10-08): el letal,
    /// el peligro y el mazo probable del rival. Va debajo del consejo en una línea
    /// propia, en tu idioma, y no lo escribe la IA: son cuentas, no opiniones. Fue
    /// lo que pidió el usuario al no notar nada nuevo en el 1.21.0, que ya hacía
    /// esas cuentas pero sólo se las daba a la IA.
    /// </summary>
    internal sealed record DatosConsejo(
        [property: System.Text.Json.Serialization.JsonPropertyName("letal")] LetalConsejo? Letal,
        [property: System.Text.Json.Serialization.JsonPropertyName("peligro")] PeligroConsejo? Peligro,
        [property: System.Text.Json.Serialization.JsonPropertyName("rival")] RivalConsejo? Rival);
    internal sealed record LetalConsejo(
        [property: System.Text.Json.Serialization.JsonPropertyName("via")] string? Via,
        [property: System.Text.Json.Serialization.JsonPropertyName("dano")] int Dano,
        [property: System.Text.Json.Serialization.JsonPropertyName("vida")] int Vida);
    internal sealed record PeligroConsejo(
        [property: System.Text.Json.Serialization.JsonPropertyName("fuerza")] int Fuerza,
        [property: System.Text.Json.Serialization.JsonPropertyName("vida")] int Vida);
    internal sealed record RivalConsejo(
        [property: System.Text.Json.Serialization.JsonPropertyName("nombre")] string? Nombre,
        [property: System.Text.Json.Serialization.JsonPropertyName("via")] string? Via,
        [property: System.Text.Json.Serialization.JsonPropertyName("coincidencias")] int Coincidencias,
        // Qué hace ese mazo y qué vigilar, en una frase de la IA (desde el 1.22.1).
        [property: System.Text.Json.Serialization.JsonPropertyName("plan")] string? Plan = null);

    /// <summary>
    /// El mazo del rival ya avisado en esta partida: se dice UNA vez, no cada
    /// turno. La suposición por colores cambia de un turno a otro según lo que
    /// enseña el rival (Izzet, luego Grixis…) y repetirla mareaba; sólo se vuelve
    /// a avisar si después encaja una LISTA, que es más fiable. Se borra al acabar
    /// la partida.
    /// </summary>
    private static string? mazoRivalAvisado;
    private static bool mazoRivalPorLista;

    /// <summary>
    /// EL MAZO DEL RIVAL DE ESTA PARTIDA, para la columna (el usuario,
    /// 2026-10-09: «que se quede allí»). El bocadillo lo dice una vez; la fila
    /// «Rival: …» se queda toda la partida y, al pulsarla, el entrenador lo
    /// repite con lo que hace ese mazo. Se mejora si llega una pista mejor (una
    /// lista, o la explicación que aún no había) y se borra al acabar.
    /// </summary>
    private static (string Nombre, bool PorLista, string? Plan)? mazoRivalPartida;

    /// <summary>La línea de debajo del consejo con lo calculado, o "" si no hay nada que decir.</summary>
    private static string LineaCalculada(DatosConsejo? datos, bool rival)
    {
        if (datos is null) return "";
        var partes = new List<string>();
        if (datos.Letal is { } l) partes.Add(Textos.T(l.Via == "aire" ? "cons_letal_aire" : "cons_letal_mesa", l.Dano, l.Vida));
        if (datos.Peligro is { } p) partes.Add(Textos.T(rival ? "cons_peligro_ahora" : "cons_peligro", p.Fuerza, p.Vida));
        if (datos.Rival is { Nombre: { Length: > 0 } nombre } r)
        {
            var porLista = r.Via == "lista";
            var antes = mazoRivalPartida;
            if (antes is null || (porLista && !antes.Value.PorLista)
                || (antes.Value.Nombre == nombre && antes.Value.Plan is null && r.Plan is { Length: > 0 }))
            {
                mazoRivalPartida = (nombre, porLista, r.Plan is { Length: > 0 } ? r.Plan : antes?.Nombre == nombre ? antes?.Plan : null);
                refrescarColumna?.Invoke();
            }
            if (mazoRivalAvisado is null || (porLista && !mazoRivalPorLista && nombre != mazoRivalAvisado))
            {
                partes.Add(Textos.T(porLista ? "cons_rival_lista" : "cons_rival_colores", nombre)
                    // Y debajo del nombre, qué hace ese mazo (el usuario, 2026-10-09).
                    + (r.Plan is { Length: > 0 } plan ? "\n" + plan : ""));
                mazoRivalAvisado = nombre;
                mazoRivalPorLista = porLista;
            }
        }
        return string.Join("\n", partes);
    }

    /// <summary>Una carta de la mesa como la lee /api/mtga-device/consejo.</summary>
    private static object EnMesaJson(Contexto.EnMesa c) => new
    {
        grp = c.Grp, girada = c.Girada, tierra = c.Tierra, id = c.Id,
        fuerza = c.Fuerza, resistencia = c.Resistencia, mareada = c.Mareada, en = c.En, ficha = c.Ficha, subtipos = c.Subtipos,
        // 1.26.1: las cartas que tiene exiliadas hasta que abandone el campo (ver Contexto.EnMesa).
        retiene = c.Retiene,
    };

    /// <summary>
    /// AL ACABAR UNA PARTIDA, SU FICHA (1.22.1, el usuario el 2026-10-09: «que
    /// el prompt del mazo se mejore a medida que se va probando»): lo que jugaste
    /// en cada turno y el resultado. La web lo cruza con los consejos que dio en
    /// esa partida y, cada pocas partidas de un mazo, la IA revisa su plan (ver
    /// lib/aprendizajeMazo.ts en la web). No se manda en eventos competitivos,
    /// donde no hay consejo. Sin red, no pasa nada.
    /// </summary>
    private static async Task MandarFicha(HttpClient http)
    {
        try
        {
            if (Contexto.UltimaPartida is not { } p || Contexto.PartidaActual is not { } id || EventoCompetitivo(Contexto.Evento)) return;
            var cuerpo = new
            {
                partida = id,
                mazo = p.Mazo,
                gane = p.Gane,
                idioma = Textos.Idioma,
                turnos = p.Turnos.Select(t => new { n = t.N, activo = t.Activo, jugadas = t.JugadasYo.ToArray() }).ToArray(),
            };
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/partida-fin", cuerpo, JsonOpciones);
        }
        catch { /* sin ficha esta vez */ }
    }

    /// <summary>
    /// EL ÚLTIMO CONSEJO DE LA PARTIDA, para volver a verlo (el usuario,
    /// 2026-10-09: «a veces se cierran; que haya una fila que diga último consejo
    /// y que al hacer clic se recupere»). Con su bocadillo de cuentas, si lo
    /// tenía. Se renueva con cada consejo y se borra al acabar la partida.
    /// </summary>
    private static (string Titulo, string Texto, string Calculado, int Turno)? ultimoConsejo;

    /// <summary>El consejo y, debajo, sus cuentas: al darlo y al recuperarlo desde la columna.</summary>
    private static void MostrarConsejo(string titulo, string texto, string calculado)
    {
        if (texto.Length > 0)
            Superposicion.MostrarSinEsperar(titulo, texto, 25, importante: true, avatar: FiguraEntrenador());
        if (calculado.Length > 0)
            Superposicion.MostrarSinEsperar(Textos.T("consejo_cuentas"), calculado, 25, importante: true, avatar: FiguraEntrenador(), ranura: Superposicion.RANURA_CUENTAS);
    }

    /// <summary>El consejo del entrenador en el draft, en un aviso con su figura (ver Draft.Mostrar).</summary>
    private static void AvisoDraft(string titulo, string texto) =>
        Superposicion.MostrarSinEsperar(titulo, texto, 20, importante: true, avatar: FiguraEntrenador());

    /// <summary>Lo que se manda a /api/mtga-device/consejo con una mesa.</summary>
    private static object CuerpoConsejo(Contexto.Mesa mesa, bool rival) => new
    {
        idioma = Textos.Idioma,
        tono = tonoActual,
        momento = rival ? "rival" : "propio",
        formato = Contexto.Formato,
        turno = mesa.Turno,
        vidaYo = mesa.VidaYo,
        vidaRival = mesa.VidaRival,
        mano = mesa.Mano,
        // Desde el 1.21.0, con lo que hace falta para sumar el combate (ver Contexto.EnMesa).
        mia = mesa.Mia.Select(EnMesaJson),
        rival = mesa.DelRival.Select(EnMesaJson),
        // Lo que el rival ha enseñado en la partida: la web adivina su mazo.
        vistasRival = Contexto.VistasRival,
        // La partida: la web apunta cada consejo para que el plan del mazo aprenda (1.22.1).
        partida = Contexto.PartidaActual,
        // El mazo que se juega, para su plan (la web lo guarda por persona y nombre).
        nombreMazo = Contexto.Mazo,
        lista = Contexto.CartasMazo.Select(c => new { grp = c.Grp, n = c.N }),
        // Brawl (1.25.0): los comandantes de cada uno, si están en la zona de mando y cuántas veces se lanzaron.
        comandantes = (mesa.Comandantes ?? []).Select(c => new { grp = c.Grp, enZona = c.EnZona, lanzado = c.Lanzado }),
        comandantesRival = (mesa.ComandantesRival ?? []).Select(c => new { grp = c.Grp, enZona = c.EnZona, lanzado = c.Lanzado }),
    };

    /// <summary>¿Es una partida de Brawl? Arena dice «HistoricBrawl» o «Brawl» en el mazo (ver Contexto.Formato).</summary>
    internal static bool EsBrawl(string? formato) => formato?.Contains("brawl", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Pide el consejo de este turno y lo enseña encima del juego.</summary>
    private static async Task ConsejoTurno(HttpClient http, Contexto.Mesa mesa, bool rival = false)
    {
        if (EventoCompetitivo(Contexto.Evento) || mesa.Mano.Length == 0) return;
        try
        {
            var r = await http.PostAsJsonAsync($"{PuertaDevice}/consejo", CuerpoConsejo(mesa, rival), JsonOpciones);
            if (!r.IsSuccessStatusCode) return;
            var d = await r.Content.ReadFromJsonAsync<RespuestaConsejo>(JsonOpciones);
            if (d is null) return;
            var texto = string.Join(" ", new[] { d.Jugada, d.Ataque, d.PorQue is { Length: > 0 } pq ? "— " + pq : null }.Where(t => t is { Length: > 0 }));
            // Sin IA, al menos lo que se puede jugar con el maná de este turno.
            if (texto.Length == 0 && d.Jugables is { Length: > 0 } j) texto = Textos.T("consejo_jugables", string.Join(", ", j), d.Mana);
            // Y lo calculado (letal, peligro, mazo del rival), aunque la IA no diga
            // nada: en SU PROPIO BOCADILLO debajo del consejo, como otro mensaje
            // del entrenador (el usuario, 2026-10-09: al final del texto, en la
            // misma letra, pasaba desapercibido).
            var calculado = LineaCalculada(d.Datos, rival);
            if (texto.Length == 0 && calculado.Length == 0) return;
            var titulo = Textos.T(rival ? "consejo_titulo_rival" : "consejo_titulo", mesa.Turno);
            // Y se guarda: la fila «Último consejo» de la columna lo vuelve a sacar.
            ultimoConsejo = (titulo, texto, calculado, mesa.Turno);
            refrescarColumna?.Invoke();
            MostrarConsejo(titulo, texto, calculado);
        }
        catch { /* sin consejo este turno */ }
    }

    // ── EL CONSEJO DE MULLIGAN (pedido del usuario el 2026-10-03) ─────────

    /// <summary>La última mano ofrecida (tierras, mulligans y si empezabas): al acabar la partida se apunta con el resultado.</summary>
    private static (int Tierras, int Mulligans, bool? Empiezo)? ultimaMano;

    private static string FicheroManos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "manos.json");

    /// <summary>
    /// Una mano jugada: con qué mazo, cuántas tierras, tras cuántos mulligans y
    /// si se ganó. Y desde el 1.26.3 si empezabas tú (null en las de antes): con
    /// eso se podrá separar el historial por quién empieza cuando haya bastantes.
    /// </summary>
    internal sealed record ManoJugada(string Mazo, int Tierras, int Mulligans, bool Gane, DateTime Cuando, bool? Empiezo = null);

    private static List<ManoJugada> LeerManos()
    {
        try { return JsonSerializer.Deserialize<List<ManoJugada>>(File.ReadAllText(FicheroManos), JsonOpciones) ?? []; }
        catch { return []; }
    }

    /// <summary>
    /// AL ACABAR LA PARTIDA, la mano con que se jugó y el resultado, a un
    /// fichero de este ordenador. Es lo que deja decir «con 2 tierras en este
    /// mazo vas 5–2»: la web no guarda las manos, y esto no necesita red.
    /// </summary>
    private static void ApuntarMano()
    {
        if (ultimaMano is not { } m || Contexto.UltimaPartida?.Gane is not bool gane || Contexto.Mazo is not { Length: > 0 } mazo) return;
        ultimaMano = null;
        try
        {
            var lista = LeerManos();
            lista.Add(new ManoJugada(mazo, m.Tierras, m.Mulligans, gane, DateTime.UtcNow, m.Empiezo));
            Directory.CreateDirectory(Path.GetDirectoryName(FicheroManos)!);
            File.WriteAllText(FicheroManos, JsonSerializer.Serialize(lista.TakeLast(2000), JsonOpciones));
        }
        catch { /* sin historial, el consejo sigue con la probabilidad */ }
    }

    /// <summary>
    /// EL CONSEJO DE LA MANO, TAMBIÉN EN LA COLUMNA: una fila «Mano: Quédatela»
    /// en ámbar mientras decides (hasta tu primer turno o noventa segundos), que
    /// al pulsarla vuelve a enseñar el consejo entero. El aviso solo podía
    /// perderse (ver Superposicion: lo tapaba otro); la fila no.
    /// </summary>
    private static (string Corto, string Texto, DateTime Hasta)? manoAviso;
    /// <summary>Rehace las filas de la columna; la pone el residente (es su función local).</summary>
    private static Action? refrescarColumna;

    /// <summary>Las figuras de los tres entrenadores, ya en disco: los consejos las enseñan junto al texto.</summary>
    private static readonly Dictionary<string, string> figurasEntrenador = new();

    private static async Task PrecargarEntrenadores()
    {
        foreach (var t in TONOS)
            if (await BajarImagen($"{Sitio}{PuertaDevice}/logo/entrenador-{t}.png") is { } f)
                lock (figurasEntrenador) figurasEntrenador[t] = f;
    }

    /// <summary>El entrenador para los avisos: su figura, su nombre y su color (sargento verde militar, amable rosa, directo azul).</summary>
    private static (string? Figura, string Nombre, (int R, int G, int B) Color) DatosEntrenador() =>
        (FiguraEntrenador(), Textos.T("tono_" + tonoActual),
         tonoActual == "sargento" ? (132, 204, 22) : tonoActual == "amable" ? (244, 114, 182) : (56, 189, 248));

    /// <summary>
    /// El botón de los avisos que cambia de entrenador (ver Superposicion): pasa
    /// al siguiente de TONOS y lo recuerda como el del resumen; los avisos leen
    /// sus datos de DatosEntrenador.
    /// </summary>
    private static void ConectarCambioDeEntrenador()
    {
        static string Siguiente() => TONOS[(Array.IndexOf(TONOS, tonoActual) + 1) % TONOS.Length];
        Superposicion.SiguienteEntrenador = () => Textos.T("tono_" + Siguiente());
        Superposicion.CambiarEntrenador = () =>
        {
            tonoActual = Siguiente();
            GuardarAjustes();
        };
    }

    /// <summary>La figura del entrenador elegido, o null si aún no ha bajado.</summary>
    private static string? FiguraEntrenador()
    {
        lock (figurasEntrenador) return figurasEntrenador.TryGetValue(tonoActual, out var f) ? f : null;
    }

    // ── BRAWL: EL PLAN DEL COMANDANTE RIVAL (1.26.1, 2026-10-25) ───────────
    //
    // El usuario: «¿se podría predecir el modo de juego del oponente a partir
    // del comandante y del color?». En Brawl el comandante rival está a la vista
    // desde el turno 0 y su mazo gira alrededor de él: con la primera mano se
    // pide a la web qué suele hacer y cómo jugarle (/api/mtga-device/comandante-rival,
    // que lo guarda por comandante e idioma), y se enseña en la zona del
    // entrenador al empezar el primer turno, ya pasado el mulligan. Una vez por
    // partida, y nunca en eventos competitivos.

    private static string? comandanteRivalPartida;
    private static string? comandanteRivalTexto;

    internal sealed record RespuestaComandanteRival([property: System.Text.Json.Serialization.JsonPropertyName("texto")] string? Texto);

    private static async Task PrepararComandanteRival(HttpClient http)
    {
        if (!EsBrawl(Contexto.Formato) || EventoCompetitivo(Contexto.Evento)) return;
        var rivales = Contexto.ComandantesRivalAlRepartir;
        var partida = Contexto.PartidaActual ?? "";
        if (rivales.Length == 0 || partida == comandanteRivalPartida) return;
        comandanteRivalPartida = partida;
        try
        {
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/comandante-rival",
                new { comandantes = rivales.Select(c => c.Grp), formato = Contexto.Formato, idioma = Textos.Idioma, tono = tonoActual }, JsonOpciones);
            if (!r.IsSuccessStatusCode) return;
            if ((await r.Content.ReadFromJsonAsync<RespuestaComandanteRival>(JsonOpciones))?.Texto is { Length: > 0 } texto)
                Interlocked.Exchange(ref comandanteRivalTexto, texto);
        }
        catch { /* sin aviso: la partida sigue igual */ }
    }

    private static void MostrarComandanteRival()
    {
        if (Interlocked.Exchange(ref comandanteRivalTexto, null) is not { } texto) return;
        Superposicion.MostrarSinEsperar(Textos.T("comandante_rival"), texto, 16, importante: true, avatar: FiguraEntrenador());
    }

    internal sealed record RespuestaMulligan(
        [property: System.Text.Json.Serialization.JsonPropertyName("veredicto")] string? Veredicto,
        [property: System.Text.Json.Serialization.JsonPropertyName("razon")] string? Razon,
        [property: System.Text.Json.Serialization.JsonPropertyName("alFondo")] string[]? AlFondo = null);

    /// <summary>
    /// Arena te ofrece una mano: el consejo, encima del juego (importante: no
    /// lo tapa otro aviso) y en la columna. UN SOLO AVISO: el de la IA mirando
    /// la mano entera —qué cartas se apoyan entre sí, si hay plan para los
    /// primeros turnos— (el usuario, 2026-10-03: «que no sólo se base en el
    /// número de tierras»), con las cuentas detrás; si la IA no contesta en
    /// <see cref="ESPERA_IA_MANO"/> segundos, el de las cuentas solo. Antes
    /// salía primero el de las cuentas y encima el de la IA, y se pisaban
    /// (el usuario, 2026-10-03). En eventos competitivos, nada.
    /// </summary>
    private static void ConsejoMulligan(int[] cartas, int tierras, int mulligans)
    {
        var empiezo = Contexto.EmpiezoAlRepartir;
        ultimaMano = (tierras, mulligans, empiezo);
        if (EventoCompetitivo(Contexto.Evento)) return;
        // En Brawl el primer mulligan es gratis: siete nuevas y ninguna al fondo.
        var alFondo = EsBrawl(Contexto.Formato) ? Math.Max(0, mulligans - 1) : mulligans;
        var texto = TextoMulligan(cartas, tierras, alFondo, Contexto.CartasMazo, Contexto.Mazo, empiezo);
        var esta = Interlocked.Increment(ref manoEnCurso);
        if (autonomo) _ = MulliganAutonomo(cartas, tierras, mulligans, alFondo, texto, esta, empiezo);
        else if (httpResidente is { } http) _ = MulliganConIa(http, cartas, tierras, mulligans, alFondo, texto, esta, empiezo);
        else MostrarMano(texto);
    }

    /// <summary>
    /// LAS PROBABILIDADES DE LA MANO: llegar a 3 tierras en el turno 3 (o a 4 en
    /// el 4, si ya tienes 3) y, con una sola tierra, a la segunda en el turno 2.
    /// Empezando el rival se roba una carta más antes de cada turno tuyo (1.26.3;
    /// el usuario, 2026-10-28: «no es lo mismo salir primero que segundo»): con
    /// 1 tierra en un mazo de 60 con 17, la segunda en el turno 2 pasa de un 30 %
    /// a un 52 %. Sin saber quién empieza, como si empezaras tú, que es lo prudente.
    /// </summary>
    private static (double P, int Objetivo, double? Segunda) Probabilidades(int[] cartas, int tierras, (int Grp, int N)[] mazo, bool? empiezo)
    {
        var datos = cartasDelMazoActual.GroupBy(c => c.Grp).ToDictionary(g => g.Key, g => g.First());
        var tamMazo = mazo.Length > 0 ? mazo.Sum(c => c.N) : 60;
        // Las que se pueden jugar como tierra por su otra cara cuentan como tierra, en la mano y en el mazo.
        var dobles = CartasLocales.ValenDeTierra([.. cartas, .. mazo.Select(c => c.Grp)]);
        tierras += cartas.Count(dobles.Contains);
        var tierrasMazo = datos.Count > 0 ? mazo.Where(c => dobles.Contains(c.Grp) || datos.TryGetValue(c.Grp, out var d) && d.Tierra).Sum(c => c.N) : (int)Math.Round(tamMazo * 0.4);
        var quedan = Math.Max(0, tierrasMazo - tierras);
        var biblioteca = Math.Max(1, tamMazo - cartas.Length);
        var extra = empiezo == false ? 1 : 0;
        var objetivo = tierras < 3 ? 3 : 4;
        var p = AlMenos(Math.Max(0, objetivo - tierras), objetivo - 1 + extra, quedan, biblioteca);
        double? segunda = tierras == 1 ? AlMenos(1, 1 + extra, quedan, biblioteca) : null;
        return (p, objetivo, segunda);
    }

    /// <summary>La IA tarda 2-4 s (medido en producción el 2026-10-03); con más de esto, el de las cuentas.</summary>
    private const int ESPERA_IA_MANO = 8;

    /// <summary>
    /// La mano que se está aconsejando: sube con cada mano nueva y al empezar la
    /// partida. Un consejo que llega cuando ya hay otra mano (o ya se juega) se tira.
    /// </summary>
    private static int manoEnCurso;

    /// <summary>El consejo de la mano en el aviso y en la fila «Mano: …» de la columna; el veredicto es la primera frase.</summary>
    private static void MostrarMano(string texto)
    {
        var veredicto = ValorDeFila(texto, "mul_l_decision") ?? texto.Split(". ", 2)[0].TrimEnd('.');
        manoAviso = (Textos.T("col_mano", veredicto), texto, DateTime.UtcNow.AddSeconds(90));
        Columna.Destacar("mano");
        refrescarColumna?.Invoke();
        Superposicion.MostrarSinEsperar(Textos.T("mul_titulo"), texto, 20, importante: true, avatar: FiguraEntrenador());
    }

    // ── LOS CONSEJOS, EN FILAS (2027-01-01) ───────────────────────────────
    //
    // El usuario: «formatea mejor los consejos de salida, si mulligan o
    // continuar, para que se entienda mejor: siempre la misma información en el
    // mismo sitio, para que la vista vaya rápido a lo que interesa. Y lo mismo
    // para los consejos». Eran frases seguidas. Ahora cada dato va en su fila,
    // con su etiqueta, y siempre en el mismo orden (las pinta en dos columnas
    // Superposicion.CuerpoEnFilas): en la mano, decisión, al fondo, mano, por
    // qué y cuentas; en el turno, tierra, juega, ataca y por qué.

    /// <summary>Una fila «ETIQUETA⇥valor» de un aviso. Sin valor, una raya: la fila sigue en su sitio.</summary>
    private static string FilaDeAviso(string claveEtiqueta, string? valor) =>
        Textos.T(claveEtiqueta) + "\t" + (valor is { Length: > 0 } ? valor.Trim() : "—");

    /// <summary>El valor de una fila de un aviso en filas, por su etiqueta; null si no la lleva.</summary>
    private static string? ValorDeFila(string texto, string claveEtiqueta)
    {
        var etiqueta = Textos.T(claveEtiqueta) + "\t";
        return texto.Split('\n').FirstOrDefault(l => l.StartsWith(etiqueta, StringComparison.Ordinal))?[etiqueta.Length..];
    }

    /// <summary>
    /// Las filas de un combo en su aviso: las cartas que ya están, la que falta
    /// (si falta, con su nota: «está en tu mazo») y lo que hace. Con el combo
    /// completo van todas juntas.
    /// </summary>
    private static string FilasDeCombo(PiezaAmenaza[] piezas, string? resultado, bool completo, string? notaDeLaQueFalta = null)
    {
        var estan = piezas.Where(p => completo || p.EnMesa).Select(p => p.Nombre).ToArray();
        var l = new List<string> { FilaDeAviso("aviso_l_cartas", string.Join(" + ", estan)) };
        var falta = completo ? "" : string.Join(" + ", piezas.Where(p => !p.EnMesa).Select(p => p.Nombre));
        if (falta.Length > 0) l.Add(FilaDeAviso("aviso_l_falta", falta + (notaDeLaQueFalta is { Length: > 0 } ? " " + notaDeLaQueFalta : "")));
        if (resultado is { Length: > 0 }) l.Add(FilaDeAviso("aviso_l_hace", resultado));
        return string.Join("\n", l);
    }

    /// <summary>El consejo de la mano, siempre en el mismo orden: decisión, al fondo (si toca), mano, por qué (si lo dice la IA) y cuentas.</summary>
    private static string LineasDeMano(string decision, string? fondo, string mano, string? porQue, string? cuentas)
    {
        var l = new List<string> { FilaDeAviso("mul_l_decision", decision.TrimEnd('.', '。')) };
        if (fondo is { Length: > 0 }) l.Add(FilaDeAviso("mul_l_fondo", (fondo[0] is '(' or '（' ? fondo.Trim('(', ')', '（', '）') : fondo).TrimEnd('.', '。')));
        if (mano.Length > 0) l.Add(FilaDeAviso("mul_l_mano", mano.TrimEnd('.', '。')));
        if (porQue is { Length: > 0 }) l.Add(FilaDeAviso("consejo_l_porque", porQue));
        if (cuentas is { Length: > 0 }) l.Add(FilaDeAviso("mul_l_cuentas", cuentas));
        return string.Join("\n", l);
    }

    /// <summary>El consejo de la mano con lo que dice la IA: su decisión, su porqué y lo que manda al fondo; lo demás, de las cuentas y en su sitio.</summary>
    private static string ManoConIa(string deLasCuentas, string veredicto, string razon, string[]? alFondoIa, int alFondo)
    {
        var clave = veredicto == "keep" ? "mul_quedate" : veredicto == "mulligan" ? "mul_mulligan" : "mul_arriesgada";
        var fondo = clave == "mul_mulligan" ? null
            : alFondo > 0 && alFondoIa is { Length: > 0 } ? Textos.T("mul_bajo_biblioteca", string.Join(", ", alFondoIa))
            : ValorDeFila(deLasCuentas, "mul_l_fondo");
        return LineasDeMano(Textos.T(clave), fondo, ValorDeFila(deLasCuentas, "mul_l_mano") ?? "", razon, ValorDeFila(deLasCuentas, "mul_l_cuentas"));
    }

    private static async Task MulliganConIa(HttpClient http, int[] cartas, int tierras, int mulligans, int alFondo, string deLasCuentas, int esta, bool? empiezo)
    {
        string? conIa = null;
        try
        {
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(ESPERA_IA_MANO));
            var mazo = Contexto.CartasMazo;
            var (p, objetivo, segunda) = Probabilidades(cartas, tierras, mazo, empiezo);
            var r = await http.PostAsJsonAsync($"{PuertaDevice}/mulligan", new
            {
                idioma = Textos.Idioma,
                tono = tonoActual,
                formato = Contexto.Formato,
                mano = cartas,
                mazo = mazo.Select(c => new { grp = c.Grp, n = c.N }),
                // Para el plan del mazo (desde el 1.21.0).
                nombreMazo = Contexto.Mazo,
                // Brawl (1.25.0): el comandante, que no está en la mano pero siempre se puede lanzar.
                comandantes = Contexto.ComandantesAlRepartir.Select(c => new { grp = c.Grp, enZona = c.EnZona, lanzado = c.Lanzado }),
                mulligans,
                tierras,
                probabilidad = Math.Round(p * 100),
                objetivo,
                // 1.26.3: quién empieza (null si no se sabe) y, con 1 tierra, la segunda en el turno 2.
                empiezo,
                segunda = segunda is { } s ? Math.Round(s * 100) : (double?)null,
            }, JsonOpciones, tope.Token);
            var d = r.IsSuccessStatusCode ? await r.Content.ReadFromJsonAsync<RespuestaMulligan>(JsonOpciones, tope.Token) : null;
            // El veredicto y la razón de la IA, y lo que manda al fondo; lo demás, de las cuentas (ver ManoConIa).
            if (d?.Veredicto is { } v && d.Razon is { Length: > 0 } razon) conIa = ManoConIa(deLasCuentas, v, razon, d.AlFondo, alFondo);
        }
        catch { /* sin IA (o tarda demasiado): el de las cuentas */ }
        // Si mientras pensaba ha llegado otra mano o ya ha empezado la partida, ya no sirve.
        if (esta != Volatile.Read(ref manoEnCurso)) return;
        MostrarMano(conIa ?? deLasCuentas);
    }

    /// <summary>
    /// EL CONSEJO EN UNAS LÍNEAS: quedártela, arriesgada o mulligan; con
    /// cuántas tierras y jugadas baratas; la probabilidad de llegar a 3 tierras
    /// en el turno 3 (o a 4 en el 4, si ya tienes 3) empezando tú; y, si hay
    /// historial suficiente, cómo te ha ido con manos así en este mazo.
    ///
    /// Las reglas son las de siempre en Construido de 60: con 0 o 6–7 tierras,
    /// mulligan; con 1, mulligan salvo robando primero con tres jugadas baratas
    /// o más, que es arriesgada (la IA, si contesta, lo mira carta a carta); con
    /// 2, sólo si hay con qué jugar pronto y la tercera llega a tiempo la mitad
    /// de las veces; 3–4, quedártela; 5, floja. Con 5 cartas o menos casi todo
    /// se queda: otra más es peor.
    /// </summary>
    internal static string TextoMulligan(int[] cartas, int tierras, int mulligans, (int Grp, int N)[] mazo, string? nombreMazo, bool? empiezo = null)
    {
        var datos = cartasDelMazoActual.GroupBy(c => c.Grp).ToDictionary(g => g.Key, g => g.First());
        var baratas = cartas.Count(g => datos.TryGetValue(g, out var d) && !d.Tierra && d.Cmc <= 2);
        var conservas = 7 - mulligans;

        var (p, objetivo, segunda) = Probabilidades(cartas, tierras, mazo, empiezo);
        // Con las que también valen de tierra (con demasiadas tierras, ésas se juegan por la otra cara y no sobran).
        var deDobleUso = CartasLocales.ValenDeTierra(cartas);
        var dobles = cartas.Count(deDobleUso.Contains);
        var conDobles = tierras >= 4 ? tierras : Math.Min(4, tierras + dobles);

        var veredicto = conservas <= 5 ? (conDobles is >= 1 and <= 5 ? "mul_quedate" : "mul_arriesgada")
            : conDobles == 0 || conDobles >= 6 ? "mul_mulligan"
            : conDobles == 1 ? (empiezo == false && baratas >= 3 ? "mul_arriesgada" : "mul_mulligan")
            : conDobles == 2 ? (baratas >= 2 && p >= 0.5 ? "mul_quedate" : "mul_arriesgada")
            : conDobles == 5 ? (conservas <= 6 ? "mul_quedate" : "mul_arriesgada")
            : "mul_quedate";

        var fondo = mulligans > 0 && veredicto != "mul_mulligan" ? FondoPorCuentas(cartas, tierras, mulligans, datos) : null;
        var lineas = new List<string>();
        // La probabilidad, sólo si dice algo: con 4 tierras o más ya está hecha.
        if (tierras + dobles < objetivo) lineas.Add(Textos.T(empiezo == false ? "mul_prob_robando" : "mul_prob", Math.Round(p * 100), objetivo));
        if (segunda is { } s2) lineas.Add(Textos.T("mul_segunda", Math.Round(s2 * 100)));
        // Tu historial con manos así (mismo mazo, mismas tierras, mismos mulligans), si hay bastante.
        if (nombreMazo is { Length: > 0 })
        {
            var parecidas = LeerManos().Where(m => m.Mazo == nombreMazo && m.Tierras == tierras && m.Mulligans == mulligans).ToList();
            if (parecidas.Count >= 3)
            {
                var g = parecidas.Count(m => m.Gane);
                lineas.Add(Textos.T("mul_historial", tierras, g, parecidas.Count - g, Math.Round(100.0 * g / parecidas.Count)));
            }
        }
        // En filas, siempre en el mismo orden (ver LineasDeMano).
        return LineasDeMano(Textos.T(veredicto), fondo, Textos.T("mul_resumen", dobles > 0 ? Textos.T("mul_con_dobles", tierras, dobles) : tierras.ToString(), baratas), null, string.Join(" ", lineas));
    }

    /// <summary>Taller: «--probar-mano grp,grp,…[ mulligans]» escribe el consejo de esa mano, sin ventanas ni IA, con un mazo de 100 de relleno con 36 islas.</summary>
    private static int ProbarMano(string[] a)
    {
        var mano = (a.ElementAtOrDefault(0) ?? "").Split(',').Select(x => int.TryParse(x, out var g) ? g : 0).Where(g => g > 0).ToArray();
        int.TryParse(a.ElementAtOrDefault(1), out var mulligans);
        const int isla = 91303, relleno = 97663;
        var datos = CartasLocales.De([.. mano, isla, relleno]);
        (int Grp, int N)[] mazo = [.. mano.Where(g => g != isla && g != relleno).Distinct().Select(g => (g, 1)), (isla, 36)];
        mazo = [.. mazo, (relleno, 100 - mazo.Sum(c => c.N))];
        cartasDelMazoActual = [.. mazo.Where(c => datos.ContainsKey(c.Grp)).Select(c => new Columna.CartaMazo(c.Grp, c.N, datos[c.Grp].Nombre, datos[c.Grp].Coste, datos[c.Grp].Cmc, datos[c.Grp].Tierra, null))];
        var cuentas = TextoMulligan(mano, mano.Count(g => datos.TryGetValue(g, out var d) && d.Tierra), mulligans, mazo, null, true);
        Console.WriteLine(cuentas);
        Console.WriteLine("-- con lo que diria la IA:");
        Console.WriteLine(ManoConIa(cuentas, "keep", "(reason)", mulligans > 0 ? [datos[mano[^1]].Nombre] : null, mulligans));
        return 0;
    }

    /// <summary>
    /// QUÉ PONER DEBAJO TRAS UN MULLIGAN, sin IA (el usuario, 2026-10-03: «que
    /// te aconseje qué carta poner debajo»): con cuatro tierras o más, sobran
    /// tierras; si no, lo más caro, que es lo que tarda en jugarse. Con nombres
    /// si se conocen las cartas; si no, cuántas.
    /// </summary>
    private static string FondoPorCuentas(int[] cartas, int tierras, int mulligans, Dictionary<int, Columna.CartaMazo> datos)
    {
        if (datos.Count == 0) return Textos.T("mul_al_fondo", mulligans);
        var restantes = cartas.Where(g => datos.ContainsKey(g)).Select(g => datos[g]).ToList();
        var elegidas = new List<string>();
        // Las que también valen de tierra, las últimas en devolverse mientras falten tierras.
        var valen = CartasLocales.ValenDeTierra(cartas);
        for (var i = 0; i < mulligans && restantes.Count > 0; i++)
        {
            var quedanTierras = restantes.Count(c => c.Tierra);
            var c = quedanTierras >= 4 ? restantes.First(x => x.Tierra) : restantes.Where(x => !x.Tierra).OrderBy(x => quedanTierras < 4 && valen.Contains(x.Grp)).ThenByDescending(x => x.Cmc).FirstOrDefault() ?? restantes[0];
            elegidas.Add(c.Nombre);
            restantes.Remove(c);
        }
        // Los nombres y adónde van: en su fila, «DEVUELVE».
        return elegidas.Count > 0 ? Textos.T("mul_bajo_biblioteca", string.Join(", ", elegidas)) : Textos.T("mul_al_fondo", mulligans);
    }

    /// <summary>Quita de un texto de las cuentas la frase de qué poner debajo (cuando la IA ya lo ha dicho).</summary>
    private static string QuitarFondo(string texto)
    {
        var frase = Textos.T("mul_fondo_cuales", "\u0001");
        var inicio = frase.Split('\u0001')[0];
        var i = texto.IndexOf(inicio, StringComparison.Ordinal);
        if (i < 0) return texto;
        var fin = texto.IndexOf(". ", i, StringComparison.Ordinal);
        return (texto[..i] + (fin < 0 ? "" : texto[(fin + 2)..])).Trim();
    }

    /// <summary>Probabilidad de sacar al menos <paramref name="k"/> éxitos en <paramref name="n"/> robos (hipergeométrica).</summary>
    private static double AlMenos(int k, int n, int exitos, int total)
    {
        if (k <= 0) return 1;
        if (n <= 0 || total <= 0) return 0;
        static double C(int a, int b)
        {
            if (b < 0 || b > a) return 0;
            double r = 1;
            for (var i = 1; i <= b; i++) r = r * (a - b + i) / i;
            return r;
        }
        var p = 0.0;
        for (var x = k; x <= Math.Min(n, exitos); x++) p += C(exitos, x) * C(total - exitos, n - x) / C(total, n);
        return Math.Clamp(p, 0, 1);
    }

    /// <summary>
    /// LAS CARTAS DEL MAZO DE AHORA, PARA EL DESPLEGABLE «MEJORAR» de la
    /// columna (pedido el 2026-10-03). El registro da los números de Arena y
    /// cuántas; la web, de una vez, el nombre, el coste y la ilustración
    /// (/api/mtga-device/cartas), que se baja a disco como las demás imágenes.
    /// Sólo cuando cambia el mazo: Contexto avisa con cada carta que señalas.
    /// </summary>
    private static async Task CargarCartasMazo(HttpClient http)
    {
        // Sin mazo de Arena todavía, las del recordado: sólo para el desplegable,
        // nunca para el rastreador ni el consejo (ver MazoRecordado).
        var recordado = Contexto.Mazo is null && mazoRecordado is not null;
        var cartas = recordado ? mazoRecordado!.Cartas.Select(c => (c.Grp, c.N)).ToArray() : Contexto.CartasMazo;
        var firma = string.Join(",", cartas.Select(c => $"{c.Grp}x{c.N}"));
        if (firma == firmaCartasMazo) return;
        firmaCartasMazo = firma;
        if (cartas.Length == 0) { Columna.CartasDelMazo([]); return; }
        try
        {
            var r = await http.GetAsync($"{PuertaDevice}/cartas?ids={string.Join(",", cartas.Select(c => c.Grp))}");
            if (!r.IsSuccessStatusCode) { firmaCartasMazo = ""; return; }
            var d = await r.Content.ReadFromJsonAsync<RespuestaCartasMazo>(JsonOpciones);
            var cuantas = cartas.ToDictionary(c => c.Grp, c => c.N);
            var lista = new List<Columna.CartaMazo>();
            foreach (var c in d?.Cartas ?? [])
            {
                if (c.Nombre is not { Length: > 0 } nombre || !cuantas.TryGetValue(c.Arena, out var n)) continue;
                lista.Add(new Columna.CartaMazo(c.Arena, n, nombre, c.Coste ?? "", c.Cmc, c.Tierra, await BajarImagen(c.Arte), CartaEntera(c.Arte)));
            }
            // Si mientras bajaba se cambió de mazo, esto ya no es lo de ahora.
            if (firma == firmaCartasMazo)
            {
                Columna.CartasDelMazo(lista);
                if (!recordado)
                {
                    cartasDelMazoActual = lista;
                    ActualizarRastreador();
                }
            }
        }
        catch { firmaCartasMazo = ""; }
    }

    /// <summary>
    /// «INSTRUCCIONES DEL ENTRENADOR»: lo que el jugador le pide a su
    /// entrenador, guardado en su cuenta (ver EditorInstrucciones.cs y, en la
    /// web, lib/instruccionesEntrenador.ts). Se lee lo de ahora, se edita y, si
    /// cambió, se guarda; el aviso dice cómo fue. Con la web caída, o una web
    /// anterior a esta ruta, sólo el aviso: no se abre un editor vacío que luego
    /// no podría guardar.
    /// </summary>
    private static async Task EditarInstrucciones(HttpClient http)
    {
        RespuestaInstrucciones? actual;
        Columna.EnCurso("entrenador");
        try { actual = await http.GetFromJsonAsync<RespuestaInstrucciones>($"{PuertaDevice}/entrenador", JsonOpciones); }
        catch { actual = null; }
        finally { Columna.EnCurso(null); }
        if (actual is null)
        {
            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("instr_fallo"), 10);
            return;
        }
        var antes = (actual.Texto ?? "").Trim();
        var nuevo = await EditorInstrucciones.Editar(antes, actual.Tope is > 0 ? actual.Tope.Value : 500);
        if (nuevo is null || nuevo.Trim() == antes) return;
        bool ok;
        Columna.EnCurso("entrenador");
        try
        {
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/entrenador", new { texto = nuevo }, JsonOpciones);
            ok = r.IsSuccessStatusCode;
        }
        catch { ok = false; }
        finally { Columna.EnCurso(null); }
        AvisoInstrucciones(ok, nuevo.Trim().Length == 0);
    }

    /// <summary>
    /// ¿TOCA PREGUNTAR QUÉ LE PARECE EL PROGRAMA? (el usuario, 2026-10-24: «de
    /// vez en cuando preguntar qué le parece… algo que sea divertido y que no
    /// moleste»). Sólo a quien ya lo ha usado algo: tres días desde que lo
    /// instaló o cinco partidas. Como mucho una vez al mes. Y nunca más si ya
    /// contestó o si se le preguntó dos veces sin respuesta: a la tercera es
    /// pesadez. El botón de «Programa» no cuenta: ése lo pide uno mismo.
    /// </summary>
    private static bool TocaPreguntarOpinion()
    {
        if (opinionRespondida || opinionVeces >= 2) return false;
        var dias = primerUso is { } p ? (DateTime.UtcNow - p).TotalDays : 0;
        if (dias < 3 && partidasVistas < 5) return false;
        return opinionPreguntada is not { } u || (DateTime.UtcNow - u).TotalDays >= 30;
    }

    /// <summary>
    /// «¿QUÉ RAREZA LE DAS AL PROGRAMA?», en la voz de su entrenador y en su
    /// zona, con las cinco gemas debajo (de bulk a mítica, ver
    /// Superposicion.Opciones): un clic y ya. Debajo, «Escribir algo (opcional)»
    /// para quien quiera contar más. Con su propia ranura: no se lleva el consejo
    /// ni el plan del mazo que haya a la vista. Desde el botón, además, el correo.
    /// </summary>
    private static void PreguntarOpinion(HttpClient http, string origen)
    {
        if (origen != "boton")
        {
            opinionPreguntada = DateTime.UtcNow;
            opinionVeces++;
            GuardarAjustes();
        }
        var rarezas = Enumerable.Range(1, 5).Select(n => Textos.T("rareza_" + n)).ToArray();
        var texto = Textos.T("opinion_pregunta_" + tonoActual) + (origen == "boton" ? "\n" + Textos.T("opinion_correo") : "");
        Superposicion.MostrarSinEsperar(Textos.T("opinion_titulo"), texto, 30, importante: true, avatar: FiguraEntrenador(), ranura: "opinion",
            opciones: new Superposicion.Opciones(rarezas,
                n => _ = Task.Run(() => EnviarNota(http, n, origen)),
                Textos.T("opinion_escribir"),
                () => _ = Task.Run(() => EscribirOpinion(http, null, origen))));
    }

    internal sealed record RespuestaOpinion([property: JsonPropertyName("id")] long? Id);

    /// <summary>Lo que se manda a /api/mtga-device/opinion: la nota, el texto o los dos, y de dónde viene.</summary>
    private static async Task<long?> MandarOpinion(HttpClient http, int? rareza, string? texto, long? id, string origen)
    {
        try
        {
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/opinion", new { id, rareza, texto, origen, idioma = Textos.Idioma, tono = tonoActual }, JsonOpciones);
            return r.IsSuccessStatusCode ? (await r.Content.ReadFromJsonAsync<RespuestaOpinion>(JsonOpciones))?.Id ?? 0 : null;
        }
        catch { return null; }
    }

    /// <summary>Una gema pulsada: se manda, y el entrenador contesta según la rareza, con la puerta abierta a escribir.</summary>
    private static async Task EnviarNota(HttpClient http, int rareza, string origen)
    {
        opinionRespondida = true;
        GuardarAjustes();
        var id = await MandarOpinion(http, rareza, null, null, origen);
        if (id is null) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("opinion_fallo"), 10); return; }
        Superposicion.MostrarSinEsperar(Textos.T("rareza_" + rareza), Textos.T("opinion_respuesta_" + rareza), 20, importante: true, avatar: FiguraEntrenador(), ranura: "opinion",
            opciones: new Superposicion.Opciones(Enlace: Textos.T("opinion_escribir"), AlEnlace: () => _ = Task.Run(() => EscribirOpinion(http, id > 0 ? id : null, origen))));
    }

    /// <summary>«Escribir algo»: la ventanita de texto (la de las instrucciones, con sus textos), y se manda sobre la nota si la hay.</summary>
    private static async Task EscribirOpinion(HttpClient http, long? id, string origen)
    {
        var texto = await EditorInstrucciones.Editar("", 1000, Textos.T("opinion_editor_titulo"), Textos.T("opinion_editor_explicacion"), Textos.T("opinion_enviar"));
        if (string.IsNullOrWhiteSpace(texto)) return;
        opinionRespondida = true;
        GuardarAjustes();
        var ok = await MandarOpinion(http, null, texto, id, origen) is not null;
        if (ok) Superposicion.MostrarSinEsperar(Textos.T("opinion_titulo"), Textos.T("opinion_gracias"), 12, importante: true, avatar: FiguraEntrenador(), ranura: "opinion");
        else Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("opinion_fallo"), 10);
    }

    /// <summary>
    /// EL SALUDO DEL ENTRENADOR AL ABRIR ARENA (el usuario, 2026-10-19: «el coach
    /// que salga nada más empezar a la derecha y que diga hola y una frase
    /// divertida para cada uno de los tipos de personajes»; y «que pueda decir
    /// dame instrucciones de cómo quieres que juegue, y pones unos pocos
    /// ejemplos»). Su frase según quién sea, lo que puedes pedirle y el bocadillo
    /// para hacerlo. Una vez cada vez que se abre Arena, cuando ya ha cargado, y
    /// nunca en mitad de una partida: entonces se calla. Sin su figura (no ha
    /// bajado) tampoco: el texto habla de su bocadillo.
    /// </summary>
    private static async Task Saludar()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30));
            if (!LectorArena.ArenaAbierto() || Contexto.EnPartida || FiguraEntrenador() is null) return;
            MostrarSaludo();
        }
        catch { /* un saludo que no sale no estropea nada */ }
    }

    private static void MostrarSaludo() =>
        Superposicion.MostrarSinEsperar(Textos.T("saludo_titulo_" + tonoActual),
            Textos.T("saludo_" + tonoActual) + "\n" + Textos.T("saludo_pideme"), 25, importante: true, avatar: FiguraEntrenador());

    /// <summary>
    /// Guardadas o borradas, lo dice el entrenador, en su zona y con su figura
    /// (el usuario, 2026-10-19: «¿los mensajes no deberían ir en la zona de los
    /// comentarios del coach?»). Un fallo de red es cosa del programa: aviso normal.
    /// </summary>
    private static void AvisoInstrucciones(bool ok, bool borradas)
    {
        if (!ok) Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("instr_fallo"), 10);
        else Superposicion.MostrarSinEsperar(Textos.T("col_entrenador"), Textos.T(borradas ? "instr_borradas" : "instr_guardadas"),
            12, importante: true, avatar: FiguraEntrenador());
    }

    private static async Task PanelEstadisticas(HttpClient http)
    {
        try
        {
            if (partidaPorSubir) await SubirTrasPartida(LogArena.Leer(LogArena.FicherosPorDefecto(LogArena.Carpeta())).Fragmentos);
            var tz = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;
            // Por POST desde la 1.26.0: con las listas de los mazos vistos, para su curva (ver ListasParaStats).
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/estadisticas", new { idioma = Textos.Idioma, tz, mazo = Contexto.Mazo ?? "", listas = ListasParaStats() }, JsonOpciones);
            if (!r.IsSuccessStatusCode) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("est_fallo")); return; }
            var d = await r.Content.ReadFromJsonAsync<RespuestaEstadisticas>(JsonOpciones);
            if (d is null) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("est_fallo")); return; }
            PanelCartas.AlAbrir = AbrirDelPanel;
            await EnsenarEstadisticas(d);
        }
        catch { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("est_fallo")); }
    }

    private static DateTime Local(string? iso) =>
        DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var f)
            ? f.ToLocalTime() : DateTime.MinValue;

    /// <summary>Monta Stats con lo que devuelve /estadisticas: baja las insignias de rango y pasa todo al panel.</summary>
    private static async Task EnsenarEstadisticas(RespuestaEstadisticas d)
    {
        var total = d.Total ?? new MarcadorEst(0, 0);
        if (total.Ganadas + total.Perdidas == 0)
        {
            PanelCartas.MostrarTexto(Textos.T("est_titulo"), [new PanelCartas.SeccionTexto(Textos.T("est_titulo"), [Textos.T("est_vacio")], false)], Textos.T("est_vacio"));
            return;
        }
        // Las insignias, a disco (las pinta GDI+ desde fichero).
        var iconos = new Dictionary<string, string>();
        foreach (var (clave, url) in d.Iconos ?? new Dictionary<string, string>())
            if (await BajarImagen(url) is { } fichero) iconos[clave] = fichero;
        var partidas = (d.Partidas ?? []).Select(q => new PanelCartas.PartidaEst(Local(q.Cuando), q.Gane, q.Mazo, q.Modo))
            .Where(q => q.Cuando != DateTime.MinValue).ToArray();
        var escalera = (d.EscaleraCompleta ?? []).Select(q => new PanelCartas.PeldanoEst(q.Antes, q.Pos, q.Clase ?? "Bronze", q.Nivel, q.Gane, Local(q.Cuando), q.Mazo, q.Subio, q.Puesto, q.Modo)).ToArray();
        var modos = (d.Modos ?? []).Where(m => m.Id is { Length: > 0 }).Select(m => new PanelCartas.ModoEst(m.Id!, m.Nombre ?? m.Id!, m.Ganadas, m.Perdidas)).ToArray();
        var mazos = (d.MazosAnalisis ?? []).Where(m => m.Nombre is { Length: > 0 }).Select(m => new PanelCartas.MazoEst(
            m.Nombre!, m.Ganadas, m.Perdidas, m.Actual,
            m.Analisis is { } a ? new PanelCartas.AnalisisMazo(a.Tierras, a.Medio, a.Mano?.Buenas ?? 0, a.LandDrops?.FirstOrDefault(l => l.Turno == 3)?.P ?? 0,
                (a.Curva ?? []).Select(c => new PanelCartas.ColumnaCurva(c.Cmc, c.Total,
                    (c.Tipos ?? []).Select(t => new PanelCartas.SegmentoCurva(t.Tipo ?? "other", t.N,
                        (t.Cartas ?? []).Select(x => $"{x.N}× {x.Nombre}").ToArray())).ToArray())).ToArray())
            : null)).ToArray();
        var e = new PanelCartas.Estadisticas(total.Ganadas, total.Perdidas, partidas, mazos, d.Rango?.Clase, d.Rango?.Nivel, escalera, iconos, d.MazoArena ?? Contexto.Mazo, d.Rango?.Puesto, modos);
        // Lo que se copia: el resumen en unas líneas.
        var jugadas = total.Ganadas + total.Perdidas;
        var plano = new List<string> { $"{Textos.T("est_total")}: {total.Ganadas}–{total.Perdidas} ({Math.Round(100.0 * total.Ganadas / jugadas)}%)" };
        if (e.Clase is { } clase) plano.Add($"{Textos.T("est_rango")}: {Textos.T("clase_" + clase.ToLowerInvariant())}{(clase != "Mythic" && e.Nivel is { } nv ? " " + nv : "")}{(clase == "Mythic" && e.Puesto is { } pu ? " " + Textos.T("est_puesto", pu) : "")}");
        foreach (var m in e.Mazos) plano.Add($"• {m.Nombre}: {m.Ganadas}–{m.Perdidas}");
        if (modos.Length > 1) foreach (var m in modos) plano.Add($"• {m.Nombre}: {m.Ganadas}–{m.Perdidas}");
        PanelCartas.MostrarTexto(Textos.T("est_titulo"), [], string.Join("\r\n", plano), conEstadisticas: e);
    }

    /// <summary>
    /// LA PARTIDA RECIÉN ACABADA, A LA WEB EN SEGUIDA. El residente sube el
    /// registro como mucho cada diez minutos; tras una partida no espera, para
    /// que el marcador de Stats (y el de la web) la cuente ya. `huellaSubida`
    /// le dice al bucle del residente que eso ya está subido.
    /// </summary>
    private static async Task<bool> SubirTrasPartida(string? fragmentos)
    {
        if (!partidaPorSubir || fragmentos is null) return false;
        await subiendoPartida.WaitAsync();
        try
        {
            if (!partidaPorSubir) return false;
            var ok = subirSinAviso is { } subir && await subir(fragmentos);
            if (ok) { partidaPorSubir = false; huellaSubida = Huella(fragmentos); }
            return ok;
        }
        catch { return false; }
        finally { subiendoPartida.Release(); }
    }
    private static volatile bool partidaPorSubir;
    /// <summary>La subida del residente (su función local, con su turno), sin aviso. Null fuera del residente.</summary>
    private static Func<string, Task<bool>>? subirSinAviso;
    private static string? huellaSubida;
    private static readonly SemaphoreSlim subiendoPartida = new(1, 1);

    private static async Task<bool> PanelResumen(HttpClient http)
    {
        var partida = partidaPendiente;
        if (partida is null) return false;
        if (!ReferenceEquals(partidaDeResumenes, partida)) { resumenesListos.Clear(); partidaDeResumenes = partida; }
        if (resumenesListos.TryGetValue(tonoActual, out var ya)) { await EnsenarResumen(ya); return true; }
        try
        {
            var envio = new PartidaEnvio(partida.Manos.Select(m => new ManoEnvio(m.Cartas, m.Aceptada)).ToArray(), partida.Formato, partida.Mazo, partida.Gane, partida.Razon,
                partida.Turnos.Select(t => new TurnoEnvio(t.N, t.Activo, t.VidaYo, t.VidaRival, [.. t.JugadasYo], [.. t.JugadasRival], t.DanoAYo, t.DanoARival, [.. t.ManoYo])).ToArray());
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/resumen", new { idioma = Textos.Idioma, tono = tonoActual, partida = envio }, JsonOpciones);
            if (!r.IsSuccessStatusCode) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_resumen_fallo")); return true; }
            var d = await r.Content.ReadFromJsonAsync<RespuestaResumen>(JsonOpciones);
            if (d is null || (d.Texto is not { Length: > 0 } && d.Secciones is not { Length: > 0 })) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_resumen_fallo")); return true; }
            resumenesListos[tonoActual] = d;
            await EnsenarResumen(d);
            return true;
        }
        catch
        {
            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_resumen_fallo"));
            return true;
        }
    }

    /// <summary>
    /// LAS AMENAZAS DEL RIVAL. Cada vez que cambia su mesa (Contexto.MesaRival),
    /// tras dos segundos de calma se pregunta a la web qué combos tiene ya
    /// montados y a cuáles le falta una carta. Los nuevos se AVISAN una vez
    /// encima del juego y se quedan como filas en la columna, que abren un
    /// panel con las piezas. Pedido del usuario el 2026-09-25: «detectar
    /// combinaciones que hacen combos del contrincante y que avise».
    /// </summary>
    private static readonly List<(AmenazaPuente Combo, bool Lista)> Amenazas = new();
    private static readonly HashSet<string> Avisadas = new();
    /// <summary>Las sinergias entre lo que el rival ha enseñado, y las reglas de las que ya se avisó.</summary>
    private static readonly List<SinergiaRivalPuente> SinergiasRival = new();
    private static readonly HashSet<string> AvisadasSinergias = new();

    /// <summary>El nombre de una regla de sinergia en el idioma del programa («cementerio» → «Graveyard»).</summary>
    private static string NombreRegla(string? regla)
    {
        var t = Textos.T("regla_" + (regla ?? ""));
        return t.StartsWith("regla_", StringComparison.Ordinal) ? regla ?? "" : t;
    }
    private static CancellationTokenSource? esperaAmenazas;
    private static string mesaRevisada = "";

    private static void VigilarAmenazas(HttpClient? http, Action alCambiar)
    {
        // Versión autónoma: en eventos competitivos no se avisa de nada, como con los consejos.
        if (autonomo && EventoCompetitivo(Contexto.Evento)) return;
        var mesa = string.Join(",", Contexto.MesaRival);
        var vistas = string.Join(",", Contexto.VistasRival);
        var clave = mesa + "|" + vistas;
        if (clave == mesaRevisada) return;
        if (!Contexto.EnPartida || (Contexto.MesaRival.Length == 0 && Contexto.VistasRival.Length < 2))
        {
            // Partida acabada o nada visto: se olvida todo para la siguiente. Y
            // la consulta que hubiera en marcha, fuera: si no, sus dos segundos
            // de espera y la respuesta de la web caían después del final y su
            // aviso salía con la partida ya acabada, cuando nadie lo iba a cerrar
            // (el usuario, 2026-10-11, con un combo encima de la pantalla de inicio).
            esperaAmenazas?.Cancel();
            mesaRevisada = clave;
            lock (Amenazas) { Amenazas.Clear(); Avisadas.Clear(); SinergiasRival.Clear(); AvisadasSinergias.Clear(); }
            OlvidarCombosAvisados("combo:");
            alCambiar();
            return;
        }
        esperaAmenazas?.Cancel();
        var cts = esperaAmenazas = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2000, cts.Token);
                mesaRevisada = clave;
                // Un combo suyo al que ya le falta una pieza que tenía en mesa: su aviso se despide (ver combosAvisados).
                var rotosSuyos = DespedirCombosRotos("combo:", Contexto.MesaRival);
                if (rotosSuyos.Count > 0) lock (Amenazas) foreach (var (id, lista) in rotosSuyos) Avisadas.Remove(lista ? id : id + ":casi");
                // Versión autónoma: las sinergias, del texto de las cartas; los combos, de Commander Spellbook (AmenazasLocales.cs).
                var r = autonomo
                    ? await AmenazasDelRivalLocales(cts.Token)
                    : await http!.GetFromJsonAsync<RespuestaAmenazas>(
                        $"{PuertaDevice}/amenazas?ids={Uri.EscapeDataString(mesa)}&vistas={Uri.EscapeDataString(vistas)}&idioma={Textos.Idioma}{Juego()}", JsonOpciones, cts.Token);
                // Si la partida acabó mientras se preguntaba, ya no se avisa de nada.
                if (!Contexto.EnPartida || cts.IsCancellationRequested) return;
                var nuevas = new List<(AmenazaPuente, bool)>();
                foreach (var c in r?.Listos ?? []) nuevas.Add((c, true));
                foreach (var c in (r?.Casi ?? []).Take(2)) nuevas.Add((c, false));
                (AmenazaPuente Combo, bool Lista)? avisar = null;
                lock (Amenazas)
                {
                    Amenazas.Clear();
                    Amenazas.AddRange(nuevas.Take(3));
                    foreach (var n in nuevas)
                        if (n.Item1.Id is { } id)
                        {
                            // Listo y «a una carta» se apuntan por separado: el que se completa vuelve a avisar,
                            // y el que estaba listo y pierde una pieza no avisa de que ahora le falta una.
                            var nuevo = Avisadas.Add(n.Item2 ? id : id + ":casi");
                            if (n.Item2) Avisadas.Add(id + ":casi");
                            if (nuevo && avisar is null) avisar = n;
                        }
                }
                if (avisar is { } a)
                {
                    // Con las cartas del combo en miniatura, las de la mesa primero.
                    var piezasCombo = (a.Combo.Piezas ?? []).OrderByDescending(p => p.EnMesa).ToArray();
                    var minis = await Task.WhenAll(piezasCombo.Take(4).Select(p => BajarImagen(p.Imagen)));
                    if (!Contexto.EnPartida || cts.IsCancellationRequested) return;
                    // En filas, como los consejos: qué pasa en el título, y debajo las cartas, la que falta y lo que hace.
                    var tituloCombo = Textos.T(a.Lista ? "aviso_t_combo_rival" : "aviso_t_combo_rival_casi");
                    var texto = FilasDeCombo(piezasCombo, a.Combo.Resultado, a.Lista);
                    var imagenes = minis.Where(f => f is not null).Select(f => f!).ToArray();
                    // Su propia ranura: así se puede completar sin tocar a los demás avisos.
                    var ranura = "combo:" + (a.Combo.Id ?? "");
                    // Debajo, QUÉ HACE el combo en una frase (la web la resume de
                    // Commander Spellbook; el usuario, 2026-10-10).
                    // Con el contorno rojo: es del rival (los tuyos, en verde; ver VigilarMisCombos).
                    void Avisar(string? resumen) => Superposicion.MostrarSinEsperar(tituloCombo,
                        texto + (resumen is { Length: > 0 } ? "\n" + FilaDeAviso("aviso_l_como", resumen) : ""), 8, imagenes, fijo: true, ranura: ranura,
                        opciones: new Superposicion.Opciones(Borde: Superposicion.BORDE_RIVAL));
                    Avisar(a.Combo.Resumen);
                    ApuntarComboAvisado(ranura, a.Combo, a.Lista);
                    // EL AVISO NO ESPERA A LA FRASE (el usuario, 2026-10-10: «primero que
                    // avise rápido del combo y de mientras que se pida la explicación»). Si
                    // no venía, se pide aparte y se añade al aviso en cuanto llega, si
                    // sigue abierto. Si no llega nunca, no ha hecho esperar a nadie.
                    if (a.Combo.Resumen is not { Length: > 0 } && a.Combo.Id is { } idCombo)
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var rr = autonomo
                                    ? new RespuestaResumenCombo(await ResumenComboLocal(a.Combo, propio: false))
                                    : await http!.GetFromJsonAsync<RespuestaResumenCombo>(
                                        $"{PuertaDevice}/combo-resumen?id={Uri.EscapeDataString(idCombo)}&idioma={Textos.Idioma}", JsonOpciones);
                                if (rr?.Resumen is not { Length: > 0 } frase) return;
                                // También para su panel (PanelAmenaza), si lo abren después.
                                lock (Amenazas)
                                    for (var k = 0; k < Amenazas.Count; k++)
                                        if (Amenazas[k].Item1.Id == idCombo) Amenazas[k] = (Amenazas[k].Item1 with { Resumen = frase }, Amenazas[k].Item2);
                                if (Superposicion.RanuraAbierta(ranura)) Avisar(frase);
                            }
                            catch { /* sin frase: el aviso ya salió */ }
                        });
                }
                // Y LAS SINERGIAS entre lo que ha enseñado: una vez por regla.
                SinergiaRivalPuente? avisarSin = null;
                lock (Amenazas)
                {
                    SinergiasRival.Clear();
                    SinergiasRival.AddRange((r?.Sinergias ?? []).Where(g => g.Cartas is { Length: >= 2 }).Take(2));
                    foreach (var g in SinergiasRival)
                        if (g.Regla is { } regla && AvisadasSinergias.Add(regla) && avisarSin is null) avisarSin = g;
                }
                if (avisar is null && avisarSin is { } g2)
                {
                    var cartasSin = (g2.Cartas ?? []).OrderByDescending(c => c.EnMesa).Take(4).ToArray();
                    var minis = await Task.WhenAll(cartasSin.Select(c => BajarImagen(c.Imagen)));
                    if (!Contexto.EnPartida || cts.IsCancellationRequested) return;
                    var cartas = string.Join(" + ", cartasSin.Select(c => c.Nombre));
                    var tituloSin = Textos.T("aviso_t_sinergia_rival", NombreRegla(g2.Regla));
                    var textoSin = FilaDeAviso("aviso_l_cartas", cartas);
                    var imagenesSin = minis.Where(f => f is not null).Select(f => f!).ToArray();
                    var ranuraSin = "sinergia:" + (g2.Regla ?? "");
                    // Debajo, CÓMO SE ALIMENTAN sus cartas en una frase, como en los combos
                    // (el usuario, 2026-10-10: «no me ha salido el comentario de cómo
                    // funciona la sinergia»). Sin esperarla: si no venía, se pide aparte.
                    void AvisarSin(string? resumen) => Superposicion.MostrarSinEsperar(tituloSin,
                        textoSin + (resumen is { Length: > 0 } ? "\n" + FilaDeAviso("aviso_l_como", resumen) : ""), 8, imagenesSin, fijo: true, ranura: ranuraSin,
                        opciones: new Superposicion.Opciones(Borde: Superposicion.BORDE_RIVAL));
                    AvisarSin(g2.Resumen);
                    if (!autonomo && g2.Resumen is not { Length: > 0 } && g2.Regla is { } reglaSin && g2.Cartas is { Length: >= 2 } todas)
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                // Las mismas cartas que trajo el aviso (todas, no sólo las de la miniatura): es la clave de la frase.
                                var param = string.Join("|", todas.Select(c => $"{c.Nombre}~{c.Papel}"));
                                var rr = await http!.GetFromJsonAsync<RespuestaResumenCombo>(
                                    $"{PuertaDevice}/sinergia-resumen?regla={Uri.EscapeDataString(reglaSin)}&cartas={Uri.EscapeDataString(param)}&idioma={Textos.Idioma}", JsonOpciones);
                                if (rr?.Resumen is not { Length: > 0 } frase) return;
                                lock (Amenazas)
                                    for (var k = 0; k < SinergiasRival.Count; k++)
                                        if (SinergiasRival[k].Regla == reglaSin) SinergiasRival[k] = SinergiasRival[k] with { Resumen = frase };
                                if (Superposicion.RanuraAbierta(ranuraSin)) AvisarSin(frase);
                            }
                            catch { /* sin frase: el aviso ya salió */ }
                        });
                }
                alCambiar();
            }
            catch { /* cancelado o sin red: a la siguiente */ }
        });
    }

    /// <summary>
    /// TUS COMBOS (1.26.4; el usuario, 2026-10-29: «en el bridge te avisa de los
    /// combos del rival, pero estaría bien que también avisase de los míos… con
    /// imágenes de las cartas como cuando son del rival… verde si son míos y rojo
    /// si son del rival»). Como las amenazas del rival, con tus cartas en mesa,
    /// mano y zona de mando: un combo LISTO si las tienes todas, y A UNA CARTA si
    /// la que falta está en tu mazo (la web lo filtra con `mazo=`). Una vez por
    /// combo y partida; en eventos competitivos, nada, como el resto de consejos.
    /// </summary>
    private static readonly HashSet<string> AvisadosMios = new();

    /// <summary>
    /// COMBO DESHECHO (el usuario, 2027-01-01: «cuando un combo desaparece porque
    /// se ha muerto alguna carta, se puede quitar el combo con alguna animación»).
    /// Los avisos de combo son fijos: se quedaban en pantalla diciendo «combo en
    /// mesa» con la pieza ya en el cementerio. De cada aviso se apuntan las piezas
    /// que estaban a la vista; en cuanto falta una, el aviso se despide solo (ver
    /// Superposicion.Despedir) y el combo puede volver a avisarse si se rehace.
    /// Se mira con las cartas de ahora, sin preguntar a nadie: la lista de combos
    /// que vuelve de fuera viene recortada y no vale para saber si uno sigue.
    /// </summary>
    private static readonly Dictionary<string, (string Id, bool Lista, string[] Presentes)> combosAvisados = new();

    private static void ApuntarComboAvisado(string ranura, AmenazaPuente combo, bool lista)
    {
        var presentes = (combo.Piezas ?? []).Where(p => p.EnMesa && p.Nombre is { Length: > 0 }).Select(p => p.Nombre!).ToArray();
        lock (combosAvisados) combosAvisados[ranura] = (combo.Id ?? "", lista, presentes);
    }

    private static void OlvidarCombosAvisados(string prefijo)
    {
        lock (combosAvisados)
            foreach (var r in combosAvisados.Keys.Where(k => k.StartsWith(prefijo, StringComparison.Ordinal)).ToList()) combosAvisados.Remove(r);
    }

    /// <summary>Despide los avisos de combo (los de ese prefijo de ranura) a los que ya les falta una pieza que tenían, y dice cuáles eran.</summary>
    private static List<(string Id, bool Lista)> DespedirCombosRotos(string prefijo, int[] cartasAhora)
    {
        var rotos = new List<(string Id, bool Lista)>();
        try
        {
            KeyValuePair<string, (string Id, bool Lista, string[] Presentes)>[] suyos;
            lock (combosAvisados) suyos = combosAvisados.Where(c => c.Key.StartsWith(prefijo, StringComparison.Ordinal)).ToArray();
            if (suyos.Length == 0) return rotos;
            var tengo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in CartasLocales.De(cartasAhora.Distinct()).Values) { tengo.Add(d.Nombre); tengo.Add(d.Nombre.Split(" // ")[0]); }
            foreach (var (ranura, c) in suyos)
            {
                if (c.Presentes.All(n => tengo.Contains(n) || tengo.Contains(n.Split(" // ")[0]))) continue;
                lock (combosAvisados) combosAvisados.Remove(ranura);
                Superposicion.Despedir(ranura, Textos.T("aviso_t_combo_roto"));
                rotos.Add((c.Id, c.Lista));
            }
        }
        catch { /* sin despedida: el aviso se queda con su X */ }
        return rotos;
    }

    /// <summary>Tus combos deshechos: su aviso se despide y pueden volver a avisarse si se rehacen.</summary>
    private static void RevisarMisCombosRotos()
    {
        var rotos = DespedirCombosRotos("micombo:", Contexto.MisCartas);
        if (rotos.Count > 0) lock (AvisadosMios) foreach (var (id, lista) in rotos) AvisadosMios.Remove(lista ? id : id + ":casi");
    }
    private static CancellationTokenSource? esperaMios;
    private static string misCartasRevisadas = "";

    private static void VigilarMisCombos(HttpClient? http)
    {
        var mias = string.Join(",", Contexto.MisCartas);
        if (mias == misCartasRevisadas) return;
        if (!Contexto.EnPartida || Contexto.MisCartas.Length < 2 || EventoCompetitivo(Contexto.Evento))
        {
            esperaMios?.Cancel();
            misCartasRevisadas = mias;
            if (!Contexto.EnPartida) { lock (AvisadosMios) AvisadosMios.Clear(); OlvidarCombosAvisados("micombo:"); }
            else _ = Task.Run(RevisarMisCombosRotos);
            return;
        }
        esperaMios?.Cancel();
        var cts = esperaMios = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2000, cts.Token);
                misCartasRevisadas = mias;
                RevisarMisCombosRotos();
                var mazo = string.Join(",", Contexto.CartasMazo.Select(c => c.Grp).Take(120));
                var r = autonomo
                    ? await MisCombosLocales(cts.Token)
                    : await http!.GetFromJsonAsync<RespuestaAmenazas>(
                        $"{PuertaDevice}/amenazas?ids={Uri.EscapeDataString(mias)}&mazo={Uri.EscapeDataString(mazo)}&propio=1&idioma={Textos.Idioma}{Juego()}", JsonOpciones, cts.Token);
                if (!Contexto.EnPartida || cts.IsCancellationRequested) return;
                (AmenazaPuente Combo, bool Lista)? avisar = null;
                lock (AvisadosMios)
                {
                    foreach (var c in r?.Listos ?? []) if (avisar is null && c.Id is { } id && AvisadosMios.Add(id)) avisar = (c, true);
                    foreach (var c in (r?.Casi ?? []).Take(2)) if (avisar is null && c.Id is { } id && AvisadosMios.Add(id + ":casi")) avisar = (c, false);
                    // El que se avisa listo ya no avisará de que le falta una si pierde una pieza.
                    if (avisar is { Lista: true } listo && listo.Combo.Id is { } idListo) AvisadosMios.Add(idListo + ":casi");
                }
                if (avisar is not { } a) return;
                // Las que ya tienes primero, y la que falta al final.
                var piezasCombo = (a.Combo.Piezas ?? []).OrderByDescending(p => p.EnMesa).ToArray();
                var minis = await Task.WhenAll(piezasCombo.Take(4).Select(p => BajarImagen(p.Imagen)));
                if (!Contexto.EnPartida || cts.IsCancellationRequested) return;
                var tituloCombo = Textos.T(a.Lista ? "aviso_t_mi_combo" : "aviso_t_mi_combo_casi");
                var texto = FilasDeCombo(piezasCombo, a.Combo.Resultado, a.Lista, Textos.T("aviso_en_tu_mazo"));
                var imagenes = minis.Where(f => f is not null).Select(f => f!).ToArray();
                var ranura = "micombo:" + (a.Combo.Id ?? "");
                void Avisar(string? resumen) => Superposicion.MostrarSinEsperar(tituloCombo,
                    texto + (resumen is { Length: > 0 } ? "\n" + FilaDeAviso("aviso_l_como", resumen) : ""), 8, imagenes, fijo: true, ranura: ranura,
                    opciones: new Superposicion.Opciones(Borde: Superposicion.BORDE_MIO));
                Avisar(a.Combo.Resumen);
                ApuntarComboAvisado(ranura, a.Combo, a.Lista);
                // La frase de qué hace, si no venía: se pide aparte y se añade, como en las del rival.
                if (a.Combo.Resumen is not { Length: > 0 } && a.Combo.Id is { } idCombo)
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var rr = autonomo
                                ? new RespuestaResumenCombo(await ResumenComboLocal(a.Combo, propio: true))
                                : await http!.GetFromJsonAsync<RespuestaResumenCombo>(
                                    $"{PuertaDevice}/combo-resumen?id={Uri.EscapeDataString(idCombo)}&idioma={Textos.Idioma}", JsonOpciones);
                            if (rr?.Resumen is { Length: > 0 } frase && Superposicion.RanuraAbierta(ranura)) Avisar(frase);
                        }
                        catch { /* sin frase: el aviso ya salió */ }
                    });
            }
            catch { /* cancelado o sin red: a la siguiente */ }
        });
    }

    /// <summary>El panel de una amenaza: sus piezas, y en el rótulo qué hay en la mesa y qué le falta.</summary>
    private static async Task<bool> PanelAmenaza(int indice)
    {
        (AmenazaPuente Combo, bool Lista) a;
        lock (Amenazas) { if (indice < 0 || indice >= Amenazas.Count) return false; a = Amenazas[indice]; }
        var piezas = a.Combo.Piezas ?? [];
        var bajadas = await Task.WhenAll(piezas.Select(async p => (Pieza: p, Fichero: await BajarImagen(p.Imagen))));
        var cartas = bajadas.Where(b => b.Fichero is not null)
            .Select(b => new PanelCartas.Carta(b.Pieza.Nombre ?? "", b.Fichero!, b.Pieza.Ruta, b.Pieza.PrecioUsd)).ToArray();
        if (cartas.Length == 0) return false;
        var enMesa = string.Join(", ", piezas.Where(p => p.EnMesa).Select(p => p.Nombre));
        var faltan = string.Join(", ", piezas.Where(p => !p.EnMesa).Select(p => p.Nombre));
        var rotulo = (faltan.Length > 0
            ? Textos.T("panel_mesa_falta", a.Combo.Resultado ?? "", enMesa, faltan)
            : Textos.T("panel_mesa", a.Combo.Resultado ?? "", enMesa))
            + (a.Combo.Resumen is { Length: > 0 } rs ? " " + rs : "");
        PanelCartas.AlAbrir = AbrirDelPanel;
        PanelCartas.Mostrar(Textos.T(a.Lista ? "col_amenaza" : "col_amenaza_casi", a.Combo.Resultado ?? ""),
            [new PanelCartas.Seccion(rotulo, a.Combo.Url, cartas)]);
        return true;
    }

    /// <summary>
    /// EL PLAN DEL ENTRENADOR DE UN MAZO, en el panel de texto: el plan, qué
    /// cambió la última revisión, cuántas partidas lleva y el plan contra cada
    /// rival. Lo escribe la IA en inglés y así se enseña (es lo que lee el
    /// consejo). Se edita en la web: el enlace del final.
    /// </summary>
    private static async Task PanelPlanMazo(HttpClient http, string mazo)
    {
        var editar = new PanelCartas.Enlace(Textos.T("plan_editar"), $"/api/puente/mazo?nombre={Uri.EscapeDataString(mazo)}&idioma={Textos.Idioma}&ver=plan");
        PanelCartas.AlAbrir = AbrirDelPanel;
        RespuestaPlanMazo? r = null;
        try { r = await http.GetFromJsonAsync<RespuestaPlanMazo>($"{PuertaDevice}/plan?mazo={Uri.EscapeDataString(mazo)}", JsonOpciones); }
        catch { /* sin red: se dice abajo */ }
        if (r?.Plan is not { Length: > 0 } plan)
        {
            var nada = Textos.T(r is null ? "plan_sin_red" : "plan_ninguno");
            PanelCartas.MostrarTexto(Textos.T("plan_titulo", mazo), [new PanelCartas.SeccionTexto(Textos.T("plan_titulo", mazo), [nada], false)], nada, [editar]);
            return;
        }
        static string[] Lineas(string texto) => texto.Split('\n').Select(l => l.Trim().TrimStart('-', '•', ' ')).Where(l => l.Length > 0).ToArray();
        var secciones = new List<PanelCartas.SeccionTexto>
        {
            new(Textos.T(r.Origen == "usuario" ? "plan_tuyo" : "plan_de_ia", mazo), Lineas(plan), true),
        };
        if (r.Cambios is { Length: > 0 } cambios)
            secciones.Add(new(Textos.T("plan_cambios", r.RevisadoEn is { Length: >= 10 } f ? f[..10] : "—"), Lineas(cambios), true));
        if (r.Partidas is { Partidas: > 0 } p)
            secciones.Add(new(Textos.T("plan_partidas_titulo"), [Textos.T("plan_partidas", p.Partidas, p.Ganadas)], false));
        foreach (var e in (r.Enfrentamientos ?? []).Take(6))
            if (e.Rival is { Length: > 0 } rival && e.Plan is { Length: > 0 } pe)
                secciones.Add(new(Textos.T("plan_contra", rival), Lineas(pe), true));
        var plano = string.Join("\r\n\r\n", secciones.Select(s => s.Titulo + "\r\n" + string.Join("\r\n", s.Parrafos.Select(x => (s.Lista ? "- " : "") + x))));
        PanelCartas.MostrarTexto(Textos.T("plan_titulo", mazo), secciones, plano, [editar]);
    }

    /// <summary>El panel de una sinergia del rival: las cartas que dan y las que aprovechan, con lo que hay en mesa.</summary>
    private static async Task<bool> PanelSinergiaRival(int indice)
    {
        SinergiaRivalPuente g;
        lock (Amenazas) { if (indice < 0 || indice >= SinergiasRival.Count) return false; g = SinergiasRival[indice]; }
        var cartas = g.Cartas ?? [];
        var bajadas = await Task.WhenAll(cartas.Select(async c => (Carta: c, Fichero: await BajarImagen(c.Imagen))));
        var secciones = new List<PanelCartas.Seccion>();
        foreach (var papel in new[] { "da", "aprovecha" })
        {
            var suyas = bajadas.Where(b => b.Fichero is not null && b.Carta.Papel == papel)
                .Select(b => new PanelCartas.Carta((b.Carta.EnMesa ? "▲ " : "") + (b.Carta.Nombre ?? ""), b.Fichero!, b.Carta.Ruta, b.Carta.PrecioUsd)).ToArray();
            if (suyas.Length > 0) secciones.Add(new PanelCartas.Seccion(Textos.T(papel == "da" ? "panel_rival_dan" : "panel_rival_aprovechan", NombreRegla(g.Regla)), null, suyas));
        }
        if (secciones.Count == 0) return false;
        // Cómo se alimentan, si ya se sabe: en el rótulo de la primera sección.
        if (g.Resumen is { Length: > 0 } rs) secciones[0] = secciones[0] with { Rotulo = secciones[0].Rotulo + " " + rs };
        PanelCartas.AlAbrir = AbrirDelPanel;
        PanelCartas.Mostrar(Textos.T("col_sinergia_rival", NombreRegla(g.Regla)), secciones);
        return true;
    }

    /// <summary>Abre una ruta del panel: las de la web son relativas; las de Commander Spellbook, absolutas.</summary>
    private static void AbrirDelPanel(string ruta) =>
        Abrir(ruta.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? ruta : Sitio + ruta);

    /// <summary>
    /// LO DE UNA PESTAÑA de la ventana de similares/combos/sinergias, con las
    /// imágenes ya en disco: similares en una rejilla; cada combo con lo que
    /// produce de rótulo (pulsable: abre el combo en Commander Spellbook) y sus
    /// otras piezas; cada sinergia con su regla de rótulo. Vacía si no hay
    /// nada; null si falló, y entonces la ventana ofrece la web.
    /// </summary>
    private static async Task<IReadOnlyList<PanelCartas.Seccion>?> SeccionesDe(HttpClient http, string arena, string pestana, string? formato)
    {
        try
        {
            async Task<PanelCartas.Carta[]> Bajar(IEnumerable<(string? Nombre, string? Imagen, string? Ruta, double? Precio)> cartas)
            {
                var bajadas = await Task.WhenAll(cartas.Select(async c => (c, Fichero: await BajarImagen(c.Imagen))));
                return bajadas.Where(b => b.Fichero is not null)
                    .Select(b => new PanelCartas.Carta(b.c.Nombre ?? "", b.Fichero!, b.c.Ruta, b.c.Precio)).ToArray();
            }
            var secciones = new List<PanelCartas.Seccion>();
            // Cuántas tienes de cada una (el «×2» sobre la carta), pedido en cuanto
            // se saben los nombres, mientras bajan las imágenes.
            var copiasT = Task.FromResult(new Dictionary<string, int>());
            switch (pestana)
            {
                case "similares":
                {
                    var d = await Similares(http, arena, JuegoCon(formato));
                    copiasT = CopiasDe(http, (d?.Cartas ?? []).Select(c => c.Nombre));
                    var cartas = await Bajar((d?.Cartas ?? []).Select(c => (c.Nombre, c.Imagen, c.Ruta, c.PrecioUsd)));
                    if (cartas.Length > 0) secciones.Add(new PanelCartas.Seccion(null, null, cartas));
                    break;
                }
                case "combos":
                {
                    var d = await Combos(http, arena, JuegoCon(formato));
                    copiasT = CopiasDe(http, (d?.Combos ?? []).SelectMany(c => c.Piezas ?? []).Select(p => p.Nombre));
                    foreach (var combo in d?.Combos ?? [])
                    {
                        var cartas = await Bajar((combo.Piezas ?? []).Select(p => (p.Nombre, p.Imagen, p.Ruta, p.PrecioUsd)));
                        if (cartas.Length > 0) secciones.Add(new PanelCartas.Seccion(combo.Resultado ?? "", combo.Url, cartas));
                    }
                    break;
                }
                default:
                {
                    var d = await Sinergias(http, arena, JuegoCon(formato));
                    copiasT = CopiasDe(http, (d?.Grupos ?? []).SelectMany(g => g.Cartas ?? []).Select(c => c.Nombre));
                    foreach (var g in d?.Grupos ?? [])
                    {
                        var cartas = await Bajar((g.Cartas ?? []).Select(c => (c.Nombre, c.Imagen, c.Ruta, c.PrecioUsd)));
                        if (cartas.Length > 0) secciones.Add(new PanelCartas.Seccion(Textos.T(g.Sentido == "dan" ? "panel_sin_dan" : "panel_sin_pagan", NombreRegla(g.Regla)), null, cartas));
                    }
                    break;
                }
            }
            var copias = await copiasT;
            if (copias.Count == 0) return secciones;
            return secciones.Select(s => s with { Cartas = s.Cartas.Select(c => copias.TryGetValue(c.Nombre, out var n) ? c with { Copias = n } : c).ToArray() }).ToList();
        }
        catch { return null; }
    }

    /// <summary>Modo de taller (--probar-panel … --copias): copias inventadas, sin preguntar a la web.</summary>
    private static bool copiasDePrueba;

    /// <summary>
    /// CUÁNTAS TIENES de cada carta, por su nombre (sólo las que tienes): las
    /// copias de tu colección en la web, como las marca ella. Aparte de lo de
    /// las pestañas, que se guarda en la caché pública y no lleva nada tuyo.
    /// Vacío sin cuenta o si falla: la ventana sale igual, sin las marcas.
    /// </summary>
    private static async Task<Dictionary<string, int>> CopiasDe(HttpClient http, IEnumerable<string?> nombres)
    {
        var lista = nombres.OfType<string>().Where(n => n.Length > 0).Distinct().ToArray();
        if (lista.Length == 0) return new();
        if (copiasDePrueba) return lista.Where((_, i) => i % 2 == 0).Select((n, i) => (n, i % 4 + 1)).ToDictionary(x => x.n, x => x.Item2);
        try
        {
            using var r = await http.PostAsJsonAsync($"{PuertaDevice}/copias", new { nombres = lista }, JsonOpciones);
            if (!r.IsSuccessStatusCode) return new();
            var d = await r.Content.ReadFromJsonAsync<RespuestaCopias>(JsonOpciones);
            return d?.Copias ?? new();
        }
        catch { return new(); }
    }

    /// <summary>
    /// ABRE LA VENTANA DE SIMILARES/COMBOS/SINERGIAS de una carta («grp» o
    /// «grp:otra») en la pestaña pedida. Antes de abrir sólo se pide la carta
    /// misma —nombre, imagen y su ficha—, que es una consulta pequeña; lo de
    /// las pestañas lo carga la ventana (y si se precalentó, ya está).
    /// </summary>
    private static async Task<bool> PanelRelacionadas(HttpClient http, string arena, string pestana)
    {
        try
        {
            var (cara, otra) = Caras(arena);
            CartaPuente? carta = null;
            try { carta = await http.GetFromJsonAsync<CartaPuente>($"{PuertaDevice}/carta/{cara}?idioma={Textos.Idioma}{otra}", JsonOpciones); }
            catch { /* sin la carta, la ventana igual: con su nombre genérico */ }
            // La imagen GRANDE: la web da la pequeña (146 px), que a este tamaño se ve borrosa.
            var imagen = await BajarImagen(carta?.Imagen?.Replace("/small/", "/normal/"));
            PanelCartas.AlAbrir = AbrirDelPanel;
            PanelCartas.MostrarRelacionadas(new PanelCartas.Relacionadas(
                carta?.Nombre ?? Textos.T("col_esta_carta"), imagen, carta?.Ruta, pestana,
                (p, formato) => SeccionesDe(http, arena, p, formato),
                p => Textos.T(p == "similares" ? "panel_nada" : p == "combos" ? "panel_sin_combos" : "panel_sin_sinergias"),
                p => Abrir($"{Sitio}/api/puente/carta/{cara}?abrir={p}&idioma={Textos.Idioma}{otra}"),
                Contexto.Formato));
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// La carta entera a partir de su ilustración: en Scryfall sólo cambia el
    /// tamaño en la dirección (art_crop → normal, que mide 488×680).
    /// </summary>
    private static string? CartaEntera(string? arte) =>
        arte is { Length: > 0 } && arte.Contains("/art_crop/", StringComparison.Ordinal) ? arte.Replace("/art_crop/", "/normal/") : null;

    /// <summary>
    /// La ilustración de una carta, en disco. Ya bajada, se reutiliza: el
    /// nombre del fichero es la huella de su dirección, así que dos cartas
    /// distintas no se pisan y la misma no se baja dos veces.
    /// </summary>
    private static async Task<string?> BajarImagen(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var carpeta = Path.Combine(Path.GetTempPath(), "MtgCorner", "cartas");
            Directory.CreateDirectory(carpeta);
            var nombre = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..24] + ".jpg";
            var destino = Path.Combine(carpeta, nombre);
            if (File.Exists(destino) && new FileInfo(destino).Length > 0) return destino;

            // Un cliente aparte: las imágenes están en scryfall.io y no llevan
            // —ni deben llevar— el token de la cuenta.
            using var img = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            img.DefaultRequestHeaders.Add("User-Agent", "MtgCornerArenaBridge/" + VersionPropia);
            // LA API DE SCRYFALL CONTESTA 400 A LO QUE LLEGA SIN «Accept» (2027-01-01:
            // el aviso de una sinergia del rival salió sin sus cartas; las fotos se
            // pedían por nombre a api.scryfall.com y fallaban todas, en silencio).
            // Y pide dos por segundo como mucho: las de la API esperan su turno; las
            // del almacén de fotos (*.scryfall.io) no tienen límite.
            img.DefaultRequestHeaders.Add("Accept", "*/*");
            if (url.StartsWith("https://api.scryfall.com/", StringComparison.OrdinalIgnoreCase)) await MazoLocal.TurnoScryfall();
            var bytes = await img.GetByteArrayAsync(url);
            if (bytes.Length == 0) return null;
            // SÓLO LO QUE WINDOWS SABE PINTAR. Un WebP (así vienen las fotos de Commander Spellbook) se
            // guardaba con nombre de .jpg, GDI+ no lo abría y el aviso dejaba vacío el hueco de las cartas.
            if (bytes.Length > 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
                && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P') return null;
            await File.WriteAllBytesAsync(destino, bytes);
            return destino;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Abre una dirección en el navegador de siempre; si falla, nada.</summary>
    private static void Abrir(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* sin navegador no hay a dónde ir */ }
    }

    /// <summary>
    /// Las páginas de la web a las que lleva la columna, en el idioma del
    /// vínculo. Las rutas van traducidas (i18n/pathnames.ts en la web), y el
    /// inglés sin prefijo.
    /// </summary>
    private static string RutaWeb(string pagina) => (pagina, Textos.Idioma) switch
    {
        ("coleccion", "es") => "/es/coleccion",
        ("coleccion", "de") => "/de/sammlung",
        ("coleccion", "fr") => "/fr/collection",
        ("coleccion", "pt") => "/pt/colecao",
        ("coleccion", "it") => "/it/collezione",
        ("coleccion", "ja") => "/ja/collection",
        ("coleccion", "zh") => "/zh/collection",
        ("coleccion", _) => "/collection",
        ("inicio", "en") => "/",
        ("inicio", var idioma) => "/" + idioma,
        ("constructor", "es") => "/es/constructor-de-mazos",
        ("constructor", "de") => "/de/deckbuilder",
        ("constructor", "fr") => "/fr/constructeur-de-deck",
        ("constructor", "pt") => "/pt/construtor-de-baralhos",
        ("constructor", "it") => "/it/costruttore-di-mazzi",
        ("constructor", "ja") => "/ja/deck-builder",
        ("constructor", "zh") => "/zh/deck-builder",
        ("constructor", _) => "/deck-builder",
        _ => "/",
    };

    /// <summary>
    /// La colección, reintentando mientras Arena siga abierto (hasta cinco
    /// minutos). Recién arrancado el juego todavía no hay nada que leer, y
    /// quedarse con el «no se pudo» de los primeros segundos sería perder la
    /// única lectura buena de la sesión.
    /// </summary>
    private static async Task<CartaColeccion[]?> EsperarColeccion(Action<CartaColeccion[]> alLeerConPermiso)
    {
        var limite = DateTime.UtcNow.AddMinutes(5);
        while (DateTime.UtcNow < limite && LectorArena.ArenaAbierto())
        {
            var cartas = LectorArena.LeerColeccion(out _);
            if (cartas is not null && cartas.Length > 0) return cartas;
            // Arena abierto como administrador: esperar no lo arregla. Antes se
            // reintentaba cinco minutos y se rendía en silencio; ahora se avisa
            // encima del juego, con «Leer ahora» (ver AvisarSinPermiso), y los
            // mazos se suben ya sin la colección.
            if (LectorArena.ArenaSinPermiso()) { AvisarSinPermiso(alLeerConPermiso); return null; }
            await Task.Delay(TimeSpan.FromSeconds(20));
        }
        return null;
    }

    /// <summary>
    /// Sube sin consola y avisa encima del juego. Devuelve false SÓLO cuando el
    /// vínculo ha dejado de valer, que es lo único que hace inútil seguir
    /// despierto: lo demás (sin red, un rechazo, nada que subir) se reintenta en
    /// la siguiente sesión de Arena.
    /// </summary>
    /// <summary>Cómo acabó una subida de fondo, para quien la pidió con un icono.</summary>
    private enum Subida { Nada, Pendiente, AlDia, Fallo }

    private static async Task<bool> SubirDeFondo(HttpClient http, CartaColeccion[]? coleccion, string? fragmentos, bool avisar = true, Action<Subida>? alTerminar = null, bool abrirNavegador = false)
    {
        if (coleccion is null && fragmentos is null) { alTerminar?.Invoke(Subida.Nada); return true; }

        var (respuesta, estado, _) = await SubirImportacion(http, null, coleccion, fragmentos);
        if (estado == 401) { Vinculo.Borrar(); alTerminar?.Invoke(Subida.Fallo); return false; }
        if (estado != 200) { alTerminar?.Invoke(Subida.Fallo); return true; }
        if (respuesta?.Pendiente is null) { alTerminar?.Invoke(Subida.AlDia); return true; }

        // Pedido desde la columna: SE ELIGE AHÍ MISMO, encima de Arena (ver
        // PanelImportacion.cs). Sólo si el diálogo no puede salir —la web no
        // contesta, o es una anterior a /importacion— se abre la página de
        // revisión, como antes. De fondo no se abre nada: quien juega no quiere
        // que le salte nada encima; el aviso dice dónde está el botón.
        if (abrirNavegador)
        {
            if (!await PanelImportacion(http, respuesta.Pendiente))
            {
                Abrir($"{Sitio}{RutaImportar()}?revisar={Uri.EscapeDataString(respuesta.Pendiente)}");
                Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_pendiente_navegador", respuesta.Mazos ?? 0), 8);
            }
        }
        // `avisar` en falso: a media partida (ver Residente), el aviso se guarda para el cierre.
        else if (avisar) Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_pendiente_columna", respuesta.Mazos ?? 0, Textos.T("col_importar")));
        alTerminar?.Invoke(Subida.Pendiente);
        return true;
    }

    /// <summary>
    /// EL DIÁLOGO DE IMPORTAR, ENCIMA DE ARENA (pedido el 2026-10-03): pide a
    /// la web la lectura pendiente ya preparada para elegir y la enseña. Devuelve
    /// false si no ha podido, y entonces quien llama abre la página de revisión.
    /// Si no hay nada que decidir —todos los mazos iguales a los guardados y sin
    /// colección— no se abre nada: se dice que está al día.
    /// </summary>
    private static async Task<bool> PanelImportacion(HttpClient http, string pendiente)
    {
        try
        {
            var r = await http.GetAsync($"{PuertaDevice}/importacion?idioma={Textos.Idioma}&id={Uri.EscapeDataString(pendiente)}");
            if (!r.IsSuccessStatusCode) return false;
            var d = await r.Content.ReadFromJsonAsync<RespuestaRevision>(JsonOpciones);
            if (d?.Pendiente is not string id || d.Rotulos is not { } rot) return false;
            var mazos = (d.Mazos ?? []).Where(m => m.ArenaId is { Length: > 0 } && m.Nombre is { Length: > 0 })
                .Select(m => new PanelCartas.MazoImp(m.ArenaId!, m.Nombre!, m.Estado ?? "nuevo", m.Etiqueta ?? "", m.Detalle ?? "", m.Marcado))
                .ToArray();
            if (mazos.All(m => m.Estado == "igual") && d.Coleccion == 0)
            {
                Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_al_dia"));
                return true;
            }
            var revisar = $"{Sitio}{RutaImportar()}?revisar={Uri.EscapeDataString(id)}";
            var dialogo = new PanelCartas.Importacion(
                rot.Intro ?? "", rot.Recientes ?? "", rot.Todos ?? "", rot.Ninguno ?? "",
                d.Coleccion, d.ColeccionTexto, mazos,
                Guardar: (elegidos, coleccion) => GuardarEleccion(http, id, elegidos, coleccion),
                AbrirWeb: () => Abrir(revisar));
            // El «subiendo…» de la columna ya ha dicho lo suyo: ahora habla el diálogo.
            Superposicion.Ocultar();
            PanelCartas.MostrarTexto(rot.Titulo ?? Textos.T("imp_titulo"), [], "", conImportacion: dialogo);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Guarda lo marcado en el diálogo y lo cuenta encima del juego. False si no se pudo.</summary>
    private static async Task<bool> GuardarEleccion(HttpClient http, string id, string[] mazos, bool coleccion)
    {
        try
        {
            var r = await http.PostAsJsonAsync($"{PuertaDevice}/importacion", new { id, mazos, coleccion }, JsonOpciones);
            if (!r.IsSuccessStatusCode) return false;
            var d = await r.Content.ReadFromJsonAsync<RespuestaImportar>(JsonOpciones);
            // «Arena» es el mazo de la colección, no uno de los elegidos.
            var n = (d?.MazosGuardados ?? []).Count(x => x != "Arena");
            var partes = new List<string>();
            if (coleccion) partes.Add(Textos.T("imp_hecho_coleccion"));
            if (n > 0) partes.Add(Textos.T("imp_hecho_mazos", n));
            if (partes.Count == 0) partes.Add(Textos.T("imp_hecho_nada"));
            Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), string.Join(" ", partes));
            return true;
        }
        catch { return false; }
    }

    /// <summary>La clave de Windows que arranca programas al iniciar sesión.</summary>
    private const string ClaveInicio = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string NombreInicio = "MtgCornerArenaBridge";

    /// <summary>¿Está puesto para arrancar solo?</summary>
    private static bool ArrancaSolo()
    {
        try
        {
            using var clave = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ClaveInicio);
            return clave?.GetValue(NombreInicio) is not null;
        }
        catch { return false; }
    }

    /// <summary>Lo que hay escrito en el arranque automático, tal cual, o null.</summary>
    private static string? MandatoDeArranque()
    {
        try
        {
            using var clave = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ClaveInicio);
            return clave?.GetValue(NombreInicio) as string;
        }
        catch { return null; }
    }

    /// <summary>
    /// EL ARRANQUE AUTOMÁTICO APUNTA A UN .EXE CONCRETO, Y LA GENTE DESCARGA OTRO.
    ///
    /// Aquí no hay instalador: el programa es un fichero suelto que se vuelve a
    /// descargar con cada versión, y el navegador lo guarda al lado del
    /// anterior con otro nombre —«MtgCornerArenaBridge (9).exe»—. El arranque
    /// automático se escribió una vez con la ruta de aquel día y ahí se quedó,
    /// porque la oferta sólo se hace cuando NO está puesto. Resultado: se usa
    /// la versión nueva a mano y en cada inicio de sesión sigue levantándose la
    /// vieja, que no tiene ni las correcciones ni la columna.
    ///
    /// Visto en una máquina real el 2026-09-24: la 1.10.0 recién descargada y
    /// el registro llamando a una 1.8.0 de hacía cuatro días.
    ///
    /// Así que cuando el arranque está puesto y apunta a OTRO fichero, se
    /// reescribe con el que se está ejecutando ahora y se cierra el residente
    /// viejo, que no sabe apartarse solo: es de antes del mutex.
    /// </summary>
    private static void RefrescarArranque()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;
        var mandato = MandatoDeArranque();
        if (mandato is null) return;                                            // no está puesto: no es asunto de aquí
        if (mandato.Contains(exe, StringComparison.OrdinalIgnoreCase)) return;  // ya es éste

        Inicio(true, lanzar: false);
        Textos.Linea("arranque_actualizado");
        CerrarResidentesViejos(exe);
    }

    /// <summary>
    /// Cierra los residentes que sean de OTRO ejecutable. Los de antes de la
    /// 1.10.0 no comparten el mutex, así que dos copias se pisarían: las dos
    /// subiendo lo mismo y, desde la 1.10.0, dos columnas sobre el juego.
    /// </summary>
    private static void CerrarResidentesViejos(string exe)
    {
        try
        {
            var yo = Environment.ProcessId;
            // POR PREFIJO, no por el nombre exacto: cada descarga se llama de
            // su manera —«MtgCornerArenaBridge (7)»— y buscar el nombre del
            // ejecutable de ahora no encontraría precisamente a los viejos,
            // que son los que hay que cerrar.
            foreach (var p in Process.GetProcesses()
                         .Where(p => p.ProcessName.StartsWith("MtgCornerArena", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    if (p.Id == yo) continue;
                    if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    p.Kill();
                    // A que termine de verdad: mientras agoniza sigue teniendo
                    // cogido el mutex del residente, y quien pregunte por él se
                    // creerá que hay uno funcionando.
                    p.WaitForExit(3000);
                }
                catch { /* sin permiso o ya cerrado: el mutex se encarga del resto */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* si no se puede enumerar, se sigue igual */ }
    }

    /// <summary>
    /// Poner o quitar el arranque automático. En la clave del USUARIO y no en la
    /// de la máquina: no hace falta ser administrador, no afecta a nadie más y
    /// se quita igual de fácil. Windows lo lanza al iniciar sesión y el programa
    /// se queda esperando a que abras Arena.
    /// </summary>
    private static int Inicio(bool poner, bool lanzar = true, string? ejecutable = null)
    {
        try
        {
            using var clave = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ClaveInicio, writable: true);
            if (clave is null) return 1;
            if (poner)
            {
                var exe = ejecutable ?? Environment.ProcessPath;
                if (exe is null) return 1;
                clave.SetValue(NombreInicio, "\"" + exe + "\" --residente");
                Textos.Linea("residente_puesto");
                // Y AHORA, no en el siguiente inicio de sesión: quien acaba de
                // decir que sí espera que empiece a funcionar ya. El residente
                // lleva un Mutex, así que si ya hubiera uno, éste se cierra solo.
                if (lanzar) LanzarResidente();
            }
            else
            {
                clave.DeleteValue(NombreInicio, throwOnMissingValue: false);
                Textos.Linea("residente_quitado");
            }
            return 0;
        }
        catch (Exception ex)
        {
            Textos.Linea("residente_fallo", ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// AL TERMINAR, DEJAR LA COLUMNA PUESTA.
    ///
    /// La columna de iconos sobre Arena (ver Columna.cs) vive en el modo
    /// residente, y hasta la 1.10.0 el residente sólo arrancaba al iniciar
    /// sesión en Windows o al aceptar el arranque automático. Así que quien
    /// abría el programa a mano con Arena delante —que es lo normal la primera
    /// vez— importaba sus mazos y no veía ninguna capa por ningún lado
    /// (comunicado por el usuario el 2026-09-24: «lo he ejecutado y voy a Arena
    /// y no veo nada superpuesto»).
    ///
    /// Ahora, al acabar una ejecución normal, el modo de fondo se queda puesto
    /// PARA ESTA SESIÓN DE WINDOWS. Es cosa distinta del arranque automático,
    /// que es el permiso para volver solo después de reiniciar y se sigue
    /// preguntando aparte: decir «no» a aquello no obliga a cerrar esto, y para
    /// quitarlo está «Cerrar MTG Corner» en la propia columna.
    ///
    /// No se lanza si ya hay uno —el residente se protege con este mismo
    /// mutex—, ni sin vínculo, porque sin token el residente se cierra solo.
    /// </summary>
    private static void DejarResidenteEnMarcha()
    {
        if (Vinculo.Leer() is null) return;
        // Antes de mirar si hay uno vivo: si el que arranca con Windows es otro
        // fichero (una versión anterior), se corrige y se cierra aquél. Si no,
        // el mutex de abajo vería vivo al viejo y se dejaría todo como estaba.
        RefrescarArranque();
        if (HayResidente()) return;
        // `--recien-subido`: sin esto el residente subiría otra vez, al segundo
        // de hacerlo esta ejecución, y en la web quedarían DOS revisiones
        // idénticas esperando.
        LanzarResidente("--recien-subido");
        Textos.Linea("columna_puesta");
    }

    /// <summary>
    /// ¿Hay ya un residente vivo? Lo dice su mutex.
    ///
    /// CON REINTENTOS, y no de adorno: justo antes de esto se ha podido cerrar
    /// un residente de una versión anterior, y `Kill()` no espera a que el
    /// proceso termine. Entre que muere y suelta el mutex pasan unos
    /// milisegundos en los que preguntar una sola vez contesta «sí lo hay»: se
    /// daba por hecho que quedaba uno funcionando, no se lanzaba ninguno y la
    /// columna desaparecía del juego (el usuario, 2026-09-24: «he vuelto a
    /// ejecutar el programa y me ha desaparecido la barra vertical»).
    /// </summary>
    private static bool HayResidente()
    {
        for (var intento = 0; ; intento++)
        {
            try
            {
                using var vivo = Mutex.OpenExisting(@"Local\MtgCornerArenaBridgeResidente");
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }   // no hay ninguno
            catch { return true; }                                        // otro problema: no tocar nada
            if (intento >= 10) return true;
            Thread.Sleep(200);
        }
    }

    /// <summary>Arranca el modo de fondo en este momento, escondido.</summary>
    private static void LanzarResidente(string banderas = "")
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            Process.Start(new ProcessStartInfo(exe, ("--residente " + banderas).Trim()) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
            Textos.Linea("residente_lanzado");
        }
        catch { /* si no arranca ahora, arrancará con Windows */ }
    }

    /// <summary>
    /// LA VINCULACIÓN DE LA PRIMERA VEZ: un código de un solo uso, confirmado
    /// en el navegador, que se cambia aquí por un token de larga duración.
    ///
    /// Devuelve el token si el canje salió. Si no salió pero sí la confirmación
    /// —una web anterior a /api/mtga-device/token, o un corte de red en el peor
    /// momento— devuelve el CÓDIGO, que sigue sin gastar: esta ejecución sube
    /// igual, como se hacía antes, y la siguiente volverá a intentarlo. Los dos
    /// nulos significan que no hay nada que hacer, y por qué ya está dicho por
    /// consola.
    /// </summary>
    private static async Task<(string? Token, string? Codigo)> Vincular(HttpClient http)
    {
        string codigo;
        try
        {
            var r = await http.PostAsync("/api/mtga-device/iniciar", null);
            r.EnsureSuccessStatusCode();
            var d = await r.Content.ReadFromJsonAsync<RespuestaIniciar>(JsonOpciones);
            if (d is null) throw new Exception("respuesta vacía");
            codigo = d.Codigo;
        }
        catch (Exception ex)
        {
            Textos.Linea("sin_conexion", ex.Message);
            return (null, null);
        }

        var url = $"{Sitio}/vincular-dispositivo?codigo={codigo}";
        Textos.Linea("abriendo_navegador");
        Textos.Linea("si_no_abre", url);
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* el aviso de arriba con la URL ya basta si esto falla */ }

        Textos.Linea("esperando_confirmacion");
        var confirmado = await EsperarConfirmacion(http, codigo, TimeSpan.FromMinutes(3));
        if (!confirmado)
        {
            Console.WriteLine();
            Textos.Linea("no_confirmado");
            return (null, null);
        }
        // Tras confirmar, el visitante está mirando el navegador y aquí sigue
        // habiendo trabajo: esta ventana se trae al frente y, si Windows no deja,
        // al menos parpadea en la barra de tareas.
        TraerAlFrente();
        Textos.Linea("confirmado");

        // EL CANJE. El nombre del equipo viaja para que en la web se puedan
        // distinguir dos ordenadores y revocar el que toque.
        try
        {
            var r = await http.PostAsJsonAsync("/api/mtga-device/token",
                new PeticionToken(codigo, Environment.MachineName), JsonOpciones);
            if (r.IsSuccessStatusCode)
            {
                var d = await r.Content.ReadFromJsonAsync<RespuestaToken>(JsonOpciones);
                if (!string.IsNullOrWhiteSpace(d?.Token))
                {
                    Vinculo.Guardar(d!.Token!, Textos.Idioma);
                    Textos.Linea("vinculo_guardado");
                    Console.WriteLine();
                    return (d.Token, null);
                }
            }
        }
        catch { /* sin token se sigue con el código, que es lo de siempre */ }

        Console.WriteLine();
        return (null, codigo);
    }

    /// <summary>
    /// La colección de la memoria de Arena, esperando a que el juego esté
    /// abierto. <c>null</c> si no se pudo leer, ya explicado por consola: esto
    /// no corta el resto, porque los mazos y los comodines salen del log y se
    /// pueden guardar igual.
    /// </summary>
    private static async Task<CartaColeccion[]?> LeerColeccion()
    {
        if (!LectorArena.ArenaAbierto())
        {
            Textos.Linea("arena_cerrado");
            Textos.Linea("arena_cerrado_2");
            await LectorArena.EsperarArena(TimeSpan.FromMinutes(3));
        }

        if (!LectorArena.ArenaAbierto())
        {
            Textos.Linea("arena_no_abrio");
            Avisar();
            return null;
        }

        Textos.Linea("arena_detectado");
        for (var intento = 1; intento <= 3; intento++)
        {
            var cartas = LectorArena.LeerColeccion(out var error);
            if (cartas is not null)
            {
                Textos.Linea("coleccion_leida", cartas.Length);
                return cartas;
            }
            // Arena abierto como administrador: reintentar no sirve. Se dice qué
            // pasa y se ofrece leerla con permiso (ver LectorArena.ArenaSinPermiso).
            if (LectorArena.ArenaSinPermiso())
            {
                var conPermiso = await OfrecerLecturaConPermiso();
                if (conPermiso is not null)
                {
                    Textos.Linea("coleccion_leida", conPermiso.Length);
                    return conPermiso;
                }
                Avisar();
                return null;
            }
            // Arena recién abierto responde sin cartas: se reintenta antes de
            // darlo por perdido.
            Textos.Linea("fallo_coleccion", intento, error);
            if (intento < 3) await Task.Delay(TimeSpan.FromSeconds(10));
        }

        // El recorrido paso a paso de la ruta que lee, que es lo único que
        // permite arreglarla si Arena la ha cambiado.
        Console.WriteLine();
        Console.WriteLine("Diagnosis (please send these lines to MTG Corner):");
        foreach (var linea in LectorArena.Diagnostico()) Console.WriteLine($"[diagnosis] {linea}");
        Avisar();
        return null;

        static void Avisar()
        {
            Console.WriteLine();
            Textos.Linea("aviso_sin_coleccion");
            Textos.Linea("aviso_sin_coleccion_2");
        }
    }

    /// <summary>
    /// En la ventana: Arena está abierto como administrador. Se explica y se
    /// espera un minuto a que se pulse Intro para leerla con permiso; sin
    /// respuesta, se sigue sin colección (mazos y comodines se guardan igual).
    /// </summary>
    private static async Task<CartaColeccion[]?> OfrecerLecturaConPermiso()
    {
        Console.WriteLine();
        Textos.Linea("sin_permiso");
        Textos.Linea("sin_permiso_2");
        if (Console.IsInputRedirected) return null;
        Textos.Linea("sin_permiso_tecla");
        var limite = DateTime.UtcNow.AddMinutes(1);
        while (DateTime.UtcNow < limite && !Console.KeyAvailable) await Task.Delay(100);
        if (!Console.KeyAvailable || Console.ReadKey(true).Key != ConsoleKey.Enter) return null;
        Textos.Linea("leyendo_con_permiso");
        var cartas = await LectorArena.LeerConPermiso();
        if (cartas is null) Textos.Linea("sin_permiso_fallo");
        return cartas;
    }

    /// <summary>
    /// Encima del juego: Arena está abierto como administrador. El aviso lo
    /// explica y lleva «Leer ahora», que lee la colección con permiso y se la
    /// pasa a <paramref name="alLeer"/> (quien la sube). Ranura propia para no
    /// pisar los demás avisos.
    /// </summary>
    private static void AvisarSinPermiso(Action<CartaColeccion[]> alLeer)
    {
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_sin_permiso"), 60, ranura: "permiso",
            opciones: new Superposicion.Opciones(Enlace: Textos.T("sup_leer_con_permiso"), AlEnlace: () => _ = Task.Run(async () =>
            {
                Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("leyendo_con_permiso"), 30, ranura: "permiso");
                var cartas = await LectorArena.LeerConPermiso();
                if (cartas is null) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sin_permiso_fallo"), 12, ranura: "permiso"); return; }
                alLeer(cartas);
            })));
    }

    /// <summary>
    /// <c>--probar-coleccion</c>: lee la colección y dice cuántas cartas salen, o
    /// el diagnóstico si falla. No conecta con mtgcorner.com ni guarda nada.
    /// </summary>
    private static int ProbarColeccion()
    {
        Console.WriteLine("MTG Arena open: " + LectorArena.ArenaAbierto());
        Console.WriteLine("Arena as administrator and this program not: " + LectorArena.ArenaSinPermiso());
        var cartas = LectorArena.LeerColeccion(out var error);
        if (cartas is not null)
        {
            Console.WriteLine($"Collection read: {cartas.Length} cards with copies, {cartas.Sum(c => c.Cantidad)} copies in total.");
            return 0;
        }
        Console.WriteLine("Couldn't read the collection: " + error);
        foreach (var linea in LectorArena.Diagnostico()) Console.WriteLine("[diagnosis] " + linea);
        return 1;
    }

    /// <summary>
    /// <c>--licencia</c>: deja el texto de la GPLv3 al lado del ejecutable. Va
    /// dentro del propio programa porque se distribuye como un único fichero.
    /// </summary>
    private static int EscribirLicencia()
    {
        try
        {
            using var recurso = Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENCIA-GPLv3.txt");
            if (recurso is null)
            {
                Console.WriteLine("The license text isn't embedded in this build. See https://www.gnu.org/licenses/gpl-3.0.txt");
                return 1;
            }
            var destino = Path.Combine(Environment.CurrentDirectory, "LICENCIA-GPLv3.txt");
            using var fichero = File.Create(destino);
            recurso.CopyTo(fichero);
            Console.WriteLine("Written to " + destino);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Couldn't write the license: " + ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// <c>--probar-log [fichero o carpeta …] [--salida fichero]</c>: recorta el
    /// log como en una importación real y dice qué saldría, sin conectar con
    /// nada. Sin rutas, usa la carpeta de Arena de este ordenador.
    /// </summary>
    private static int ProbarLog(string[] args)
    {
        string? salida = null;
        var rutas = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--salida" && i + 1 < args.Length) { salida = args[++i]; continue; }
            rutas.Add(args[i]);
        }
        var ficheros = rutas.Count == 0
            ? LogArena.FicherosPorDefecto(LogArena.Carpeta())
            : rutas.SelectMany(r => Directory.Exists(r) ? LogArena.FicherosPorDefecto(r) : [r]).ToList();

        Console.WriteLine($"Arena folder on this computer: {LogArena.Carpeta()}");
        Console.WriteLine($"Review page for this computer's language: {Sitio}{RutaImportar()}?revisar=<id>");
        var log = LogArena.Leer(ficheros);
        Console.WriteLine($"Files read: {(log.Ficheros.Count == 0 ? "none" : string.Join(" | ", log.Ficheros))}");
        Console.WriteLine($"Detailed data: {log.HayDetalle} · logins: {log.InicioSesion} · deck changes: {log.Ediciones} · matches: {log.Partidas}");
        Console.WriteLine($"Would send: {(log.Fragmentos is null ? "nothing" : $"{Encoding.UTF8.GetByteCount(log.Fragmentos) / 1024} KB")}");
        if (salida is not null && log.Fragmentos is not null)
        {
            File.WriteAllText(salida, log.Fragmentos, new UTF8Encoding(false));
            Console.WriteLine($"Written to {salida}");
        }
        return log.Fragmentos is null ? 1 : 0;
    }

    /// <summary>
    /// Espera a que confirmes en el navegador. Al confirmar, la web dice además
    /// EN QUÉ IDIOMA lo has hecho —el del sitio, no el de tu Windows— y a partir
    /// de ahí el programa habla en ése y abre la revisión en ése. Ver Textos.cs.
    /// </summary>
    private static async Task<bool> EsperarConfirmacion(HttpClient http, string codigo, TimeSpan plazo)
    {
        var limite = DateTime.UtcNow + plazo;
        while (DateTime.UtcNow < limite)
        {
            try
            {
                var r = await http.GetFromJsonAsync<RespuestaEstado>($"/api/mtga-device/estado?codigo={codigo}", JsonOpciones);
                if (r?.Confirmado == true) { Textos.Escoger(r.Idioma); return true; }
            }
            catch { /* un fallo de red suelto no corta la espera */ }
            await Task.Delay(2000);
        }
        return false;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr ventana);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr ventana, int comando);

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    /// <summary>
    /// Trae esta ventana al frente cuando vuelve a haber algo que mirar aquí.
    /// Windows no siempre deja robar el foco a otra aplicación, así que además
    /// se hace parpadear en la barra de tareas, que es lo que sí funciona
    /// siempre.
    /// </summary>
    private static void TraerAlFrente()
    {
        try
        {
            var ventana = GetConsoleWindow();
            if (ventana == IntPtr.Zero) return;
            ShowWindow(ventana, 9); // SW_RESTORE
            SetForegroundWindow(ventana);
            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = ventana,
                dwFlags = 3 | 12, // FLASHW_ALL | FLASHW_TIMERNOFG
                uCount = 5,
                dwTimeout = 0,
            };
            FlashWindowEx(ref info);
        }
        catch { /* si no se puede, la consola sigue ahí esperando */ }
    }

    /// <summary>
    /// La página de importar EN EL IDIOMA DEL PROCESO — el que dijo la web al
    /// confirmar, o el de Windows mientras no se sabe. La ruta está traducida
    /// (i18n/routing.ts, '/importar-arena') y el inglés, idioma por defecto del
    /// sitio, va sin prefijo.
    /// </summary>
    private static string RutaImportar() => Textos.Idioma switch
    {
        "es" => "/es/importar-arena",
        "de" => "/de/arena-importieren",
        "fr" => "/fr/importer-arena",
        "pt" => "/pt/importar-arena",
        "it" => "/it/importa-arena",
        "ja" => "/ja/import-arena",
        "zh" => "/zh/import-arena",
        _ => "/import-arena",
    };

    /// <summary>
    /// El identificador de idioma primario de Windows. Con InvariantGlobalization
    /// la cultura de .NET no dice nada, así que se pregunta al sistema.
    /// </summary>
    private static int IdiomaDeWindows()
    {
        try { return GetUserDefaultUILanguage() & 0x3FF; }
        catch { return 0; }
    }

    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();

    /// <summary>Segundos de cortesía antes de cerrarse solo cuando todo ha ido bien.</summary>
    private const int SegundosParaCerrar = 10;

    /// <summary>
    /// El final: se cierra SOLO cuando ha ido bien, y espera cuando no.
    ///
    /// Antes se quedaba siempre en «pulsa una tecla», y una ventana negra que no
    /// se va parece que aún hace falta algo, cuando el trabajo ya está hecho y
    /// la persona está en el navegador eligiendo qué guardar. Con éxito cuenta
    /// atrás y se cierra; cualquier tecla lo cierra ya.
    ///
    /// SI ALGO FALLÓ, SE QUEDA. El mensaje de error es lo único que explica qué
    /// pasó —y lo que se copia para contarlo—, así que esa ventana no se cierra
    /// sola pase lo que pase.
    /// </summary>
    private static int Esperar(int codigo)
    {
        Console.WriteLine();
        if (codigo != 0)
        {
            Textos.Linea("pulsa_tecla");
            try { Console.ReadKey(true); }
            catch { /* sin consola interactiva (lanzado desde un script): no se espera */ }
            return codigo;
        }

        try
        {
            for (var quedan = SegundosParaCerrar; quedan > 0; quedan--)
            {
                // `\r` y espacios al final: la cuenta atrás se reescribe sobre sí
                // misma en vez de dejar diez líneas seguidas.
                Console.Write("\r" + Textos.T("cerrando", quedan) + "   ");
                for (var i = 0; i < 10; i++)
                {
                    if (Console.KeyAvailable) { Console.ReadKey(true); Console.WriteLine(); return codigo; }
                    Thread.Sleep(100);
                }
            }
            Console.WriteLine();
        }
        catch { /* sin consola interactiva no hay cuenta atrás: se cierra y ya */ }
        return codigo;
    }
}

/// <summary>
/// EL <c>Player.log</c> DE ARENA, SIN PREGUNTAR DÓNDE ESTÁ.
///
/// Arena es un juego de Unity, y Unity escribe el log en una carpeta que sale
/// del nombre de la empresa y del producto, NO de dónde esté instalado el
/// juego: es la misma con el instalador de Wizards, con Steam y con Epic.
/// En Windows, <c>%USERPROFILE%\AppData\LocalLow\Wizards Of The Coast\MTGA</c>.
/// Al lado queda <c>Player-prev.log</c>, el de la sesión anterior: Arena lo
/// renombra al volver a abrirse.
///
/// Se leen LOS DOS, primero el anterior. Arena guarda los mazos en una caché
/// propia y sólo manda las listas cuando esa caché está desfasada: en un log
/// real de 2026-09-15 venían en el primer inicio de sesión y en los otros
/// cinco no. Con Arena recién reabierto, las listas pueden estar sólo en el
/// log anterior.
///
/// Y SÓLO LO QUE IMPORTA. De cada inicio de sesión (la respuesta de
/// <c>StartHook</c>) se quedan los cuatro comodines, los nombres y formatos
/// de TUS mazos y sus listas — fuera los precon de Arena, cosméticos, logros,
/// definiciones de fichas y el resto, que es casi todo. De la sesión, las
/// líneas en las que editas o juegas un mazo. Nunca el fichero entero: en él
/// hay también las partidas, con los nombres de los rivales.
/// </summary>
internal static partial class LogArena
{
    public sealed record Resultado(
        string? Fragmentos,
        bool HayLog,
        bool HayDetalle,
        int InicioSesion,
        int Ediciones,
        int Partidas,
        IReadOnlyList<string> Ficheros);

    private static readonly string[] Comodines = ["WildCardCommons", "WildCardUnCommons", "WildCardRares", "WildCardMythics"];
    private const string PrefijoPrecon = "?=?Loc/";

    // FOLDERID_LocalAppDataLow. Se pide al sistema en vez de componer la ruta
    // a mano: si el perfil está redirigido, la carpeta de verdad es otra.
    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    /// <summary>La carpeta donde Arena deja su log en este ordenador.</summary>
    public static string Carpeta()
    {
        string? localLow = null;
        try
        {
            if (SHGetKnownFolderPath(new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16"), 0, IntPtr.Zero, out var p) == 0)
            {
                localLow = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
            }
        }
        catch { /* sin shell32 o sin la carpeta conocida: se compone a mano */ }
        localLow ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
        return Path.Combine(localLow, "Wizards Of The Coast", "MTGA");
    }

    /// <summary>Los dos logs de una carpeta, el anterior primero.</summary>
    public static List<string> FicherosPorDefecto(string carpeta) =>
        [Path.Combine(carpeta, "Player-prev.log"), Path.Combine(carpeta, "Player.log")];

    [GeneratedRegex(@"(?:^|\])<==\s*StartHook\b")]
    private static partial Regex CabeceraStartHook();

    public static Resultado Leer(IEnumerable<string> ficheros)
    {
        var sb = new StringBuilder();
        int inicios = 0, ediciones = 0, partidas = 0;
        bool hayLog = false, hayDetalle = false;
        var leidos = new List<string>();

        foreach (var fichero in ficheros)
        {
            if (!File.Exists(fichero)) continue;
            hayLog = true;
            string[] lineas;
            try { lineas = LeerCompartido(fichero); }
            catch (Exception ex)
            {
                Textos.Linea("no_pude_leer", fichero, ex.Message);
                continue;
            }
            leidos.Add(fichero);

            for (var i = 0; i < lineas.Length; i++)
            {
                var linea = lineas[i];
                if (CabeceraStartHook().IsMatch(linea))
                {
                    hayDetalle = true;
                    var llave = linea.IndexOf('{');
                    var json = llave >= 0 ? linea[llave..] : (i + 1 < lineas.Length ? lineas[i + 1] : "");
                    var recortado = RecortarStartHook(json);
                    if (recortado is null) continue;
                    sb.Append("<== StartHook\n").Append(recortado).Append('\n');
                    inicios++;
                    continue;
                }
                if (linea.Contains("==> DeckUpsertDeckV3 ") || linea.Contains("==> EventSetDeckV3 "))
                {
                    hayDetalle = true;
                    sb.Append(linea).Append('\n');
                    ediciones++;
                    continue;
                }
                /**
                 * UNA PARTIDA TERMINADA, REDUCIDA AQUÍ Y NO EN EL SERVIDOR.
                 *
                 * El resto de líneas viajan tal cual —el servidor las analiza,
                 * y así un cambio de formato se arregla en un solo sitio—, pero
                 * ésta no puede: el aviso de fin de partida lleva el NOMBRE y el
                 * identificador de tu rival, y eso no tiene por qué salir de tu
                 * ordenador para contar quién ganó. Se queda el marcador: la
                 * partida, el evento, tu equipo, el equipo que ganó y cuándo.
                 *
                 * QUIÉN ERES TÚ sale de la línea de cabecera —Arena escribe
                 * "Match to <tu id>:"— y es la única forma de saber cuál de los
                 * dos equipos es el tuyo una vez quitados los nombres.
                 */
                if (linea.Contains("\"finalMatchResult\"") || (linea.Contains("Match to ") && i + 1 < lineas.Length && lineas[i + 1].Contains("\"finalMatchResult\"")))
                {
                    hayDetalle = true;
                    var conJson = linea.Contains("\"finalMatchResult\"") ? linea : lineas[i + 1];
                    var cabecera = linea.Contains("\"finalMatchResult\"") && i > 0 ? lineas[i - 1] : linea;
                    var llave = conJson.IndexOf('{');
                    if (llave < 0) continue;
                    var marcador = RecortarPartida(conJson[llave..], MiIdentificador(cabecera));
                    if (marcador is null) continue;
                    sb.Append("<== PartidaTerminada\n").Append(marcador).Append('\n');
                    partidas++;
                    continue;
                }
                /**
                 * LA FOTO DE TU RANGO, también reducida aquí.
                 *
                 * La respuesta de `RankGetCombinedRankInfo` viene de dos formas:
                 * unas veces es tu posición —temporada, nivel, derrotas de ese
                 * nivel— y otras arrastra además la ESCALA entera de la
                 * clasificación (todas las clases y sus escalones, unos 4 KB que
                 * son iguales para todo el mundo). Se envían sólo tus cinco
                 * números: lo otro engorda el envío y no dice nada de nadie.
                 *
                 * No lleva nombres ni identificadores: es en qué punto de la
                 * temporada estás, y es lo que permite dibujar cuándo subiste.
                 */
                if (linea.Contains("<== RankGetCombinedRankInfo") && i + 1 < lineas.Length)
                {
                    hayDetalle = true;
                    var llaveRango = lineas[i + 1].IndexOf('{');
                    if (llaveRango < 0) continue;
                    var rango = RecortarRango(lineas[i + 1][llaveRango..]);
                    if (rango is null) continue;
                    sb.Append("<== RangoMtgCorner\n").Append(rango).Append('\n');
                    continue;
                }
                // Cualquier llamada con JSON dice que los registros detallados
                // están activados, aunque no haya inicio de sesión en este log.
                if (!hayDetalle && (linea.Contains("==> ") || linea.Contains("<== "))) hayDetalle = true;
            }
        }

        return new Resultado(sb.Length > 0 ? sb.ToString() : null, hayLog, hayDetalle, inicios, ediciones, partidas, leidos);
    }

    /// <summary>
    /// Arena tiene el log abierto mientras juega: se abre compartido para
    /// lectura y escritura, o Windows no dejaría leerlo con el juego en marcha.
    /// </summary>
    private static string[] LeerCompartido(string fichero)
    {
        using var fs = new FileStream(fichero, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
    }

    /// <summary>
    /// Tu identificador de Arena, sacado de la cabecera "Match to &lt;id&gt;:" que
    /// el juego escribe delante del aviso. Es lo único que distingue tu equipo
    /// del suyo cuando ya no hay nombres.
    /// </summary>
    private static string? MiIdentificador(string cabecera)
    {
        var i = cabecera.IndexOf("Match to ", StringComparison.Ordinal);
        if (i < 0) return null;
        var resto = cabecera[(i + 9)..];
        var fin = resto.IndexOf(':');
        var id = (fin > 0 ? resto[..fin] : resto).Trim();
        return id.Length > 0 ? id : null;
    }

    /// <summary>
    /// El marcador de una partida terminada: quién ganó, en qué evento y
    /// cuándo. SIN NOMBRES NI IDENTIFICADORES DE NADIE — ni del rival ni tuyo:
    /// del tuyo sólo se usa aquí dentro, para saber qué equipo era el tuyo, y
    /// lo que sale es un número de equipo.
    ///
    /// <c>null</c> si la línea viene cortada, si no trae resultado de partida
    /// (hay avisos intermedios con la misma forma) o si no se sabe cuál era tu
    /// equipo: media partida no se puede contar.
    /// </summary>
    private static string? RecortarPartida(string json, string? miId)
    {
        try
        {
            var raiz = JsonNode.Parse(json)?.AsObject();
            var sala = raiz?["matchGameRoomStateChangedEvent"]?["gameRoomInfo"];
            var config = sala?["gameRoomConfig"];
            var resultado = sala?["finalMatchResult"];
            if (config is null || resultado is null) return null;

            var matchId = Texto(resultado["matchId"]) ?? Texto(config["matchId"]);
            if (matchId is null) return null;

            int? miEquipo = null;
            string? evento = null;
            if (config["reservedPlayers"] is JsonArray jugadores)
            {
                foreach (var j in jugadores)
                {
                    var id = Texto(j?["userId"]);
                    evento ??= Texto(j?["eventId"]);
                    if (miId is not null && id == miId && j?["teamId"] is JsonValue t && t.TryGetValue<int>(out var equipo))
                    {
                        miEquipo = equipo;
                        evento = Texto(j?["eventId"]) ?? evento;
                    }
                }
            }
            if (miEquipo is null) return null;

            // El resultado de la PARTIDA, no el de cada juego suelto: un mejor
            // de tres trae una línea por juego y otra del conjunto.
            int? gana = null;
            string? motivo = null;
            if (resultado["resultList"] is JsonArray lista)
            {
                foreach (var r in lista)
                {
                    if (Texto(r?["scope"]) != "MatchScope_Match") continue;
                    if (r?["winningTeamId"] is JsonValue w && w.TryGetValue<int>(out var equipo)) gana = equipo;
                    motivo = Texto(r?["reason"]);
                }
            }
            if (gana is null) return null;

            var marcador = new JsonObject
            {
                ["id"] = matchId,
                ["evento"] = evento,
                ["mio"] = miEquipo,
                ["gana"] = gana,
                ["cuando"] = Texto(raiz?["timestamp"]),
                ["motivo"] = motivo,
            };
            return marcador.ToJsonString();
        }
        catch { return null; }
    }

    /**
     * TU POSICIÓN EN LA CLASIFICACIÓN, en cinco números.
     *
     * LA CLASE PUEDE NO VENIR, y no es un fallo: Arena omite el valor por
     * defecto al serializar, así que "sin clase" significa la primera —bronce—.
     * Se manda tal cual viene, con su hueco, y es el servidor quien decide qué
     * hacer con la ausencia: aquí no se inventa un dato que el juego no dio.
     *
     * `null` si la línea no es la de tu posición (la misma llamada devuelve a
     * veces la escala entera de la clasificación, igual para todo el mundo).
     */
    private static string? RecortarRango(string json)
    {
        try
        {
            var raiz = JsonNode.Parse(json)?.AsObject();
            if (raiz is null || raiz["constructedSeasonOrdinal"] is null) return null;
            var foto = new JsonObject();
            // Y el puesto en mítico (1.22.3): sin él la escalera se queda plana al llegar.
            foreach (var clave in new[] { "constructedSeasonOrdinal", "constructedClass", "constructedLevel", "constructedStep", "constructedMatchesLost", "constructedLeaderboardPlace" })
            {
                if (raiz[clave] is JsonNode v) foto[clave] = v.DeepClone();
            }
            return foto.Count > 1 ? foto.ToJsonString() : null;
        }
        catch { return null; }
    }

    private static string? Texto(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>
    /// La respuesta de StartHook reducida a lo que lee lib/mtgaLog.ts, con los
    /// mismos nombres de campo que trae (Decks o DecksInternal, DeckId o
    /// DeckIdInternal, DeckSummaries o DeckSummariesV2). <c>null</c> si la
    /// línea viene cortada y no es JSON.
    /// </summary>
    private static string? RecortarStartHook(string json)
    {
        JsonNode? nodo;
        try { nodo = JsonNode.Parse(json); }
        catch { return null; }
        if (nodo is not JsonObject hook) return null;

        var salida = new JsonObject();

        if (hook["InventoryInfo"] is JsonObject inventario)
        {
            var wc = new JsonObject();
            foreach (var k in Comodines)
                if (inventario[k] is JsonNode v) wc[k] = v.DeepClone();
            salida["InventoryInfo"] = wc;
        }

        var propios = new HashSet<string>();
        var claveResumenes = hook.ContainsKey("DeckSummariesV2") ? "DeckSummariesV2" : "DeckSummaries";
        if (hook[claveResumenes] is JsonArray resumenes)
        {
            var lista = new JsonArray();
            foreach (var r in resumenes)
            {
                if (r is not JsonObject resumen) continue;
                var nombre = Texto(resumen["Name"]);
                if (nombre is null || nombre.StartsWith(PrefijoPrecon, StringComparison.Ordinal)) continue;
                var copia = new JsonObject { ["Name"] = nombre };
                foreach (var clave in new[] { "DeckId", "DeckIdInternal" })
                {
                    var id = Texto(resumen[clave]);
                    if (id is null) continue;
                    copia[clave] = id;
                    propios.Add(id);
                }
                if (resumen["Attributes"] is JsonArray atributos)
                {
                    // Formato y fechas de última partida y última edición: con
                    // ellas la web ordena los mazos y marca de salida los recientes.
                    var utiles = new JsonArray();
                    foreach (var a in atributos.OfType<JsonObject>())
                    {
                        var nombreAtributo = Texto(a["name"])?.ToLowerInvariant();
                        if (nombreAtributo is "format" or "lastplayed" or "lastupdated") utiles.Add(a.DeepClone());
                    }
                    if (utiles.Count > 0) copia["Attributes"] = utiles;
                }
                lista.Add(copia);
            }
            salida[claveResumenes] = lista;
        }

        var claveListas = hook.ContainsKey("DecksInternal") ? "DecksInternal" : "Decks";
        if (hook[claveListas] is JsonObject listas)
        {
            var reducidas = new JsonObject();
            foreach (var (id, valor) in listas)
            {
                if (!propios.Contains(id) || valor is not JsonObject mazo) continue;
                var copia = new JsonObject();
                if (mazo["MainDeck"] is JsonNode principal) copia["MainDeck"] = principal.DeepClone();
                if (mazo["Sideboard"] is JsonNode banca) copia["Sideboard"] = banca.DeepClone();
                // El comandante de Brawl (1.26.4). lib/mtgaLog.ts lo lee de aquí desde
                // la 1.25.0, pero este recorte no lo copiaba: cada arranque de Arena
                // dejaba los mazos de Brawl en la web con 99 cartas y sin comandante
                // (visto el 2026-10-29 en cinco mazos del usuario; sólo lo conservaban
                // los que llegaron después por otra línea, al editarlos o jugarlos).
                if (mazo["CommandZone"] is JsonNode mando) copia["CommandZone"] = mando.DeepClone();
                reducidas[id] = copia;
            }
            salida[claveListas] = reducidas;
        }

        return salida.ToJsonString();
    }
}

// ─── mtgcorner.com — el vínculo de dispositivo ──────────────────────────────

internal sealed record RespuestaIniciar([property: JsonPropertyName("codigo")] string Codigo);

/// <summary>Lo que se manda a /api/mtga-device/token para canjear el código ya
/// confirmado por el token de este ordenador. <c>Nombre</c> es el del equipo,
/// para poder distinguirlos en la web.</summary>
internal sealed record PeticionToken(
    [property: JsonPropertyName("codigo")] string Codigo,
    [property: JsonPropertyName("nombre")] string? Nombre);

/// <summary>El token, que se enseña UNA sola vez: en el servidor sólo queda su
/// huella. Ver Vinculo.cs.</summary>
internal sealed record RespuestaToken([property: JsonPropertyName("token")] string? Token);
/// <summary>
/// El estado del código de vinculación. <c>Idioma</c> es el del SITIO donde se
/// confirmó ("es", "ja"…), no el de Windows: con él, el resto del proceso —esta
/// consola y la página de revisión— va en una sola lengua. Llega nulo si el
/// servidor todavía no lo guarda (sql/2026-09-16-mtga-device-idioma.sql).
/// </summary>
internal sealed record RespuestaEstado(
    [property: JsonPropertyName("confirmado")] bool Confirmado,
    [property: JsonPropertyName("idioma")] string? Idioma = null);

/// <summary>La respuesta de /api/mtga-import: con el paso de revisión, <c>pendiente</c>
/// y los recuentos; un servidor anterior, el resumen de lo guardado.</summary>
/// <summary>Lo que devuelve /api/puente/sinergias: grupos por regla con sus cartas.</summary>
internal sealed record RespuestaSinergias(
    [property: JsonPropertyName("fuente")] FuenteSimilares? Fuente,
    [property: JsonPropertyName("grupos")] GrupoSinergiaPuente[]? Grupos);

internal sealed record GrupoSinergiaPuente(
    [property: JsonPropertyName("regla")] string? Regla,
    [property: JsonPropertyName("sentido")] string? Sentido,
    [property: JsonPropertyName("cartas")] CartaSimilar[]? Cartas);

/// <summary>El resumen de la partida que devuelve /api/mtga-device/resumen.</summary>
/// <summary>La respuesta de /api/mtga-device/estadisticas (ver esa ruta).</summary>
internal sealed record RespuestaEstadisticas(
    [property: JsonPropertyName("total")] MarcadorEst? Total,
    [property: JsonPropertyName("hoy")] MarcadorEst? Hoy,
    [property: JsonPropertyName("racha")] RachaEst? Racha,
    [property: JsonPropertyName("ultimas")] bool[]? Ultimas,
    [property: JsonPropertyName("evolucion")] EvolucionEst? Evolucion,
    [property: JsonPropertyName("mazos")] MazoEstPuente[]? Mazos,
    [property: JsonPropertyName("rango")] RangoEst? Rango,
    [property: JsonPropertyName("escalera")] PeldanoEstPuente[]? Escalera,
    [property: JsonPropertyName("mazo")] MazoActualEst? Mazo,
    [property: JsonPropertyName("partidas")] PartidaEstPuente[]? Partidas = null,
    [property: JsonPropertyName("escaleraCompleta")] PeldanoCompletoPuente[]? EscaleraCompleta = null,
    [property: JsonPropertyName("iconos")] Dictionary<string, string>? Iconos = null,
    [property: JsonPropertyName("mazoArena")] string? MazoArena = null,
    [property: JsonPropertyName("mazosAnalisis")] MazoAnalisisPuente[]? MazosAnalisis = null,
    [property: JsonPropertyName("modos")] ModoEstPuente[]? Modos = null);
/// <summary>Un juego de Arena con partidas (lib/modosArena.ts en la web), con su nombre ya en tu idioma. Desde la 1.26.0.</summary>
internal sealed record ModoEstPuente(
    [property: JsonPropertyName("id")] string? Id, [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("ganadas")] int Ganadas, [property: JsonPropertyName("perdidas")] int Perdidas);
internal sealed record PartidaEstPuente([property: JsonPropertyName("cuando")] string? Cuando, [property: JsonPropertyName("gane")] bool Gane, [property: JsonPropertyName("mazo")] string? Mazo,
    [property: JsonPropertyName("modo")] string? Modo = null);
internal sealed record PeldanoCompletoPuente(
    [property: JsonPropertyName("antes")] int Antes, [property: JsonPropertyName("pos")] int Pos,
    [property: JsonPropertyName("clase")] string? Clase, [property: JsonPropertyName("nivel")] int Nivel,
    [property: JsonPropertyName("gane")] bool Gane, [property: JsonPropertyName("cuando")] string? Cuando,
    [property: JsonPropertyName("mazo")] string? Mazo, [property: JsonPropertyName("subio")] bool Subio,
    [property: JsonPropertyName("puesto")] int? Puesto = null, [property: JsonPropertyName("modo")] string? Modo = null);
internal sealed record MazoAnalisisPuente(
    [property: JsonPropertyName("nombre")] string? Nombre, [property: JsonPropertyName("ganadas")] int Ganadas, [property: JsonPropertyName("perdidas")] int Perdidas,
    [property: JsonPropertyName("actual")] bool Actual, [property: JsonPropertyName("analisis")] AnalisisPuente? Analisis);
internal sealed record AnalisisPuente(
    [property: JsonPropertyName("tierras")] int Tierras, [property: JsonPropertyName("medio")] double Medio,
    [property: JsonPropertyName("mano")] ManoEst? Mano, [property: JsonPropertyName("landDrops")] LandDropEst[]? LandDrops,
    [property: JsonPropertyName("curva")] ColumnaPuente[]? Curva);
internal sealed record ColumnaPuente([property: JsonPropertyName("cmc")] int Cmc, [property: JsonPropertyName("total")] int Total, [property: JsonPropertyName("tipos")] TipoPuente[]? Tipos);
internal sealed record TipoPuente([property: JsonPropertyName("tipo")] string? Tipo, [property: JsonPropertyName("n")] int N, [property: JsonPropertyName("cartas")] CartaCurvaPuente[]? Cartas);
internal sealed record CartaCurvaPuente([property: JsonPropertyName("nombre")] string? Nombre, [property: JsonPropertyName("n")] int N);
internal sealed record MarcadorEst([property: JsonPropertyName("ganadas")] int Ganadas, [property: JsonPropertyName("perdidas")] int Perdidas);
internal sealed record RachaEst([property: JsonPropertyName("gane")] bool Gane, [property: JsonPropertyName("n")] int N);
internal sealed record EvolucionEst([property: JsonPropertyName("porDia")] bool PorDia, [property: JsonPropertyName("puntos")] PuntoEstPuente[]? Puntos);
internal sealed record PuntoEstPuente(
    [property: JsonPropertyName("etiqueta")] string? Etiqueta, [property: JsonPropertyName("valor")] int Valor,
    [property: JsonPropertyName("ganadas")] int Ganadas, [property: JsonPropertyName("perdidas")] int Perdidas);
internal sealed record MazoEstPuente(
    [property: JsonPropertyName("nombre")] string? Nombre, [property: JsonPropertyName("ganadas")] int Ganadas, [property: JsonPropertyName("perdidas")] int Perdidas,
    [property: JsonPropertyName("ruta")] string? Ruta, [property: JsonPropertyName("actual")] bool Actual);
internal sealed record RangoEst([property: JsonPropertyName("clase")] string? Clase, [property: JsonPropertyName("nivel")] int? Nivel, [property: JsonPropertyName("temporada")] int? Temporada,
    [property: JsonPropertyName("puesto")] int? Puesto = null);
internal sealed record PeldanoEstPuente(
    [property: JsonPropertyName("posicion")] int Posicion, [property: JsonPropertyName("clase")] string? Clase,
    [property: JsonPropertyName("nivel")] int Nivel, [property: JsonPropertyName("gane")] bool Gane);
internal sealed record MazoActualEst(
    [property: JsonPropertyName("nombre")] string? Nombre, [property: JsonPropertyName("ruta")] string? Ruta,
    [property: JsonPropertyName("cartas")] int Cartas, [property: JsonPropertyName("tierras")] int Tierras,
    [property: JsonPropertyName("curva")] int[]? Curva, [property: JsonPropertyName("medio")] double Medio,
    [property: JsonPropertyName("mano")] ManoEst? Mano, [property: JsonPropertyName("landDrops")] LandDropEst[]? LandDrops,
    [property: JsonPropertyName("colores")] ColorEstPuente[]? Colores);
internal sealed record ManoEst([property: JsonPropertyName("pocas")] double Pocas, [property: JsonPropertyName("buenas")] double Buenas, [property: JsonPropertyName("muchas")] double Muchas);
internal sealed record LandDropEst([property: JsonPropertyName("turno")] int Turno, [property: JsonPropertyName("p")] double P);
internal sealed record ColorEstPuente([property: JsonPropertyName("color")] string? Color, [property: JsonPropertyName("fuentes")] int Fuentes, [property: JsonPropertyName("t3")] double T3);

internal sealed record RespuestaResumen(
    [property: JsonPropertyName("tono")] string? Tono,
    [property: JsonPropertyName("nota")] int? Nota,
    [property: JsonPropertyName("titular")] string? Titular,
    [property: JsonPropertyName("jugada")] JugadaPuente? Jugada,
    [property: JsonPropertyName("texto")] string? Texto,
    [property: JsonPropertyName("secciones")] SeccionResumen[]? Secciones,
    [property: JsonPropertyName("mazosRival")] MazoRivalPuente[]? MazosRival,
    [property: JsonPropertyName("compras")] CompraPuente[]? Compras);

/// <summary>La carta que decidió la partida, según el entrenador.</summary>
internal sealed record JugadaPuente(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("imagen")] string? Imagen,
    [property: JsonPropertyName("bando")] string? Bando,
    [property: JsonPropertyName("turno")] int? Turno,
    [property: JsonPropertyName("frase")] string? Frase);

/// <summary>Algo que comprar tras la partida (sellado de la edición o carta cara del rival), con su mejor precio y tienda.</summary>
internal sealed record CompraPuente(
    [property: JsonPropertyName("tipo")] string? Tipo,
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("imagen")] string? Imagen,
    [property: JsonPropertyName("precio")] string? Precio,
    [property: JsonPropertyName("tienda")] string? Tienda,
    [property: JsonPropertyName("logo")] string? Logo,
    [property: JsonPropertyName("ruta")] string? Ruta);

/// <summary>Un mazo nuestro (del meta o de la gente) que se parece a lo que jugó el rival.</summary>
internal sealed record MazoRivalPuente(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("tipo")] string? Tipo,
    [property: JsonPropertyName("coincidencias")] int Coincidencias,
    [property: JsonPropertyName("cartas")] string[]? Cartas,
    [property: JsonPropertyName("ruta")] string? Ruta,
    [property: JsonPropertyName("logo")] string? Logo,
    [property: JsonPropertyName("autor")] string? Autor,
    [property: JsonPropertyName("avatar")] string? Avatar,
    [property: JsonPropertyName("fecha")] string? Fecha = null);

internal sealed record SeccionResumen(
    [property: JsonPropertyName("clave")] string? Clave,
    [property: JsonPropertyName("parrafos")] string[]? Parrafos);

/// <summary>La partida que se manda para el resumen: lo mismo que Contexto.Partida, con nombres JSON.</summary>
internal sealed record ManoEnvio(
    [property: JsonPropertyName("cartas")] int[] Cartas,
    [property: JsonPropertyName("aceptada")] bool? Aceptada);

internal sealed record PartidaEnvio(
    [property: JsonPropertyName("manos")] ManoEnvio[] Manos,
    [property: JsonPropertyName("formato")] string? Formato,
    [property: JsonPropertyName("miMazo")] string? MiMazo,
    [property: JsonPropertyName("gane")] bool? Gane,
    [property: JsonPropertyName("razon")] string? Razon,
    [property: JsonPropertyName("turnos")] TurnoEnvio[] Turnos);

internal sealed record TurnoEnvio(
    [property: JsonPropertyName("n")] int N,
    [property: JsonPropertyName("activo")] string Activo,
    [property: JsonPropertyName("vidaYo")] int? VidaYo,
    [property: JsonPropertyName("vidaRival")] int? VidaRival,
    [property: JsonPropertyName("jugadasYo")] int[] JugadasYo,
    [property: JsonPropertyName("jugadasRival")] int[] JugadasRival,
    [property: JsonPropertyName("danoAYo")] int DanoAYo,
    [property: JsonPropertyName("danoARival")] int DanoARival,
    [property: JsonPropertyName("manoYo")] int[] ManoYo);

/// <summary>Lo que devuelve /api/puente/amenazas: los combos del rival montados en la mesa y a una carta.</summary>
internal sealed record RespuestaAmenazas(
    [property: JsonPropertyName("listos")] AmenazaPuente[]? Listos,
    [property: JsonPropertyName("casi")] AmenazaPuente[]? Casi,
    [property: JsonPropertyName("sinergias")] SinergiaRivalPuente[]? Sinergias);

/// <summary>Una sinergia entre cartas que el rival ha enseñado: la regla y sus cartas, con el papel de cada una.</summary>
internal sealed record SinergiaRivalPuente(
    [property: JsonPropertyName("regla")] string? Regla,
    [property: JsonPropertyName("cartas")] CartaSinergiaRival[]? Cartas,
    // Cómo se alimentan sus cartas, en una frase y en tu idioma (desde la web del 2026-10-10).
    [property: JsonPropertyName("resumen")] string? Resumen = null);

internal sealed record CartaSinergiaRival(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("imagen")] string? Imagen,
    [property: JsonPropertyName("precioUsd")] double? PrecioUsd,
    [property: JsonPropertyName("ruta")] string? Ruta,
    [property: JsonPropertyName("papel")] string? Papel,
    [property: JsonPropertyName("enMesa")] bool EnMesa);

/// <summary>Lo que devuelve /api/mtga-device/plan: el plan del entrenador de un mazo, sus cambios, partidas y enfrentamientos.</summary>
internal sealed record RespuestaPlanMazo(
    [property: JsonPropertyName("plan")] string? Plan,
    [property: JsonPropertyName("origen")] string? Origen,
    [property: JsonPropertyName("cambios")] string? Cambios,
    [property: JsonPropertyName("revisadoEn")] string? RevisadoEn,
    [property: JsonPropertyName("partidas")] PartidasPlan? Partidas,
    [property: JsonPropertyName("enfrentamientos")] EnfrentamientoPlan[]? Enfrentamientos);
internal sealed record PartidasPlan([property: JsonPropertyName("partidas")] int Partidas, [property: JsonPropertyName("ganadas")] int Ganadas);
internal sealed record EnfrentamientoPlan([property: JsonPropertyName("rival")] string? Rival, [property: JsonPropertyName("plan")] string? Plan);

/// <summary>Lo que devuelve /api/puente/combo-resumen: qué hace el combo, en una frase, o null.</summary>
internal sealed record RespuestaResumenCombo([property: JsonPropertyName("resumen")] string? Resumen);

internal sealed record AmenazaPuente(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("resultado")] string? Resultado,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("piezas")] PiezaAmenaza[]? Piezas,
    // Qué hace el combo, en una frase y en tu idioma (desde la web del 2026-10-10).
    [property: JsonPropertyName("resumen")] string? Resumen = null);

internal sealed record PiezaAmenaza(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("imagen")] string? Imagen,
    [property: JsonPropertyName("precioUsd")] double? PrecioUsd,
    [property: JsonPropertyName("ruta")] string? Ruta,
    [property: JsonPropertyName("enMesa")] bool EnMesa);

/// <summary>Lo que devuelve /api/puente/combos: de qué carta se parte y sus combos, cada uno con lo que produce y sus otras piezas.</summary>
internal sealed record RespuestaCombos(
    [property: JsonPropertyName("fuente")] FuenteSimilares? Fuente,
    [property: JsonPropertyName("combos")] ComboPuente[]? Combos);

internal sealed record ComboPuente(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("resultado")] string? Resultado,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("piezas")] CartaSimilar[]? Piezas);

/// <summary>Lo que devuelve /api/puente/similares: de qué carta se parte y las parecidas.</summary>
internal sealed record RespuestaSimilares(
    [property: JsonPropertyName("fuente")] FuenteSimilares? Fuente,
    [property: JsonPropertyName("cartas")] CartaSimilar[]? Cartas);

internal sealed record FuenteSimilares(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("ruta")] string? Ruta);

internal sealed record CartaSimilar(
    [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("imagen")] string? Imagen,
    [property: JsonPropertyName("precioUsd")] double? PrecioUsd,
    [property: JsonPropertyName("ruta")] string? Ruta);

/// <summary>Lo que devuelve /api/puente/carta/&lt;arena_id&gt;: el nombre para la columna.</summary>
internal sealed record CartaPuente([property: JsonPropertyName("nombre")] string? Nombre, [property: JsonPropertyName("imagen")] string? Imagen, [property: JsonPropertyName("ruta")] string? Ruta = null);

internal sealed record RespuestaImportar(
    [property: JsonPropertyName("pendiente")] string? Pendiente,
    [property: JsonPropertyName("mazos")] int? Mazos,
    [property: JsonPropertyName("coleccion")] int? Coleccion,
    [property: JsonPropertyName("cartasGuardadas")] int? CartasGuardadas,
    [property: JsonPropertyName("sinTraducir")] int? SinTraducir,
    [property: JsonPropertyName("comodinesGuardados")] bool? ComodinesGuardados,
    [property: JsonPropertyName("mazosGuardados")] string[]? MazosGuardados);

/// <summary>Lo que devuelve POST /api/mtga-device/copias: cuántas tienes de cada nombre pedido (sólo las que tienes).</summary>
internal sealed record RespuestaCopias([property: JsonPropertyName("copias")] Dictionary<string, int>? Copias);

/// <summary>Lo que devuelve GET /api/mtga-device/entrenador: las instrucciones del jugador para su entrenador y su tope.</summary>
internal sealed record RespuestaInstrucciones([property: JsonPropertyName("texto")] string? Texto, [property: JsonPropertyName("tope")] int? Tope);

/// <summary>Lo que devuelve /api/mtga-device/cartas: las cartas del mazo, con coste e ilustración.</summary>
internal sealed record RespuestaCartasMazo([property: JsonPropertyName("cartas")] CartaMazoPuente[]? Cartas);
internal sealed record CartaMazoPuente(
    [property: JsonPropertyName("arena")] int Arena, [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("coste")] string? Coste, [property: JsonPropertyName("cmc")] double Cmc,
    [property: JsonPropertyName("tierra")] bool Tierra, [property: JsonPropertyName("arte")] string? Arte);

/// <summary>Lo que devuelve GET /api/mtga-device/importacion: la lectura pendiente, lista para el diálogo.</summary>
internal sealed record RespuestaRevision(
    [property: JsonPropertyName("pendiente")] string? Pendiente,
    [property: JsonPropertyName("textos")] RotulosRevision? Rotulos,
    [property: JsonPropertyName("coleccion")] int Coleccion,
    [property: JsonPropertyName("coleccionTexto")] string? ColeccionTexto,
    [property: JsonPropertyName("mazos")] MazoRevision[]? Mazos);
internal sealed record RotulosRevision(
    [property: JsonPropertyName("titulo")] string? Titulo, [property: JsonPropertyName("intro")] string? Intro,
    [property: JsonPropertyName("recientes")] string? Recientes, [property: JsonPropertyName("todos")] string? Todos,
    [property: JsonPropertyName("ninguno")] string? Ninguno);
internal sealed record MazoRevision(
    [property: JsonPropertyName("arenaId")] string? ArenaId, [property: JsonPropertyName("nombre")] string? Nombre,
    [property: JsonPropertyName("estado")] string? Estado, [property: JsonPropertyName("etiqueta")] string? Etiqueta,
    [property: JsonPropertyName("detalle")] string? Detalle, [property: JsonPropertyName("marcado")] bool Marcado);

// ─── lo que espera /api/mtga-import (lib/mtgaLog.ts) ────────────────────────

internal sealed record CartaColeccion(
    [property: JsonPropertyName("arenaId")] int ArenaId,
    [property: JsonPropertyName("cantidad")] int Cantidad);

/// <summary>El cuerpo de /api/mtga-import. <c>FragmentosLog</c> son los trozos
/// del Player.log que analiza el servidor (ver <see cref="LogArena"/>).</summary>
internal sealed record PeticionImportar(
    // Nulo en cuanto el ordenador está vinculado: entonces quien dice quién
    // eres es la cabecera Authorization: Bearer (ver Vinculo.cs).
    [property: JsonPropertyName("codigo")] string? Codigo,
    [property: JsonPropertyName("comodines")] object? Comodines,
    [property: JsonPropertyName("mazos")] object[] Mazos,
    [property: JsonPropertyName("coleccion")] CartaColeccion[]? Coleccion,
    [property: JsonPropertyName("avisos")] string[] Avisos,
    [property: JsonPropertyName("fragmentosLog")] string? FragmentosLog,
    /// <summary>Que el servidor lo deje pendiente para elegir en el navegador, sin guardar.</summary>
    [property: JsonPropertyName("revisar")] bool Revisar
);
