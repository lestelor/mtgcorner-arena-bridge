using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MtgCornerArenaBridge;

/// <summary>
/// LA COLUMNA DE ICONOS SOBRE ARENA, al estilo de Untapped.
///
/// Una tira estrecha pegada al borde derecho de la ventana del juego, con un
/// icono por cosa que se puede hacer. Al pasar el ratón se abre hacia la
/// izquierda y enseña qué es cada icono; al pulsar uno, hace lo suyo; al quitar
/// el ratón se cierra. Lo pidió el usuario el 2026-09-24: «que el menú salga
/// estilo Untapped, como una columna expansible con icono y cada icono hace
/// una cosa».
///
/// A DIFERENCIA DEL AVISO (Superposicion.cs), ESTA SÍ SE PULSA. Por eso NO
/// lleva WS_EX_TRANSPARENT. Lo que sí conserva es WS_EX_NOACTIVATE, y además
/// contesta WM_MOUSEACTIVATE con «no me actives»: pulsar un icono no le quita
/// el foco al juego ni un instante. Es lo que separa un accesorio de una
/// ventana que se pone en medio.
///
/// SIGUE A ARENA: cada medio segundo mira dónde está su ventana y se recoloca;
/// se esconde si Arena está minimizado, no existe, o no es la ventana activa
/// (para no flotar encima del navegador o del escritorio). En PANTALLA COMPLETA
/// EXCLUSIVA no se ve, como ninguna superposición; Arena viene por defecto en
/// ventana sin bordes, donde sí.
///
/// LOS ICONOS SON GLIFOS de la fuente «Segoe MDL2 Assets», que trae Windows 10
/// y 11: no hay imágenes que embeber ni escalar, y se pintan con el mismo GDI
/// que el texto. Win32 a pelo por lo mismo que el aviso: WinForms doblaba el
/// ejecutable.
///
/// VIVE EN SU PROPIO HILO con su bucle de mensajes, durante toda la vida del
/// modo residente. Lo que hace cada icono lo decide quien la arranca, con la
/// función que le pasa: esta clase sólo pinta y avisa.
/// </summary>
internal static class Columna
{
    public enum Accion { Importar, Coleccion, Constructor, Arranque, Salir, Mejorar, Similares, Combos, Amenaza, Sinergias, Resumen, Version, SinergiaRival, Inicio, Estadisticas, Creador, CartaMazo, MasCartas, Consejo, Biblioteca, Rastreo, Mano, MazoRival, UltimoConsejo, Programa, PlanMazo, Draft, CartaDraft, ConsejoDraft, MazoDraft, Entrenador, Opinion, Ia, PedirConsejo, CopiarColeccion, CopiarMazos, Copiar, CopiarComodines }

    /// <summary>
    /// Una fila. Las de contexto traen su etiqueta hecha y un dato (nombre del
    /// mazo, id de la carta). <paramref name="Nivel"/>: 0 las de siempre; 1 lo
    /// que cuelga del desplegable del mazo (el creador y cada carta).
    /// <paramref name="Carta"/>, en las cartas.
    /// </summary>
    private sealed record Fila(Accion Accion, string Glifo, string Clave, string? Dato = null, string? Etiqueta = null, int Nivel = 0, CartaMazo? Carta = null, FilaDraft? Draft = null, string? AyudaPropia = null);

    /// <summary>
    /// Una carta del mazo de Arena para el desplegable: su grpId, cuántas, nombre,
    /// coste, la ilustración ya bajada y la dirección de la carta entera (para
    /// verla en grande al pasar el ratón; se baja la primera vez que se señala).
    /// </summary>
    public sealed record CartaMazo(int Grp, int N, string Nombre, string Coste, double Cmc, bool Tierra, string? Arte, string? Imagen = null);

