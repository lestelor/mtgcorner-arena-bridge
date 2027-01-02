using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>
/// LA VERSIÓN AUTÓNOMA DEL PROGRAMA (2026-12-31; el encargo está en AUTONOMO.md).
///
/// Hasta el 2026-12-24 esto era un cliente de nuestra web, que preguntaba a una
/// IA que pagábamos nosotros. Esa puerta está cerrada. Ahora el programa lo hace
/// todo en el ordenador de quien lo usa: lee la partida del registro de Arena,
/// saca los datos de las cartas de la base del juego (CartasLocales.cs), hace
/// las cuentas (MesaConsejo.cs) y pregunta A LA IA DE LA PERSONA (Ia.cs). Sin
/// cuenta, sin vinculación y sin servidor nuestro.
///
/// Versión 1: el consejo de turno y el de la mano inicial, y el rastreador de
/// la biblioteca, que no necesita a nadie. Lo demás (importar, estadísticas,
/// combos, draft, resumen) dependía de la web y aquí no se enciende.
///
/// DOS ENTRADAS:
///  · sin argumentos, la ventana de configuración (<see cref="Configurar"/>):
///    conectar la IA, elegir modelo, probarla y dejar el programa de fondo;
///  · <c>--residente</c>, el modo de fondo (<see cref="ResidenteAutonomo"/>):
///    la columna sobre el juego y los consejos.
/// </summary>
internal static partial class Program
{
    /// <summary>Se está en la versión autónoma: los consejos se hacen aquí y no en la web.</summary>
    private static bool autonomo;

    /// <summary>
    /// Cuándo se pregunta a la IA: «turno» (al empezar cada turno), «pulsar»
    /// (sólo al pedirlo en la columna) o «no». Con una cuenta gratuita de
    /// OpenRouter, unas 50 preguntas al día, un consejo por turno gasta el cupo
    /// en una o dos partidas: por eso existe «pulsar», y es lo de salida ahí.
    /// </summary>
    private static string? modoConsejo;

    /// <summary>La carpeta donde se instaló el programa (null si aún no se ha instalado): ahí van también las listas.</summary>
    private static string? carpetaInstalacion;
    private static string CarpetaPorDefecto => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MTG Corner Arena Companion");
    private const string NOMBRE_EXE = "MtgCornerArenaCompanion.exe";

