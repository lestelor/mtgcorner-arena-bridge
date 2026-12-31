using System.Diagnostics;
using System.Reflection;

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

    private static async Task<int> MainAutonomo(string[] args)
    {
        autonomo = true;
        var ajustes = LeerAjustes();
        modoConsejo = ajustes.ModoConsejo ?? (ajustes.Consejo ? "turno" : null);
        if (ajustes.Tono is { } t && TONOS.Contains(t)) tonoActual = t;

        if (args.Length > 0 && args[0] == "--licencia") return EscribirLicencia();
        if (args.Length > 0 && args[0] == "--arrancar-solo") return Inicio(true);
        if (args.Length > 0 && args[0] == "--no-arrancar-solo") return Inicio(false);
        if (args.Contains("--residente")) return await ResidenteAutonomo();
        // Talleres: los datos de unas cartas, una pregunta a la IA y un turno inventado.
        if (args.Length > 0 && args[0] == "--probar-cartas") return ProbarCartas(args.Skip(1));
        if (args.Length > 0 && args[0] == "--probar-ia") return await ProbarIa();
        if (args.Length > 0 && args[0] == "--probar-exportar") return ProbarExportar();
        if (args.Length > 0 && args[0] == "--probar-turno") return await ProbarTurno(args.Skip(1).ToArray());
        return await Configurar();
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

    private static void MostrarAnterior()
    {
        if (consejoAnterior is { } a)
            Superposicion.MostrarSinEsperar(a.Titulo, a.Texto, SEGUNDOS_CONSEJO, importante: true, avatar: FiguraEntrenador(), ranura: "consejo-anterior");
    }

    /// <summary>El consejo (o el «pensando») en su hueco y, debajo, las cuentas. El anterior, si lo hay, se queda arriba.</summary>
    private static void MostrarConsejoAutonomo(string titulo, string texto, string calculado)
    {
        MostrarAnterior();
        if (texto.Length > 0)
            Superposicion.MostrarSinEsperar(titulo, texto, SEGUNDOS_CONSEJO, importante: true, avatar: FiguraEntrenador());
        if (calculado.Length > 0)
            Superposicion.MostrarSinEsperar(Textos.T("consejo_cuentas"), calculado, SEGUNDOS_CONSEJO, importante: true, avatar: FiguraEntrenador(), ranura: Superposicion.RANURA_CUENTAS);
    }

    /// <summary>Apunta el consejo que se acaba de dar; el que había pasa a ser el anterior.</summary>
    private static void ApuntarConsejo(string titulo, string texto, string calculado, int turno)
    {
        if (ultimoConsejo is { } u && u.Titulo != titulo && u.Texto.Length > 0) consejoAnterior = (u.Titulo, u.Texto);
        ultimoConsejo = (titulo, texto, calculado, turno);
        refrescarColumna?.Invoke();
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

        Columna.Autonomo = true;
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
                    if (ultimoConsejo is { } uc) MostrarConsejoAutonomo(uc.Titulo, uc.Texto, uc.Calculado);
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
                    // La ventana de configuración, en su propio proceso: aquí no hay consola.
                    try { if (Environment.ProcessPath is { } exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); } catch { }
                    break;
                case Columna.Accion.Entrenador:
                    await EditarInstruccionesLocales();
                    break;
                case Columna.Accion.CopiarColeccion:
                    Columna.EnCurso("copiarcoleccion");
                    try { await CopiarColeccion(); }
                    finally { Columna.EnCurso(null); }
                    break;
                case Columna.Accion.CopiarMazos:
                    Columna.EnCurso("copiarmazos");
                    try { await CopiarMazos(); }
                    finally { Columna.EnCurso(null); }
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
        // Empieza tu primer turno: la fila de la mano ya no hace falta.
        Contexto.MiFasePrincipal += _ => { Interlocked.Increment(ref manoEnCurso); if (manoAviso is not null) { manoAviso = null; Columna.Olvidar("mano"); refrescarColumna?.Invoke(); } };
        Contexto.PartidaAcabada += () => { ultimoConsejo = null; consejoAnterior = null; ultimaMesa = null; Interlocked.Increment(ref consejoEnCurso); refrescarColumna?.Invoke(); };
        Contexto.PartidaAcabada += Superposicion.CerrarAvisosDePartida;
        Contexto.PartidaAcabada += ApuntarMano;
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

    /// <summary>Las cartas del mazo de ahora, de la base de Arena: para el rastreador y las cuentas de la mano.</summary>
    private static void CargarCartasMazoLocal()
    {
        var cartas = Contexto.CartasMazo;
        var firma = string.Join(",", cartas.Select(c => $"{c.Grp}x{c.N}"));
        if (firma == firmaCartasMazo) return;
        firmaCartasMazo = firma;
        _ = Task.Run(() =>
        {
            var datos = CartasLocales.De(cartas.Select(c => c.Grp));
            var lista = cartas.Where(c => datos.ContainsKey(c.Grp))
                .Select(c => new Columna.CartaMazo(c.Grp, c.N, datos[c.Grp].Nombre, datos[c.Grp].Coste, datos[c.Grp].Cmc, datos[c.Grp].Tierra, null)).ToList();
            if (firma != firmaCartasMazo) return;
            cartasDelMazoActual = lista;
            ActualizarRastreador();
        });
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

    /// <summary>Guarda un texto en Documentos\MTG Corner y lo deja en el portapapeles. Devuelve la ruta (o "") y si se copió.</summary>
    private static (string Fichero, bool Copiado) GuardarYCopiar(string nombre, string texto)
    {
        var fichero = "";
        try
        {
            var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MTG Corner");
            Directory.CreateDirectory(carpeta);
            fichero = Path.Combine(carpeta, nombre);
            File.WriteAllText(fichero, texto);
        }
        catch { fichero = ""; }
        return (fichero, AlPortapapeles(texto));
    }

    /// <summary>
    /// TU COLECCIÓN DE ARENA, COMO TEXTO (el usuario, 2026-12-31: «leer las
    /// colecciones y ponerlas como texto para copiar»). Antes se subía a la web;
    /// ahora se queda en el ordenador: se lee de la memoria de Arena (sólo
    /// lectura, como siempre), se escribe una línea por carta con el formato que
    /// exporta Arena, se copia al portapapeles y se guarda en
    /// Documentos\MTG Corner\arena-collection.txt, por si el portapapeles se
    /// pisa. Con Arena abierto como administrador, pide permiso para leerla.
    /// </summary>
    private static async Task CopiarColeccion()
    {
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("col_leyendo_coleccion"), 30);
        var coleccion = await Task.Run(() => LectorArena.LeerColeccion(out _));
        if (coleccion is null && LectorArena.ArenaSinPermiso()) coleccion = await LectorArena.LeerConPermiso();
        var cuantas = (coleccion ?? []).GroupBy(c => c.ArenaId).ToDictionary(g => g.Key, g => g.Max(c => c.Cantidad));
        var lineas = cuantas.Count > 0 ? await Task.Run(() => LineasDeCartas(cuantas)) : [];
        if (lineas.Count == 0) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_coleccion_no"), 12); return; }
        var (fichero, copiado) = GuardarYCopiar("arena-collection.txt", string.Join(Environment.NewLine, lineas));
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T(copiado ? "sup_coleccion_copiada" : "sup_coleccion_guardada", lineas.Count, cuantas.Values.Sum(), fichero), 16);
    }

    /// <summary>
    /// TUS MAZOS DE ARENA, COMO TEXTO (el mismo día: «leer los mazos creados o
    /// toda la colección»). Los que el programa ha visto: el que llevas ahora y
    /// los que has abierto o jugado con él en marcha (mazos-arena.json; Arena no
    /// deja en su registro la lista de todos). Cada uno con su nombre y sus
    /// cartas en el formato de importar de Arena, separados por una línea en
    /// blanco. Al portapapeles y a Documentos\MTG Corner\arena-decks.txt.
    /// </summary>
    private static async Task CopiarMazos()
    {
        var mazos = new List<(string Nombre, (int Grp, int N)[] Cartas)>();
        if (Contexto.Mazo is { Length: > 0 } actual && Contexto.CartasMazo.Length > 0) mazos.Add((actual, Contexto.CartasMazo));
        foreach (var v in MazosVistos().Where(v => !mazos.Any(m => m.Nombre == v.Nombre))) mazos.Add((v.Nombre, v.Cartas.Select(c => (c.Grp, c.N)).ToArray()));
        var bloques = await Task.Run(() => mazos.Select(m =>
        {
            var lineas = LineasDeCartas(m.Cartas.GroupBy(c => c.Grp).ToDictionary(g => g.Key, g => g.Sum(c => c.N)));
            return lineas.Count == 0 ? null : $"// {m.Nombre}{Environment.NewLine}Deck{Environment.NewLine}{string.Join(Environment.NewLine, lineas)}";
        }).Where(b => b is not null).ToList());
        if (bloques.Count == 0) { Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T("sup_mazos_no"), 14); return; }
        var (fichero, copiado) = GuardarYCopiar("arena-decks.txt", string.Join(Environment.NewLine + Environment.NewLine, bloques));
        Superposicion.MostrarSinEsperar(Textos.T("sup_titulo"), Textos.T(copiado ? "sup_mazos_copiados" : "sup_mazos_guardados", bloques.Count, fichero), 16);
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
            var titulo = Textos.T(rival ? "consejo_titulo_rival" : "consejo_titulo", mesa.Turno);
            var jugables = cuentas.Jugables.Length > 0 ? Textos.T("consejo_jugables", string.Join(", ", cuentas.Jugables), cuentas.Mana) : "";

            var preguntar = (pedido || modoConsejo == "turno") && cuentas.Pregunta is not null && Ia.Actual is not null;
            if (!preguntar)
            {
                // Sin IA este turno: sólo si hay letal o peligro que decir (o lo ha pedido).
                var texto = pedido ? jugables : "";
                if (texto.Length == 0 && calculado.Length == 0) return;
                // El último consejo sólo se cambia por otro consejo: unas cuentas solas (el
                // turno del rival sin nada que jugar) se enseñan y no borran el de tu turno.
                if (texto.Length > 0) ApuntarConsejo(titulo, texto, calculado, mesa.Turno);
                MostrarConsejoAutonomo(titulo, texto, calculado);
                return;
            }

            // Sólo cuenta como «otro consejo en marcha» una pregunta a la IA: antes subía con
            // cada turno, y el consejo de tu turno se tiraba si llegaba con el del rival empezado.
            var esta = Interlocked.Increment(ref consejoEnCurso);
            // Las cuentas ya, y que está pensando: los modelos tardan y sin esto parece colgado.
            // El consejo que había (el de tu turno, si ahora empieza el del rival) pasa arriba y no se pierde.
            if (ultimoConsejo is { } previo && previo.Titulo != titulo && previo.Texto.Length > 0) consejoAnterior = (previo.Titulo, previo.Texto);
            MostrarConsejoAutonomo(titulo, Textos.T("ia_pensando"), calculado);
            string consejo;
            try
            {
                using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(75));
                var d = await ConsejoLocal.Preguntar(cuentas, tope.Token);
                consejo = string.Join(" ", new[] { d.Jugada, d.Ataque, d.PorQue is { Length: > 0 } pq ? "— " + pq : null }.Where(t => t is { Length: > 0 }));
            }
            catch (ErrorIa e) { consejo = ""; AvisarFalloIa(e); }
            catch (OperationCanceledException) { consejo = ""; AvisarFalloIa(new ErrorIa("red")); }
            // Ya hay otra pregunta más nueva hecha a la IA: ésta no se enseña.
            if (esta != Volatile.Read(ref consejoEnCurso)) return;
            if (consejo.Length == 0) consejo = jugables;
            // Sin nada que decir, se dice: si no, se quedaría el «pensando» en pantalla.
            if (consejo.Length == 0) consejo = Textos.T("ia_sin_consejo");
            ApuntarConsejo(titulo, consejo, calculado, mesa.Turno);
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
            if (d.Veredicto is { } v && d.Razon is { Length: > 0 } razon)
            {
                var clave = v == "keep" ? "mul_quedate" : v == "mulligan" ? "mul_mulligan" : "mul_arriesgada";
                var cuentas = deLasCuentas.Split(". ", 2) is { Length: 2 } partes ? partes[1] : "";
                var fondo = alFondo > 0 && clave != "mul_mulligan" && d.AlFondo is { Length: > 0 } af ? " " + Textos.T("mul_fondo_cuales", string.Join(", ", af)) : "";
                if (fondo.Length > 0) cuentas = QuitarFondo(cuentas);
                conIa = $"{Textos.T(clave)}{fondo} {razon} {cuentas}".Trim();
            }
        }
        catch (ErrorIa e) { AvisarFalloIa(e); }
        catch { /* sin IA: las cuentas */ }
        if (esta != Volatile.Read(ref manoEnCurso)) return;
        if (conIa is not null) MostrarMano(conIa);
        else if (!mostradas) MostrarMano(deLasCuentas);
    }

    // ── talleres ──────────────────────────────────────────────────────────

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

    /// <summary><c>--probar-ia</c>: una pregunta a la IA conectada.</summary>
    private static async Task<int> ProbarIa()
    {
        if (Ia.Actual is not { } c) { Console.WriteLine("No AI connected."); return 1; }
        Console.WriteLine("Connected: " + Ia.Resumen(c));
        try
        {
            var reloj = Stopwatch.StartNew();
            using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var r = await Ia.Preguntar("Answer as JSON with exactly one key: {\"saludo\": \"a short hello to a Magic: The Gathering player\"}", 400, tope.Token);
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
        Contexto.EnMesa[] Lado(string clave) => Lista(clave).Select(g => new Contexto.EnMesa(g, false, datos.TryGetValue(g, out var d) && d.Tierra, id++)).ToArray();
        var vida = Lista("vida");
        var turno = Lista("turno").FirstOrDefault(3);
        var mesa = new Contexto.Mesa(turno, Lista("mano"), Lado("mia"), Lado("rival"), vida.ElementAtOrDefault(0) is > 0 and var v ? v : 20, vida.ElementAtOrDefault(1) is > 0 and var w ? w : 20);
        var esRival = args.Contains("rival");
        var c = ConsejoLocal.Calcular(mesa, esRival, "standard", tonoActual);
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