    // ── Lo que hace falta de Windows ──────────────────────────────────────

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc; public bool fErase; public RECT rcPaint; public bool fRestore, fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public uint cbSize, dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX clase);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string clase, string titulo, uint estilo, int x, int y, int ancho, int alto, IntPtr padre, IntPtr menu, IntPtr instancia, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int comando);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int codigo);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr id, uint ms, IntPtr fn);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint clave, byte alfa, uint banderas);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr hdc, ref RECT rc, IntPtr pincel);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawText(IntPtr hdc, string texto, int largo, ref RECT rc, uint formato);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rc);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT rc);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr region, bool repintar);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr despues, int x, int y, int ancho, int alto, uint banderas);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr hWnd, IntPtr rc, bool borrar);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instancia, int cursor);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr contexto);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int tecla);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint banderas);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreatePen(int estilo, int ancho, uint color);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int ancho, int alto);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr destino, int x, int y, int ancho, int alto, IntPtr origen, int x1, int y1, uint op);
    [DllImport("gdi32.dll")] private static extern int IntersectClipRect(IntPtr hdc, int izq, int arriba, int der, int abajo);
    [DllImport("gdi32.dll")] private static extern int SelectClipRgn(IntPtr hdc, IntPtr region);
    [DllImport("gdi32.dll")] private static extern bool Ellipse(IntPtr hdc, int izq, int arriba, int der, int abajo);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int objeto);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int izq, int arriba, int der, int abajo, int anchoElipse, int altoElipse);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFont(int alto, int ancho, int escape, int orientacion, int grosor, uint cursiva, uint subrayado, uint tachado, uint juego, uint precision, uint recorte, uint calidad, uint paso, string cara);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr objeto);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr objeto);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int modo);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? nombre);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr instancia, string nombre, uint tipo, int cx, int cy, uint banderas);
    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icono, int cx, int cy, uint paso, IntPtr pincel, uint banderas);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string fichero, int indice, out IntPtr grandes, out IntPtr pequenos, uint cuantos);

    private const uint WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;
    private const uint WS_POPUP = 0x80000000;
    private const uint WM_DESTROY = 0x2, WM_PAINT = 0xF, WM_ERASEBKGND = 0x14, WM_CLOSE = 0x10, WM_MOUSEACTIVATE = 0x21, WM_TIMER = 0x113;
    private const uint WM_MOUSEMOVE = 0x200, WM_LBUTTONUP = 0x202, WM_MOUSELEAVE = 0x2A3, WM_MOUSEWHEEL = 0x20A;
    private const int MA_NOACTIVATE = 3;
    private const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
    private const uint LWA_ALPHA = 0x2;
    private const int TRANSPARENT_BK = 1;
    private const uint DT_LEFT = 0x0, DT_RIGHT = 0x2, DT_CENTER = 0x1, DT_VCENTER = 0x4, DT_SINGLELINE = 0x20, DT_CALCRECT = 0x400, DT_WORDBREAK = 0x10, DT_END_ELLIPSIS = 0x8000;
    private const uint TME_LEAVE = 0x2;
    private const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const int IDC_ARROW = 32512;

    private static uint Rgb(int r, int g, int b) => (uint)(r | (g << 8) | (b << 16));

    // ── Medidas ───────────────────────────────────────────────────────────

    /// <summary>Cerrada, sólo iconos; abierta, con su nombre al lado.</summary>
    /// <summary>
    /// Cerrada, y abierta: lo que mide de ancho como mínimo y como máximo.
    ///
    /// Antes era un ancho fijo de 238 px y el nombre del mazo se cortaba —
    /// «Improve "Mono-White Aur…"» (visto por el usuario el 2026-09-24). Ahora
    /// se mide la etiqueta más larga con la fuente con la que se va a pintar y
    /// la columna se abre lo que haga falta, con un tope: lo que pase de ahí
    /// sí se corta con puntos suspensivos, porque una columna de media
    /// pantalla tapa el juego, que es lo que se ha venido a jugar.
    /// </summary>
    private const int ANCHO_CERRADA = 46, ANCHO_ABIERTA = 238, ANCHO_MAXIMO = 420;
    private const uint IMAGE_ICON = 1, LR_DEFAULTCOLOR = 0, DI_NORMAL = 3;
    private const int ALTO_CABECERA = 40, ALTO_FILA = 44, AIRE_ABAJO = 8;
    /// <summary>Separación con el borde derecho de Arena.</summary>
    private const int MARGEN = 10;

    /// <summary>
    /// Qué se puede hacer, en orden. Los glifos son de «Segoe MDL2 Assets»:
    /// descargar, biblioteca, gráfica, bombilla, editar y el engranaje de «Programa».
    /// </summary>
    private static readonly Fila[] Fijas =
    [
        new(Accion.Importar, "", "col_importar"),
        new(Accion.Coleccion, "", "col_coleccion"),
        new(Accion.Estadisticas, "\uE9D2", "col_estadisticas", "estadisticas"),
        // El consejo de cada turno, experimental: un interruptor, apagado de salida.
        new(Accion.Consejo, "\uE82F", "col_consejo_no", "consejo"),
        new(Accion.Constructor, "", "col_constructor"),
        // Arranque, versión y salir, que casi no se usan, en UNA fila con sus
        // tres botones (el usuario, 2026-10-09: «me parece bien la propuesta de
        // unificación de menús»). La versión sale además sola, destacada,
        // cuando hay una nueva (ver Rehacer).
        new(Accion.Programa, "\uE713", "col_programa", "programa"),
    ];

    /// <summary>
    /// LA VERSIÓN AUTÓNOMA (2026-12-31, ver AUTONOMO.md): sin nuestra web, la
    /// columna sólo lleva lo que funciona en el propio ordenador: el consejo, la
    /// IA conectada y la fila «Programa» (sin la opinión, que iba a la web).
    /// </summary>
    public static bool Autonomo { get; set; }
    /// <summary>En el programa autónomo, si el desplegable del mazo lleva la fila del constructor de mazos de la web (ver Program.AbrirConstructor).</summary>
    public static bool ConstructorAutonomo { get; set; }
    private static readonly Fila[] FijasAutonomo =
    [
        new(Accion.Consejo, "", "col_consejo_no", "consejo"),
        new(Accion.Ia, "", "col_ia", "ia"),
        // Tu colección, tus mazos y tus comodines de Arena, en UNA fila con sus tres botones (ver BotonesCopiar).
        new(Accion.Copiar, "\uE8C8", "col_copiar", "copiar"),
        new(Accion.Programa, "", "col_programa", "programa"),
    ];
    /// <summary>Lo que dicen las filas del consejo y de la IA en la versión autónoma; las pone Program.</summary>
    public static Func<string>? EtiquetaConsejo { get; set; }
    public static Func<string>? EtiquetaIa { get; set; }

    /// <summary>Las tres que agrupa la fila «Programa», con su glifo y su dato de siempre.</summary>
    private static readonly Fila[] FilasPrograma =
    [
        new(Accion.Arranque, "", "col_arranque"),
        new(Accion.Version, "\uE946", "col_version", "version"),
        // Qu\u00E9 te parece el programa: las rarezas y, si quieres, unas l\u00EDneas (1.25.0).
        new(Accion.Opinion, "\uEB51", "col_opinion", "opinion"),
        new(Accion.Salir, "", "col_salir"),
    ];

    /// <summary>
    /// LAS FILAS QUE SE VEN: primero las de CONTEXTO, luego las fijas.
    ///
    /// Las de contexto las pone quien vigila el juego (Contexto.cs, desde el
    /// residente): «Mejorar “tal mazo”» cuando acabas de guardarlo o llevarlo a
    /// la cola, «Similares a X» y «Combos con X» cuando señalas una carta en la
    /// mesa. Van arriba porque son lo que cambia y lo que se busca en el momento;
    /// las cinco de siempre siguen debajo, en su orden.
    ///
    /// Se sustituye el array entero y de golpe (volatile): quien pinta y quien
    /// atiende el ratón toman su copia y trabajan con ella, y el hilo del vigía
    /// nunca escribe dentro de lo que otro está leyendo. La altura de la ventana
    /// sale de cuántas filas hay; el latido de medio segundo la recoloca.
    /// </summary>
    private static volatile Fila[] Filas = Fijas;
    private static volatile int cuantasDeContexto;
    /// <summary>Lo que mide abierta: lo que pida la etiqueta más larga, entre el mínimo y el tope.</summary>
    private static volatile int anchoAbierta = ANCHO_ABIERTA;
    /// <summary>Alguna etiqueta no cabe ni en el ancho máximo: el visor tiene trabajo.</summary>
    private static volatile bool hayDesbordadas;
    /// <summary>
    /// Lo que dice el botón bajo el ratón no cabe en su fila. `hayDesbordadas`
    /// sólo mide los nombres de las filas, y en la fila «Programa» el nombre
    /// cabe pero lo que dice el botón de la versión («MTG Corner v1.26.4 ·
    /// buscar actualización») no: se quedaba cortado y quieto (el usuario,
    /// 2026-11-22: «no se mueve como si fuese un cartel»). Lo pone el pintado.
    /// </summary>
    private static bool botonDesborda;
    private static int ticksVisor;

    /// <summary>
    /// LA FILA CUYA ACCIÓN ESTÁ EN CURSO (bajando las cartas parecidas), por su
    /// dato, o null. Mientras dura, esa fila cambia el glifo por un reloj y a
    /// su nombre se le van sumando puntos con el latido de la columna.
    ///
    /// Es el indicador de carga, y está AQUÍ y no en un panel a propósito: el
    /// panel grande tapa el juego, y quien está en mitad de una partida no
    /// quiere que le tapen la mesa mientras se bajan ocho imágenes. La columna
    /// ya está en pantalla y ocupa lo que ocupa (el usuario, 2026-09-24: «la
    /// gente puede estar jugando y no queremos tapar mientras está recuperando
    /// las cartas»).
    /// </summary>
    private static volatile string? enCurso;
    private static int faseCurso;

    // ── UNA FILA POR CARTA, CON SUS TRES BOTONES ─────────────────────────
    //
    // En partida salían tres filas por carta señalada —«Similares a X»,
    // «Combos con X», «Sinergias de X»— y otras tres por la del rival: seis
    // filas para dos cartas. Desde el 2026-10-09 (el usuario: «quizás se podría
    // poner un desplegable que salga a la derecha y de allí seleccionar
    // similares/combos») es UNA fila por carta, con su nombre, y a su derecha
    // tres botones: parecidas, combos y sinergias. Pulsar el nombre abre las
    // parecidas, como antes. Al pasar por un botón, la fila dice cuál es.
    private const int ANCHO_BOTON = 30;
    /// <summary>Un botón de una fila: su glifo, lo que dice al pasar por encima y lo que hace.</summary>
    private sealed record Boton(Fila Fila, string? Clave);
    private static readonly Boton[] BotonesCarta =
    [
        new(new Fila(Accion.Similares, "\uE8C8", ""), "col_boton_similares"),
        new(new Fila(Accion.Combos, "\uE71B", ""), "col_boton_combos"),
        new(new Fila(Accion.Sinergias, "\uE945", ""), "col_boton_sinergias"),
    ];
    // Los de «Programa» dicen su rótulo de siempre («Arranque automático: sí», la versión…).
    private static readonly Boton[] BotonesPrograma = FilasPrograma.Select(f => new Boton(f, null)).ToArray();
    private static readonly Boton[] BotonesProgramaAutonomo = BotonesPrograma.Where(b => b.Fila.Accion != Accion.Opinion).ToArray();
    // El de «Consejo por turno»: hablar con el entrenador (sus instrucciones). Era
    // una fila propia en la 1.24.0; ahora es este botón y el bocadillo de sus avisos
    // (el usuario, 2026-10-19: «así aligeramos la barra»). Pulsar el resto de la
    // fila sigue encendiendo y apagando el consejo.
    private static readonly Boton[] BotonesConsejo = [new(new Fila(Accion.Entrenador, "", "", "entrenador"), "hablar_entrenador")];
    // Los de «Copiar de Arena»: la colección, los mazos y los comodines. Al pasar por cada uno, la fila dice cuál
    // es; pulsar la fila fuera de ellos lo copia todo (el usuario, 2027-01-01: «que solo haya una entrada si
    // quieres que despliegue varias opciones, para saber qué copiar, además deben copiarse los comodines»).
    private static readonly Boton[] BotonesCopiar =
    [
        new(new Fila(Accion.CopiarColeccion, "\uE8F1", "", "copiar"), "col_copiar_coleccion"),
        new(new Fila(Accion.CopiarMazos, "\uE81E", "", "copiar"), "col_copiar_mazos"),
        new(new Fila(Accion.CopiarComodines, "\uE734", "", "copiar"), "col_copiar_comodines"),
    ];
    /// <summary>Los botones de una fila, o null si no lleva.</summary>
    private static Boton[]? BotonesDe(Fila f) =>
        f.Nivel > 0 ? null : f.Accion switch
        {
            Accion.Similares => BotonesCarta,
            Accion.Programa => Autonomo ? BotonesProgramaAutonomo : BotonesPrograma,
            Accion.Consejo => BotonesConsejo,
            Accion.Copiar => BotonesCopiar,
            _ => null,
        };
    private static string RotuloBoton(Boton b) => b.Clave is { } c ? Textos.T(c) : Etiqueta(b.Fila);
    /// <summary>El botón bajo el ratón en la fila señalada, o -1.</summary>
    private static int botonBajoRaton = -1;

    /// <summary>
    /// UN CLIC EN EL JUEGO CIERRA LO QUE HAYA ABIERTO (el usuario, 2026-10-09:
    /// «si se pincha en el juego —no en el menú ni en la ventana emergente— que
    /// se compacte el menú y se cierre la ventana»). Lo hace la propia columna
    /// (el desplegable del mazo) y quien la arranca, con esto: las ventanas de
    /// cartas, estadísticas y resúmenes. Lo pone Program.
    /// </summary>
    public static Action? AlPulsarFuera { get; set; }
    private static bool botonAbajo;

    /// <summary>
    /// LA FILA QUE PIDE ATENCIÓN: su glifo y su nombre en ámbar y un punto en la
    /// esquina, hasta que se pulsa. Es cómo se ve, con la columna cerrada, que
    /// hay un resumen de la partida esperando (pedido del usuario el
    /// 2026-09-26). El ámbar ya es el color de la marca en la cabecera, así que
    /// no se añade nada nuevo al diseño.
    /// </summary>
    private static readonly HashSet<string> destacadas = new();

    public static void Destacar(string dato)
    {
        lock (destacadas) destacadas.Add(dato);
        // La de la versión entra o sale de la lista (ver Rehacer); las demás sólo se repintan.
        if (dato == "version") Rehacer(); else Refrescar();
    }

    public static void Olvidar(string dato)
    {
        lock (destacadas) destacadas.Remove(dato);
        if (dato == "version") Rehacer(); else Refrescar();
    }

    /// <summary>Si el consejo de cada turno está encendido, para el rótulo de su fila. Lo pone Program.</summary>
    public static Func<bool>? ConsejoActivo { get; set; }

    /// <summary>La versión del programa, para la fila que la enseña. La pone Program al arrancar.</summary>
    public static string Version { get; set; } = "";

    // ── Lo de la sesión y de la partida (ideas del usuario, 2026-09-27) ──
    private static volatile int victorias, derrotas;
    /// <summary>El marcador de la sesión, en la cabecera abierta: verde si vas ganando, rojo si perdiendo.</summary>
    public static void Marcador(int v, int d) { victorias = v; derrotas = d; Refrescar(); }


    private static readonly Dictionary<string, string> miniaturas = new();
    /// <summary>La miniatura de una carta (fichero) para la fila de parecidas cuyo dato empieza por ese grpId.</summary>
    public static void Miniatura(string grp, string fichero) { lock (miniaturas) miniaturas[grp] = fichero; Refrescar(); }

    private static volatile bool soloContexto;
    private static (Accion Accion, string Dato, string Etiqueta)[] ultimoContexto = [];
    /// <summary>Modo compacto: en partida, sólo las filas del momento.</summary>
    public static void SoloContexto(bool solo) { if (soloContexto == solo) return; soloContexto = solo; FilasDeContexto(ultimoContexto); }

    // ── EL DESPLEGABLE DEL MAZO ───────────────────────────────────────────
    //
    // «Mejorar “tal mazo”» era un enlace a la web. Desde el 2026-10-03 es UN
    // SOLO DESPLEGABLE (pedido del usuario: «arriba una opción de ir al creador
    // de mazos inteligente, y debajo las cartas para poder seleccionar las
    // similares, combos y demás»): al pulsarlo se abre dentro de la propia
    // columna, con la misma forma —no otra ventana—, la primera fila lleva al
    // creador y debajo va cada carta del mazo como una barra con su
    // ilustración, a la manera del rastreador de mazo de Untapped. Pulsar una
    // carta abre ya la ventana de sus similares, con pestañas para combos y
    // sinergias (ver PanelRelacionadas.cs; antes eran tres botones en medio, y
    // el usuario prefirió ir directo, 2026-10-03). Con el ratón encima se
    // precalienta, para que al pulsar salga llena.
    //
    // Mientras está abierto, las filas de siempre se esconden (la lista ya es
    // larga y la columna no puede salirse de Arena) y, si el mazo no cabe, se
    // recorre con la rueda. Al quitar el ratón de la columna se pliega.
    private static volatile CartaMazo[] cartasMazo = [];
    private static volatile bool desplegado;
    /// <summary>La carta cuya ventana se abrió la última: lleva la raya azul.</summary>
    private static int? cartaAbierta;
    private static int desdeCarta;
    private const int ALTO_CARTA = 30, ANCHO_ARTE = 104;

    // ── EL RASTREADOR, DENTRO DE LA COLUMNA ──────────────────────────────
    //
    // Era una ventana aparte siempre a la vista; el usuario, el 2026-10-03:
    // «que esté dentro de la columna, es decir, cuando se hace hover que
    // aparezca, pero si no, que esté comprimido». Así que en partida la columna
    // lleva una fila «Biblioteca · 38 · tierra 45 %» y, al abrirse con el
    // ratón, debajo cada carta con las que quedan y la probabilidad de robarla,
    // con la misma barra que el desplegable del mazo. Cerrada, sólo el icono.
    /// <summary>
    /// UNA CARTA DEL SOBRE DEL DRAFT (ver Draft.cs): la carta, su nota de 0 a 5,
    /// lo que gana cuando está en la mano y si es la que se aconseja.
    /// </summary>
    public sealed record FilaDraft(CartaMazo Carta, string Nota, string Gana, bool Mejor);
    private static volatile FilaDraft[] draft = [];
    private static string tituloDraft = "";
    private static int desdeDraft;
    /// <summary>Lo que dice el entrenador del sobre: la fila corta y el porqué (en la ayuda), o null mientras piensa.</summary>
    private static (string Corto, string Largo)? consejoDraft;

    /// <summary>
    /// El sobre de ahora, ya ordenado, o nada (fuera de un draft). Mientras dura
    /// el draft la columna se queda ABIERTA: el sobre se mira a la vez que el de
    /// Arena, y abrirla con el ratón en cada elección sería un engorro.
    /// </summary>
    public static void Draft(string? titulo, IReadOnlyList<FilaDraft> filas, (string Corto, string Largo)? consejo = null)
    {
        var habia = draft.Length > 0;
        // El mismo sobre con el consejo puesto: no se vuelve arriba de la lista.
        var mismo = titulo == tituloDraft && filas.Count == draft.Length;
        draft = filas.ToArray();
        tituloDraft = titulo ?? "";
        consejoDraft = consejo;
        if (!mismo) desdeDraft = 0;
        Rehacer();
        if (ventana != IntPtr.Zero && habia != (draft.Length > 0)) PostMessage(ventana, WM_DRAFT, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>La fila «Mazo sugerido» tras un draft (ver Draft.MostrarMazo), o null.</summary>
    private static string? filaMazoDraft;

    /// <summary>Pone (o quita, con null) la fila para volver a ver el mazo sugerido del draft.</summary>
    public static void MazoDraft(string? etiqueta)
    {
        filaMazoDraft = etiqueta;
        Rehacer();
    }

    /// <summary>Abierta sin el ratón encima: en el taller (--abierta) y durante un draft (salvo que la plegaras).</summary>
    private static bool SiempreAbierta => ForzarAbierta || (draft.Length > 0 && !DraftPlegada);

    /// <summary>
    /// PLEGARLA EN EL DRAFT (1.26.2). Abierta todo el draft tapaba la primera
    /// columna de cartas del sobre, y no había forma de cerrarla (el usuario,
    /// 2026-10-25: «la barra sale abierta y no la puedo comprimir y me tapa»).
    /// Pulsando la fila del sobre se pliega como fuera del draft (se abre al
    /// pasar el ratón) o vuelve a quedarse abierta. Lo pone y lo guarda Program
    /// (ajustes.json), para que el próximo draft empiece como lo dejaste.
    ///
    /// PLEGADA DE SALIDA (el usuario, 2026-10-25: «sí, que salga plegada por
    /// defecto»): el consejo del entrenador ya sale en un aviso en cada elección,
    /// así que la columna no hace falta abierta para leerlo.
    /// </summary>
    public static volatile bool DraftPlegada = true;
    /// <summary>Quien guarda el cambio de <see cref="DraftPlegada"/> (Program, en ajustes.json).</summary>
    public static Action<bool>? AlPlegarDraft { get; set; }

    private static volatile CartaMazo[] rastreo = [];
    private static volatile int bibliotecaTam;
    private static int desdeRastreo;
    private static string firmaRastreo = "";
    private const int ALTO_RASTREO = 26;

    /// <summary>
    /// Lo que queda en tu biblioteca (en cada CartaMazo, N es lo que QUEDA de
    /// esa carta) y cuántas cartas tiene. Vacío fuera de partida. Lo pone Program.
    /// </summary>
    public static void Rastreo(IReadOnlyList<CartaMazo> filas, int biblioteca)
    {
        var orden = filas.OrderBy(c => c.Tierra).ThenBy(c => c.Cmc).ThenBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).ToArray();
        var firma = biblioteca + "|" + string.Join(",", orden.Select(c => $"{c.Grp}x{c.N}"));
        if (firma == firmaRastreo) return;
        firmaRastreo = firma;
        rastreo = orden;
        bibliotecaTam = biblioteca;
        if (orden.Length == 0) desdeRastreo = 0;
        Rehacer();
    }

    private static string Pct(int quedan, int total) => total <= 0 ? "—" : $"{Math.Round(100.0 * quedan / total)}%";

    /// <summary>
    /// Dónde acaba la columna ABIERTA, en la pantalla: el panel de similares se
    /// pone a su derecha para no taparla (el usuario, 2026-10-03: «la ventana
    /// que sale se solapa con la lista de cartas»). Null si no hay Arena.
    /// </summary>
    public static (int X, int Y)? EsquinaAbierta()
    {
        var (x, y, _) = Donde();
        return VentanaDeArena() == IntPtr.Zero ? null : (x + anchoAbierta, y);
    }

    /// <summary>Con el ratón encima de una carta del desplegable: su dato («grp»), para precalentarla. Lo pone Program.</summary>
    public static Action<string>? AlSenalarCarta { get; set; }

    /// <summary>Las cartas del mazo de ahora, ya con su ilustración en disco. Las pone Program.</summary>
    public static void CartasDelMazo(IReadOnlyList<CartaMazo> cartas)
    {
        // Como en el rastreador: por coste, las tierras al final, y por nombre.
        cartasMazo = cartas.OrderBy(c => c.Tierra).ThenBy(c => c.Cmc).ThenBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).ToArray();
        desdeCarta = 0;
        if (cartaAbierta is { } g && !cartasMazo.Any(c => c.Grp == g)) cartaAbierta = null;
        Rehacer();
    }

    /// <summary>Cuántas filas de carta caben debajo de lo demás sin salirse de la ventana de Arena.</summary>
    private static int CartasQueCaben(int altoResto)
    {
        var arena = VentanaDeArena();
        var altoArena = arena != IntPtr.Zero && GetWindowRect(arena, out var r) && r.Bottom > r.Top ? r.Bottom - r.Top : 1080;
        // La columna empieza al 18 % (ver Donde) y deja un margen abajo.
        var libre = altoArena - altoArena * 18 / 100 - 24 - altoResto;
        return Math.Max(4, libre / ALTO_CARTA);
    }

    private static int faseLatido;

    public static void EnCurso(string? dato)
    {
        enCurso = dato;
        faseCurso = 0;
        Refrescar();
    }

    /// <summary>
    /// Mide las etiquetas con la MISMA fuente con la que se pintan (Segoe UI
    /// 16) y ajusta el ancho abierto. `DT_CALCRECT` no dibuja: rellena el
    /// rectángulo con lo que ocuparía, que es justo lo que hace falta y lo
    /// único que acierta con nombres en japonés o en chino, donde contar
    /// caracteres no vale de nada.
    /// </summary>
    private static void MedirAncho()
    {
        var hdc = GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return;
        var fuente = CreateFont(16, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        var anterior = SelectObject(hdc, fuente);
        try
        {
            var ancho = ANCHO_ABIERTA;
            foreach (var f in Filas)
            {
                var r = new RECT();
                DrawText(hdc, Etiqueta(f), -1, ref r, DT_CALCRECT | DT_SINGLELINE);
                // El hueco del icono, el texto, y el aire de la derecha (y la
                // flecha del desplegable, o la ilustración y el coste de la carta).
                var extra = f.Accion is Accion.Mejorar or Accion.Draft ? 30 : f.Accion is Accion.CartaMazo or Accion.Rastreo or Accion.CartaDraft ? 70 : BotonesDe(f) is { } bf ? bf.Length * ANCHO_BOTON + 4 : 0;
                ancho = Math.Max(ancho, ANCHO_CERRADA + 2 + (r.Right - r.Left) + 16 + extra);
            }
            // Abierto el desplegable, un ancho fijo cómodo: si cambiara con cada
            // carta abierta, la columna daría saltos al recorrerla.
            if (desplegado) ancho = Math.Max(ancho, 340);
            anchoAbierta = Math.Min(ancho, ANCHO_MAXIMO);
            hayDesbordadas = ancho > ANCHO_MAXIMO && !desplegado;
        }
        catch { /* sin medir se queda el de siempre */ }
        finally
        {
            SelectObject(hdc, anterior);
            DeleteObject(fuente);
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    public static void FilasDeContexto(params (Accion Accion, string Dato, string Etiqueta)[] contexto)
    {
        ultimoContexto = contexto;
        // Sin fila del mazo no hay desplegable que mantener abierto.
        if (!contexto.Any(c => c.Accion == Accion.Mejorar)) { desplegado = false; cartaAbierta = null; }
        Rehacer();
    }

    /// <summary>
    /// Las filas que se ven: las del momento, con el desplegable del mazo
    /// metido debajo de su fila si está abierto, y las de siempre (salvo en
    /// partida o con el desplegable abierto).
    /// </summary>
    private static void Rehacer()
    {
        var contexto = ultimoContexto;
        var arriba = new List<Fila>();
        // El mazo sugerido del último draft, mientras no empiece otro.
        if (filaMazoDraft is { } fm && draft.Length == 0) arriba.Add(new Fila(Accion.MazoDraft, GlifoDe(Accion.MazoDraft), "", "mazodraft", fm));
        // EL SOBRE DEL DRAFT, lo primero: mientras dura, es lo único que se decide.
        var dr = draft;
        if (dr.Length > 0)
        {
            arriba.Add(new Fila(Accion.Draft, GlifoDe(Accion.Draft), "", "draft", tituloDraft,
                AyudaPropia: Textos.T(DraftPlegada ? "draft_fijar" : "draft_plegar")));
            if (consejoDraft is { } cd)
                arriba.Add(new Fila(Accion.ConsejoDraft, GlifoDe(Accion.ConsejoDraft), "", "draftconsejo", cd.Corto, AyudaPropia: cd.Largo));
            if (abierta)
            {
                var resto = ALTO_CABECERA + AIRE_ABAJO + (contexto.Length + 1) * ALTO_FILA + ALTO_CARTA * 2;
                var caben = CartasQueCaben(resto);
                desdeDraft = Math.Clamp(desdeDraft, 0, Math.Max(0, dr.Length - caben));
                if (desdeDraft > 0) arriba.Add(new Fila(Accion.MasCartas, "", "", "draft-arriba", Textos.T("col_cartas_antes", desdeDraft), Nivel: 1));
                foreach (var f in dr.Skip(desdeDraft).Take(caben))
                    arriba.Add(new Fila(Accion.CartaDraft, "", "", f.Carta.Grp.ToString(), f.Carta.Nombre, 1, f.Carta, f));
                var despues = dr.Length - desdeDraft - caben;
                if (despues > 0) arriba.Add(new Fila(Accion.MasCartas, "", "", "draft-abajo", Textos.T("col_cartas_despues", despues), Nivel: 1));
            }
        }
        // La mano ofrecida, lo primero: es lo único que hay que decidir YA.
        foreach (var c in contexto.Where(c => c.Accion == Accion.Mano)) arriba.Add(new Fila(c.Accion, GlifoDe(c.Accion), "", c.Dato, c.Etiqueta));
        // Y el último consejo, justo después: antes que la biblioteca (el usuario,
        // 2026-10-10: «que lo del último consejo salga en primera opción»).
        foreach (var c in contexto.Where(c => c.Accion == Accion.UltimoConsejo)) arriba.Add(new Fila(c.Accion, GlifoDe(c.Accion), "", c.Dato, c.Etiqueta));
        var rast = rastreo;
        if (rast.Length > 0)
        {
            var tierras = rast.Where(c => c.Tierra).Sum(c => c.N);
            arriba.Add(new Fila(Accion.Biblioteca, GlifoDe(Accion.Biblioteca), "", "biblioteca", Textos.T("col_biblioteca", bibliotecaTam, Pct(tierras, bibliotecaTam))));
            // Las cartas sólo con la columna abierta (cerrada, el icono) y sin el
            // desplegable del mazo abierto, que ya es una lista larga.
            if (abierta && !desplegado)
            {
                var resto = ALTO_CABECERA + AIRE_ABAJO + (contexto.Length + 1) * ALTO_FILA + ALTO_CARTA * 2;
                var caben = Math.Max(4, CartasQueCaben(resto) * ALTO_CARTA / ALTO_RASTREO);
                desdeRastreo = Math.Clamp(desdeRastreo, 0, Math.Max(0, rast.Length - caben));
                if (desdeRastreo > 0) arriba.Add(new Fila(Accion.MasCartas, "", "", "rast-arriba", Textos.T("col_cartas_antes", desdeRastreo), Nivel: 1));
                foreach (var c in rast.Skip(desdeRastreo).Take(caben))
                    arriba.Add(new Fila(Accion.Rastreo, "", "", c.Grp.ToString(), c.Nombre, 1, c));
                var despues = rast.Length - desdeRastreo - caben;
                if (despues > 0) arriba.Add(new Fila(Accion.MasCartas, "", "", "rast-abajo", Textos.T("col_cartas_despues", despues), Nivel: 1));
            }
        }
        foreach (var c in contexto.Where(c => c.Accion is not (Accion.Mano or Accion.UltimoConsejo)))
        {
            arriba.Add(new Fila(c.Accion, GlifoDe(c.Accion), "", c.Dato, c.Etiqueta));
            if (c.Accion != Accion.Mejorar || !desplegado) continue;
            // El creador de mazos y el plan eran de la web: el programa autónomo no los lleva.
            if (!Autonomo || ConstructorAutonomo) arriba.Add(new Fila(Accion.Creador, "", "col_creador", c.Dato, Nivel: 1));
            // El plan del entrenador de este mazo, para verlo y corregirlo en la web
            // (el usuario, 2026-10-11: «en el desplegable de mejorar el mazo debería
            // haber una opción para ver el prompt y en su caso editarlo»).
            if (!Autonomo) arriba.Add(new Fila(Accion.PlanMazo, "", "col_plan_mazo", c.Dato, Nivel: 1));
            var cartas = cartasMazo;
            // Lo que ocupa lo demás, para saber cuántas cartas caben.
            var resto = ALTO_CABECERA + AIRE_ABAJO + contexto.Length * ALTO_FILA + ALTO_CARTA * 3;
            var caben = CartasQueCaben(resto);
            desdeCarta = Math.Clamp(desdeCarta, 0, Math.Max(0, cartas.Length - caben));
            if (desdeCarta > 0) arriba.Add(new Fila(Accion.MasCartas, "", "", "arriba", Textos.T("col_cartas_antes", desdeCarta), Nivel: 1));
            foreach (var carta in cartas.Skip(desdeCarta).Take(caben))
                arriba.Add(new Fila(Accion.CartaMazo, "", "", carta.Grp.ToString(), carta.Nombre, 1, carta));
            var despues = cartas.Length - desdeCarta - caben;
            if (despues > 0) arriba.Add(new Fila(Accion.MasCartas, "", "", "abajo", Textos.T("col_cartas_despues", despues), Nivel: 1));
        }
        var conFijas = !(soloContexto && contexto.Length > 0) && !desplegado;
        var nuevas = new List<Fila>(arriba);
        if (conFijas)
        {
            nuevas.AddRange(Autonomo ? FijasAutonomo : Fijas);
            bool novedad; lock (destacadas) novedad = destacadas.Contains("version");
            if (novedad) nuevas.Insert(nuevas.Count - 1, FilasPrograma.First(f => f.Accion == Accion.Version));
        }
        cuantasDeContexto = conFijas ? arriba.Count : 0;
        Filas = nuevas.ToArray();
        MedirAncho();   // el nombre del mazo o de la carta cambia lo que mide
        Refrescar();
    }

    /// <summary>Glifos de «Segoe MDL2 Assets» de las filas de contexto: estrella, copiar, enlace.</summary>
    private static string GlifoDe(Accion a) => a switch
    {
        Accion.Mejorar => "\uE735",
        Accion.Similares => "\uE8C8",
        Accion.Combos => "\uE71B",
        Accion.Amenaza => "\uE7BA",
        Accion.Sinergias => "\uE945",
        Accion.Resumen => "\uE7C3",
        Accion.SinergiaRival => "\uE7BA",
        Accion.Biblioteca => "\uE8F1",
        Accion.Consejo => "\uE82F",
        Accion.Mano => "\uE82F",
        Accion.MazoRival => "\uE77B",
        Accion.UltimoConsejo => "\uE81C",
        Accion.Draft => "\uE8FD",
        Accion.ConsejoDraft => "\uE82F",
        Accion.PedirConsejo => "\uE82F",
        Accion.MazoDraft => "\uE8F1",
        _ => "",
    };

    /// <summary>El hueco entre lo del momento (arriba) y lo de siempre (abajo), con su raya en medio.</summary>
    private const int AIRE_GRUPO = 14;
    private static int Alto
    {
        get
        {
            var filas = Filas;
            var suma = 0;
            foreach (var f in filas) suma += AltoDe(f);
            return ALTO_CABECERA + suma + (cuantasDeContexto > 0 ? AIRE_GRUPO : 0) + AIRE_ABAJO;
        }
    }

    /// <summary>Lo que mide una fila: las de siempre 44; las del desplegable, más finas.</summary>
    private static int AltoDe(Fila f) => f.Nivel == 0 ? ALTO_FILA : f.Accion == Accion.Rastreo ? ALTO_RASTREO : ALTO_CARTA;

    /// <summary>Dónde empieza la fila i: las de siempre bajan el hueco del grupo cuando hay filas del momento.</summary>
    private static int ArribaDe(int i)
    {
        var filas = Filas;
        var y = ALTO_CABECERA;
        for (var k = 0; k < i && k < filas.Length; k++) y += AltoDe(filas[k]);
        return y + (cuantasDeContexto > 0 && i >= cuantasDeContexto ? AIRE_GRUPO : 0);
    }

    // El procedimiento en un campo estático a propósito: Windows guarda su
    // puntero, y si el recolector se llevara el delegado el siguiente mensaje
    // saltaría a memoria liberada.
    private static WndProc? procedimiento;
    private static IntPtr ventana;

    /// <summary>
    /// LA FLOR DE LA MARCA, que es el icono del propio ejecutable.
    ///
    /// Antes iba un cuadrado ámbar con las letras «MC»: se entendía, pero sobre
    /// el juego una marca se reconoce por el dibujo, no leyéndola (pedido por
    /// el usuario el 2026-09-24). No hace falta meter ninguna imagen nueva: el
    /// .exe ya lleva `mtgcorner.ico` con la flor en seis tamaños, y de ahí se
    /// saca.
    ///
    /// Primero por el recurso del módulo —el apphost de .NET guarda el icono de
    /// la aplicación con el identificador 32512—, que deja escoger el tamaño y
    /// coge el fotograma que mejor le va. Si eso fallara, se extrae del fichero
    /// del ejecutable, que devuelve el de 32×32. Y si tampoco, se pinta el
    /// cuadro de letras de siempre: la columna nunca se queda sin cabecera.
    /// </summary>
    private static IntPtr iconoMarca;
    private static bool iconoBuscado;

    // GDI+ para la miniatura de la carta en la fila (como en PanelCartas).
    private struct GdiplusStartupInput { public int GdiplusVersion; public IntPtr DebugEventCallback; public bool SuppressBackgroundThread, SuppressExternalCodecs; }
    [DllImport("gdiplus.dll")] private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput entrada, IntPtr salida);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] private static extern int GdipLoadImageFromFile(string fichero, out IntPtr imagen);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateFromHDC(IntPtr hdc, out IntPtr grafico);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteGraphics(IntPtr grafico);
    [DllImport("gdiplus.dll")] private static extern int GdipSetInterpolationMode(IntPtr grafico, int modo);
    [DllImport("gdiplus.dll")] private static extern int GdipDrawImageRectI(IntPtr grafico, IntPtr imagen, int x, int y, int ancho, int alto);
    private static IntPtr gdiplus;
    private static readonly Dictionary<string, IntPtr> imagenesMini = new();

    /// <summary>La carta pequeña (22×31) centrada en el hueco del glifo. False si no se pudo cargar.</summary>
    private static bool PintarMiniatura(IntPtr hdc, string fichero, RECT hueco)
    {
        if (gdiplus == IntPtr.Zero) { var entrada = new GdiplusStartupInput { GdiplusVersion = 1 }; GdiplusStartup(out gdiplus, ref entrada, IntPtr.Zero); }
        if (!imagenesMini.TryGetValue(fichero, out var img))
        {
            img = GdipLoadImageFromFile(fichero, out var cargada) == 0 ? cargada : IntPtr.Zero;
            imagenesMini[fichero] = img;
        }
        if (img == IntPtr.Zero) return false;
        if (GdipCreateFromHDC(hdc, out var g) != 0 || g == IntPtr.Zero) return false;
        GdipSetInterpolationMode(g, 7);
        const int w = 22, h = 31;
        GdipDrawImageRectI(g, img, hueco.Left + (hueco.Right - hueco.Left - w) / 2, hueco.Top + (hueco.Bottom - hueco.Top - h) / 2, w, h);
        GdipDeleteGraphics(g);
        return true;
    }

    private static IntPtr IconoMarca(int tam)
    {
        if (iconoBuscado) return iconoMarca;
        iconoBuscado = true;
        try
        {
            iconoMarca = LoadImage(GetModuleHandle(null), "#32512", IMAGE_ICON, tam, tam, LR_DEFAULTCOLOR);
            if (iconoMarca == IntPtr.Zero && Environment.ProcessPath is { } exe
                && ExtractIconEx(exe, 0, out var grande, out var pequeno, 1) > 0)
            {
                iconoMarca = grande != IntPtr.Zero ? grande : pequeno;
            }
        }
        catch { iconoMarca = IntPtr.Zero; }
        return iconoMarca;
    }
    private static Thread? hilo;
    private static bool abierta;
    private static bool siguiendoRaton;
    private static int filaBajoRaton = -1;
    private static bool visible;
    private static Func<Accion, string?, Task>? alPulsar;
    private static Func<bool>? arrancaSolo;
    /// <summary>Modo de prueba: se ve aunque Arena no sea la ventana activa (para
    /// mirarla desde otra ventana). En el residente, nunca.</summary>
    public static bool SiempreVisible;
    /// <summary>Modo de prueba: nace abierta y no se cierra al salir el ratón, para fotografiarla
    /// (Unity recoloca el cursor y una foto con ratón simulado sale siempre cerrada).</summary>
    public static bool ForzarAbierta;

    /// <summary>
    /// Arranca la columna en su hilo. <paramref name="pulsar"/> es lo que hace
    /// cada icono (corre fuera del hilo de la ventana, así que puede tardar);
    /// <paramref name="arranque"/> dice si el arranque automático está puesto,
    /// para el texto de ese icono.
    /// </summary>
    public static void Iniciar(Func<Accion, string?, Task> pulsar, Func<bool> arranque)
    {
        if (hilo is not null) return;
        alPulsar = pulsar;
        arrancaSolo = arranque;
        hilo = new Thread(Correr) { IsBackground = true, Name = "columna" };
        hilo.Start();
    }

    /// <summary>La quita. Se puede llamar desde cualquier hilo.</summary>
    public static void Cerrar()
    {
        if (ventana != IntPtr.Zero) PostMessage(ventana, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Vuelve a pintar (por ejemplo, tras cambiar el arranque automático).</summary>
    public static void Refrescar()
    {
        if (ventana != IntPtr.Zero) InvalidateRect(ventana, IntPtr.Zero, true);
    }

    private static void Correr()
    {
        try
        {
            // En píxeles de verdad, como el aviso: sin esto, en una pantalla al
            // 150 % la columna saldría fuera del borde de Arena.
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { /* Windows viejos */ }

            procedimiento = Procedimiento;
            var instancia = GetModuleHandle(null);
            var clase = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedimiento),
                hInstance = instancia,
                // La flecha de siempre: sin cursor de clase, Windows deja el que
                // hubiera (a veces el reloj de arena del arranque).
                hCursor = LoadCursor(IntPtr.Zero, IDC_ARROW),
                lpszClassName = "MtgCornerColumna",
            };
            RegisterClassEx(ref clase);

            abierta = ForzarAbierta;
            MedirAncho();
            var anchoInicial = abierta ? anchoAbierta : ANCHO_CERRADA;
            var (x, y, ver) = Donde();
            ventana = CreateWindowEx(
                WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE,
                "MtgCornerColumna", "MTG Corner", WS_POPUP,
                x, y, anchoInicial, Alto, IntPtr.Zero, IntPtr.Zero, instancia, IntPtr.Zero);
            if (ventana == IntPtr.Zero) return;

            Recortar(anchoInicial);
            SetLayeredWindowAttributes(ventana, 0, 236, LWA_ALPHA);
            CrearAyuda(instancia);
            CrearVista(instancia);
            SetTimer(ventana, new IntPtr(1), 500, IntPtr.Zero);
            // El latido rápido del visor: sólo hace algo con la columna abierta
            // y alguna etiqueta que no cabe (ver Pintar).
            SetTimer(ventana, new IntPtr(2), 40, IntPtr.Zero);
            visible = ver;
            ShowWindow(ventana, ver ? SW_SHOWNOACTIVATE : SW_HIDE);

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch { /* sin escritorio o sin permisos: el residente sigue sin columna */ }
        finally
        {
            if (ayuda != IntPtr.Zero) DestroyWindow(ayuda);
            if (vista != IntPtr.Zero) DestroyWindow(vista);
            ayuda = vista = IntPtr.Zero; vistaVisible = false; ventana = IntPtr.Zero; hilo = null;
        }
    }

    private static void Recortar(int ancho) =>
        SetWindowRgn(ventana, CreateRoundRectRgn(0, 0, ancho + 1, Alto + 1, 14, 14), true);

    /// <summary>La ventana principal de Arena, o cero. La usa también el panel de cartas.</summary>
    internal static IntPtr VentanaDeArena()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("MTGA"))
            {
                using (p) { if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; }
            }
        }
        catch { /* sin permisos para listar procesos */ }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Pegada al borde IZQUIERDO de Arena, en el TERCIO SUPERIOR.
    ///
    /// A la izquierda porque es donde la pone Untapped y es lo que la gente
    /// tiene aprendido (pedido por el usuario el 2026-09-24), y porque el lado
    /// derecho es justo donde Arena amplía la carta que tienes bajo el ratón
    /// en la partida: ahí un accesorio siempre acaba estorbando. En el tercio
    /// superior y no a media altura por lo mismo.
    ///
    /// La posición NO depende de lo ancha que esté: anclada a la izquierda, al
    /// abrirse crece hacia la derecha y los iconos no se mueven de su sitio.
    ///
    /// Y si se ve: sólo con Arena delante (o la propia columna, que al pulsarla
    /// es lo que hay debajo del ratón) y sin minimizar. No mira en qué pantalla
    /// del juego estás: sale igual en la home, en los mazos y en la partida.
    /// </summary>
    private static (int X, int Y, bool Ver) Donde()
    {
        var arena = VentanaDeArena();
        if (arena == IntPtr.Zero || IsIconic(arena) || !GetWindowRect(arena, out var r) || r.Right <= r.Left) return (0, 0, false);
        var delante = GetForegroundWindow();
        var ver = SiempreVisible || delante == arena || delante == ventana;
        return (r.Left + MARGEN, r.Top + (r.Bottom - r.Top) * 18 / 100, ver);
    }

    private static void Recolocar()
    {
        var ancho = abierta ? anchoAbierta : ANCHO_CERRADA;
        var (x, y, ver) = Donde();
        if (ver != visible)
        {
            visible = ver;
            if (!ver && !SiempreAbierta) { abierta = false; filaBajoRaton = -1; ancho = ANCHO_CERRADA; }
            // Vuelve Arena en pleno draft: abierta otra vez.
            if (ver && SiempreAbierta && !abierta) { abierta = true; ancho = anchoAbierta; Rehacer(); }
        }
        SetWindowPos(ventana, HWND_TOPMOST, x, y, ancho, Alto, SWP_NOACTIVATE | (ver ? SWP_SHOWWINDOW : SWP_HIDEWINDOW));
        Recortar(ancho);
    }

    /// <summary>El hueco del botón k de la fila de una carta.</summary>
    private static RECT RectBoton(int k, int n, int arriba, int ancho)
    {
        var izq = ancho - 6 - (n - k) * ANCHO_BOTON;
        return new RECT { Left = izq, Top = arriba + 7, Right = izq + ANCHO_BOTON - 2, Bottom = arriba + ALTO_FILA - 7 };
    }

    /// <summary>Qué botón hay bajo el ratón en esa fila (0..2), o -1 (no es la fila de una carta, o no está encima).</summary>
    private static int BotonEn(int fila, IntPtr lParam)
    {
        var filas = Filas;
        if (!abierta || fila < 0 || fila >= filas.Length || BotonesDe(filas[fila]) is not { } botones) return -1;
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var arriba = ArribaDe(fila);
        for (var k = 0; k < botones.Length; k++)
        {
            var r = RectBoton(k, botones.Length, arriba, anchoAbierta);
            if (x >= r.Left && x < r.Right) return k;
        }
        return -1;
    }

    /// <summary>
    /// Un clic nuevo con el botón izquierdo: si NO cae en una ventana de este
    /// programa (la columna, una ventana de cartas, un aviso), es en el juego, y
    /// se cierra lo abierto: el desplegable del mazo (la columna vuelve a su
    /// sitio) y lo que cierre quien la arrancó (AlPulsarFuera).
    /// </summary>
    private static void MirarClicFuera()
    {
        if (!GetCursorPos(out var p)) return;
        var raiz = GetAncestor(WindowFromPoint(p), 2 /* GA_ROOT */);
        if (raiz == IntPtr.Zero) return;
        GetWindowThreadProcessId(raiz, out var pid);
        if (pid == (uint)Environment.ProcessId) return;
        if (desplegado || cartaAbierta is not null)
        {
            desplegado = false; cartaAbierta = null; desdeCarta = 0;
            if (!SiempreAbierta) { abierta = false; filaBajoRaton = -1; botonBajoRaton = -1; }
            Rehacer(); Recolocar();
        }
        try { AlPulsarFuera?.Invoke(); } catch { /* lo de fuera, a su aire */ }
    }

    /// <summary>La fila bajo un punto de la ventana, o -1.</summary>
    private static int FilaEn(IntPtr lParam)
    {
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        var filas = Filas;
        for (var i = 0; i < filas.Length; i++)
        {
            var arriba = ArribaDe(i);
            if (y >= arriba && y < arriba + AltoDe(filas[i])) return i;
        }
        return -1;
    }

    private static IntPtr Procedimiento(IntPtr hWnd, uint mensaje, IntPtr wParam, IntPtr lParam)
    {
        switch (mensaje)
        {
            case WM_PAINT:
                Pintar(hWnd);
                return IntPtr.Zero;

            // Sin borrado de fondo: el doble búfer de Pintar cubre la ventana
            // entera, y borrar antes es justo el fogonazo que se veía.
            case WM_ERASEBKGND:
                return new IntPtr(1);

            case WM_TIMER:
                if (wParam.ToInt64() == 2)
                {
                    // ¿Un clic nuevo? Si cae fuera de nuestras ventanas, se cierra lo abierto.
                    var abajo = (GetAsyncKeyState(0x01 /* VK_LBUTTON */) & 0x8000) != 0;
                    if (abajo && !botonAbajo && visible) MirarClicFuera();
                    botonAbajo = abajo;
                    // EL VISOR: las etiquetas que no caben se desplazan de lado
                    // (pedido del usuario el 2026-09-26: «a veces se recortan las
                    // letras»). Sólo se repinta cuando hay algo que mover.
                    bool late; lock (destacadas) late = destacadas.Count > 0;
                    if (late) faseLatido++;
                    if ((abierta && (hayDesbordadas || botonDesborda)) || late) { ticksVisor++; InvalidateRect(hWnd, IntPtr.Zero, false); }
                    else ticksVisor = 0;
                    return IntPtr.Zero;
                }
                Recolocar();
                ActualizarVista();
                ActualizarAyuda();
                // Los puntos del indicador de carga andan con este latido.
                if (enCurso is not null) { faseCurso++; InvalidateRect(hWnd, IntPtr.Zero, false); }
                return IntPtr.Zero;

            // Pulsar la columna NO activa la columna: el teclado y el foco
            // siguen en el juego.
            case WM_MOUSEACTIVATE:
                return new IntPtr(MA_NOACTIVATE);

            case WM_MOUSEMOVE:
            {
                if (!siguiendoRaton)
                {
                    var seguir = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = hWnd };
                    siguiendoRaton = TrackMouseEvent(ref seguir);
                }
                var fila = FilaEn(lParam);
                var boton = BotonEn(fila, lParam);
                var cambia = !abierta || fila != filaBajoRaton || boton != botonBajoRaton;
                // Otro botón: su frase empieza a correr desde el principio.
                if (fila != filaBajoRaton || boton != botonBajoRaton) { botonDesborda = false; ticksVisor = 0; }
                botonBajoRaton = boton;
                if (!abierta) { abierta = true; if (rastreo.Length > 0) Rehacer(); Recolocar(); }
                // Una carta del desplegable recién señalada: a precalentar (ver AlSenalarCarta).
                var filasM = Filas;
                if (fila != filaBajoRaton && fila >= 0 && fila < filasM.Length && filasM[fila].Accion is Accion.CartaMazo or Accion.Rastreo
                    && filasM[fila].Dato is { } datoSenalado && AlSenalarCarta is { } senalar)
                    _ = Task.Run(() => { try { senalar(datoSenalado); } catch { /* sin precalentar, se pide al pulsar */ } });
                var otraFila = fila != filaBajoRaton;
                filaBajoRaton = fila;
                if (otraFila) ActualizarVista();
                if (cambia) InvalidateRect(hWnd, IntPtr.Zero, true);
                return IntPtr.Zero;
            }

            // Ya bajó la carta grande que se esperaba: a la vista, si sigue señalada.
            case WM_VISTA:
                ActualizarVista();
                ActualizarAyuda();
                return IntPtr.Zero;

            // Empieza un draft (se abre) o acaba (se cierra, si no está el ratón encima).
            case WM_DRAFT:
                if (SiempreAbierta) abierta = true;
                else if (!siguiendoRaton) { abierta = false; filaBajoRaton = -1; }
                Rehacer();
                Recolocar();
                InvalidateRect(hWnd, IntPtr.Zero, true);
                return IntPtr.Zero;

            case WM_MOUSELEAVE:
                siguiendoRaton = false;
                if (SiempreAbierta) return IntPtr.Zero;
                /**
                 * EL DESPLEGABLE DEL MAZO SE QUEDA ABIERTO hasta que se cierra con
                 * su flecha o se elige otra cosa de la columna (el usuario,
                 * 2026-10-03: al ir a la ventana de similares, que está a la
                 * derecha, se cerraba y había que volver a abrirlo). La columna se
                 * queda abierta con él; sólo deja de resaltar la fila.
                 */
                if (desplegado)
                {
                    filaBajoRaton = -1;
                    ActualizarVista();
                    InvalidateRect(hWnd, IntPtr.Zero, true);
                    return IntPtr.Zero;
                }
                abierta = false;
                filaBajoRaton = -1;
                ActualizarVista();
                botonBajoRaton = -1;
                // Al cerrarse la columna, el desplegable se pliega y el rastreador se queda en su fila.
                if (desplegado || rastreo.Length > 0) { desplegado = false; cartaAbierta = null; desdeCarta = 0; Rehacer(); }
                Recolocar();
                InvalidateRect(hWnd, IntPtr.Zero, true);
                return IntPtr.Zero;

            case WM_MOUSEWHEEL:
            {
                // La rueda recorre las cartas del desplegable (o, sin él, las del rastreador), de tres en tres.
                var giro = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                if (desplegado && cartasMazo.Length > 0) desdeCarta = Math.Max(0, desdeCarta - Math.Sign(giro) * 3);
                else if (draft.Length > 0) desdeDraft = Math.Max(0, desdeDraft - Math.Sign(giro) * 3);
                else if (rastreo.Length > 0) desdeRastreo = Math.Max(0, desdeRastreo - Math.Sign(giro) * 3);
                else return IntPtr.Zero;
                Rehacer();
                Recolocar();
                return IntPtr.Zero;
            }

            case WM_LBUTTONUP:
            {
                var fila = FilaEn(lParam);
                var filas = Filas;
                // La cabecera (el trébol y la marca) lleva a la portada de la web
                // (pedido del usuario el 2026-09-26).
                var yPulsado = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                if (fila < 0 && yPulsado >= 0 && yPulsado < ALTO_CABECERA && alPulsar is { } pulsarInicio)
                {
                    _ = Task.Run(async () => { try { await pulsarInicio(Accion.Inicio, null); } catch { /* lo cuenta quien la lanzó */ } });
                    return IntPtr.Zero;
                }
                if (fila >= 0 && fila < filas.Length)
                {
                    // EL DESPLEGABLE se maneja aquí mismo, sin salir de la columna.
                    var f = filas[fila];
                    switch (f.Accion)
                    {
                        // En el programa autónomo la fila no se despliega: abre el programa en ese mazo (lo hace quien escucha).
                        case Accion.Mejorar when !Autonomo:
                            desplegado = !desplegado; cartaAbierta = null; desdeCarta = 0;
                            // Abierto el desplegable, abierta la columna: se queda así hasta cerrarlo.
                            if (desplegado) abierta = true;
                            Rehacer(); Recolocar();
                            return IntPtr.Zero;
                        case Accion.CartaMazo or Accion.Rastreo when f.Carta is { } carta && alPulsar is { } pulsarCarta:
                        {
                            // Directo a la ventana de sus similares (con pestañas para lo demás).
                            // En el autónomo la carta se abre en el programa, no en una ventanita de la columna: no queda marcada.
                            cartaAbierta = Autonomo ? null : carta.Grp;
                            InvalidateRect(hWnd, IntPtr.Zero, false);
                            var datoC = carta.Grp.ToString();
                            _ = Task.Run(async () => { try { await pulsarCarta(Accion.Similares, datoC); } catch { /* lo cuenta quien la lanzó */ } });
                            return IntPtr.Zero;
                        }
                        case Accion.Draft:
                        {
                            // La chincheta: clavar o soltar la columna durante el draft (ver DraftPlegada).
                            // Con el ratón encima sigue abierta; al salir, se pliega si se soltó.
                            DraftPlegada = !DraftPlegada;
                            var guardar = AlPlegarDraft;
                            var valor = DraftPlegada;
                            if (guardar is not null) _ = Task.Run(() => { try { guardar(valor); } catch { /* sin guardar, vale para esta sesión */ } });
                            filaAyuda = -1;   // la ayuda de la fila cambia con ella
                            Rehacer(); Recolocar();
                            InvalidateRect(hWnd, IntPtr.Zero, true);
                            return IntPtr.Zero;
                        }
                        case Accion.CartaDraft:
                            return IntPtr.Zero;
                        case Accion.MasCartas when f.Dato is "draft-arriba" or "draft-abajo":
                            desdeDraft = Math.Max(0, desdeDraft + (f.Dato == "draft-arriba" ? -8 : 8));
                            Rehacer(); Recolocar();
                            return IntPtr.Zero;
                        case Accion.MasCartas when f.Dato is "rast-arriba" or "rast-abajo":
                            desdeRastreo = Math.Max(0, desdeRastreo + (f.Dato == "rast-arriba" ? -8 : 8));
                            Rehacer(); Recolocar();
                            return IntPtr.Zero;
                        case Accion.MasCartas:
                            desdeCarta = Math.Max(0, desdeCarta + (f.Dato == "arriba" ? -8 : 8));
                            Rehacer(); Recolocar();
                            return IntPtr.Zero;
                    }
                }
                if (fila >= 0 && fila < filas.Length && alPulsar is { } pulsar)
                {
                    var accion = filas[fila].Accion;
                    var dato = filas[fila].Dato;
                    // Una fila con botones: el pulsado decide. Sin botón, en la de una carta
                    // sus parecidas; en «Programa», la versión.
                    if (BotonesDe(filas[fila]) is { } bs)
                    {
                        var bp = BotonEn(fila, lParam);
                        if (bp >= 0 && bp < bs.Length) { accion = bs[bp].Fila.Accion; if (accion is not (Accion.Similares or Accion.Combos or Accion.Sinergias)) dato = bs[bp].Fila.Dato; }
                        else if (accion == Accion.Programa) { accion = Accion.Version; dato = "version"; }
                    }
                    // Otra opción de la columna: el desplegable del mazo se pliega.
                    if (desplegado) { desplegado = false; cartaAbierta = null; desdeCarta = 0; Rehacer(); Recolocar(); }
                    // Fuera del hilo de la ventana: lo que hace un icono puede
                    // tardar (subir la colección), y el bucle de mensajes no
                    // puede pararse a esperarlo.
                    _ = Task.Run(async () => { try { await pulsar(accion, dato); } catch { /* lo cuenta quien la lanzó */ } });
                }
                return IntPtr.Zero;
            }

            case WM_CLOSE:
                DestroyWindow(hWnd);
                return IntPtr.Zero;

            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProc(hWnd, mensaje, wParam, lParam);
    }

    /// <summary>
    /// El dibujo: fondo oscuro como el aviso, la marca ámbar arriba, y una fila
    /// por icono. Abierta, el nombre a la derecha del icono y la fila bajo el
    /// ratón resaltada.
    /// </summary>
    private static void Pintar(IntPtr hWnd)
    {
        var pantalla = BeginPaint(hWnd, out var ps);
        var ancho = abierta ? anchoAbierta : ANCHO_CERRADA;
        // Se vuelve a decidir en cada pintado: sin botón señalado (el ratón se fue,
        // la columna se cerró), el visor deja de latir por su frase.
        botonDesborda = false;
        // DOBLE BÚFER: todo se pinta en un mapa de bits y se vuelca de una vez.
        // Pintando directo, al abrirse la columna (cambia de ancho y se repinta
        // entera) y con el visor repintando cada 40 ms se veía el fondo un
        // instante antes que los iconos: «un parpadeo del menú» (el usuario,
        // 2026-09-27). Y WM_ERASEBKGND no borra nada (ver Procedimiento).
        var hdc = CreateCompatibleDC(pantalla);
        var lienzo = CreateCompatibleBitmap(pantalla, Math.Max(1, ancho), Math.Max(1, Alto));
        var lienzoAnterior = SelectObject(hdc, lienzo);
        var fondo = CreateSolidBrush(Rgb(9, 13, 24));
        var resalte = CreateSolidBrush(Rgb(26, 34, 54));
        var separador = CreateSolidBrush(Rgb(148, 163, 184));
        var ambar = CreateSolidBrush(Rgb(245, 158, 11));
        var glifos = CreateFont(19, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe MDL2 Assets");
        var marca = CreateFont(12, 0, 0, 0, 800, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        var texto = CreateFont(16, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        try
        {
            var todo = new RECT { Left = 0, Top = 0, Right = ancho, Bottom = Alto };
            FillRect(hdc, ref todo, fondo);
            SetBkMode(hdc, TRANSPARENT_BK);

            // La marca: la flor del programa, centrada en la parte estrecha. Si
            // el icono no se pudiera cargar, el cuadro ámbar con «MC» de antes.
            var cuadro = new RECT { Left = 11, Top = 9, Right = 35, Bottom = 33 };
            // EL LATIDO: con algo nuevo esperando (un resumen, una versión), el
            // trébol respira: crece y encoge suave.
            bool late; lock (destacadas) late = destacadas.Count > 0;
            var extra = late ? (int)Math.Round(2.5 * (1 + Math.Sin(faseLatido / 9.0))) : 0;
            var flor = IconoMarca(cuadro.Right - cuadro.Left);
            if (flor != IntPtr.Zero)
            {
                DrawIconEx(hdc, cuadro.Left - extra, cuadro.Top - extra, flor,
                    cuadro.Right - cuadro.Left + extra * 2, cuadro.Bottom - cuadro.Top + extra * 2, 0, IntPtr.Zero, DI_NORMAL);
            }
            else
            {
                FillRect(hdc, ref cuadro, ambar);
                SelectObject(hdc, marca);
                SetTextColor(hdc, Rgb(15, 16, 34));
                DrawText(hdc, "MC", -1, ref cuadro, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            }
            if (abierta)
            {
                SetTextColor(hdc, Rgb(252, 211, 77));
                var rMarca = new RECT { Left = ANCHO_CERRADA + 2, Top = 9, Right = ancho - 10, Bottom = 33 };
                DrawText(hdc, "MTG CORNER", -1, ref rMarca, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                // EL MARCADOR DE LA SESIÓN, a la derecha: «3 – 1».
                if (victorias + derrotas > 0)
                {
                    SelectObject(hdc, texto);
                    SetTextColor(hdc, victorias > derrotas ? Rgb(74, 222, 128) : derrotas > victorias ? Rgb(248, 113, 113) : Rgb(203, 213, 225));
                    var rMarcador = new RECT { Left = ancho - 90, Top = 9, Right = ancho - 12, Bottom = 33 };
                    DrawText(hdc, $"{victorias} – {derrotas}", -1, ref rMarcador, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
                    SelectObject(hdc, marca);
                }
            }

            var filas = Filas;
            var contexto = cuantasDeContexto;
            for (var i = 0; i < filas.Length; i++)
            {
                var arriba = ArribaDe(i);
                if (filas[i].Nivel > 0 && abierta)
                {
                    PintarDelMazo(hdc, filas[i], i, arriba, ancho, texto, glifos);
                    continue;
                }
                // La raya entre lo del momento y lo de siempre, en medio del
                // hueco: que se vea dónde acaba lo de la partida (pedido del
                // usuario el 2026-09-26: la fina de antes no se distinguía).
                if (contexto > 0 && i == contexto)
                {
                    var raya = new RECT { Left = 10, Top = arriba - AIRE_GRUPO / 2 - 1, Right = ancho - 10, Bottom = arriba - AIRE_GRUPO / 2 + 1 };
                    FillRect(hdc, ref raya, separador);
                }
                if (abierta && i == filaBajoRaton)
                {
                    var r = new RECT { Left = 4, Top = arriba + 2, Right = ancho - 4, Bottom = arriba + ALTO_FILA - 2 };
                    FillRect(hdc, ref r, resalte);
                }
                bool nueva;
                lock (destacadas) nueva = filas[i].Dato is { } dd && destacadas.Contains(dd);
                SelectObject(hdc, glifos);
                SetTextColor(hdc, i == filaBajoRaton ? Rgb(255, 255, 255) : nueva ? Rgb(252, 211, 77) : Rgb(186, 196, 214));
                var rGlifo = new RECT { Left = 0, Top = arriba, Right = ANCHO_CERRADA, Bottom = arriba + ALTO_FILA };
                var ocupada = enCurso is not null && filas[i].Dato == enCurso;
                string? mini = null;
                if (!ocupada && filas[i].Accion == Accion.Similares && filas[i].Dato is { } datoMini)
                    lock (miniaturas) miniaturas.TryGetValue(datoMini.Split(':')[0], out mini);
                if (mini is not null && PintarMiniatura(hdc, mini, rGlifo)) { /* la carta en vez del glifo */ }
                else DrawText(hdc, ocupada ? "" : filas[i].Glifo, -1, ref rGlifo, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                if (nueva && !ocupada)
                {
                    // El punto: en la esquina del glifo, sin borde.
                    var pincelAnterior = SelectObject(hdc, ambar);
                    var plumaAnterior = SelectObject(hdc, GetStockObject(8 /* NULL_PEN */));
                    Ellipse(hdc, ANCHO_CERRADA - 15, arriba + 9, ANCHO_CERRADA - 6, arriba + 18);
                    SelectObject(hdc, plumaAnterior);
                    SelectObject(hdc, pincelAnterior);
                }

                if (abierta)
                {
                    SelectObject(hdc, texto);
                    SetTextColor(hdc, i == filaBajoRaton ? Rgb(255, 255, 255) : nueva ? Rgb(252, 211, 77) : Rgb(226, 232, 240));
                    var esMazo = filas[i].Accion == Accion.Mejorar;
                    var esSobre = filas[i].Accion == Accion.Draft;
                    var botones = ocupada ? null : BotonesDe(filas[i]);
                    var conBotones = botones is not null;
                    var rTexto = new RECT { Left = ANCHO_CERRADA + 2, Top = arriba, Right = ancho - (esMazo || esSobre ? 36 : botones is not null ? botones.Length * ANCHO_BOTON + 12 : 10), Bottom = arriba + ALTO_FILA };
                    if (esSobre)
                    {
                        // La chincheta del sobre: clavada (azul), la columna se queda abierta
                        // todo el draft; suelta (gris), se pliega como siempre. Ver DraftPlegada.
                        SelectObject(hdc, glifos);
                        SetTextColor(hdc, DraftPlegada ? Rgb(148, 163, 184) : Rgb(56, 189, 248));
                        var rChincheta = new RECT { Left = ancho - 36, Top = arriba, Right = ancho - 8, Bottom = arriba + ALTO_FILA };
                        DrawText(hdc, DraftPlegada ? "" : "", -1, ref rChincheta, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                        SelectObject(hdc, texto);
                        SetTextColor(hdc, i == filaBajoRaton ? Rgb(255, 255, 255) : nueva ? Rgb(252, 211, 77) : Rgb(226, 232, 240));
                    }
                    if (botones is not null)
                    {
                        // Los botones a la derecha; el señalado, resaltado y en azul.
                        SelectObject(hdc, glifos);
                        for (var k = 0; k < botones.Length; k++)
                        {
                            var rB = RectBoton(k, botones.Length, arriba, ancho);
                            var sobreBoton = i == filaBajoRaton && k == botonBajoRaton;
                            if (sobreBoton) { var pb = CreateSolidBrush(Rgb(40, 52, 82)); FillRect(hdc, ref rB, pb); DeleteObject(pb); }
                            SetTextColor(hdc, sobreBoton ? Rgb(56, 189, 248) : Rgb(148, 163, 184));
                            DrawText(hdc, botones[k].Fila.Glifo, -1, ref rB, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                        }
                        SelectObject(hdc, texto);
                        SetTextColor(hdc, i == filaBajoRaton ? Rgb(255, 255, 255) : nueva ? Rgb(252, 211, 77) : Rgb(226, 232, 240));
                    }
                    if (esMazo && !Autonomo)
                    {
                        // La flecha del desplegable, a la derecha: abajo cerrado, arriba abierto.
                        SelectObject(hdc, glifos);
                        SetTextColor(hdc, desplegado ? Rgb(56, 189, 248) : Rgb(148, 163, 184));
                        var rFlecha = new RECT { Left = ancho - 36, Top = arriba, Right = ancho - 8, Bottom = arriba + ALTO_FILA };
                        DrawText(hdc, desplegado ? "\uE70E" : "\uE70D", -1, ref rFlecha, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                        SelectObject(hdc, texto);
                        SetTextColor(hdc, i == filaBajoRaton ? Rgb(255, 255, 255) : nueva ? Rgb(252, 211, 77) : Rgb(226, 232, 240));
                    }
                    var rotulo = ocupada ? Etiqueta(filas[i]) + new string('.', 1 + faseCurso % 3) : Etiqueta(filas[i]);
                    // Sobre un botón de la fila de la carta, la fila dice qué hace.
                    var dePulsador = botones is not null && i == filaBajoRaton && botonBajoRaton >= 0 && botonBajoRaton < botones.Length;
                    if (dePulsador)
                    {
                        rotulo = RotuloBoton(botones![botonBajoRaton]);
                        SetTextColor(hdc, Rgb(125, 211, 252));
                    }
                    // ¿Cabe? Si no, se pinta entera desplazada según el latido
                    // del visor, recortada a su hueco: espera al principio, corre
                    // hasta el final, espera, y vuelve.
                    var rMedida = new RECT();
                    DrawText(hdc, rotulo, -1, ref rMedida, DT_CALCRECT | DT_SINGLELINE);
                    var sobra = (rMedida.Right - rMedida.Left) - (rTexto.Right - rTexto.Left);
                    // Y si es la frase de un botón la que no cabe, el visor tiene que latir (ver botonDesborda).
                    if (dePulsador) botonDesborda = sobra > 0;
                    if (sobra <= 0)
                    {
                        DrawText(hdc, rotulo, -1, ref rTexto, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                    }
                    else
                    {
                        const int ESPERA_INICIO = 30, ESPERA_FIN = 20, PASO = 2;
                        var ciclo = ESPERA_INICIO + sobra / PASO + ESPERA_FIN;
                        var fase = ticksVisor % ciclo;
                        var desplazado = Math.Clamp((fase - ESPERA_INICIO) * PASO, 0, sobra);
                        IntersectClipRect(hdc, rTexto.Left, rTexto.Top, rTexto.Right, rTexto.Bottom);
                        var rCorrido = new RECT { Left = rTexto.Left - desplazado, Top = rTexto.Top, Right = rTexto.Left - desplazado + (rMedida.Right - rMedida.Left) + 4, Bottom = rTexto.Bottom };
                        DrawText(hdc, rotulo, -1, ref rCorrido, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                        SelectClipRgn(hdc, IntPtr.Zero);
                    }
                }
            }
        }
        finally
        {
            BitBlt(pantalla, 0, 0, ancho, Alto, hdc, 0, 0, 0x00CC0020 /* SRCCOPY */);
            SelectObject(hdc, lienzoAnterior);
            DeleteObject(lienzo);
            DeleteDC(hdc);
            EndPaint(hWnd, ref ps);
            DeleteObject(fondo);
            DeleteObject(resalte);
            DeleteObject(separador);
            DeleteObject(ambar);
            DeleteObject(glifos);
            DeleteObject(marca);
            DeleteObject(texto);
        }
    }

    // GDI+ para la ilustración que se funde en la barra de la carta.
    [StructLayout(LayoutKind.Sequential)] private struct PuntoG { public int X, Y; }
    [DllImport("gdiplus.dll")] private static extern int GdipDrawImageRectRectI(IntPtr g, IntPtr imagen, int dx, int dy, int dw, int dh, int sx, int sy, int sw, int sh, int unidad, IntPtr atributos, IntPtr llamada, IntPtr datos);
    [DllImport("gdiplus.dll")] private static extern int GdipGetImageWidth(IntPtr imagen, out uint ancho);
    [DllImport("gdiplus.dll")] private static extern int GdipGetImageHeight(IntPtr imagen, out uint alto);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateLineBrushI(ref PuntoG p1, ref PuntoG p2, uint c1, uint c2, int envoltura, out IntPtr brocha);
    [DllImport("gdiplus.dll")] private static extern int GdipFillRectangleI(IntPtr g, IntPtr brocha, int x, int y, int ancho, int alto);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteBrush(IntPtr brocha);

    private static IntPtr ImagenMini(string fichero)
    {
        if (gdiplus == IntPtr.Zero) { var entrada = new GdiplusStartupInput { GdiplusVersion = 1 }; GdiplusStartup(out gdiplus, ref entrada, IntPtr.Zero); }
        if (!imagenesMini.TryGetValue(fichero, out var img))
        {
            img = GdipLoadImageFromFile(fichero, out var cargada) == 0 ? cargada : IntPtr.Zero;
            imagenesMini[fichero] = img;
        }
        return img;
    }

    /// <summary>
    /// Las filas del desplegable del mazo. El creador, en azul; cada carta como
    /// una barra: cuántas a la izquierda, el nombre, y a la derecha la
    /// ilustración fundiéndose con el fondo y el coste encima, como el
    /// rastreador de Untapped.
    /// </summary>
    private static void PintarDelMazo(IntPtr hdc, Fila f, int i, int arriba, int ancho, IntPtr texto, IntPtr glifos)
    {
        var sobre = i == filaBajoRaton;
        var alto = AltoDe(f);
        var fChica = CreateFont(14, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        var fGlifoChico = CreateFont(15, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe MDL2 Assets");
        try
        {
            switch (f.Accion)
            {
                case Accion.Creador:
                case Accion.PlanMazo:
                case Accion.MasCartas:
                {
                    if (sobre) { var pincel = CreateSolidBrush(Rgb(26, 34, 54)); var r = new RECT { Left = 4, Top = arriba + 1, Right = ancho - 4, Bottom = arriba + alto - 1 }; FillRect(hdc, ref r, pincel); DeleteObject(pincel); }
                    var creador = f.Accion is Accion.Creador or Accion.PlanMazo;
                    SelectObject(hdc, fGlifoChico);
                    SetTextColor(hdc, creador ? Rgb(56, 189, 248) : Rgb(148, 163, 184));
                    var rG = new RECT { Left = 0, Top = arriba, Right = ANCHO_CERRADA, Bottom = arriba + alto };
                    DrawText(hdc, creador ? f.Glifo : (f.Dato is "arriba" or "rast-arriba" ? "\uE70E" : "\uE70D"), -1, ref rG, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                    SelectObject(hdc, fChica);
                    SetTextColor(hdc, sobre ? Rgb(255, 255, 255) : creador ? Rgb(125, 211, 252) : Rgb(148, 163, 184));
                    var rT = new RECT { Left = ANCHO_CERRADA + 2, Top = arriba, Right = ancho - 10, Bottom = arriba + alto };
                    DrawText(hdc, Etiqueta(f), -1, ref rT, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                    break;
                }
                case Accion.CartaMazo when f.Carta is { } c:
                {
                    // El desplegable: cuántas tiene el mazo y su coste.
                    var coste = c.Tierra ? "" : (c.Cmc % 1 == 0 ? ((int)c.Cmc).ToString() : c.Cmc.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
                    PintarBarra(hdc, c, arriba, alto, ancho, sobre, cartaAbierta == c.Grp, enCurso is not null && f.Dato == enCurso, $"{c.N}", coste, false, fChica, fGlifoChico);
                    break;
                }
                case Accion.CartaDraft when f.Carta is { } c && f.Draft is { } d:
                {
                    PintarBarra(hdc, c, arriba, alto, ancho, sobre, d.Mejor, false, d.Nota, d.Gana, false, fChica, fGlifoChico);
                    break;
                }
                case Accion.Rastreo when f.Carta is { } c:
                {
                    // El rastreador: cuántas QUEDAN y la probabilidad del siguiente robo; apagada si no queda ninguna.
                    var apagada = c.N <= 0;
                    PintarBarra(hdc, c, arriba, alto, ancho, sobre, cartaAbierta == c.Grp, enCurso is not null && f.Dato == enCurso, $"{Math.Max(0, c.N)}", apagada ? "—" : Pct(c.N, bibliotecaTam), apagada, fChica, fGlifoChico);
                    break;
                }
            }
        }
        finally
        {
            DeleteObject(fChica);
            DeleteObject(fGlifoChico);
            SelectObject(hdc, texto);
        }
    }

    /// <summary>
    /// UNA CARTA COMO BARRA, a la manera del rastreador de Untapped: a la
    /// izquierda un número (las del mazo, o las que quedan), el nombre, y a la
    /// derecha la ilustración fundiéndose con el fondo y un texto encima (el
    /// coste, o la probabilidad). Apagada: sin ilustración y en gris.
    /// </summary>
    private static void PintarBarra(IntPtr hdc, CartaMazo c, int arriba, int alto, int ancho, bool sobre, bool marcada, bool ocupada,
        string izquierda, string derecha, bool apagada, IntPtr fChica, IntPtr fGlifoChico)
    {
        var fondoBarra = sobre || marcada ? Rgb(30, 41, 64) : Rgb(17, 24, 39);
        var rB = new RECT { Left = 8, Top = arriba + 2, Right = ancho - 8, Bottom = arriba + alto - 1 };
        var pincelB = CreateSolidBrush(fondoBarra); FillRect(hdc, ref rB, pincelB); DeleteObject(pincelB);
        var img = !apagada && c.Arte is not null ? ImagenMini(c.Arte) : IntPtr.Zero;
        var xArte = rB.Right - ANCHO_ARTE;
        if (img != IntPtr.Zero && GdipCreateFromHDC(hdc, out var g) == 0 && g != IntPtr.Zero)
        {
            GdipSetInterpolationMode(g, 7);
            GdipGetImageWidth(img, out var iw); GdipGetImageHeight(img, out var ih);
            var hBarra = rB.Bottom - rB.Top;
            // Una franja del centro de la ilustración con la proporción de la barra.
            var sh = (int)Math.Min(ih, iw * (double)hBarra / ANCHO_ARTE);
            GdipDrawImageRectRectI(g, img, xArte, rB.Top, ANCHO_ARTE, hBarra, 0, (int)(ih - sh) / 2, (int)iw, sh, 2, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            var p1 = new PuntoG { X = xArte - 1, Y = 0 }; var p2 = new PuntoG { X = rB.Right, Y = 0 };
            var (r0, g0, b0) = ((int)(fondoBarra & 0xFF), (int)((fondoBarra >> 8) & 0xFF), (int)((fondoBarra >> 16) & 0xFF));
            if (GdipCreateLineBrushI(ref p1, ref p2, (uint)((255 << 24) | (r0 << 16) | (g0 << 8) | b0), (uint)((40 << 24) | (r0 << 16) | (g0 << 8) | b0), 0, out var brocha) == 0)
            {
                GdipFillRectangleI(g, brocha, xArte, rB.Top, ANCHO_ARTE, hBarra);
                GdipDeleteBrush(brocha);
            }
            GdipDeleteGraphics(g);
        }
        // La raya azul de la que tiene su ventana abierta, a la izquierda.
        if (marcada) { var pincelR = CreateSolidBrush(Rgb(56, 189, 248)); var rR = new RECT { Left = 8, Top = rB.Top, Right = 11, Bottom = rB.Bottom }; FillRect(hdc, ref rR, pincelR); DeleteObject(pincelR); }
        var gris = Rgb(71, 85, 105);
        // El número, en el hueco de los iconos (el reloj mientras se buscan sus parecidas).
        SelectObject(hdc, ocupada ? fGlifoChico : fChica);
        SetTextColor(hdc, apagada ? gris : Rgb(252, 211, 77));
        var rN = new RECT { Left = 12, Top = rB.Top, Right = ANCHO_CERRADA - 2, Bottom = rB.Bottom };
        DrawText(hdc, ocupada ? "\uE823" : izquierda, -1, ref rN, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        SelectObject(hdc, fChica);
        if (derecha.Length > 0)
        {
            SetTextColor(hdc, apagada ? gris : Rgb(226, 232, 240));
            var rC = new RECT { Left = rB.Right - 44, Top = rB.Top, Right = rB.Right - 8, Bottom = rB.Bottom };
            DrawText(hdc, derecha, -1, ref rC, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
        }
        SetTextColor(hdc, apagada ? gris : sobre || marcada ? Rgb(255, 255, 255) : Rgb(226, 232, 240));
        var rT = new RECT { Left = ANCHO_CERRADA + 2, Top = rB.Top, Right = rB.Right - 48, Bottom = rB.Bottom };
        DrawText(hdc, c.Nombre, -1, ref rT, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
    }

    /// <summary>El nombre de cada icono; el del arranque dice si está puesto.</summary>
    private static string Etiqueta(Fila f) =>
        f.Etiqueta ?? (f.Accion == Accion.Arranque
            ? Textos.T(arrancaSolo?.Invoke() == true ? "col_arranque_si" : "col_arranque_no")
            : f.Accion == Accion.Version ? Textos.T("col_version", Version)
            : f.Accion == Accion.Consejo ? EtiquetaConsejo?.Invoke() ?? Textos.T(ConsejoActivo?.Invoke() == true ? "col_consejo_si" : "col_consejo_no")
            : f.Accion == Accion.Ia ? EtiquetaIa?.Invoke() ?? Textos.T("col_ia")
            : Textos.T(f.Clave));

    // ── La ayuda: qué hace cada fila, al pasar el ratón ──────────────────
    //
    // Una ventanita a la derecha de la columna abierta, con una frase sobre la
    // fila que hay bajo el ratón (pedido del usuario el 2026-09-26). Sale con
    // el tic de medio segundo de la columna, no al instante, para que mover el
    // ratón por la lista no vaya dejando cajas por el camino.
    private const int ANCHO_AYUDA = 300, MARGEN_AYUDA = 12;
    private static IntPtr ayuda;
    private static WndProc? procedimientoAyuda;
    private static int filaAyuda = -1, filaCandidata = -1, ticsCandidata;
    private static string textoAyuda = "";

    private static string ClaveAyuda(Accion a) => "ayuda_" + a.ToString().ToLowerInvariant();

    private static void CrearAyuda(IntPtr instancia)
    {
        procedimientoAyuda = ProcedimientoAyuda;
        var clase = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedimientoAyuda),
            hInstance = instancia,
            hCursor = LoadCursor(IntPtr.Zero, IDC_ARROW),
            lpszClassName = "MtgCornerAyuda",
        };
        RegisterClassEx(ref clase);
        ayuda = CreateWindowEx(
            WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE,
            "MtgCornerAyuda", "", WS_POPUP, 0, 0, ANCHO_AYUDA, 40, IntPtr.Zero, IntPtr.Zero, instancia, IntPtr.Zero);
        if (ayuda != IntPtr.Zero) SetLayeredWindowAttributes(ayuda, 0, 240, LWA_ALPHA);
    }

    /// <summary>Con la columna abierta y una fila bajo el ratón, la ayuda de esa fila; si no, nada.</summary>
    private static void ActualizarAyuda()
    {
        if (ayuda == IntPtr.Zero) return;
        var filas = Filas;
        var fila = abierta && visible && filaBajoRaton >= 0 && filaBajoRaton < filas.Length ? filaBajoRaton : -1;
        // Un segundo quieto sobre la fila (dos tics) antes de enseñarla: quien
        // baja el ratón por la lista no quiere una caja por cada fila.
        if (fila != filaCandidata) { filaCandidata = fila; ticsCandidata = 0; if (fila < 0 || fila != filaAyuda) { filaAyuda = -1; ShowWindow(ayuda, SW_HIDE); } if (fila < 0) return; }
        if (fila == filaAyuda) return;
        if (++ticsCandidata < 2) return;
        filaAyuda = fila;
        textoAyuda = filas[fila].AyudaPropia ?? Textos.T(Autonomo && filas[fila].Accion == Accion.Mejorar ? "ayuda_mejorar_programa" : ClaveAyuda(filas[fila].Accion));
        if (textoAyuda.Length == 0 || textoAyuda.StartsWith("ayuda_", StringComparison.Ordinal)) { ShowWindow(ayuda, SW_HIDE); return; }

        // El alto, medido con la fuente con la que se pinta.
        var hdc = GetDC(IntPtr.Zero);
        var fuente = CreateFont(15, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        var anterior = SelectObject(hdc, fuente);
        var r = new RECT { Left = 0, Top = 0, Right = ANCHO_AYUDA - MARGEN_AYUDA * 2, Bottom = 0 };
        DrawText(hdc, textoAyuda, -1, ref r, DT_LEFT | DT_WORDBREAK | DT_CALCRECT);
        SelectObject(hdc, anterior); DeleteObject(fuente); ReleaseDC(IntPtr.Zero, hdc);
        var alto = r.Bottom - r.Top + MARGEN_AYUDA * 2;

        GetWindowRect(ventana, out var rc);
        var x = rc.Right + 6;
        var y = rc.Top + ArribaDe(fila);
        var arena = VentanaDeArena();
        var hayArena = GetWindowRect(arena, out var ra) && arena != IntPtr.Zero && ra.Bottom > ra.Top;
        // Con la carta en grande a la vista, la ayuda debajo de ella (o encima, si no cabe).
        if (vistaVisible)
        {
            y = rectVista.Bottom + 6;
            if (hayArena && y + alto > ra.Bottom - 12) y = rectVista.Top - 6 - alto;
        }
        // Sin salirse de Arena por abajo: la de las últimas filas se iba fuera (2026-10-11).
        if (hayArena) y = Math.Max(ra.Top, Math.Min(y, ra.Bottom - 12 - alto));
        SetWindowPos(ayuda, HWND_TOPMOST, x, y, ANCHO_AYUDA, alto, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        InvalidateRect(ayuda, IntPtr.Zero, true);
    }

    // ── La carta en grande, al pasar por una carta del mazo ───────────────
    //
    // El usuario, 2026-10-12: «cuando se pone Mejorar el mazo, que haya hover en
    // las cartas del mazo ampliando la carta». A la derecha de la columna y a la
    // altura de la fila, la carta entera: la imagen «normal» de Scryfall a la
    // mitad (244×340), que se ve nítida. Vale igual para el rastreador de la
    // biblioteca, que pinta las cartas con la misma barra. La imagen la baja
    // quien arranca la columna (BajarImagenCarta) la primera vez que se señala,
    // y luego sale al momento. Transparente al ratón: nunca le quita el sitio a
    // la fila que se está señalando.
    private const int ANCHO_VISTA = 244, ALTO_VISTA = 340;
    /// <summary>Mensaje propio: ya bajó la imagen de una carta (WM_APP + 3).</summary>
    private const uint WM_VISTA = 0x8003;
    /// <summary>Mensaje propio: empieza o acaba un draft (WM_APP + 4).</summary>
    private const uint WM_DRAFT = 0x8004;
    private static IntPtr vista;
    private static WndProc? procedimientoVista;
    private static string? ficheroVista;
    private static bool vistaVisible;
    private static RECT rectVista;
    /// <summary>Dirección de la carta entera → fichero en disco (null: no se pudo bajar).</summary>
    private static readonly Dictionary<string, string?> imagenesVista = new();

    /// <summary>Baja la imagen de una carta y dice dónde quedó (o null). La pone Program.</summary>
    public static Func<string, Task<string?>>? BajarImagenCarta { get; set; }

    private static void CrearVista(IntPtr instancia)
    {
        procedimientoVista = ProcedimientoVista;
        var clase = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedimientoVista),
            hInstance = instancia,
            hCursor = LoadCursor(IntPtr.Zero, IDC_ARROW),
            lpszClassName = "MtgCornerVistaCarta",
        };
        RegisterClassEx(ref clase);
        vista = CreateWindowEx(
            WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE,
            "MtgCornerVistaCarta", "", WS_POPUP, 0, 0, ANCHO_VISTA, ALTO_VISTA, IntPtr.Zero, IntPtr.Zero, instancia, IntPtr.Zero);
        if (vista == IntPtr.Zero) return;
        SetLayeredWindowAttributes(vista, 0, 255, LWA_ALPHA);
        // Las esquinas de una carta de verdad.
        SetWindowRgn(vista, CreateRoundRectRgn(0, 0, ANCHO_VISTA + 1, ALTO_VISTA + 1, 18, 18), true);
    }

    /// <summary>
    /// Con la columna abierta y el ratón en una carta del mazo (o del
    /// rastreador), su carta en grande; si no, nada. Si aún no está en disco se
    /// pide, y al llegar (WM_VISTA) se vuelve a mirar.
    /// </summary>
    private static void ActualizarVista()
    {
        if (vista == IntPtr.Zero) return;
        var filas = Filas;
        var fila = abierta && visible && filaBajoRaton >= 0 && filaBajoRaton < filas.Length ? filaBajoRaton : -1;
        var url = fila >= 0 && filas[fila].Accion is Accion.CartaMazo or Accion.Rastreo or Accion.CartaDraft ? filas[fila].Carta?.Imagen : null;
        string? fichero = null;
        if (url is not null)
        {
            bool sabida;
            lock (imagenesVista) sabida = imagenesVista.TryGetValue(url, out fichero);
            if (!sabida && BajarImagenCarta is { } bajar)
            {
                // Pedida: hasta que llegue cuenta como «no se pudo», y no se pide dos veces.
                lock (imagenesVista) imagenesVista[url] = null;
                var columna = ventana;
                _ = Task.Run(async () =>
                {
                    string? f = null;
                    try { f = await bajar(url); } catch { /* sin carta grande */ }
                    lock (imagenesVista) imagenesVista[url] = f;
                    if (f is not null && columna != IntPtr.Zero) PostMessage(columna, WM_VISTA, IntPtr.Zero, IntPtr.Zero);
                });
            }
        }
        if (fichero is null)
        {
            if (vistaVisible) { ShowWindow(vista, SW_HIDE); vistaVisible = false; }
            ficheroVista = null;
            return;
        }
        // A la derecha de la columna, centrada en la fila y sin salirse de Arena.
        GetWindowRect(ventana, out var rc);
        var x = rc.Right + 6;
        var y = rc.Top + ArribaDe(fila) + AltoDe(filas[fila]) / 2 - ALTO_VISTA / 2;
        var arena = VentanaDeArena();
        if (arena != IntPtr.Zero && GetWindowRect(arena, out var ra) && ra.Bottom > ra.Top)
            y = Math.Max(ra.Top + 8, Math.Min(y, ra.Bottom - 8 - ALTO_VISTA));
        rectVista = new RECT { Left = x, Top = y, Right = x + ANCHO_VISTA, Bottom = y + ALTO_VISTA };
        var otra = fichero != ficheroVista;
        ficheroVista = fichero;
        SetWindowPos(vista, HWND_TOPMOST, x, y, ANCHO_VISTA, ALTO_VISTA, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        vistaVisible = true;
        if (otra) InvalidateRect(vista, IntPtr.Zero, false);
    }

    private static IntPtr ProcedimientoVista(IntPtr hWnd, uint mensaje, IntPtr wParam, IntPtr lParam)
    {
        switch (mensaje)
        {
            case WM_PAINT:
            {
                var hdc = BeginPaint(hWnd, out var ps);
                try
                {
                    var img = ficheroVista is { } f ? ImagenMini(f) : IntPtr.Zero;
                    if (img != IntPtr.Zero && GdipCreateFromHDC(hdc, out var g) == 0 && g != IntPtr.Zero)
                    {
                        GdipSetInterpolationMode(g, 7);
                        GdipDrawImageRectI(g, img, 0, 0, ANCHO_VISTA, ALTO_VISTA);
                        GdipDeleteGraphics(g);
                    }
                }
                finally { EndPaint(hWnd, ref ps); }
                return IntPtr.Zero;
            }
            case WM_ERASEBKGND:
                return new IntPtr(1);
            case WM_MOUSEACTIVATE:
                return new IntPtr(MA_NOACTIVATE);
        }
        return DefWindowProc(hWnd, mensaje, wParam, lParam);
    }

    private static IntPtr ProcedimientoAyuda(IntPtr hWnd, uint mensaje, IntPtr wParam, IntPtr lParam)
    {
        switch (mensaje)
        {
            case WM_PAINT:
            {
                var hdc = BeginPaint(hWnd, out var ps);
                var fondo = CreateSolidBrush(Rgb(9, 13, 24));
                var marco = CreateSolidBrush(Rgb(56, 189, 248));
                var fuente = CreateFont(15, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
                try
                {
                    GetClientRect(hWnd, out var rc);
                    FillRect(hdc, ref rc, marco);
                    var dentro = new RECT { Left = 1, Top = 1, Right = rc.Right - 1, Bottom = rc.Bottom - 1 };
                    FillRect(hdc, ref dentro, fondo);
                    SetBkMode(hdc, TRANSPARENT_BK);
                    SelectObject(hdc, fuente);
                    SetTextColor(hdc, Rgb(226, 232, 240));
                    var rt = new RECT { Left = MARGEN_AYUDA, Top = MARGEN_AYUDA, Right = rc.Right - MARGEN_AYUDA, Bottom = rc.Bottom - MARGEN_AYUDA };
                    DrawText(hdc, textoAyuda, -1, ref rt, DT_LEFT | DT_WORDBREAK);
                }
                finally
                {
                    DeleteObject(fuente); DeleteObject(fondo); DeleteObject(marco);
                    EndPaint(hWnd, ref ps);
                }
                return IntPtr.Zero;
            }
            case WM_MOUSEACTIVATE:
                return new IntPtr(MA_NOACTIVATE);
        }
        return DefWindowProc(hWnd, mensaje, wParam, lParam);
    }
}