    private static async Task<int> MainAutonomo(string[] args)
    {
        autonomo = true;
        var ajustes = LeerAjustes();
        modoConsejo = ajustes.ModoConsejo ?? (ajustes.Consejo ? "turno" : null);
        if (ajustes.Tono is { } t && TONOS.Contains(t)) tonoActual = t;
        carpetaInstalacion = ajustes.CarpetaInstalacion;
        // Todo lo que guarda GuardarAjustes, leído ya: si no, guardar desde la configuración borraría lo demás.
        (primerUso, partidasVistas, opinionPreguntada, opinionVeces, opinionRespondida) =
            (ajustes.PrimerUso, ajustes.Partidas, ajustes.OpinionPreguntada, ajustes.OpinionVeces, ajustes.OpinionRespondida);

        if (args.Length > 0 && args[0] == "--licencia") return EscribirLicencia();
        if (args.Length > 0 && args[0] == "--arrancar-solo") return Inicio(true);
        if (args.Length > 0 && args[0] == "--no-arrancar-solo") return Inicio(false);
        if (args.Contains("--residente")) return await ResidenteAutonomo();
        // Talleres: los datos de unas cartas, una pregunta a la IA y un turno inventado.
        if (args.Length > 0 && args[0] == "--probar-cartas") return ProbarCartas(args.Skip(1));
        if (args.Length > 0 && args[0] == "--probar-ia") return await ProbarIa(args.Skip(1).Contains("razonar"));
        if (args.Length > 0 && args[0] == "--probar-amenazas") return await ProbarAmenazas(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-exportar") return ProbarExportar();
        // Lo que vería la ventana del programa (mazos guardados, comodines, enlaces de compra), por la consola.
        if (args.Length > 0 && args[0] == "--probar-casa") return await ProbarCasa(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-mazo") return await ProbarMazo(args.Skip(1).ToArray());
        // Talleres de la ventana: un mazo abierto (grupos, sinergias, combos) y el creador con la IA conectada, por la consola.
        if (args.Length > 0 && args[0] == "--probar-abrir") return ProbarAbrir(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-creador") return await ProbarCreador(args.Skip(1).ToArray());
        // Taller: el historial de partidas leído del registro de Arena (se apunta, como haría el programa) y su resumen.
        if (args.Length > 0 && args[0] == "--probar-mano") return ProbarMano(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-historial") return ProbarHistorial();
        if (args.Length > 0 && args[0] == "--probar-conexion") return ProbarConexion(int.TryParse(args.ElementAtOrDefault(1), out var segundos) ? segundos : 60);
        // Taller: los mazos recomendados de un formato, como los lee la ventana (de la web, o del fichero de MTGCORNER_RECOMENDADOS).
        // Taller: manda una sugerencia de verdad a la web de MTGCORNER_SITIO. Sin esa variable no manda nada.
        if (args.Length > 0 && args[0] == "--probar-sugerencia")
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MTGCORNER_SITIO"))) { Console.WriteLine("set MTGCORNER_SITIO first"); return 1; }
            Console.WriteLine(await CasaEnviarSugerencia(args.ElementAtOrDefault(1) ?? "", args.ElementAtOrDefault(2), CancellationToken.None) ? "sent" : "not sent");
            return 0;
        }
        if (args.Length > 0 && args[0] == "--probar-recomendados") return await ProbarRecomendados(args.ElementAtOrDefault(1) ?? "standard");
        // Taller: «--probar-constructor <fichero>» escribe ahí el paquete del último mazo visto, sin portapapeles ni navegador.
        if (args.Length > 1 && args[0] == "--probar-constructor")
        {
            mazoRecordado = LeerMazoRecordado();
            if (mazoRecordado is null) { Console.WriteLine("no deck remembered"); return 1; }
            var paquete = await PaqueteParaElConstructor(mazoRecordado.Nombre, mazoRecordado.Cartas.Select(c => (c.Grp, c.N)).ToArray());
            File.WriteAllText(args[1], paquete.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Console.WriteLine($"deck {mazoRecordado.Nombre}: {(paquete["mazo"]?["cartas"] as JsonArray)?.Count} cards | wildcards {paquete["comodines"]?.ToJsonString() ?? "none"} | collection {(paquete["coleccion"] as JsonArray)?.Count.ToString() ?? "not read"} | combos ready {(paquete["combos"]?["listos"] as JsonArray)?.Count}, one away {(paquete["combos"]?["a_una_carta"] as JsonArray)?.Count}");
            return 0;
        }
        // Taller: instala en la carpeta dada SIN tocar el arranque, los ajustes ni el menú Inicio (el acceso directo, dentro de esa carpeta).
        if (args.Length > 1 && args[0] == "--probar-instalar")
        {
            var copia = Instalar(args[1], acceso: false);
            var enlace = Path.Combine(args[1], "prueba.lnk");
            if (copia is not null) AccesoEnInicio(copia, enlace);
            Console.WriteLine($"installed: {copia ?? "FAILED"} | shortcut: {(File.Exists(enlace) ? new FileInfo(enlace).Length + " bytes" : "FAILED")} | lists: {CarpetaDeListas()}");
            return copia is null ? 1 : 0;
        }
        if (args.Length > 0 && args[0] == "--probar-turno") return await ProbarTurno(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-eleccion") return await ProbarEleccion(args.Skip(1).ToArray());
        if (args.Length > 0 && args[0] == "--probar-rival") return await ProbarRival();
        if (args.Length > 0 && args[0] == "--probar-avisos") return await ProbarAvisos();
        if (args.Length > 0 && args[0] == "--probar-mana") return await ProbarMana();
        // La ventana negra de antes, para quien la prefiera o si la ventana no puede salir.
        if (args.Contains("--consola")) { try { AllocConsole(); } catch { } return await Configurar(); }
        // Ver el asistente sin cambiar nada: «--probar-asistente [Modelos|Contesta|Entrenador|Hecho|Fallo|Clave|Navegador]».
        if (args.Length > 0 && args[0] == "--probar-asistente")
        {
            FigurasDeDentro();
            Asistente.Mostrar(tonoActual, ArrancaSolo(), FiguraDe, carpetaInstalacion ?? CarpetaPorDefecto, args.ElementAtOrDefault(1) ?? "Bienvenida");
            return 0;
        }
        // Un taller que aquí no existe NO abre el programa: «--probar-mesa» (que es del modo clásico) trajo la
        // ventana del usuario al frente en plena partida el 2027-01-01.
        if (args.Length > 0 && args[0].StartsWith("--probar-", StringComparison.Ordinal)) { Console.WriteLine("unknown workshop mode: " + args[0]); return 2; }
        // Abrir el programa: la primera vez, el asistente; después, su ventana de siempre (Casa.cs).
        return await AbrirPrograma();
    }

    /// <summary>La figura de un entrenador, ya en disco (ver FigurasDeDentro).</summary>
    private static string? FiguraDe(string tono)
    {
        lock (figurasEntrenador) return figurasEntrenador.TryGetValue(tono, out var f) ? f : null;
    }

    /// <summary>
    /// INSTALA EL PROGRAMA EN SU CARPETA (2027-01-01; el usuario: «se puede
    /// preguntar al usuario dónde quiere guardar el programa, por defecto en la
    /// carpeta donde se suelen guardar los programas, y que se pueda
    /// sobrescribir; los mazos y la colección, en un subdirectorio de esa
    /// carpeta»). Hasta ahora corría desde donde se hubiera descargado, casi
    /// siempre Descargas y con nombres como «… (33).exe».
    ///
    /// Copia este mismo ejecutable a la carpeta elegida, con su nombre de
    /// siempre, y deja un acceso en el menú Inicio. La de salida es la de los
    /// programas de un solo usuario (%LocalAppData%\Programs), que no pide
    /// permiso de administrador. Devuelve la ruta de la copia, o null si no se
    /// pudo: entonces sigue funcionando desde donde está.
    /// </summary>
    private static string? Instalar(string carpeta, bool acceso = true)
    {
        try
        {
            var origen = Environment.ProcessPath;
            // La copia de desarrollo (con su .dll al lado) no se instala: copiar sólo el .exe dejaría un programa roto.
            if (origen is null || !SeBastaSolo()) return null;
            Directory.CreateDirectory(carpeta);
            var destino = Path.Combine(carpeta, NOMBRE_EXE);
            if (!string.Equals(Path.GetFullPath(origen), Path.GetFullPath(destino), StringComparison.OrdinalIgnoreCase))
            {
                // El de fondo acaba de cerrarse y puede tardar un instante en soltar el fichero.
                for (var intento = 0; ; intento++)
                {
                    try { File.Copy(origen, destino, overwrite: true); break; }
                    catch (IOException) when (intento < 8) { Thread.Sleep(400); }
                }
            }
            carpetaInstalacion = carpeta;
            if (acceso) AccesoEnInicio(destino);
            return destino;
        }
        catch { return null; }
    }

    /// <summary>Un acceso directo en el menú Inicio, con el objeto de Windows que los crea (WScript.Shell). Si falla, no pasa nada.</summary>
    private static void AccesoEnInicio(string exe, string? enlace = null)
    {
        try
        {
            var menu = enlace ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MTG Corner Arena Companion.lnk");
            var tipo = Type.GetTypeFromProgID("WScript.Shell");
            if (tipo is null) return;
            var shell = Activator.CreateInstance(tipo);
            var acceso = tipo.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, [menu]);
            if (acceso is null) return;
            var t = acceso.GetType();
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, acceso, [exe]);
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, acceso, [Path.GetDirectoryName(exe)!]);
            t.InvokeMember("Description", BindingFlags.SetProperty, null, acceso, ["MTG Corner Arena Companion"]);
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, acceso, null);
        }
        catch { /* sin acceso directo */ }
    }

    // ── la ventana de configuración ───────────────────────────────────────

    private static string? LeerLinea()
    {
        try { return Console.ReadLine()?.Trim(); } catch { return null; }
    }

    private static async Task<int> Configurar()
    {
        Console.WriteLine();
        Textos.Linea("au_titulo");
        Textos.Linea("au_intro");
        Console.WriteLine();

        var conexion = Ia.Actual;
        if (conexion is not null)
        {
            Textos.Linea("au_conectada", Ia.Resumen(conexion));
            Textos.Linea("au_opciones_conectada");
            var tecla = (LeerLinea() ?? "").ToLowerInvariant();
            if (tecla == "d") { Ia.Borrar(); Textos.Linea("au_desconectada"); conexion = null; }
            else if (tecla == "c") conexion = null;
        }

        if (conexion is null)
        {
            conexion = await Conectar();
            if (conexion is null) return Esperar(1);
            Ia.Guardar(conexion);
            // De salida: con un modelo gratis de OpenRouter, sólo al pedirlo; con lo demás, cada turno.
            var gratis = conexion.Tipo == "openrouter" && conexion.Modelo.EndsWith(":free", StringComparison.Ordinal);
            modoConsejo = gratis ? "pulsar" : "turno";
            consejoActivo = true;
            GuardarAjustes();
            if (gratis) { Console.WriteLine(); Textos.Linea("au_cupo_openrouter"); }
            if (conexion.Tipo == "chatgpt") { Console.WriteLine(); Textos.Linea("au_chatgpt_plan"); }
        }

        // La prueba: que diga algo.
        Console.WriteLine();
        Textos.Linea("au_probando");
        try
        {
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var hola = await Ia.Preguntar($"Reply with ONE short friendly sentence in {IdiomaEnIngles()} to a Magic: The Gathering player, saying you are ready to coach. No preamble.", 400, tope.Token);
            Textos.Linea("au_dice", hola.Trim().Split('\n')[0]);
        }
        catch (ErrorIa e) { Textos.Linea("au_fallo", Textos.T(Ia.TextoDeError(e)) + $" ({e.Detalle})"); }
        catch (OperationCanceledException) { Textos.Linea("au_fallo", Textos.T("ia_error_red")); }

        Console.WriteLine();
        await OfrecerArranqueSolo();
        // El de fondo: si Windows arrancaba una copia anterior, ahora arranca ésta, y la vieja se cierra.
        RefrescarArranque();
        if (Environment.ProcessPath is { } exe) CerrarResidentesViejos(exe);
        if (!HayResidente()) LanzarResidente();
        Console.WriteLine();
        Textos.Linea("au_listo");
        return Esperar(0);
    }

    private static string IdiomaEnIngles() => Textos.Idioma switch
    {
        "es" => "Spanish", "de" => "German", "fr" => "French", "pt" => "Portuguese", "it" => "Italian", "ja" => "Japanese", "zh" => "Chinese", _ => "English",
    };

    /// <summary>Las tres maneras de poner la IA, en la ventana. null si no se llegó a conectar.</summary>
    private static async Task<Ia.Conexion?> Conectar()
    {
        Textos.Linea("au_elige");
        Textos.Linea("au_op1");
        Textos.Linea("au_op2");
        Textos.Linea("au_op3");
        Textos.Linea("au_elige_num");
        var opcion = LeerLinea();
        Console.WriteLine();
        using var tope = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        void AlAbrir(string url) { Textos.Linea("au_abriendo"); Console.WriteLine(url); Console.WriteLine(); Textos.Linea("au_esperando"); }
        try
        {
            switch (opcion)
            {
                case "1":
                {
                    var c = await Ia.EntrarConChatGpt(AlAbrir, tope.Token);
                    var modelo = ElegirModelo(await Ia.ModelosDeChatGpt(c, tope.Token));
                    return modelo is null ? null : c with { Modelo = modelo.Id };
                }
                case "2":
                {
                    var clave = await Ia.ClaveDeOpenRouter(AlAbrir, tope.Token);
                    var modelos = await Ia.ModelosDeOpenRouter(tope.Token);
                    var modelo = ElegirModelo(modelos);
                    if (modelo is null) return null;
                    // Si es gratis, los dos gratis siguientes de reserva: los gratuitos se saturan a menudo.
                    var reserva = modelo.Gratis ? modelos.Where(m => m.Gratis && m.Id != modelo.Id).Take(2).Select(m => m.Id).ToArray() : null;
                    return new Ia.Conexion("openrouter", modelo.Id, clave, "https://openrouter.ai/api/v1", Reserva: reserva);
                }
                case "3":
                {
                    Textos.Linea("au_pega_clave");
                    var clave = LeerLinea();
                    if (clave is not { Length: > 8 }) return null;
                    var porDefecto = Ia.UrlPorClave(clave);
                    Textos.Linea("au_pega_url", porDefecto);
                    var url = LeerLinea() is { Length: > 0 } u ? u : porDefecto;
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var destino) || destino.Scheme != "https") { Textos.Linea("au_fallo", url); return null; }
                    List<Ia.Modelo> modelos;
                    try { modelos = await Ia.ModelosDeClave(url, clave, tope.Token); } catch (ErrorIa e) when (e.Codigo == "otro") { modelos = []; }
                    var modelo = ElegirModelo(modelos);
                    return modelo is null ? null : new Ia.Conexion("clave", modelo.Id, clave, url.TrimEnd('/'));
                }
                default: return null;
            }
        }
        catch (ErrorIa e) { Textos.Linea("au_fallo", Textos.T(Ia.TextoDeError(e)) + $" ({e.Detalle})"); return null; }
        catch (OperationCanceledException) { Textos.Linea("au_fallo", Textos.T("ia_error_red")); return null; }
        catch (Exception e) { Textos.Linea("au_fallo", e.Message); return null; }
    }

    /// <summary>La lista de modelos numerada: Intro elige el primero. Sin lista, se escribe el nombre.</summary>
    private static Ia.Modelo? ElegirModelo(List<Ia.Modelo> modelos)
    {
        Console.WriteLine();
        if (modelos.Count == 0)
        {
            Textos.Linea("au_modelo_cual");
            return LeerLinea() is { Length: > 0 } nombre ? new Ia.Modelo(nombre, nombre, false) : null;
        }
        var lista = modelos.Take(20).ToList();
        Textos.Linea("au_modelos");
        for (var i = 0; i < lista.Count; i++)
            Console.WriteLine($"  {i + 1,2}  {lista[i].Nombre}{(lista[i].Gratis ? $"  ({Textos.T("au_gratis")})" : "")}");
        var elegido = LeerLinea();
        if (elegido is not { Length: > 0 }) return lista[0];
        if (int.TryParse(elegido, out var n) && n >= 1 && n <= lista.Count) return lista[n - 1];
        // Un nombre escrito a mano, esté o no en la lista.
        return modelos.FirstOrDefault(m => m.Id.Equals(elegido, StringComparison.OrdinalIgnoreCase)) ?? new Ia.Modelo(elegido, elegido, false);
    }

    // ── el modo de fondo ──────────────────────────────────────────────────

    /// <summary>La última mesa de la que se podía pedir consejo (inicio de tu fase principal o del turno del rival): la usa «Pedir consejo».</summary>
    private static (Contexto.Mesa Mesa, bool Rival)? ultimaMesa;
    /// <summary>Sube con cada consejo pedido: una respuesta que llega con otro ya en marcha se tira.</summary>
    private static int consejoEnCurso;
    /// <summary>Cuándo se avisó por última vez de un fallo de la IA, para no repetirlo cada turno.</summary>
    private static DateTime avisoFalloIa = DateTime.MinValue;

    /// <summary>
    /// LOS DOS ÚLTIMOS CONSEJOS, A LA VISTA (el usuario, 2026-12-31: «los consejos
    /// nuevos sobrescriben los antiguos; se podrían dejar los dos últimos, porque
    /// cuando tira el oponente desaparece y no sé qué hacer»). El de tu turno se
    /// iba al llegar el del turno del rival, o el «pensando» del siguiente. Ahora
    /// el anterior pasa a su propio hueco, encima del nuevo, y los dos duran un
    /// minuto. La fila «Último consejo» de la columna vuelve a sacar los dos.
    /// </summary>
    private static (string Titulo, string Texto)? consejoAnterior;
    private const int SEGUNDOS_CONSEJO = 60;

    /// <summary>
    /// EL DE AHORA ARRIBA Y EL DE ANTES DEBAJO, APAGADO (el usuario, 2027-01-01:
    /// «mejor el orden de los consejos poner el más reciente arriba, e ir
    /// desplazando los otros abajo», «y lo que ya no sean activos ponerlos con
    /// algún degradado, pero que se puedan leer»). El de antes ya no se vuelve a
    /// sacar con cada consejo si sigue en pantalla: entraba otra vez deslizándose.
    /// </summary>
    private static (string Titulo, string Texto)? anteriorEnPantalla;

    private static void MostrarAnterior()
    {
        if (consejoAnterior is not { } a) return;
        if (anteriorEnPantalla == a && Superposicion.RanuraAbierta("consejo-anterior")) return;
        anteriorEnPantalla = a;
        Superposicion.MostrarSinEsperar(a.Titulo, a.Texto, SEGUNDOS_CONSEJO, importante: true, avatar: FiguraEntrenador(), ranura: "consejo-anterior",
            opciones: new Superposicion.Opciones(Tenue: true));
    }

    /// <summary>El consejo (o el «pensando», que se mueve) arriba; debajo, sus cuentas; y al final el consejo de antes, apagado.</summary>
    private static void MostrarConsejoAutonomo(string titulo, string texto, string calculado, bool pensando = false)
    {
        if (texto.Length > 0)
            Superposicion.MostrarSinEsperar(titulo, texto, SEGUNDOS_CONSEJO, importante: true, avatar: FiguraEntrenador(),
                opciones: pensando ? new Superposicion.Opciones(Pensando: true) : null);
        if (calculado.Length > 0)
            Superposicion.MostrarSinEsperar(Textos.T("consejo_cuentas"), calculado, SEGUNDOS_CONSEJO, importante: true, avatar: FiguraEntrenador(), ranura: Superposicion.RANURA_CUENTAS);
        MostrarAnterior();
    }

    /// <summary>Apunta el consejo que se acaba de dar; el que había pasa a ser el anterior.</summary>
    private static void ApuntarConsejo(string titulo, string texto, string calculado, int turno)
    {
        if (ultimoConsejo is { } u && u.Titulo != titulo && u.Texto.Length > 0) consejoAnterior = (u.Titulo, u.Texto);
        ultimoConsejo = (titulo, texto, calculado, turno);
        refrescarColumna?.Invoke();
    }

    /// <summary>Sube con cada petición de elegir: una respuesta que llega con otra ya en marcha se tira.</summary>
    private static int eleccionEnCurso;

    /// <summary>
    /// ARENA PIDE ELEGIR («Discard a card.», «Sacrifice a creature.») Y EL
    /// ENTRENADOR PROPONE CUÁL (el usuario, 2027-01-01). Sólo con el consejo en
    /// «cada turno»: en «al pedirlo» cada pregunta cuenta y nadie la ha pedido.
    /// El aviso va en filas, como los demás: lo que pregunta Arena, qué elegir y
    /// por qué. Si la IA no contesta a tiempo o no dice nada que valga, el
    /// «pensando» se quita solo.
    /// </summary>
    private static async Task EleccionAutonoma(Contexto.Eleccion e)
    {
        if (EventoCompetitivo(Contexto.Evento) || modoConsejo != "turno" || Ia.Actual is null) return;
        try
        {
            var pregunta = await Task.Run(() => BaseArena.TextoDePrompt(e.Prompt));
            if (pregunta is null) return;
            var esta = Interlocked.Increment(ref eleccionEnCurso);
            var titulo = Textos.T("au_eleccion_titulo");
            var deArena = FilaDeAviso("consejo_l_arena", pregunta);
            Superposicion.MostrarSinEsperar(titulo, deArena + "\n" + FilaDeAviso("consejo_l_elige", Textos.T("ia_pensando")), 42, importante: true, avatar: FiguraEntrenador(), ranura: "eleccion",
                opciones: new Superposicion.Opciones(Pensando: true));
            string[] elige = [];
            var porQue = "";
            try
            {
                using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                (elige, porQue) = await ConsejoLocal.Eleccion(e.Mesa, pregunta, e.Cartas, e.Minimo, e.Maximo, e.Origen, Contexto.Formato, tonoActual, tope.Token);
            }
            catch (ErrorIa err) { ApuntarEnRegistro($"elegir «{pregunta}» -> fallo de la IA: {err.Codigo} {err.Detalle}"); AvisarFalloIa(err); }
            catch (OperationCanceledException) { ApuntarEnRegistro($"elegir «{pregunta}» -> la IA tardó más de 40 s"); }
            if (esta != Volatile.Read(ref eleccionEnCurso)) return;
            ApuntarEnRegistro($"elegir «{pregunta}» entre {e.Cartas.Length} -> {(elige.Length > 0 ? string.Join(", ", elige) + ": " + porQue : "(sin respuesta)")}");
            var texto = elige.Length > 0
                ? string.Join("\n", deArena, FilaDeAviso("consejo_l_elige", string.Join(", ", elige)), FilaDeAviso("consejo_l_porque", porQue))
                : deArena + "\n" + FilaDeAviso("consejo_l_elige", Textos.T("ia_sin_consejo"));
            Superposicion.MostrarSinEsperar(titulo, texto, elige.Length > 0 ? 30 : 6, importante: true, avatar: FiguraEntrenador(), ranura: "eleccion");
        }
        catch { /* sin consejo esta vez */ }
    }

    private static string EtiquetaModoConsejo() => Textos.T(modoConsejo switch { "turno" => "col_consejo_turno", "pulsar" => "col_consejo_pulsar", _ => "col_consejo_apagado" });

    private static async Task<int> ResidenteAutonomo()
    {
        try { ShowWindow(GetConsoleWindow(), 0); } catch { /* sin consola, mejor */ }
        using var unico = new Mutex(true, @"Local\MtgCornerArenaBridgeResidente", out var primero);
        if (!primero) return 0;

        var ajustes = LeerAjustes();
        consejoActivo = modoConsejo is "turno" or "pulsar";
        (primerUso, partidasVistas, opinionPreguntada, opinionVeces, opinionRespondida) =
            (ajustes.PrimerUso, ajustes.Partidas, ajustes.OpinionPreguntada, ajustes.OpinionVeces, ajustes.OpinionRespondida);
        if (primerUso is null) { primerUso = DateTime.UtcNow; GuardarAjustes(); }
        // Lo que se cambie en la ventana del programa (el entrenador, cuándo hay consejo) se recoge sin reiniciar.
        _ = Task.Run(VigilarAjustesDeFuera);
        // La página del constructor de mazos, abierta en este ordenador, puede pedir los mazos (ConexionWeb.cs).
        EncenderConexionWeb();

        Columna.Autonomo = true;
        Columna.ConstructorAutonomo = ConstructorEnLaWeb;
        // El último mazo visto, para que su fila salga nada más arrancar (como en el programa de antes).
        mazoRecordado = LeerMazoRecordado();
        Columna.EtiquetaConsejo = EtiquetaModoConsejo;
        Columna.EtiquetaIa = () => Ia.Actual is { } c ? Textos.T("col_ia", Ia.Resumen(c)) : Textos.T("col_ia_no");
        Columna.ConsejoActivo = () => consejoActivo;

        Columna.Iniciar(async (accion, dato) =>
        {
            switch (accion)
            {
                case Columna.Accion.Arranque:
                    Inicio(!ArrancaSolo(), lanzar: false);
                    Columna.Refrescar();
                    break;
                case Columna.Accion.Mano:
                    if (manoAviso is { } ma) Superposicion.MostrarSinEsperar(Textos.T("mul_titulo"), ma.Texto, 20, importante: true, avatar: FiguraEntrenador());
                    break;
                case Columna.Accion.UltimoConsejo:
                    // Pedido a mano: los dos vuelven a salir, también el de antes si ya se había ido.
                    if (ultimoConsejo is { } uc) { anteriorEnPantalla = null; MostrarConsejoAutonomo(uc.Titulo, uc.Texto, uc.Calculado); }
                    break;
                case Columna.Accion.Consejo:
                    // Cada turno, sólo al pedirlo, apagado, y vuelta.
                    modoConsejo = modoConsejo switch { "turno" => "pulsar", "pulsar" => "no", _ => "turno" };
                    consejoActivo = modoConsejo != "no";
                    GuardarAjustes();
                    refrescarColumna?.Invoke();
                    Columna.Refrescar();
                    Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("consejo_modo_" + modoConsejo), 10);
                    break;
                case Columna.Accion.PedirConsejo:
                    if (ultimaMesa is { } um) await ConsejoAutonomo(um.Mesa, um.Rival, pedido: true);
                    break;
                case Columna.Accion.Ia:
                    // La ventana del programa, en su propio proceso: ahí se cambia la IA, el entrenador y lo demás.
                    try { if (Environment.ProcessPath is { } exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); } catch { }
                    break;
                case Columna.Accion.Entrenador:
                    await EditarInstruccionesLocales();
                    break;
                // «Copiar de Arena»: la fila entera, todo; cada uno de sus tres botones, lo suyo (Casa.cs).
                case Columna.Accion.Copiar:
                case Columna.Accion.CopiarColeccion:
                case Columna.Accion.CopiarMazos:
                case Columna.Accion.CopiarComodines:
                    Columna.EnCurso("copiar");
                    try
                    {
                        await CopiarDeArena(accion switch
                        {
                            Columna.Accion.CopiarColeccion => "coleccion",
                            Columna.Accion.CopiarMazos => "mazos",
                            Columna.Accion.CopiarComodines => "comodines",
                            _ => "todo",
                        });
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
                case Columna.Accion.SinergiaRival:
                    if (dato is not null && int.TryParse(dato.Replace("sinrival:", ""), out var indiceSin))
                    {
                        Columna.EnCurso(dato);
                        try { await PanelSinergiaRival(indiceSin); }
                        finally { Columna.EnCurso(null); }
                    }
                    break;
                // «Abrir en el creador de mazos»: el mazo, los comodines, la colección y los combos a una carta, al constructor de la web.
                case Columna.Accion.Creador:
                    if (dato is not null)
                    {
                        Columna.EnCurso(dato);
                        try { await AbrirConstructor(); }
                        finally { Columna.EnCurso(null); }
                    }
                    break;
                // Una carta del desplegable del mazo (la columna manda «Similares»): su ventana, en la pestaña de combos.
                case Columna.Accion.Similares:
                case Columna.Accion.Combos:
                case Columna.Accion.Sinergias:
                    if (dato is not null)
                    {
                        // LA CARTA, EN EL PROGRAMA (el usuario, 2027-01-01, con la biblioteca de la columna: «lo
                        // mismo, que lleve al exe»): se abre en el mazo de ahora con esa carta a la vista, sus
                        // combos y sinergias marcados. Sin mazo conocido, la ventanita de siempre.
                        var enMazo = Contexto.Mazo ?? mazoRecordado?.Nombre;
                        var nombreCarta = int.TryParse(dato, out var grpCarta) ? BaseArena.Nombres([grpCarta]).GetValueOrDefault(grpCarta) : null;
                        if (enMazo is { Length: > 0 } && nombreCarta is { Length: > 0 }) { AbrirProgramaEnMazo(enMazo, nombreCarta); break; }
                        Columna.EnCurso(dato);
                        try { await PanelRelacionadasLocal(dato, accion == Columna.Accion.Sinergias ? "sinergias" : "combos"); }
                        finally { Columna.EnCurso(null); }
                    }
                    break;
                // «Mejorar», en la columna: el programa, en ese mazo (ver AbrirProgramaEnMazo).
                case Columna.Accion.Mejorar:
                    if (dato is { Length: > 0 }) AbrirProgramaEnMazo(dato);
                    break;
                case Columna.Accion.Version:
                    Columna.Olvidar("version");
                    Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("au_version", VersionPropia), 8);
                    break;
                case Columna.Accion.Salir:
                    Columna.Cerrar();
                    Environment.Exit(0);
                    break;
            }
        }, ArrancaSolo);

        void ActualizarColumna()
        {
            var filas = new List<(Columna.Accion, string, string)>();
            if (manoAviso is { } ma && Contexto.EnPartida && DateTime.UtcNow < ma.Hasta) filas.Add((Columna.Accion.Mano, "mano", ma.Corto));
            if (Contexto.EnPartida && ultimoConsejo is { } uc) filas.Add((Columna.Accion.UltimoConsejo, "ultimoconsejo", Textos.T("col_ultimo_consejo", uc.Turno)));
            if (Contexto.EnPartida && modoConsejo == "pulsar" && ultimaMesa is not null) filas.Add((Columna.Accion.PedirConsejo, "pedirconsejo", Textos.T("col_pedir_consejo")));
            if (Contexto.EnPartida) filas.Add((Columna.Accion.Consejo, "consejo", EtiquetaModoConsejo()));
            // EL MAZO, FUERA DE PARTIDA: su fila se despliega con las cartas y cada una abre la ventana de sus
            // combos y sinergias (el usuario, 2027-01-01; ver PanelRelacionadasLocal y MazoLocal.cs).
            if ((Contexto.Mazo ?? mazoRecordado?.Nombre) is { } mazo && !Contexto.EnPartida) filas.Add((Columna.Accion.Mejorar, mazo, Textos.T("col_mejorar", mazo)));
            // Los combos y las sinergias del rival, arriba del todo: es lo más urgente que puede decir la columna.
            lock (Amenazas)
            {
                for (var i = SinergiasRival.Count - 1; i >= 0; i--)
                    filas.Insert(0, (Columna.Accion.SinergiaRival, $"sinrival:{i}", Textos.T("col_sinergia_rival", NombreRegla(SinergiasRival[i].Regla))));
                for (var i = 0; i < Amenazas.Count; i++)
                    filas.Insert(0, (Columna.Accion.Amenaza, $"amenaza:{i}", Textos.T(Amenazas[i].Lista ? "col_amenaza" : "col_amenaza_casi", Amenazas[i].Combo.Resultado ?? "")));
            }
            Columna.SoloContexto(Contexto.EnPartida && filas.Count > 0);
            Columna.FilasDeContexto(filas.ToArray());
        }
        refrescarColumna = ActualizarColumna;
        Columna.AlPulsarFuera = PanelCartas.CerrarPorClicFuera;

        Contexto.Cambio += ActualizarColumna;
        Contexto.Cambio += CargarCartasMazoLocal;
        // Los mazos que Arena va enseñando se recuerdan: son los que saca «Copiar mis mazos».
        Contexto.Cambio += RecordarMazo;
        Contexto.BibliotecaCambio += ActualizarRastreador;
        Contexto.Cambio += ActualizarRastreador;
        Contexto.ManoNueva += ConsejoMulligan;
        Contexto.MiFasePrincipal += mesa => _ = ConsejoAutonomo(mesa, rival: false, pedido: false);
        Contexto.TurnoDelRival += mesa => _ = ConsejoAutonomo(mesa, rival: true, pedido: false);
        // Arena pide descartar, sacrificar o escoger: el entrenador propone cuál.
        Contexto.TeTocaElegir += e => _ = EleccionAutonoma(e);
        // Empieza tu primer turno: la fila de la mano ya no hace falta.
        Contexto.MiFasePrincipal += _ => { Interlocked.Increment(ref manoEnCurso); if (manoAviso is not null) { manoAviso = null; Columna.Olvidar("mano"); refrescarColumna?.Invoke(); } };
        Contexto.PartidaAcabada += () => { ultimoConsejo = null; consejoAnterior = null; ultimaMesa = null; Interlocked.Increment(ref consejoEnCurso); refrescarColumna?.Invoke(); };
        Contexto.PartidaAcabada += Superposicion.CerrarAvisosDePartida;
        // Los combos y las sinergias del rival, y tus combos (AmenazasLocales.cs).
        Contexto.Cambio += () => VigilarAmenazas(null, ActualizarColumna);
        Contexto.Cambio += () => VigilarMisCombos(null);
        Contexto.PartidaAcabada += ApuntarMano;
        Contexto.PartidaAcabada += OfrecerMazoDelRival;
        Contexto.PartidaAcabada += () =>
        {
            partidasVistas++;
            GuardarAjustes();
            if (Contexto.UltimaPartida?.Gane == true) victoriasSesion++;
            else if (Contexto.UltimaPartida?.Gane == false) derrotasSesion++;
            Columna.Marcador(victoriasSesion, derrotasSesion);
        };

        FigurasDeDentro();
        Superposicion.Entrenador = DatosEntrenador;
        ConectarCambioDeEntrenador();
        Superposicion.Hablar = () => _ = Task.Run(EditarInstruccionesLocales);

        var rutaRegistro = Path.Combine(LogArena.Carpeta(), "Player.log");
        (victoriasSesion, derrotasSesion) = Contexto.MarcadorDelRegistro(rutaRegistro);
        Columna.Marcador(victoriasSesion, derrotasSesion);
        Contexto.RegistroReiniciado += () => { victoriasSesion = derrotasSesion = 0; Columna.Marcador(0, 0); };
        ActualizarColumna();
        Contexto.Iniciar(rutaRegistro);
        // El historial de partidas (Historial.cs): lo jugado antes de abrir el programa y, después, cada partida al acabar
        // (unos segundos más tarde, cuando Arena ya ha escrito el resultado y el rango nuevo).
        _ = Task.Run(() => Historial.PonerseAlDia());
        Contexto.PartidaAcabada += () => _ = Task.Run(async () => { await Task.Delay(5000); Historial.PonerseAlDia(); });

        while (true)
        {
            while (!LectorArena.ArenaAbierto()) await Task.Delay(TimeSpan.FromSeconds(20));
            if (Ia.Actual is null)
                // Sin IA conectada no hay consejo: se dice dónde se pone.
                Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_conecta_ia", Textos.T("col_ia_no")), 20);
            else _ = Saludar();
            while (LectorArena.ArenaAbierto()) await Task.Delay(TimeSpan.FromSeconds(30));
        }
    }

    /// <summary>Lo del rival, calculado aquí: las sinergias entre lo que ha enseñado y los combos de su mesa.</summary>
    private static async Task<RespuestaAmenazas?> AmenazasDelRivalLocales(CancellationToken ct)
    {
        var mesa = Contexto.MesaRival;
        var vistas = Contexto.VistasRival;
        var sinergias = await Task.Run(() => AmenazasLocales.Sinergias(mesa, vistas), ct);
        // LAS FOTOS DE SUS CARTAS, de una sola pregunta a Scryfall y no de una por carta: el aviso las
        // enseña en miniatura (el usuario, 2027-01-01: «cuando haya un combo o demás estaría bien que
        // se enseñasen las cartas»). Lo ya preguntado no se vuelve a preguntar.
        try
        {
            var nombres = sinergias.SelectMany(s => s.Cartas ?? []).Select(c => c.Nombre).Where(n => n is { Length: > 0 }).Select(n => n!).ToArray();
            if (nombres.Length > 0)
            {
                var fichas = await MazoLocal.PorNombre(nombres, ct);
                sinergias = sinergias.Select(s => s with
                {
                    Cartas = (s.Cartas ?? []).Select(c => c.Nombre is { } n && fichas.TryGetValue(n, out var f) && f.Imagen is not null ? c with { Imagen = f.Imagen } : c).ToArray(),
                }).ToArray();
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* sin fotos nuevas, las de siempre */ }
        var (listos, casi) = await FotosDeLosCombos(await AmenazasLocales.Combos(mesa, [], propio: false, Contexto.Formato, ct), ct);
        return new RespuestaAmenazas(listos, casi, sinergias);
    }

    /// <summary>
    /// Las fotos de las piezas de unos combos, de Scryfall y de una sola
    /// pregunta. Las de Commander Spellbook son WebP y Windows no las pinta: el
    /// aviso del combo salía con el hueco de las cartas vacío (el usuario,
    /// 2027-01-01). Sólo los primeros, que son los que se avisan.
    /// </summary>
    private static async Task<(AmenazaPuente[] Listos, AmenazaPuente[] Casi)> FotosDeLosCombos((AmenazaPuente[] Listos, AmenazaPuente[] Casi) combos, CancellationToken ct)
    {
        Dictionary<string, MazoLocal.Ficha> fotos;
        try
        {
            var nombres = combos.Listos.Concat(combos.Casi).Take(5).SelectMany(a => a.Piezas ?? []).Select(p => p.Nombre).Where(n => n is { Length: > 0 }).Select(n => n!);
            fotos = await MazoLocal.PorNombre(nombres, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { fotos = new(StringComparer.OrdinalIgnoreCase); }
        AmenazaPuente Con(AmenazaPuente a) => a with
        {
            Piezas = (a.Piezas ?? []).Select(p => p with { Imagen = p.Nombre is { } n && fotos.TryGetValue(n, out var ficha) ? ficha.Imagen : null }).ToArray(),
        };
        return (combos.Listos.Select(Con).ToArray(), combos.Casi.Select(Con).ToArray());
    }

    /// <summary>Tus combos: listos con lo que tienes en mesa, mano y zona de mando, o a una carta que está en tu mazo.</summary>
    private static async Task<RespuestaAmenazas?> MisCombosLocales(CancellationToken ct)
    {
        var (listos, casi) = await FotosDeLosCombos(await AmenazasLocales.Combos(Contexto.MisCartas, Contexto.CartasMazo.Select(c => c.Grp).ToArray(), propio: true, Contexto.Formato, ct), ct);
        return new RespuestaAmenazas(listos, casi, []);
    }

    /// <summary>
    /// La frase de qué hace un combo, con la IA de la persona. Sólo con el consejo
    /// en «cada turno»: en «al pedirlo» cada pregunta cuenta, y el aviso ya dice
    /// las cartas y el resultado.
    /// </summary>
    private static async Task<string?> ResumenComboLocal(AmenazaPuente combo, bool propio)
    {
        if (modoConsejo != "turno") return null;
        using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        return await AmenazasLocales.Resumen(combo, propio, IdiomaEnIngles(), tope.Token);
    }

    /// <summary>Las figuras de los tres entrenadores van dentro del programa: se dejan en disco una vez para los avisos.</summary>
    private static void FigurasDeDentro()
    {
        try
        {
            var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MtgCornerArenaBridge", "entrenadores");
            Directory.CreateDirectory(carpeta);
            foreach (var t in TONOS)
            {
                var destino = Path.Combine(carpeta, $"entrenador-{t}.png");
                if (!File.Exists(destino))
                {
                    using var recurso = Assembly.GetExecutingAssembly().GetManifestResourceStream($"entrenador-{t}.png");
                    if (recurso is null) continue;
                    using var salida = File.Create(destino);
                    recurso.CopyTo(salida);
                }
                lock (figurasEntrenador) figurasEntrenador[t] = destino;
            }
        }
        catch { /* sin figuras, los avisos salen igual */ }
    }

    /// <summary>Las cartas del desplegable del mazo, con cuántas lleva de cada una: para marcar en la ventana las que ya están en el mazo.</summary>
    private static List<Columna.CartaMazo> cartasDelDesplegable = [];

    /// <summary>
    /// Las cartas del mazo de ahora, de la base de Arena: para el rastreador,
    /// las cuentas de la mano y el desplegable del mazo en la columna. Sin mazo
    /// de Arena todavía, las del último recordado, y ésas sólo para el
    /// desplegable (nunca para el rastreador ni el consejo).
    ///
    /// Salen en seguida con nombre y coste; las ilustraciones llegan después,
    /// de Scryfall: una pregunta por mazo (por nombres, de 75 en 75) y las
    /// fotos de su almacén, que se quedan en disco.
    /// </summary>
    private static void CargarCartasMazoLocal()
    {
        var recordado = Contexto.Mazo is null && mazoRecordado is not null;
        var cartas = recordado ? mazoRecordado!.Cartas.Select(c => (c.Grp, c.N)).ToArray() : Contexto.CartasMazo;
        var firma = string.Join(",", cartas.Select(c => $"{c.Grp}x{c.N}"));
        if (firma == firmaCartasMazo) return;
        firmaCartasMazo = firma;
        _ = Task.Run(async () =>
        {
            var datos = CartasLocales.De(cartas.Select(c => c.Grp));
            var lista = cartas.Where(c => datos.ContainsKey(c.Grp))
                .Select(c => new Columna.CartaMazo(c.Grp, c.N, datos[c.Grp].Nombre, datos[c.Grp].Coste, datos[c.Grp].Cmc, datos[c.Grp].Tierra, null)).ToList();
            if (firma != firmaCartasMazo) return;
            void Poner(List<Columna.CartaMazo> l)
            {
                cartasDelDesplegable = l;
                Columna.CartasDelMazo(l);
                if (!recordado) { cartasDelMazoActual = l; ActualizarRastreador(); }
            }
            Poner(lista);
            try
            {
                var fichas = await MazoLocal.PorNombre(lista.Select(c => c.Nombre));
                if (fichas.Count == 0 || firma != firmaCartasMazo) return;
                var conArte = new List<Columna.CartaMazo>();
                foreach (var tanda in lista.Chunk(8))
                    conArte.AddRange(await Task.WhenAll(tanda.Select(async c =>
                        fichas.TryGetValue(c.Nombre, out var f) && await BajarImagen(f.Arte) is { } arte ? c with { Arte = arte, Imagen = f.Imagen } : c)));
                if (firma == firmaCartasMazo) Poner(conArte);
            }
            catch { /* sin ilustraciones, la lista sale igual */ }
        });
    }

    /// <summary>
    /// LA VENTANA DE UNA CARTA DEL MAZO: sus combos y sus sinergias, sin nuestra
    /// web (ver MazoLocal.cs). La misma ventana del programa de antes, con dos
    /// pestañas en vez de tres: sale en seguida con la carta y lo de cada
    /// pestaña se carga dentro.
    /// </summary>
    private static async Task<bool> PanelRelacionadasLocal(string arena, string pestana)
    {
        try
        {
            if (!int.TryParse(arena.Split(':')[0], out var grp) || !CartasLocales.De([grp]).TryGetValue(grp, out var carta)) return false;
            var ficha = (await MazoLocal.PorNombre([carta.Nombre])).GetValueOrDefault(carta.Nombre);
            var imagen = await BajarImagen(ficha?.Imagen);
            PanelCartas.AlAbrir = AbrirDelPanel;
            PanelCartas.MostrarRelacionadas(new PanelCartas.Relacionadas(
                carta.Nombre, imagen, ficha?.Pagina ?? MazoLocal.PaginaDe(carta.Nombre), pestana,
                (p, formato) => SeccionesLocales(carta, p, formato),
                p => Textos.T(p == "combos" ? "panel_sin_combos" : "panel_sin_sinergias"),
                p => Abrir(p == "combos"
                    ? "https://commanderspellbook.com/search/?q=" + Uri.EscapeDataString($"card:\"{carta.Nombre}\"")
                    : MazoLocal.PaginaDe(carta.Nombre)),
                Contexto.Formato));
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Lo de una pestaña de esa ventana, con las imágenes ya en disco: cada
    /// combo con lo que consigue de rótulo (pulsable: su página de Commander
    /// Spellbook) y sus otras piezas; cada sinergia con su regla de rótulo
    /// (pulsable: la búsqueda entera en Scryfall). Sobre cada carta, cuántas
    /// llevas ya en el mazo. Vacía si no hay nada; null si falló.
    /// </summary>
    private static async Task<IReadOnlyList<PanelCartas.Seccion>?> SeccionesLocales(CartaArena carta, string pestana, string? formato)
    {
        try
        {
            async Task<PanelCartas.Carta[]> Bajar(IEnumerable<(string Nombre, string? Imagen, string? Ruta, double? Precio)> cartas)
            {
                var bajadas = await Task.WhenAll(cartas.Select(async c => (c, Fichero: await BajarImagen(c.Imagen))));
                return bajadas.Where(b => b.Fichero is not null).Select(b => new PanelCartas.Carta(b.c.Nombre, b.Fichero!, b.c.Ruta, b.c.Precio)).ToArray();
            }
            var secciones = new List<PanelCartas.Seccion>();
            if (pestana == "combos")
            {
                var combos = await MazoLocal.Combos(carta.Nombre, formato, CartasLocales.EstaEnArena);
                if (combos is null) return null;
                foreach (var c in combos)
                {
                    var cartas = await Bajar(c.Piezas.Select(p => (p.Nombre, p.Imagen, (string?)MazoLocal.PaginaDe(p.Nombre), (double?)null)));
                    if (cartas.Length > 0) secciones.Add(new PanelCartas.Seccion(c.Resultado, c.Url, cartas));
                }
            }
            else
            {
                var primera = carta.Nombre.Split(" // ")[0];
                foreach (var (regla, da, consulta) in AmenazasLocales.ParaCarta(carta))
                {
                    var entera = $"{consulta} game:arena{(formato is { Length: > 0 } ? " f:" + formato : "")} -!\"{primera}\"";
                    var fichas = await MazoLocal.Buscar(entera);
                    if (fichas is null) return null;
                    var cartas = await Bajar(fichas.Take(10).Select(f => (f.Nombre, f.Imagen, f.Pagina, f.Usd)));
                    if (cartas.Length > 0)
                        secciones.Add(new PanelCartas.Seccion(Textos.T(da ? "panel_sin_pagan" : "panel_sin_dan", NombreRegla(regla)),
                            "https://scryfall.com/search?order=edhrec&q=" + Uri.EscapeDataString(entera), cartas));
                }
            }
            var enMazo = cartasDelDesplegable.GroupBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(c => c.N), StringComparer.OrdinalIgnoreCase);
            if (enMazo.Count == 0) return secciones;
            return secciones.Select(s => s with { Cartas = s.Cartas.Select(c => enMazo.TryGetValue(c.Nombre, out var n) ? c with { Copias = n } : c).ToArray() }).ToList();
        }
        catch { return null; }
    }

    /// <summary>
    /// Taller: «--probar-mazo &lt;grp&gt; [formato]» escribe los combos y las
    /// sinergias de una carta, sin abrir ventanas; «--probar-mazo reglas» pasa
    /// por Scryfall cada búsqueda de las reglas; «--probar-mazo fotos» baja
    /// tres fotos por nombre a la vez (lo que hace el aviso de una sinergia).
    /// </summary>
    private static async Task<int> ProbarMazo(string[] args)
    {
        if (args.ElementAtOrDefault(0) == "reglas")
        {
            foreach (var (regla, lado, consulta) in AmenazasLocales.TodasLasConsultas())
            {
                var r = await MazoLocal.Buscar(consulta + " game:arena f:standard");
                Console.WriteLine($"{regla,-15} {lado,-10} {(r is null ? "FAILED  " + consulta : r.Count + " cards: " + string.Join(", ", r.Take(3).Select(f => f.Nombre)))}");
            }
            return 0;
        }
        if (args.ElementAtOrDefault(0) == "fotos")
        {
            var fotos = await Task.WhenAll(new[] { "Lord Skitter, Sewer King", "Infestation Sage", "Village Rites" }
                .Select(n => BajarImagen("https://api.scryfall.com/cards/named?format=image&version=small&exact=" + Uri.EscapeDataString(n))));
            Console.WriteLine("photos by name: " + string.Join(", ", fotos.Select(f => f is null ? "FAILED" : new FileInfo(f).Length + " bytes")));
            return 0;
        }
        if (!int.TryParse(args.ElementAtOrDefault(0), out var grp) || !CartasLocales.De([grp]).TryGetValue(grp, out var carta)) { Console.WriteLine("unknown card"); return 1; }
        Console.WriteLine($"{carta.Nombre} | {carta.Tipo}");
        foreach (var pestana in new[] { "combos", "sinergias" })
        {
            var secciones = await SeccionesLocales(carta, pestana, args.ElementAtOrDefault(1));
            Console.WriteLine($"== {pestana}: {(secciones is null ? "FAILED" : secciones.Count + " sections")}");
            foreach (var s in secciones ?? [])
                Console.WriteLine($"  {s.Rotulo} | {s.Ruta}\n    " + string.Join(", ", s.Cartas.Select(c => c.Nombre + (c.Copias > 0 ? $" x{c.Copias}" : "") + (c.PrecioUsd is { } p ? $" ${p}" : ""))));
        }
        return 0;
    }

    // ── la colección, como texto ──────────────────────────────────────────

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr dueno);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint formato, IntPtr datos);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool CloseClipboard();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr mem);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr mem);

    /// <summary>Deja un texto en el portapapeles de Windows (CF_UNICODETEXT), sin WinForms.</summary>
    private static bool AlPortapapeles(string texto)
    {
        for (var intento = 0; intento < 5; intento++)
        {
            if (!OpenClipboard(IntPtr.Zero)) { Thread.Sleep(60); continue; }
            try
            {
                EmptyClipboard();
                var bytes = System.Text.Encoding.Unicode.GetBytes(texto + "\0");
                var mem = GlobalAlloc(0x0002 /* GMEM_MOVEABLE */, (UIntPtr)bytes.Length);
                if (mem == IntPtr.Zero) return false;
                var p = GlobalLock(mem);
                System.Runtime.InteropServices.Marshal.Copy(bytes, 0, p, bytes.Length);
                GlobalUnlock(mem);
                return SetClipboardData(13 /* CF_UNICODETEXT */, mem) != IntPtr.Zero;
            }
            finally { CloseClipboard(); }
        }
        return false;
    }

    /// <summary>Cada carta como la exporta Arena («4 Lightning Bolt (STA) 42»), por orden de nombre. Los nombres salen de la base del juego.</summary>
    private static List<string> LineasDeCartas(IReadOnlyDictionary<int, int> cuantas)
    {
        var lineas = new List<(string Nombre, string Linea)>();
        foreach (var tanda in cuantas.Keys.Where(g => g > 0).Chunk(500))
            foreach (var f in BaseArena.Filas(
                "select c.GrpId, (select Loc from Localizations_enUS where LocId = c.TitleId order by Formatted limit 1), c.ExpansionCode, c.CollectorNumber " +
                $"from Cards c where c.GrpId in ({string.Join(",", tanda)})", 4))
            {
                if (!int.TryParse(f[0], out var grp) || f[1] is not { Length: > 0 } nombre) continue;
                var edicion = f[2] is { Length: > 0 } set ? $" ({set})" + (f[3] is { Length: > 0 } n ? " " + n : "") : "";
                lineas.Add((nombre, $"{cuantas[grp]} {nombre}{edicion}"));
            }
        return lineas.OrderBy(l => l.Nombre, StringComparer.OrdinalIgnoreCase).Select(l => l.Linea).ToList();
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint banderas, IntPtr token, out IntPtr ruta);

    /// <summary>La carpeta de Descargas de la persona (puede estar movida de sitio: se le pregunta a Windows).</summary>
    private static string CarpetaDeDescargas()
    {
        try
        {
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0 && p != IntPtr.Zero)
            {
                var ruta = System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
                System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p);
                if (ruta is { Length: > 0 }) return ruta;
            }
        }
        catch { /* la de siempre */ }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>
    /// Dónde se guardan las listas de la colección y de los mazos: en «Lists»,
    /// dentro de la carpeta donde se instaló el programa (el usuario,
    /// 2027-01-01: «los mazos y colección se pueden guardar en ese directorio o
    /// un subdirectorio de esa carpeta»). Si aún no se ha instalado, en Descargas.
    /// </summary>
    private static string CarpetaDeListas()
    {
        if (carpetaInstalacion is { Length: > 0 } c && Directory.Exists(c)) return Path.Combine(c, "Lists");
        return CarpetaDeDescargas();
    }

    /// <summary>
    /// Guarda un texto en la carpeta de las listas (ver CarpetaDeListas; antes, el usuario, 2027-01-01: «que el
    /// directorio de descarga de las colecciones y las cartas de Arena sea el
    /// directorio de descarga») y lo deja en el portapapeles. Devuelve la ruta
    /// (o "") y si se copió.
    /// </summary>
    private static (string Fichero, bool Copiado) GuardarYCopiar(string nombre, string texto, bool abrirCarpeta = true)
    {
        var fichero = "";
        try
        {
            var carpeta = CarpetaDeListas();
            Directory.CreateDirectory(carpeta);
            fichero = Path.Combine(carpeta, nombre);
            File.WriteAllText(fichero, texto);
        }
        catch { fichero = ""; }
        var copiado = AlPortapapeles(texto);
        // Y la carpeta abierta con el fichero señalado, si no se está en plena partida.
        if (abrirCarpeta && fichero.Length > 0 && !Contexto.EnPartida)
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + fichero + "\"") { UseShellExecute = true }); } catch { }
        return (fichero, copiado);
    }

    // ── el constructor de mazos de la web ─────────────────────────────────

    /// <summary>
    /// ¿ESTÁ YA LA WEB PARA RECIBIRLO? La fila «Abrir en el creador de mazos»
    /// sólo sale cuando el constructor de mtgcorner.com sabe leer el paquete
    /// (su parte está en el otro repositorio: ver CONSTRUCTOR-ARENA.md allí).
    /// Publicado el 2027-01-01. Con false sólo saldría con la variable de
    /// entorno MTGCORNER_CONSTRUCTOR=1.
    /// </summary>
    private static readonly bool CONSTRUCTOR_LISTO = true;
    private static bool ConstructorEnLaWeb => CONSTRUCTOR_LISTO || Environment.GetEnvironmentVariable("MTGCORNER_CONSTRUCTOR") == "1";

    /// <summary>La dirección del constructor en cada idioma (i18n/pathnames.ts de la web, «/builder»).</summary>
    private static readonly Dictionary<string, string> RUTA_CONSTRUCTOR = new()
    {
        ["en"] = "/deck-builder", ["es"] = "/es/constructor-de-mazos", ["de"] = "/de/deckbuilder", ["fr"] = "/fr/constructeur-de-deck",
        ["pt"] = "/pt/construtor-de-baralhos", ["it"] = "/it/costruttore-di-mazzi", ["ja"] = "/ja/deck-builder", ["zh"] = "/zh/deck-builder",
    };

    /// <summary>
    /// La página del constructor, en el idioma del programa, con el nombre del
    /// mazo detrás de «#arena=»: la página se lo pide al programa ella sola
    /// (ConexionWeb.cs). Lo del portapapeles queda por si no puede. Lo de detrás
    /// de # no sale del navegador: a nuestro servidor no le llega.
    /// </summary>
    private static string PaginaDelConstructor(string mazo) =>
        Sitio + RUTA_CONSTRUCTOR.GetValueOrDefault(Textos.Idioma, "/deck-builder") + "#arena=" + Uri.EscapeDataString(mazo);

    /// <summary>Los cuatro comodines, del registro de Arena (los deja al iniciar sesión); null si no están.</summary>
    private static JsonObject? ComodinesDelRegistro()
    {
        try
        {
            var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Wizards Of The Coast", "MTGA");
            foreach (var nombre in new[] { "Player.log", "Player-prev.log" })
            {
                var fichero = Path.Combine(carpeta, nombre);
                if (!File.Exists(fichero)) continue;
                string texto;
                // Arena lo tiene abierto para escribir: se lee compartiéndolo.
                using (var f = new FileStream(fichero, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var l = new StreamReader(f)) texto = l.ReadToEnd();
                var m = Regex.Matches(texto, "\"WildCardCommons\":(\\d+),\"WildCardUnCommons\":(\\d+),\"WildCardRares\":(\\d+),\"WildCardMythics\":(\\d+)").LastOrDefault();
                if (m is null) continue;
                return new JsonObject
                {
                    ["comunes"] = int.Parse(m.Groups[1].Value), ["infrecuentes"] = int.Parse(m.Groups[2].Value),
                    ["raras"] = int.Parse(m.Groups[3].Value), ["miticas"] = int.Parse(m.Groups[4].Value),
                };
            }
        }
        catch { /* sin comodines */ }
        return null;
    }

    /// <summary>
    /// EL PAQUETE PARA EL CONSTRUCTOR DE LA WEB (formato «mtgcorner_arena» 1,
    /// descrito en CONSTRUCTOR-ARENA.md del repositorio de la web): el mazo, el
    /// formato si se sabe, los comodines, la colección (null si Arena no deja
    /// leerla ahora) y los combos que el mazo ya lleva y los que tiene a una
    /// carta. Todo con los nombres en inglés, como los escribe Arena.
    /// </summary>
    /// <param name="sueltas">
    /// Las cartas sin número de Arena, por su nombre: las de un mazo creado o pegado
    /// aquí cuando el juego no está en el ordenador. Sin esto el paquete salía con el
    /// mazo vacío (2027-01-01, probado por el usuario en un portátil sin Arena).
    /// </param>
    /// <param name="formato">El formato apuntado en el mazo, si lo tiene; si no, el de la última partida.</param>
    /// <param name="comandante">Su comandante, si se sabe; la página lo deduce cuando no viene.</param>
    private static async Task<JsonObject> PaqueteParaElConstructor(string nombre, (int Grp, int N)[] cartas,
        (string Nombre, int N)[]? sueltas = null, string? formato = null, string? comandante = null)
    {
        var cuantas = cartas.Where(c => c.Grp > 0).GroupBy(c => c.Grp).ToDictionary(g => g.Key, g => g.Sum(c => c.N));
        var delMazo = new JsonArray();
        var nombres = new List<string>();
        foreach (var tanda in cuantas.Keys.Chunk(500))
            foreach (var f in BaseArena.Filas(
                "select c.GrpId, (select Loc from Localizations_enUS where LocId = c.TitleId order by Formatted limit 1), c.ExpansionCode, c.CollectorNumber " +
                $"from Cards c where c.GrpId in ({string.Join(",", tanda)})", 4))
            {
                if (!int.TryParse(f[0], out var grp) || f[1] is not { Length: > 0 } carta) continue;
                nombres.Add(carta);
                delMazo.Add(new JsonObject { ["n"] = cuantas[grp], ["nombre"] = carta, ["set"] = f[2], ["numero"] = f[3] });
            }
        foreach (var suelta in (sueltas ?? []).Where(c => c.Nombre.Length > 0 && c.N > 0))
        {
            nombres.Add(suelta.Nombre);
            delMazo.Add(new JsonObject { ["n"] = suelta.N, ["nombre"] = suelta.Nombre, ["set"] = null, ["numero"] = null });
        }

        // La colección: de la memoria de Arena, como «Copiar mi colección». Cerrado, o sin permiso y sin concederlo, va sin ella.
        JsonArray? coleccion = null;
        try
        {
            var leida = await Task.Run(() => LectorArena.LeerColeccion(out _));
            if (leida is null && LectorArena.ArenaSinPermiso()) leida = await LectorArena.LeerConPermiso();
            var tengo = (leida ?? []).GroupBy(c => c.ArenaId).ToDictionary(g => g.Key, g => g.Max(c => c.Cantidad));
            if (tengo.Count > 0)
            {
                var porNombre = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var tanda in tengo.Keys.Where(g => g > 0).Chunk(500))
                    foreach (var f in BaseArena.Filas(
                        "select c.GrpId, (select Loc from Localizations_enUS where LocId = c.TitleId order by Formatted limit 1) " +
                        $"from Cards c where c.GrpId in ({string.Join(",", tanda)})", 2))
                        // Varias impresiones de la misma carta cuentan juntas, hasta las cuatro que se pueden jugar.
                        if (int.TryParse(f[0], out var grp) && f[1] is { Length: > 0 } carta)
                            porNombre[carta] = Math.Min(4, porNombre.GetValueOrDefault(carta) + tengo[grp]);
                coleccion = new JsonArray(porNombre.Select(p => (JsonNode)new JsonArray(p.Value, p.Key)).ToArray());
            }
        }
        catch { /* sin colección */ }

        JsonObject? combos = null;
        try
        {
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (await MazoLocal.CombosDelMazo(nombres.Distinct().ToArray(), CartasLocales.EstaEnArena, tope.Token) is { } c)
            {
                static JsonNode Uno(MazoLocal.ComboDelMazo x) => new JsonObject
                {
                    ["piezas"] = new JsonArray(x.Piezas.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()),
                    ["falta"] = x.Falta, ["resultado"] = x.Resultado, ["url"] = x.Url,
                };
                combos = new JsonObject
                {
                    ["fuente"] = "Commander Spellbook",
                    ["listos"] = new JsonArray(c.Listos.Select(Uno).ToArray()),
                    ["a_una_carta"] = new JsonArray(c.AUna.Select(Uno).ToArray()),
                };
            }
        }
        catch { /* sin combos */ }

        return new JsonObject
        {
            ["mtgcorner_arena"] = 1,
            ["programa"] = VersionPublica,
            ["creado"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["idioma"] = Textos.Idioma,
            ["formato"] = formato ?? Contexto.Formato,
            ["mazo"] = new JsonObject { ["nombre"] = nombre, ["comandante"] = comandante, ["cartas"] = delMazo },
            ["comodines"] = ComodinesDelRegistro(),
            ["coleccion"] = coleccion,
            ["combos"] = combos,
        };
    }

    /// <summary>
    /// «ABRIR EN EL CREADOR DE MAZOS» (el usuario, 2027-01-01: «cómo podría hacer
    /// para mejorar los mazos que tengo... algo sencillo de usar si tienes el
    /// exe»). Una página web no puede leer una carpeta del ordenador, así que se
    /// lo lleva el portapapeles: el programa prepara el paquete, lo copia (y lo
    /// guarda en la carpeta de las listas, por si el portapapeles se pisa) y
    /// abre el constructor en el idioma del programa con «#arena». Allí basta
    /// con Ctrl+V. No se manda nada desde aquí: lo pega la persona.
    /// </summary>
    private static async Task AbrirConstructor()
    {
        (string Nombre, (int Grp, int N)[] Cartas)? mazo =
            Contexto.Mazo is { Length: > 0 } actual && Contexto.CartasMazo.Length > 0 ? (actual, Contexto.CartasMazo)
            : mazoRecordado is { } r ? (r.Nombre, r.Cartas.Select(c => (c.Grp, c.N)).ToArray())
            : null;
        if (mazo is not { } m) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_constructor_no"), 12, avatar: FiguraEntrenador()); return; }
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_constructor_preparando"), 30, avatar: FiguraEntrenador());
        var paquete = await PaqueteParaElConstructor(m.Nombre, m.Cartas);
        var json = paquete.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var (_, copiado) = GuardarYCopiar("MTG Corner Arena.json", json, abrirCarpeta: false);
        if (!copiado) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_constructor_no"), 12, avatar: FiguraEntrenador()); return; }
        Abrir(PaginaDelConstructor(m.Nombre));
        var aUna = (paquete["combos"]?["a_una_carta"] as JsonArray)?.Count ?? 0;
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"),
            Textos.T(paquete["coleccion"] is null ? "sup_constructor_listo_sin" : "sup_constructor_listo", m.Nombre, aUna), 20, importante: true, avatar: FiguraEntrenador());
    }

    /// <summary>Lo que el jugador le pide a su entrenador, en un fichero suyo (ver ConsejoLocal.Instrucciones).</summary>
    private static async Task EditarInstruccionesLocales()
    {
        string actual;
        try { actual = File.Exists(ConsejoLocal.FicheroInstrucciones) ? File.ReadAllText(ConsejoLocal.FicheroInstrucciones) : ""; } catch { actual = ""; }
        var nuevo = await EditorInstrucciones.Editar(actual, 500);
        if (nuevo is null || nuevo.Trim() == actual.Trim()) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConsejoLocal.FicheroInstrucciones)!);
            File.WriteAllText(ConsejoLocal.FicheroInstrucciones, nuevo.Trim());
            AvisoInstrucciones(ok: true, borradas: nuevo.Trim().Length == 0);
        }
        catch { AvisoInstrucciones(ok: false, borradas: false); }
    }

    /// <summary>
    /// EL REGISTRO DE LOS CONSEJOS (2027-01-01; el usuario: «creo que se ha perdido
    /// el consejo 7 por el camino»): una línea por turno en consejos.log, junto a
    /// los ajustes, con lo que se decidió: si se preguntó a la IA, qué se podía
    /// lanzar, cuánto tardó y cómo acabó. Sólo en el ordenador de la persona. Con
    /// él se mira qué pasó en un turno en vez de suponerlo.
    /// </summary>
    private static void ApuntarEnRegistro(string linea)
    {
        try
        {
            var fichero = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge", "consejos.log");
            // Que no crezca sin fin: pasado de medio mega, se empieza de nuevo.
            if (File.Exists(fichero) && new FileInfo(fichero).Length > 500_000) File.Delete(fichero);
            File.AppendAllText(fichero, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {linea}{Environment.NewLine}");
        }
        catch { /* sin disco: da igual */ }
    }

    /// <summary>Un fallo de la IA, dicho encima del juego; como mucho una vez cada cinco minutos.</summary>
    private static void AvisarFalloIa(ErrorIa e)
    {
        if (DateTime.UtcNow - avisoFalloIa < TimeSpan.FromMinutes(5)) return;
        avisoFalloIa = DateTime.UtcNow;
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T(Ia.TextoDeError(e)), 14);
    }

    /// <summary>
    /// EL CONSEJO DE UN TURNO. Las cuentas (qué se puede lanzar, letal, peligro)
    /// salen al instante y sin IA. A la IA se le pregunta si el modo es «turno» o
    /// si lo ha pedido la persona; mientras piensa se dice, y si falla queda lo
    /// calculado.
    /// </summary>
    private static async Task ConsejoAutonomo(Contexto.Mesa mesa, bool rival, bool pedido)
    {
        if (EventoCompetitivo(Contexto.Evento) || mesa.Mano.Length == 0 || modoConsejo is not ("turno" or "pulsar")) return;
        try
        {
            if (!pedido) { ultimaMesa = (mesa, rival); refrescarColumna?.Invoke(); }
            var cuentas = await Task.Run(() => ConsejoLocal.Calcular(mesa, rival, Contexto.Formato, tonoActual));
            var calculado = LineaCalculada(cuentas.Datos, rival);
            // EL NÚMERO ES EL DE TUS TURNOS, no el de la partida. Arena cuenta los turnos de los dos
            // seguidos (1 tuyo, 2 del rival, 3 tuyo) y el título decía «turno 1» y luego «turno 3»: el
            // usuario, dos veces, «me salta del 1 al 3» y «se ha perdido el consejo 7». La mitad, hacia
            // arriba, vale empiece quien empiece y para los dos: 1 y 2 son el primero de cada uno.
            var miTurno = (mesa.Turno + 1) / 2;
            var titulo = Textos.T(rival ? "au_consejo_titulo_rival" : "au_consejo_titulo", miTurno);
            var jugables = cuentas.Jugables.Length > 0 ? Textos.T("consejo_jugables", string.Join(", ", cuentas.Jugables), cuentas.Mana) : "";

            var preguntar = (pedido || modoConsejo == "turno") && cuentas.Pregunta is not null && Ia.Actual is not null;
            var quien = $"turno {mesa.Turno} {(rival ? "rival" : "propio")}{(pedido ? " (pedido)" : "")}: mano {mesa.Mano.Length}, maná {cuentas.Mana}, se puede lanzar [{string.Join(", ", cuentas.Jugables)}]";
            if (!preguntar)
            {
                ApuntarEnRegistro($"{quien} -> sin preguntar ({(cuentas.Pregunta is null ? "nada que lanzar a destiempo" : Ia.Actual is null ? "sin IA" : "modo " + modoConsejo)})");
                // Sin IA este turno: sólo si hay letal o peligro que decir (o lo ha pedido).
                var texto = pedido ? jugables : "";
                if (texto.Length == 0 && calculado.Length == 0) return;
                // El último consejo sólo se cambia por otro consejo: unas cuentas solas (el
                // turno del rival sin nada que jugar) se enseñan y no borran el de tu turno.
                if (texto.Length > 0) ApuntarConsejo(titulo, texto, calculado, miTurno);
                MostrarConsejoAutonomo(titulo, texto, calculado);
                return;
            }

            // Sólo cuenta como «otro consejo en marcha» una pregunta a la IA: antes subía con
            // cada turno, y el consejo de tu turno se tiraba si llegaba con el del rival empezado.
            var esta = Interlocked.Increment(ref consejoEnCurso);
            // Las cuentas ya, y que está pensando: los modelos tardan y sin esto parece colgado.
            // El consejo que había (el de tu turno, si ahora empieza el del rival) pasa arriba y no se pierde.
            if (ultimoConsejo is { } previo && previo.Titulo != titulo && previo.Texto.Length > 0) consejoAnterior = (previo.Titulo, previo.Texto);
            MostrarConsejoAutonomo(titulo, Textos.T("ia_pensando"), calculado, pensando: true);
            string consejo;
            var reloj = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(75));
                var d = await ConsejoLocal.Preguntar(cuentas, tope.Token);
                // En filas, siempre las mismas y en el mismo orden (ver FilaDeAviso): tierra, juega, ataca y por qué; en el turno del rival, responde y por qué.
                var dijoAlgo = new[] { d.Tierra, d.Jugada, d.Ataque, d.PorQue }.Any(t => t is { Length: > 0 });
                consejo = !dijoAlgo ? ""
                    : rival ? string.Join("\n", FilaDeAviso("consejo_l_responde", d.Jugada), FilaDeAviso("consejo_l_porque", d.PorQue))
                    : string.Join("\n", FilaDeAviso("consejo_l_tierra", d.Tierra), FilaDeAviso("consejo_l_juega", d.Jugada), FilaDeAviso("consejo_l_ataca", d.Ataque), FilaDeAviso("consejo_l_porque", d.PorQue));
                ApuntarEnRegistro($"{quien} -> IA en {reloj.ElapsedMilliseconds} ms: {(consejo.Length > 0 ? consejo.Replace("\n", " | ").Replace("\t", ": ") : "(respuesta ilegible)")}");
            }
            catch (ErrorIa e) { consejo = ""; ApuntarEnRegistro($"{quien} -> fallo de la IA: {e.Codigo} {e.Detalle}"); AvisarFalloIa(e); }
            catch (OperationCanceledException) { consejo = ""; ApuntarEnRegistro($"{quien} -> la IA tardó más de 75 s"); AvisarFalloIa(new ErrorIa("red")); }
            // Ya hay otra pregunta más nueva hecha a la IA: ésta no se enseña.
            if (esta != Volatile.Read(ref consejoEnCurso)) { ApuntarEnRegistro($"turno {mesa.Turno}: llegó con otra pregunta más nueva en marcha, no se enseña"); return; }
            if (consejo.Length == 0) consejo = jugables;
            // Sin nada que decir, se dice: si no, se quedaría el «pensando» en pantalla.
            if (consejo.Length == 0) consejo = Textos.T("ia_sin_consejo");
            ApuntarConsejo(titulo, consejo, calculado, miTurno);
            MostrarConsejoAutonomo(titulo, consejo, calculado);
        }
        catch { /* sin consejo este turno */ }
    }

    /// <summary>
    /// LA MANO INICIAL, con la IA de la persona. Las cuentas del programa salen
    /// a los ocho segundos si la IA no ha contestado; cuando contesta (puede
    /// tardar más que la nuestra de antes), su opinión las sustituye, si la mano
    /// sigue siendo la misma.
    /// </summary>
    private static async Task MulliganAutonomo(int[] cartas, int tierras, int mulligans, int alFondo, string deLasCuentas, int esta, bool? empiezo)
    {
        if (Ia.Actual is null || modoConsejo is not ("turno" or "pulsar")) { MostrarMano(deLasCuentas); return; }
        var mazo = Contexto.CartasMazo;
        var (p, objetivo, segunda) = Probabilidades(cartas, tierras, mazo, empiezo);
        using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var pregunta = ConsejoLocal.Mulligan(cartas, mazo, Contexto.ComandantesAlRepartir, mulligans, tierras, Math.Round(p * 100), objetivo, empiezo,
            segunda is { } s ? Math.Round(s * 100) : null, Contexto.Formato, tonoActual, tope.Token);
        // PENSANDO, A LA VISTA DESDE EL PRINCIPIO (el usuario, 2027-01-01: «cuando toque hacer algo y la IA
        // esté pensando, que salga pensando o un loader, para ver que puedo esperar antes de decidir por mi
        // cuenta»). Antes no salía nada hasta la respuesta o hasta los ocho segundos de las cuentas.
        Superposicion.MostrarSinEsperar(Textos.T("mul_titulo"), FilaDeAviso("mul_l_decision", Textos.T("ia_pensando")), ESPERA_IA_MANO + 3, importante: true, avatar: FiguraEntrenador(),
            opciones: new Superposicion.Opciones(Pensando: true));
        var mostradas = false;
        if (await Task.WhenAny(pregunta, Task.Delay(TimeSpan.FromSeconds(ESPERA_IA_MANO))) != pregunta)
        {
            if (esta != Volatile.Read(ref manoEnCurso)) return;
            MostrarMano(deLasCuentas);
            mostradas = true;
        }
        string? conIa = null;
        try
        {
            var d = await pregunta;
            if (d.Veredicto is { } v && d.Razon is { Length: > 0 } razon) conIa = ManoConIa(deLasCuentas, v, razon, d.AlFondo, alFondo);
        }
        catch (ErrorIa e) { AvisarFalloIa(e); }
        catch { /* sin IA: las cuentas */ }
        if (esta != Volatile.Read(ref manoEnCurso)) return;
        if (conIa is not null) MostrarMano(conIa);
        else if (!mostradas) MostrarMano(deLasCuentas);
    }

    // ── talleres ──────────────────────────────────────────────────────────

    /// <summary>
    /// <c>--probar-eleccion [ia]</c>: repasa el registro de Arena como si se
    /// estuviera jugando y escribe las peticiones de elegir cartas que habría
    /// aconsejado (la pregunta de Arena, entre qué cartas y cuántas). Con «ia»,
    /// le pregunta la última a la IA conectada y escribe lo que contesta. No
    /// enseña ninguna ventana.
    /// </summary>
    private static async Task<int> ProbarEleccion(string[] args)
    {
        var copia = Path.Combine(Path.GetTempPath(), "MtgCorner", "prueba-eleccion.log");
        Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
        // Arena lo tiene abierto para escribir: se copia compartiéndolo y se repasa la copia.
        using (var origen = new FileStream(Path.Combine(LogArena.Carpeta(), "Player.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var destino = File.Create(copia)) await origen.CopyToAsync(destino);
        var vistas = new List<Contexto.Eleccion>();
        Contexto.TeTocaElegir += e => { lock (vistas) vistas.Add(e); };
        await Task.Run(() => Contexto.Repasar(copia));
        try { File.Delete(copia); } catch { }
        string Nombres(IEnumerable<int> grps) { var d = CartasLocales.De(grps); return string.Join(", ", grps.Select(g => d.TryGetValue(g, out var c) ? c.Nombre : "#" + g)); }
        foreach (var e in vistas)
            Console.WriteLine($"prompt {e.Prompt} «{BaseArena.TextoDePrompt(e.Prompt) ?? "?"}» | choose {e.Minimo}-{e.Maximo} of [{Nombres(e.Cartas)}] | source: {(e.Origen is { } o ? Nombres([o]) : "?")} | hand {e.Mesa.Mano.Length}, board {e.Mesa.Mia.Length} vs {e.Mesa.DelRival.Length}");
        Console.WriteLine($"{vistas.Count} choice request(s) found");
        if (args.Contains("ia") && vistas.LastOrDefault() is { } ultima && BaseArena.TextoDePrompt(ultima.Prompt) is { } pregunta)
        {
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                var (elige, porQue) = await ConsejoLocal.Eleccion(ultima.Mesa, pregunta, ultima.Cartas, ultima.Minimo, ultima.Maximo, ultima.Origen, Contexto.Formato, tonoActual, tope.Token);
                Console.WriteLine($"AI: {(elige.Length > 0 ? string.Join(", ", elige) : "(nothing)")} | {porQue}");
            }
            catch (Exception ex) { Console.WriteLine("AI failed: " + ex.Message); }
        }
        return 0;
    }

    /// <summary>
    /// <c>--probar-avisos</c>: enseña unos diez segundos los avisos de la partida
    /// como quedan (el consejo que piensa, con sus cuentas, y debajo el de antes
    /// apagado; luego la respuesta; y un combo que se despide), para verlos y
    /// fotografiarlos. ENSEÑA VENTANAS: no usarlo con una partida en marcha.
    /// </summary>
    private static async Task<int> ProbarAvisos()
    {
        FigurasDeDentro();
        Superposicion.Entrenador = DatosEntrenador;
        var cuentas = "Lethal next turn if nothing blocks.";
        consejoAnterior = (Textos.T("au_consejo_titulo", 5), string.Join("\n", FilaDeAviso("consejo_l_tierra", "Forest"), FilaDeAviso("consejo_l_juega", "Eternal Witness, returning Mindslaver"),
            FilaDeAviso("consejo_l_ataca", ""), FilaDeAviso("consejo_l_porque", "Get the engine back before spending removal.")));
        MostrarConsejoAutonomo(Textos.T("au_consejo_titulo", 6), Textos.T("ia_pensando"), cuentas, pensando: true);
        await Task.Delay(600);
        Superposicion.MostrarSinEsperar(Textos.T("aviso_t_mi_combo"), FilaDeAviso("aviso_l_cartas", "Muldrotha, the Gravetide + Mindslaver"), 8, fijo: true, ranura: "micombo:prueba",
            opciones: new Superposicion.Opciones(Borde: Superposicion.BORDE_MIO));
        await Task.Delay(4000);
        MostrarConsejoAutonomo(Textos.T("au_consejo_titulo", 6), string.Join("\n", FilaDeAviso("consejo_l_tierra", "Island"), FilaDeAviso("consejo_l_juega", "Mindslaver from the graveyard"),
            FilaDeAviso("consejo_l_ataca", "Muldrotha, the Gravetide"), FilaDeAviso("consejo_l_porque", "Muldrotha lets you recast it every turn.")), cuentas);
        await Task.Delay(2600);
        Superposicion.Despedir("micombo:prueba", Textos.T("aviso_t_combo_roto"));
        await Task.Delay(2600);
        return 0;
    }

    // ── el mazo del rival, al acabar ──────────────────────────────────────

    /// <summary>Menos cartas vistas que éstas no son un mazo que merezca guardarse: no se ofrece.</summary>
    private const int MINIMO_DEL_RIVAL = 8;

    /// <summary>Lo que el rival ha enseñado, como mazo: su nombre, el formato, su comandante y las cartas (sin fichas ni tierras básicas); null si enseñó poco.</summary>
    private static (string Nombre, string? Formato, string? Comandante, string[] Cartas)? MazoDelRivalVisto(int[] vistas, int[] susComandantes, string? formatoDeArena)
    {
        var datos = CartasLocales.De(vistas.Concat(susComandantes).Distinct());
        var nombres = BaseArena.Nombres(vistas.Concat(susComandantes).Distinct());
        var cartas = vistas.Distinct()
            .Where(g => datos.TryGetValue(g, out var d) && !d.Nombre.EndsWith(" token", StringComparison.Ordinal) && !d.Tipo.StartsWith("Basic Land", StringComparison.Ordinal))
            .Select(g => nombres.GetValueOrDefault(g)).Where(n => n is { Length: > 0 }).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (cartas.Length < MINIMO_DEL_RIVAL) return null;
        var comandante = susComandantes.Select(g => nombres.GetValueOrDefault(g)).FirstOrDefault(n => n is { Length: > 0 });
        var f = (formatoDeArena ?? "").ToLowerInvariant();
        var formato = f.Contains("standardbrawl") ? "standardbrawl" : f.Contains("brawl") ? "brawl" : f.Contains("explorer") ? "pioneer"
            : FORMATOS_DE_MAZO.FirstOrDefault(x => f.Contains(x.Id))?.Id;
        return (Textos.T("rival_mazo_nombre", comandante ?? DateTime.Now.ToString("d MMM HH:mm")), formato, comandante, cartas);
    }

    /// <summary>
    /// «¿TE HA GUSTADO EL MAZO DEL RIVAL?» (el usuario, 2027-01-01). Acabada la
    /// partida, un aviso ofrece guardar lo que el rival ha enseñado como un mazo
    /// propio y abrirlo en el programa: ahí se ve por tipos, se copia para Arena
    /// y el creador, con la IA de la persona, lo completa como el mazo conocido
    /// al que más se parece (la idea va guardada con el mazo, ver
    /// GuardarMazoDelRival). Sólo lo que se vio en la mesa: no se pregunta a
    /// ninguna web por su lista. Si enseñó pocas cartas, no se ofrece nada.
    /// </summary>
    private static void OfrecerMazoDelRival()
    {
        try
        {
            // Lo visto se coge ya: en cuanto empiece otra partida, es de otro rival.
            var vistas = Contexto.VistasRival.ToArray();
            var susComandantes = Contexto.ComandantesRivalAlRepartir.Select(c => c.Grp).ToArray();
            var formato = Contexto.Formato;
            if (vistas.Length < MINIMO_DEL_RIVAL) return;
            _ = Task.Run(() =>
            {
                try
                {
                    if (MazoDelRivalVisto(vistas, susComandantes, formato) is not { } m) return;
                    Superposicion.MostrarSinEsperar(Textos.T("rival_mazo_titulo"), Textos.T("rival_mazo_texto", m.Cartas.Length), 35, avatar: FiguraEntrenador(), ranura: "mazo-rival",
                        opciones: new Superposicion.Opciones(Enlace: Textos.T("rival_mazo_enlace"), AlEnlace: () => _ = Task.Run(() =>
                        {
                            try { if (GuardarMazoDelRival(m.Nombre, m.Formato, m.Comandante, m.Cartas) is { } guardado) AbrirProgramaEnMazo(guardado); }
                            catch { /* sin guardar: no pasa nada */ }
                        })));
                }
                catch { /* sin oferta esta vez */ }
            });
        }
        catch { /* sin oferta esta vez */ }
    }

    /// <summary>
    /// <c>--probar-rival</c>: repasa el registro de Arena como si se estuviera
    /// jugando y escribe, por cada partida acabada, el mazo del rival que se
    /// habría ofrecido guardar. No guarda nada ni enseña ninguna ventana.
    /// </summary>
    private static async Task<int> ProbarRival()
    {
        var copia = Path.Combine(Path.GetTempPath(), "MtgCorner", "prueba-rival.log");
        Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
        using (var origen = new FileStream(Path.Combine(LogArena.Carpeta(), "Player.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var destino = File.Create(copia)) await origen.CopyToAsync(destino);
        var ofertas = new List<string>();
        Contexto.PartidaAcabada += () =>
        {
            var vistas = Contexto.VistasRival.ToArray();
            var m = MazoDelRivalVisto(vistas, Contexto.ComandantesRivalAlRepartir.Select(c => c.Grp).ToArray(), Contexto.Formato);
            lock (ofertas) ofertas.Add(m is { } o
                ? $"{o.Nombre} [{o.Formato ?? "?"}] commander: {o.Comandante ?? "-"} | {o.Cartas.Length} cards: {string.Join(", ", o.Cartas.Take(10))}"
                : $"(seen {vistas.Length}: too few, nothing offered)");
        };
        await Task.Run(() => Contexto.Repasar(copia));
        try { File.Delete(copia); } catch { }
        foreach (var o in ofertas) Console.WriteLine(o);
        Console.WriteLine($"{ofertas.Count} finished game(s) in the log");
        return 0;
    }

    /// <summary>
    /// <c>--probar-mana</c>: repasa el registro de Arena y, en cada fase
    /// principal tuya con un permanente que eligió tipo al entrar (Cavern of
    /// Souls), escribe cuál eligió y lo que el consejo daría por lanzable. Sin
    /// ventanas y sin preguntar a la IA.
    /// </summary>
    private static async Task<int> ProbarMana()
    {
        var copia = Path.Combine(Path.GetTempPath(), "MtgCorner", "prueba-mana.log");
        Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
        using (var origen = new FileStream(Path.Combine(LogArena.Carpeta(), "Player.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var destino = File.Create(copia)) await origen.CopyToAsync(destino);
        var lineas = new List<string>();
        Contexto.MiFasePrincipal += m =>
        {
            var elegidos = m.Mia.Where(c => c.Elegido is not null).ToArray();
            if (elegidos.Length == 0) return;
            var nombres = BaseArena.Nombres(elegidos.Select(c => c.Grp));
            var c = ConsejoLocal.Calcular(m, false, Contexto.Formato, tonoActual);
            lock (lineas) lineas.Add($"T{m.Turno}: {string.Join(", ", elegidos.Select(e => $"{(nombres.TryGetValue(e.Grp, out var n) ? n : "#" + e.Grp)} = {e.Elegido}"))} | castable: {string.Join(", ", c.Jugables)}");
        };
        await Task.Run(() => Contexto.Repasar(copia));
        try { File.Delete(copia); } catch { }
        foreach (var l in lineas) Console.WriteLine(l);
        Console.WriteLine($"{lineas.Count} main phase(s) with a chosen type");
        return 0;
    }

    /// <summary><c>--probar-cartas 75494 92073 …</c>: los datos de esas cartas, tal como los lee el consejo.</summary>
    private static int ProbarCartas(IEnumerable<string> args)
    {
        var grps = args.Select(a => int.TryParse(a, out var n) ? n : 0).Where(n => n > 0).ToArray();
        var datos = CartasLocales.De(grps);
        foreach (var g in grps)
        {
            if (!datos.TryGetValue(g, out var d)) { Console.WriteLine($"{g}: not found"); continue; }
            Console.WriteLine($"{g}: {d.Nombre} | {d.Coste} (cmc {d.Cmc}) | {d.Tipo} | {d.Fuerza ?? "-"}/{d.Resistencia ?? "-"} | land {d.Tierra} | produces {(d.Produce is null ? "-" : string.Join("", d.Produce))} | keywords {string.Join(", ", d.Claves)}");
            foreach (var linea in d.Texto.Split('\n')) Console.WriteLine("     " + linea);
        }
        return datos.Count > 0 ? 0 : 1;
    }

    /// <summary><c>--probar-exportar</c>: la colección y los mazos vistos como texto, sin copiar ni guardar nada: cuántas líneas y las primeras.</summary>
    private static int ProbarExportar()
    {
        var coleccion = LectorArena.LeerColeccion(out var error);
        if (coleccion is null) Console.WriteLine("Collection not read: " + error);
        else
        {
            var cuantas = coleccion.GroupBy(c => c.ArenaId).ToDictionary(g => g.Key, g => g.Max(c => c.Cantidad));
            var lineas = LineasDeCartas(cuantas);
            Console.WriteLine($"Collection: {cuantas.Count} ids, {lineas.Count} lines, {cuantas.Values.Sum()} copies");
            foreach (var l in lineas.Take(6)) Console.WriteLine("  " + l);
        }
        var mazos = MazosVistos();
        Console.WriteLine($"Decks seen: {mazos.Count}");
        foreach (var m in mazos.Take(2))
        {
            var lineas = LineasDeCartas(m.Cartas.GroupBy(c => c.Grp).ToDictionary(g => g.Key, g => g.Sum(c => c.N)));
            Console.WriteLine($"  // {m.Nombre}: {lineas.Count} lines");
            foreach (var l in lineas.Take(4)) Console.WriteLine("    " + l);
        }
        return 0;
    }

    /// <summary>
    /// <c>--probar-amenazas mesa=1,2 [vistas=3,4] [mazo=5,6] [mio] [formato=historic]</c>: las sinergias y los
    /// combos de esas cartas, como los vería el aviso. Con «mio», como tus combos (los «casi» sólo si la que falta está en mazo).
    /// </summary>
    private static async Task<int> ProbarAmenazas(string[] args)
    {
        int[] Lista(string clave) => (args.FirstOrDefault(a => a.StartsWith(clave + "=", StringComparison.Ordinal))?[(clave.Length + 1)..] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        var formato = args.FirstOrDefault(a => a.StartsWith("formato=", StringComparison.Ordinal))?[8..];
        var mio = args.Contains("mio");
        foreach (var g in AmenazasLocales.Sinergias(Lista("mesa"), Lista("vistas")))
            Console.WriteLine($"SYNERGY {g.Regla}: {string.Join(" + ", (g.Cartas ?? []).Select(c => $"{c.Nombre} [{c.Papel}{(c.EnMesa ? ", board" : "")}]"))} | {g.Resumen}");
        using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var (listos, casi) = await AmenazasLocales.Combos(Lista("mesa"), Lista("mazo"), mio, formato, tope.Token);
        foreach (var c in listos) Console.WriteLine($"COMBO READY {c.Id}: {string.Join(" + ", (c.Piezas ?? []).Select(p => p.Nombre))} -> {c.Resultado} | {c.Url}");
        foreach (var c in casi) Console.WriteLine($"COMBO ONE AWAY {c.Id}: {string.Join(" + ", (c.Piezas ?? []).Select(p => p.Nombre + (p.EnMesa ? "" : " (missing)")))} -> {c.Resultado}");
        Console.WriteLine($"{listos.Length} ready, {casi.Length} one away");
        return 0;
    }

    /// <summary><c>--probar-ia</c>: una pregunta a la IA conectada.</summary>
    private static int ProbarHistorial()
    {
        var reloj = Stopwatch.StartNew();
        var nuevas = Historial.PonerseAlDia();
        var t = Historial.Leer();
        Console.WriteLine($"new {nuevas} | stored {t.Partidas.Count} | rank {t.Clase ?? "-"} {t.Nivel?.ToString() ?? ""} | {reloj.ElapsedMilliseconds} ms");
        foreach (var g in t.Partidas.GroupBy(p => p.Mazo ?? "(no name)").OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Count(p => p.Gane)}-{g.Count(p => !p.Gane)}  {g.Key}");
        foreach (var p in t.Partidas.TakeLast(8))
            Console.WriteLine($"  {p.Cuando:g} {(p.Gane ? "W" : "L")} {p.Mazo} | {p.Evento} -> {Historial.NombreDeEvento(p.Evento, p.Formato)}{(Historial.Clasificatoria(p.Evento) ? " ranked " + p.Clase + " " + p.Nivel : "")} | deck format {p.Formato}");
        return 0;
    }

    private static async Task<int> ProbarRecomendados(string formato)
    {
        using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var r = await CasaRecomendados(formato, tope.Token);
        if (r is null) { Console.WriteLine("nothing (no answer, or no decks)"); return 1; }
        foreach (var g in r.Ganadores) Console.WriteLine($"  winner: {g.Nombre} | {g.Colores} | wins {g.Victorias} | share {g.Cuota} | face {g.Cara} | list {g.Lista?.Length ?? 0} chars | {g.Enlace}");
        foreach (var m in r.Moxfield) Console.WriteLine($"  moxfield: {m.Nombre} | {m.Autor} | likes {m.Gustan} | {m.Enlace}");
        return 0;
    }

    private static async Task<int> ProbarIa(bool razonar = false)
    {
        if (Ia.Actual is not { } c) { Console.WriteLine("No AI connected."); return 1; }
        Console.WriteLine("Connected: " + Ia.Resumen(c));
        try
        {
            var reloj = Stopwatch.StartNew();
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(razonar ? 180 : 90));
            // Con «razonar»: una pregunta que obliga a pensar un poco, pidiendo también lo que va pensando (lo que enseña el creador de mazos).
            var pensado = new System.Text.StringBuilder();
            var r = razonar
                ? await Ia.Preguntar("A Magic: The Gathering player has 4 lands and this hand: a 2-mana 2/2, a 3-mana spell that draws two cards, a 4-mana 4/4 and a 1-mana removal spell. The opponent has one 3/3 attacker. Think it through, then answer as JSON with exactly one key: {\"jugada\": \"the best use of the 4 mana this turn, in one sentence\"}", 2000, tope.Token, null, t => pensado.Append(t))
                : await Ia.Preguntar("Answer as JSON with exactly one key: {\"saludo\": \"a short hello to a Magic: The Gathering player\"}", 400, tope.Token);
            if (razonar)
            {
                var visto = Regex.Replace(pensado.ToString(), @"\s+", " ").Trim();
                Console.WriteLine($"reasoning shown: {visto.Length} chars{(visto.Length > 0 ? ": " + (visto.Length > 300 ? visto[..300] + "…" : visto) : "")}");
            }
            Console.WriteLine($"{reloj.ElapsedMilliseconds} ms: {r.Trim()}");
            Console.WriteLine("Parsed: " + (Ia.LeerJson(r)?.ToJsonString() ?? "(not JSON)"));
            return 0;
        }
        catch (ErrorIa e) { Console.WriteLine($"Failed: {e.Codigo} {e.Detalle}"); return 1; }
    }

    /// <summary>
    /// <c>--probar-turno mano=1,2 mia=3,4 rival=5 [vida=20,18] [turno=4] [rival] [preguntar]</c>:
    /// un turno inventado con esos números de carta. Enseña las cuentas y la
    /// pregunta que iría a la IA y, con «preguntar», su respuesta. Lo de la mesa
    /// entra enderezado y sin marear.
    /// </summary>
    private static async Task<int> ProbarTurno(string[] args)
    {
        int[] Lista(string clave) => (args.FirstOrDefault(a => a.StartsWith(clave + "=", StringComparison.Ordinal))?[(clave.Length + 1)..] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        var datos = CartasLocales.De([.. Lista("mia"), .. Lista("rival")]);
        var id = 100;
        // elegido=Elemental: el tipo de criatura elegido en las tierras que lo piden (Cavern of Souls).
        var elegidoDePrueba = args.FirstOrDefault(a => a.StartsWith("elegido=", StringComparison.Ordinal))?[8..];
        Contexto.EnMesa[] Lado(string clave) => Lista(clave).Select(g => new Contexto.EnMesa(g, false, datos.TryGetValue(g, out var d) && d.Tierra, id++, Elegido: elegidoDePrueba)).ToArray();
        var vida = Lista("vida");
        var turno = Lista("turno").FirstOrDefault(3);
        // comandante=… (en mesa; con «enzona», en la zona de mando) y cementerio=…: para probar el consejo con lo que se juega desde el cementerio.
        var suyos = Lista("comandante").Select(g => new Contexto.Comandante(g, args.Contains("enzona"), 1)).ToArray();
        var mesa = new Contexto.Mesa(turno, Lista("mano"), Lado("mia"), Lado("rival"), vida.ElementAtOrDefault(0) is > 0 and var v ? v : 20, vida.ElementAtOrDefault(1) is > 0 and var w ? w : 20,
            suyos.Length > 0 ? suyos : null, null, Lista("cementerio"));
        var esRival = args.Contains("rival");
        if (args.Contains("elegir"))
        {
            // elegir: en vez del turno, «Discard a card.» entre las cartas de la mano, con la IA conectada.
            using var topeE = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                var (elige, porQue) = await ConsejoLocal.Eleccion(mesa, "Discard a card.", mesa.Mano, 1, 1, null, suyos.Length > 0 ? "Brawl" : "standard", tonoActual, topeE.Token);
                Console.WriteLine($"Discard: {(elige.Length > 0 ? string.Join(", ", elige) : "(nothing)")} | {porQue}");
                return 0;
            }
            catch (ErrorIa e) { Console.WriteLine($"Failed: {e.Codigo} {e.Detalle}"); return 1; }
        }
        var c = ConsejoLocal.Calcular(mesa, esRival, suyos.Length > 0 ? "Brawl" : "standard", tonoActual);
        Console.WriteLine($"Castable: {string.Join(", ", c.Jugables)} | mana {c.Mana} | lethal {c.Datos.Letal} | danger {c.Datos.Peligro}");
        Console.WriteLine("----- prompt -----");
        Console.WriteLine(c.Pregunta ?? "(nothing to ask)");
        if (!args.Contains("preguntar") || c.Pregunta is null) return 0;
        Console.WriteLine("----- answer -----");
        try
        {
            var reloj = Stopwatch.StartNew();
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var d = await ConsejoLocal.Preguntar(c, tope.Token);
            Console.WriteLine($"{reloj.ElapsedMilliseconds} ms\nplay: {d.Jugada}\nattack: {d.Ataque}\nwhy: {d.PorQue}");
            return 0;
        }
        catch (ErrorIa e) { Console.WriteLine($"Failed: {e.Codigo} {e.Detalle}"); return 1; }
    }
}
