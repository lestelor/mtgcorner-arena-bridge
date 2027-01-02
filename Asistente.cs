using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MtgCornerArenaBridge;

/// <summary>
/// EL ASISTENTE: la ventana con la que se conecta la IA (2.1.0, 2027-01-01).
///
/// Antes era una ventana negra de comandos que pedía escribir 1, 2 o 3. El
/// usuario: «en lugar de un cmd podría ser una ventana divertida con los
/// personajes que te vayan guiando por el proceso para conectar la IA, que
/// parezca más un programa que una línea de comandos».
///
/// UNA VENTANA, Y TRES PERSONAJES QUE SE TURNAN. A la izquierda, el entrenador
/// que lleva el paso, grande y meciéndose un poco; a la derecha su bocadillo con
/// lo que toca y, debajo, lo que se pulsa. El amable da la bienvenida, el
/// profesor explica la conexión y los modelos, el sargento celebra que la IA
/// contesta, y al final se elige a cuál se quiere en las partidas: ése despide.
///
/// TODO PINTADO A MANO (Win32 y GDI+), como el resto del programa: sin WinForms
/// el ejecutable pesa la mitad (ver Superposicion.cs). Lo único que es un
/// control de Windows son las casillas de texto de la clave. Se pinta en un
/// mapa de bits y se vuelca de una vez, para que no parpadee.
///
/// Lo que tarda (el navegador, la lista de modelos, la prueba) va en tareas
/// aparte que, al acabar, dejan un recado para el hilo de la ventana
/// (<see cref="Publicar"/>): la ventana nunca se queda sin contestar.
/// </summary>
internal static partial class Asistente
{
    /// <summary>Cómo acabó: si se llegó al final, el entrenador elegido y si arranca con Windows.</summary>
    internal sealed record Resultado(bool Terminado, string Tono, bool Arranque, bool ConexionNueva, string Carpeta);

    // ── Windows ───────────────────────────────────────────────────────────

    private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc; public bool fErase; public RECT rcPaint; public bool fRestore, fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName, lpszClassName; public IntPtr hIconSm;
    }
    [StructLayout(LayoutKind.Sequential)] private struct GdiplusStartupInput { public uint Version; public IntPtr Callback; public bool NoThread, NoCodecs; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint exStyle, string clase, string titulo, uint estilo, int x, int y, int w, int h, IntPtr padre, IntPtr menu, IntPtr instancia, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMessage(out MSG m, IntPtr hWnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, char[] texto, int max);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(IntPtr hWnd, string texto);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr despuesDe, int x, int y, int w, int h, uint banderas);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursor(IntPtr instancia, IntPtr cursor);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr instancia, string nombre, uint tipo, int cx, int cy, uint banderas);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr contexto);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr hWnd, IntPtr r, bool borrar);
    [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hWnd, IntPtr id, uint ms, IntPtr fn);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr hdc, ref RECT r, IntPtr pincel);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawText(IntPtr hdc, string texto, int largo, ref RECT r, uint formato);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? nombre);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateFont(int h, int w, int esc, int ori, int peso, uint it, uint sub, uint tach, uint cs, uint op, uint cp, uint cal, uint fam, string cara);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("gdi32.dll")] private static extern uint SetBkColor(IntPtr hdc, uint color);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int modo);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr destino, int x, int y, int w, int h, IntPtr origen, int ox, int oy, uint rop);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hWnd, int atributo, ref int valor, int tam);
    [DllImport("gdiplus.dll")] private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput entrada, IntPtr salida);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] private static extern int GdipLoadImageFromFile(string fichero, out IntPtr imagen);
    [DllImport("gdiplus.dll")] private static extern int GdipGetImageWidth(IntPtr imagen, out uint w);
    [DllImport("gdiplus.dll")] private static extern int GdipGetImageHeight(IntPtr imagen, out uint h);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateFromHDC(IntPtr hdc, out IntPtr g);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteGraphics(IntPtr g);
    [DllImport("gdiplus.dll")] private static extern int GdipSetInterpolationMode(IntPtr g, int modo);
    [DllImport("gdiplus.dll")] private static extern int GdipSetSmoothingMode(IntPtr g, int modo);
    [DllImport("gdiplus.dll")] private static extern int GdipDrawImageRectI(IntPtr g, IntPtr imagen, int x, int y, int w, int h);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateSolidFill(uint argb, out IntPtr pincel);
    [DllImport("gdiplus.dll")] private static extern int GdipDeleteBrush(IntPtr pincel);
    [DllImport("gdiplus.dll")] private static extern int GdipCreatePath(int modo, out IntPtr camino);
    [DllImport("gdiplus.dll")] private static extern int GdipDeletePath(IntPtr camino);
    [DllImport("gdiplus.dll")] private static extern int GdipAddPathArcI(IntPtr camino, int x, int y, int w, int h, float inicio, float barrido);
    [DllImport("gdiplus.dll")] private static extern int GdipAddPathLineI(IntPtr camino, int x1, int y1, int x2, int y2);
    [DllImport("gdiplus.dll")] private static extern int GdipClosePathFigure(IntPtr camino);
    [DllImport("gdiplus.dll")] private static extern int GdipFillPath(IntPtr g, IntPtr pincel, IntPtr camino);
    [DllImport("gdiplus.dll")] private static extern int GdipFillEllipseI(IntPtr g, IntPtr pincel, int x, int y, int w, int h);

    private const uint WS_OVERLAPPED = 0, WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000, WS_THICKFRAME = 0x00040000, WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_TABSTOP = 0x00010000, WS_CLIPCHILDREN = 0x02000000;
    private const uint ES_AUTOHSCROLL = 0x80;
    private const uint WM_SIZE = 0x5, WM_GETMINMAXINFO = 0x24, DT_EDITCONTROL = 0x2000;
    private const uint WM_DESTROY = 0x2, WM_PAINT = 0xF, WM_CLOSE = 0x10, WM_ERASEBKGND = 0x14, WM_SETCURSOR = 0x20, WM_SETFONT = 0x30, WM_COMMAND = 0x111,
        WM_TIMER = 0x113, WM_CTLCOLOREDIT = 0x133, WM_MOUSEMOVE = 0x200, WM_LBUTTONUP = 0x202, WM_MOUSEWHEEL = 0x20A, WM_KEYDOWN = 0x100, WM_APP = 0x8000, EM_SETMARGINS = 0xD3, EN_CHANGE = 0x300;
    private const uint DT_CENTER = 0x1, DT_RIGHT = 0x2, DT_VCENTER = 0x4, DT_WORDBREAK = 0x10, DT_SINGLELINE = 0x20, DT_CALCRECT = 0x400, DT_END_ELLIPSIS = 0x8000, DT_NOPREFIX = 0x800;
    private const uint SWP_SHOWWINDOW = 0x40;

    // ── aspecto ───────────────────────────────────────────────────────────

    private static uint Rgb(int r, int g, int b) => (uint)(r | (g << 8) | (b << 16));
    private static uint Argb(int r, int g, int b, int a = 255) => (uint)((a << 24) | (r << 16) | (g << 8) | b);
    // Los colores de la columna y del editor (Columna.cs, EditorInstrucciones.cs).
    private static readonly uint FONDO = Rgb(9, 13, 24), PANEL = Rgb(15, 21, 38), CAMPO = Rgb(26, 34, 54), CAMPO_VIVO = Rgb(40, 52, 82),
        TEXTO = Rgb(226, 232, 240), TENUE = Rgb(148, 163, 184), AMBAR = Rgb(245, 158, 11), SOBRE_AMBAR = Rgb(15, 16, 34), TINTA = Rgb(15, 23, 42), VERDE = Rgb(110, 231, 160);
    /// <summary>Medidas a 96 ppp; se multiplican por la escala de la pantalla.</summary>
    private const int ANCHO = 800, ALTO = 520, ANCHO_PANEL = 262, MARGEN = 24, BAJO_CARTA = 148;
    /// <summary>La ventana del programa ya instalado: más grande (un mazo de cien cartas se ve entero) y se puede estirar y maximizar.</summary>
    private const int ANCHO_CASA = 1200, ALTO_CASA = 760, ANCHO_MINIMO_CASA = 900, ALTO_MINIMO_CASA = 580;

    private static readonly Dictionary<string, (int R, int G, int B)> COLOR_DE = new()
    {
        ["sargento"] = (132, 204, 22), ["amable"] = (244, 114, 182), ["directo"] = (56, 189, 248),
    };
    private static readonly string[] TONOS = ["amable", "directo", "sargento"];

    // ── estado ────────────────────────────────────────────────────────────

    private enum Paso { Bienvenida, YaConectada, Navegador, Clave, Cargando, Modelos, Probando, Contesta, Fallo, Entrenador, Instalar, Hecho,
        // La ventana del programa, ya instalado (Casa.cs).
        Instalando, Inicio, Mazos, Mazo, Guardar, Opciones,
        // Un mazo nuevo (pegado o de una idea) y el creador con la IA de cada uno (AsistenteMazos.cs).
        Nuevo, Pegar, Creador, Pensando, Propuesta, Nombre,
        // El historial de partidas y los mazos recomendados (AsistenteHistorial.cs).
        Historial, Recomendados,
        // «¿Qué mejorarías?» (AsistenteSugerencias.cs).
        Sugerir }

    private sealed record Zona(RECT R, Action AlPulsar);

    private static WndProc? procedimiento;
    private static IntPtr ventana, fTexto, fTitulo, fPeque, fBoton, fNombre, fMini, pFondo, pPanel, pCampo, pCampoVivo, pAmbar, pVerde;
    private static IntPtr campoClave, campoUrl, campoModelo, campoCarpeta;
    /// <summary>Dónde se instala el programa y se guardan las listas: la propone quien llama y se puede cambiar en su paso.</summary>
    private static string carpeta = "";
    /// <summary>La altura (en píxeles) a la que se dejó la casilla de la carpeta; -1 si aún no se ha colocado.</summary>
    private static int yCarpetaPuesta = -1;
    private static double escala = 1;
    private static int S(int v) => (int)Math.Round(v * escala);
    private static readonly Dictionary<string, IntPtr> figuras = new();
    private static readonly ConcurrentQueue<Action> recados = new();
    private static readonly List<Zona> zonas = [];
    private static int bajoRaton = -1, latido;

    private static Paso paso;
    private static string tono = "directo", servicio = "", urlNavegador = "", textoContesta = "", textoFallo = "", avisoCampos = "";
    private static bool arranque = true, conexionNueva, terminado, urlTocada;
    private static Ia.Conexion? pendiente;
    private static List<Ia.Modelo> modelos = [];
    private static int elegido, desde;
    private static CancellationTokenSource? cancelar;
    private static Func<string, string?>? figuraDe;
    /// <summary>En el taller no se conecta ni se guarda nada: los botones sólo pasan de paso.</summary>
    private static bool deTaller;

    // ── la ventana del programa (Casa.cs): lo que sale al abrirlo ya instalado ──
    /// <summary>Ya instalado: conectar la IA y elegir entrenador vuelven al inicio de la ventana, no siguen hacia la instalación.</summary>
    private static bool enCasa;
    /// <summary>La casilla del acceso del escritorio de la primera vez, y las dos casillas de «Opciones».</summary>
    private static bool escritorio = true, opArranque, opEscritorio, opWeb = true;
    /// <summary>Lo que dice el personaje tras hacer algo (vacío: lo de siempre en ese paso). Se borra al cambiar de paso.</summary>
    private static string mensaje = "";
    private static bool ocupado;
    private static IReadOnlyList<Program.MazoDeCasa> mazos = [];
    private static int cuantosMazos, mazoElegido = -1, desdeMazo;
    private static List<MazoLocal.ComboDelMazo>? combosListos, combosAUna;
    /// <summary>Los combos del mazo abierto: «buscando», «ok» o «fallo».</summary>
    private static string estadoCombos = "";
    /// <summary>
    /// Sólo en el taller, con MTGCORNER_CAPTURA=fichero.png: la ventana NO se muestra; se pinta en ese fichero y se
    /// cierra. Para revisar el diseño sin poner nada en pantalla (puede haber una partida en marcha).
    /// </summary>
    private static string? capturaEn;
    private static int latidosDeCaptura;

    /// <summary>El personaje que lleva cada paso.</summary>
    private static string Anfitrion => paso switch
    {
        Paso.Bienvenida or Paso.YaConectada or Paso.Entrenador => "amable",
        Paso.Contesta => "sargento",
        Paso.Hecho or Paso.Instalar or Paso.Instalando or Paso.Inicio or Paso.Mazos or Paso.Mazo or Paso.Guardar or Paso.Opciones
            or Paso.Nuevo or Paso.Pegar or Paso.Creador or Paso.Pensando or Paso.Propuesta or Paso.Nombre => tono,
        _ => "directo",
    };

    /// <summary>
    /// Abre el asistente y espera a que se cierre. null si la ventana no se pudo
    /// crear (entonces quien llama usa la consola de siempre).
    /// </summary>
    /// <param name="tonoDeAhora">El entrenador elegido hasta ahora.</param>
    /// <param name="arrancaSolo">Si ya arranca con Windows.</param>
    /// <param name="figura">La ruta de la figura de cada entrenador.</param>
    /// <param name="pasoDePrueba">Sólo para el taller: empieza en ese paso, con datos inventados.</param>
    /// <param name="carpetaPropuesta">La carpeta de instalación que se propone.</param>
    /// <param name="enCasa">El programa ya está instalado: sale su ventana de siempre y no se repite la instalación.</param>
    internal static Resultado? Mostrar(string tonoDeAhora, bool arrancaSolo, Func<string, string?> figura, string carpetaPropuesta, string? pasoDePrueba = null, bool enCasa = false)
    {
        carpeta = carpetaPropuesta;
        Asistente.enCasa = enCasa;
        Resultado? resultado = null;
        var hilo = new Thread(() =>
        {
            try { resultado = Correr(tonoDeAhora, arrancaSolo, figura, pasoDePrueba); }
            catch { resultado = null; }
        }) { Name = "asistente" };
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        hilo.Join();
        return resultado;
    }

    private static Resultado? Correr(string tonoDeAhora, bool arrancaSolo, Func<string, string?> figura, string? pasoDePrueba)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { /* Windows viejos */ }
        tono = TONOS.Contains(tonoDeAhora) ? tonoDeAhora : "directo";
        // De salida, marcado: es un programa para dejarlo puesto. Se puede quitar en el último paso.
        arranque = true;
        _ = arrancaSolo;
        figuraDe = figura;
        terminado = conexionNueva = false;
        // Ya instalado, su ventana de siempre; la primera vez (o sin IA), a conectarla.
        paso = Ia.Actual is null ? Paso.Bienvenida : enCasa ? Paso.Inicio : Paso.YaConectada;
        mensaje = ""; ocupado = false; escritorio = true;
        if (enCasa) { mazos = Program.CasaMazos(); cuantosMazos = mazos.Count; }
        // El taller admite «Mazo:3»: el paso y, detrás, el mazo con el que probarlo.
        var trozosDePrueba = pasoDePrueba?.Split(':') ?? [];
        var indiceDePrueba = trozosDePrueba.Length > 1 && int.TryParse(trozosDePrueba[1], out var ip) ? ip : 0;
        var cartaDePrueba = trozosDePrueba.Length > 2 && trozosDePrueba[2] != "casa" ? trozosDePrueba[2] : null;
        if (pasoDePrueba is not null && Enum.TryParse<Paso>(pasoDePrueba.Split(':')[0], ignoreCase: true, out var forzado))
        {
            // El taller: un paso cualquiera, con datos de mentira, para ver cómo queda.
            paso = forzado;
            deTaller = true;
            // Los de la ventana del programa, o cualquier otro con «:casa» detrás (conectar o elegir entrenador ya instalado).
            if (forzado is Paso.Inicio or Paso.Mazos or Paso.Mazo or Paso.Guardar or Paso.Opciones or Paso.Nuevo or Paso.Pegar or Paso.Creador or Paso.Pensando or Paso.Propuesta
                || forzado is Paso.Historial or Paso.Recomendados or Paso.Nombre or Paso.Sugerir
                || pasoDePrueba.EndsWith(":casa", StringComparison.Ordinal))
            {
                // Los pasos de la ventana del programa, con los mazos de verdad (sólo se leen).
                enCasa = true;
                mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
                opArranque = Program.CasaArrancaSolo(); opEscritorio = Program.CasaEnEscritorio(); opWeb = Program.CasaWebLee();
            }
            modelos = [new("a/uno:free", "GLM 5 Air", true), new("a/dos:free", "DeepSeek V4 Chat", true), new("a/tres:free", "Kimi K3", true), new("b/cuatro", "Claude Haiku 5.5", false),
                new("b/cinco", "GPT-6 mini", false), new("b/seis", "Gemini 3.8 Flash", false), new("b/siete", "Mistral Large 4", false), new("b/ocho", "Qwen 4 Max", false), new("b/nueve", "Grok 5 Fast", false)];
            textoContesta = Textos.Idioma == "es" ? "¡Listo para entrenarte, planeswalker!" : "Ready to coach you, planeswalker!";
            textoFallo = Textos.T("ia_error_cupo");
        }

        var gdiplus = new GdiplusStartupInput { Version = 1 };
        GdiplusStartup(out _, ref gdiplus, IntPtr.Zero);
        var ppp = 96u;
        try { ppp = GetDpiForSystem(); } catch { }
        escala = (ppp == 0 ? 96 : ppp) / 96.0;

        var instancia = GetModuleHandle(null);
        pFondo = CreateSolidBrush(FONDO); pPanel = CreateSolidBrush(PANEL); pCampo = CreateSolidBrush(CAMPO);
        pCampoVivo = CreateSolidBrush(CAMPO_VIVO); pAmbar = CreateSolidBrush(AMBAR); pVerde = CreateSolidBrush(VERDE);
        procedimiento = Procedimiento;
        var clase = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procedimiento),
            hInstance = instancia,
            hIcon = LoadImage(instancia, "#32512", 1, 0, 0, 0x40),
            hCursor = LoadCursor(IntPtr.Zero, (IntPtr)32512),
            hbrBackground = pFondo,
            lpszClassName = "MtgCornerAsistente",
        };
        if (RegisterClassEx(ref clase) == 0) return null;

        ventana = CreateWindowEx(0, "MtgCornerAsistente", Textos.T("as_titulo"), WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_THICKFRAME | WS_CLIPCHILDREN,
            0, 0, S(ANCHO), S(ALTO), IntPtr.Zero, IntPtr.Zero, instancia, IntPtr.Zero);
        if (ventana == IntPtr.Zero) return null;
        try
        {
            var si = 1;
            if (DwmSetWindowAttribute(ventana, 20, ref si, 4) != 0) DwmSetWindowAttribute(ventana, 19, ref si, 4);
            var barra = (int)FONDO;
            DwmSetWindowAttribute(ventana, 35, ref barra, 4);
        }
        catch { /* sin DWM: la barra de siempre */ }

        fTexto = CreateFont(-S(16), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        fTitulo = CreateFont(-S(16), 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        fPeque = CreateFont(-S(13), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        fBoton = CreateFont(-S(15), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        fNombre = CreateFont(-S(12), 0, 0, 0, 800, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        fMini = CreateFont(-S(10), 0, 0, 0, 800, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

        // El área útil con la medida pedida (la ventana lleva además su barra y sus bordes), y en el centro de la pantalla.
        GetClientRect(ventana, out var cliente);
        GetWindowRect(ventana, out var fuera);
        // Ya instalado, la ventana grande; la primera vez, la del asistente (crece al acabar).
        var (anchoUtil, altoUtil) = enCasa ? TamanoDeCasa() : (S(ANCHO), S(ALTO));
        var w = fuera.Right - fuera.Left - cliente.Right + anchoUtil;
        var h = fuera.Bottom - fuera.Top - cliente.Bottom + altoUtil;
        capturaEn = deTaller ? Environment.GetEnvironmentVariable("MTGCORNER_CAPTURA") : null;
        if (capturaEn is { Length: > 0 })
            // Sin mostrarla ni darle el foco: sólo su tamaño, para pintarla en el fichero.
            SetWindowPos(ventana, IntPtr.Zero, 0, 0, w, h, 0x0010 | 0x0004);
        else
        {
            capturaEn = null;
            SetWindowPos(ventana, IntPtr.Zero, Math.Max(0, (GetSystemMetrics(0) - w) / 2), Math.Max(0, (GetSystemMetrics(1) - h) / 2 - S(16)), w, h, SWP_SHOWWINDOW);
            SetForegroundWindow(ventana);
        }
        SetTimer(ventana, (IntPtr)1, 60, IntPtr.Zero);
        if (paso == Paso.Clave) PonerCampos();
        if (paso == Paso.Instalar) PonerCampoCarpeta();
        if (paso == Paso.Pegar) PonerCamposDeMazo();
        // El taller: «Creador:cero», el creador sin mazo de partida; «Mazos:elegir», la lista eligiendo el de partida.
        if (deTaller && paso == Paso.Creador && trozosDePrueba.ElementAtOrDefault(1) == "cero") ADesdeCero();
        else if (deTaller && paso == Paso.Mazos && trozosDePrueba.ElementAtOrDefault(1) == "elegir") eligiendoBase = true;
        else if (deTaller && paso is Paso.Mazo or Paso.Creador or Paso.Propuesta or Paso.Nombre && mazos.Count > 0)
        {
            // En el taller, un mazo de verdad (sólo se lee): abierto, en las opciones del creador o con una propuesta de mentira.
            var pedido = paso;
            AbrirMazo(Math.Clamp(indiceDePrueba, 0, mazos.Count - 1), cartaDePrueba);
            // «Mazo:0:Carta:3»: con las tres primeras cartas marcadas.
            if (abierto is not null && int.TryParse(trozosDePrueba.ElementAtOrDefault(3), out var marcadas))
            {
                foreach (var c in abierto.Cartas.Where(c => c.Grupo != "tierras").Take(marcadas)) elegidas.Add(c.Nombre);
                Recontar();
            }
            if (pedido == Paso.Creador) ACreador();
            if (pedido == Paso.Propuesta) PropuestaDePrueba();
            if (pedido == Paso.Nombre) ANombrar(mazoElegido, nuevo: true, Paso.Creador);
        }
        else if (deTaller && paso == Paso.Creador) { ideaSuelta = "Golgari sacrifice, cheap, with Mayhem Devil"; abierto = null; ACreador(); }
        else if (deTaller && paso == Paso.Pensando) { progreso = Textos.T("creador_pensando"); PensadoDePrueba(); }
        // El taller: «Historial» (o «Historial:mazo», con el mazo más jugado elegido) y «Recomendados» (o «Recomendados:brawl»).
        if (deTaller && enCasa && historial.Partidas.Count == 0) historial = Historial.Leer();
        if (deTaller && paso == Paso.Historial)
        {
            CargarHistorial();
            if (trozosDePrueba.ElementAtOrDefault(1) == "mazo") mazoDelHistorial = historial.Partidas.GroupBy(p => p.Mazo ?? "").OrderByDescending(grupo => grupo.Count()).FirstOrDefault()?.Key;
        }
        if (deTaller && paso == Paso.Recomendados)
        {
            CargarHistorial();
            ARecomendados();
            if (trozosDePrueba.ElementAtOrDefault(1) is { } formatoDePrueba && Program.FormatoPorId(formatoDePrueba) is not null) { recoFormato = formatoDePrueba; PedirRecomendados(formatoDePrueba); }
        }
        // La columna del juego pudo pedir un mazo justo al abrir el programa (su fila «Mejorar»).
        if (!deTaller) AbrirPedido();

        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
        {
            // Intro en la casilla del nombre: guardarlo (la casilla se queda con la tecla y no llegaría a la ventana).
            if (paso == Paso.Nombre && m.message == WM_KEYDOWN && m.wParam.ToInt64() == 0x0D) { GuardarNombre(); continue; }
            TranslateMessage(ref m);
            DispatchMessage(ref m);
        }
        cancelar?.Cancel();
        foreach (var o in new[] { fTexto, fTitulo, fPeque, fBoton, fNombre, fMini, pPanel, pCampo, pCampoVivo, pAmbar, pVerde }) if (o != IntPtr.Zero) DeleteObject(o);
        return new Resultado(terminado, tono, arranque, conexionNueva, carpeta);
    }

    // ── los recados de las tareas ─────────────────────────────────────────

    /// <summary>Deja algo que hacer en el hilo de la ventana (cambiar de paso al acabar una tarea).</summary>
    private static void Publicar(Action que)
    {
        recados.Enqueue(que);
        PostMessage(ventana, WM_APP, IntPtr.Zero, IntPtr.Zero);
    }

    private static void Repintar() => InvalidateRect(ventana, IntPtr.Zero, false);

    private static void IrA(Paso p)
    {
        if (paso is Paso.Clave or Paso.Instalar or Paso.Pegar or Paso.Creador or Paso.Nombre or Paso.Sugerir) QuitarCampos();
        paso = p;
        bajoRaton = -1;
        mensaje = "";
        borrando = false;
        if (p == Paso.Clave) PonerCampos();
        if (p == Paso.Instalar) PonerCampoCarpeta();
        if (p == Paso.Pegar) PonerCamposDeMazo();
        if (p == Paso.Creador) PonerCampoIdea();
        if (p == Paso.Nombre) PonerCampoNombre();
        if (p == Paso.Sugerir) PonerCamposDeSugerencia();
        Repintar();
    }

    private static void Fallar(string porque)
    {
        textoFallo = porque;
        IrA(Paso.Fallo);
        SetForegroundWindow(ventana);
    }

    // ── los pasos ─────────────────────────────────────────────────────────

    private static void Elegir(string cual)
    {
        if (deTaller) { IrA(cual == "clave" ? Paso.Clave : Paso.Navegador); return; }
        servicio = cual;
        if (cual == "clave") { avisoCampos = ""; IrA(Paso.Clave); return; }
        urlNavegador = "";
        cancelar?.Cancel();
        var cts = cancelar = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        IrA(Paso.Navegador);
        _ = Task.Run(async () =>
        {
            try
            {
                Ia.Conexion c;
                List<Ia.Modelo> lista;
                if (cual == "chatgpt")
                {
                    c = await Ia.EntrarConChatGpt(url => urlNavegador = url, cts.Token);
                    Publicar(() => { IrA(Paso.Cargando); SetForegroundWindow(ventana); });
                    lista = await Ia.ModelosDeChatGpt(c, cts.Token);
                }
                else
                {
                    var clave = await Ia.ClaveDeOpenRouter(url => urlNavegador = url, cts.Token);
                    Publicar(() => { IrA(Paso.Cargando); SetForegroundWindow(ventana); });
                    c = new Ia.Conexion("openrouter", "", clave, "https://openrouter.ai/api/v1");
                    lista = await Ia.ModelosDeOpenRouter(cts.Token);
                }
                if (lista.Count == 0) throw new ErrorIa("otro", "no models");
                Publicar(() => { pendiente = c; modelos = lista; elegido = 0; desde = 0; IrA(Paso.Modelos); SetForegroundWindow(ventana); });
            }
            catch (OperationCanceledException) { if (!cts.IsCancellationRequested || paso is Paso.Navegador or Paso.Cargando) Publicar(() => { if (cancelar == cts) Fallar(Textos.T("ia_error_red")); }); }
            catch (ErrorIa e) { Publicar(() => { if (cancelar == cts) Fallar(Textos.T(Ia.TextoDeError(e))); }); }
            catch (Exception e) { Publicar(() => { if (cancelar == cts) Fallar(e.Message); }); }
        });
    }

    private static string TextoDe(IntPtr campo)
    {
        var largo = GetWindowTextLength(campo);
        var buf = new char[largo + 1];
        var n = GetWindowText(campo, buf, buf.Length);
        return new string(buf, 0, Math.Clamp(n, 0, largo)).Trim();
    }

    private static void SeguirConClave()
    {
        if (deTaller) { IrA(Paso.Modelos); return; }
        var clave = TextoDe(campoClave);
        var url = TextoDe(campoUrl);
        var modelo = TextoDe(campoModelo);
        if (clave.Length < 8 || !Uri.TryCreate(url, UriKind.Absolute, out var destino) || destino.Scheme != "https") { avisoCampos = Textos.T("as_falta_clave"); Repintar(); return; }
        var c = new Ia.Conexion("clave", modelo, clave, url.TrimEnd('/'));
        if (modelo.Length > 0) { pendiente = c; Usar(new Ia.Modelo(modelo, modelo, false)); return; }
        cancelar?.Cancel();
        var cts = cancelar = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        IrA(Paso.Cargando);
        _ = Task.Run(async () =>
        {
            List<Ia.Modelo> lista;
            try { lista = await Ia.ModelosDeClave(c.Url!, clave, cts.Token); }
            catch (ErrorIa e) when (e.Codigo is "caducada" or "saldo" or "region") { Publicar(() => Fallar(Textos.T(Ia.TextoDeError(e)))); return; }
            catch { lista = []; }
            Publicar(() =>
            {
                if (lista.Count == 0) { avisoCampos = Textos.T("as_falta_modelo"); IrA(Paso.Clave); SetWindowText(campoClave, clave); SetWindowText(campoUrl, url); return; }
                pendiente = c; modelos = lista; elegido = 0; desde = 0; IrA(Paso.Modelos);
            });
        });
    }

    /// <summary>Con el modelo elegido se guarda la conexión y se prueba: que diga algo.</summary>
    private static void Usar(Ia.Modelo m)
    {
        if (deTaller) { IrA(Paso.Contesta); return; }
        if (pendiente is null) return;
        var reserva = pendiente.Tipo == "openrouter" && m.Gratis ? modelos.Where(x => x.Gratis && x.Id != m.Id).Take(2).Select(x => x.Id).ToArray() : null;
        Ia.Guardar(pendiente with { Modelo = m.Id, Reserva = reserva });
        conexionNueva = true;
        Probar();
    }

    private static void Probar()
    {
        if (deTaller) { IrA(Paso.Contesta); return; }
        cancelar?.Cancel();
        var cts = cancelar = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        IrA(Paso.Probando);
        var idioma = Textos.Idioma switch { "es" => "Spanish", "de" => "German", "fr" => "French", "pt" => "Portuguese", "it" => "Italian", "ja" => "Japanese", "zh" => "Chinese", _ => "English" };
        _ = Task.Run(async () =>
        {
            try
            {
                var r = await Ia.Preguntar($"Reply with ONE short friendly sentence in {idioma} to a Magic: The Gathering player, saying you are ready to coach. No preamble, no quotes.", 400, cts.Token);
                var frase = r.Trim().Split('\n')[0].Trim().Trim('"');
                if (frase.Length > 200) frase = frase[..200] + "…";
                Publicar(() => { textoContesta = frase; IrA(Paso.Contesta); });
            }
            catch (ErrorIa e) { Publicar(() => Fallar(Textos.T(Ia.TextoDeError(e)))); }
            catch (OperationCanceledException) { Publicar(() => { if (cancelar == cts) Fallar(Textos.T("ia_error_red")); }); }
            catch (Exception e) { Publicar(() => Fallar(e.Message)); }
        });
    }

    // ── la ventana del programa ───────────────────────────────────────────

    private static void AInicio()
    {
        if (!deTaller) tono = Program.CasaTono();
        // Lo que lleva jugado, para la tarjeta del historial (leer el fichero guardado es un momento).
        if (!deTaller || historial.Partidas.Count == 0) historial = Historial.Leer();
        mazos = Program.CasaMazos();
        cuantosMazos = mazos.Count;
        CrecerACasa();
        IrA(Paso.Inicio);
    }

    private static void AMazos()
    {
        mazos = Program.CasaMazos();
        cuantosMazos = mazos.Count;
        IrA(Paso.Mazos);
    }

    private static void AOpciones()
    {
        if (!deTaller) Program.CasaTono();
        opArranque = Program.CasaArrancaSolo();
        opEscritorio = Program.CasaEnEscritorio();
        opWeb = Program.CasaWebLee();
        IrA(Paso.Opciones);
    }

    /// <summary>«En la web»: el mazo, al constructor de mtgcorner.com (sólo cuando esa parte de la web exista).</summary>
    private static void Mejorar()
    {
        if (deTaller || ocupado) return;
        ocupado = true;
        mensaje = Textos.T("sup_constructor_preparando");
        Repintar();
        var indice = mazoElegido;
        _ = Task.Run(async () =>
        {
            var bien = false;
            try { bien = await Program.CasaMejorar(indice); } catch { /* se dice abajo */ }
            Publicar(() => { ocupado = false; mensaje = Textos.T(bien ? "casa_mejorar_listo" : "casa_no_pude"); });
        });
    }

    /// <summary>Guarda en el programa y copia al portapapeles lo pedido («todo», «coleccion», «mazos» o «comodines»).</summary>
    private static void Guardar(string que)
    {
        if (ocupado) return;
        if (deTaller) { mensaje = Textos.T("guardar_l_guardado") + ": " + Textos.T("guardar_en_programa") + " " + Textos.T("guardar_portapapeles"); Repintar(); return; }
        ocupado = true;
        mensaje = "";
        Repintar();
        _ = Task.Run(async () =>
        {
            string dicho;
            try { dicho = await Program.CasaGuardar(que); } catch { dicho = Textos.T("casa_no_pude"); }
            Publicar(() => { ocupado = false; mensaje = dicho; SetForegroundWindow(ventana); });
        });
    }

    /// <summary>El último paso de la primera vez: instalarse y dejarlo todo en marcha, y de ahí a la ventana de siempre.</summary>
    private static void Terminar()
    {
        terminado = true;
        if (deTaller) { enCasa = true; AInicio(); return; }
        IrA(Paso.Instalando);
        var (t, a, e, c, dir) = (tono, arranque, escritorio, conexionNueva, carpeta);
        _ = Task.Run(() =>
        {
            try { Program.CasaTerminar(t, a, e, c, dir); } catch { /* sigue funcionando desde donde está */ }
            Publicar(() => { enCasa = true; AInicio(); SetForegroundWindow(ventana); });
        });
    }

    private static void AbrirEnNavegador(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* sin navegador */ }
    }

    // ── las casillas de la clave ──────────────────────────────────────────

    private static void PonerCampos()
    {
        var instancia = GetModuleHandle(null);
        IntPtr Campo(int fila, string texto)
        {
            var x = S(ANCHO_PANEL + MARGEN + 150);
            var c = CreateWindowEx(0, "EDIT", texto, WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL,
                x, S(yCampos + fila * 44 + 6), S(ANCHO - MARGEN) - x, S(24), ventana, (IntPtr)(10 + fila), instancia, IntPtr.Zero);
            SendMessage(c, WM_SETFONT, fTexto, (IntPtr)1);
            SendMessage(c, EM_SETMARGINS, (IntPtr)3, (IntPtr)(S(6) | (S(6) << 16)));
            return c;
        }
        urlTocada = false;
        campoClave = Campo(0, "");
        campoUrl = Campo(1, "https://api.openai.com/v1");
        campoModelo = Campo(2, "");
        SetFocus(campoClave);
    }

    private static void QuitarCampos()
    {
        RecordarSugerencia();
        foreach (var c in new[] { campoClave, campoUrl, campoModelo, campoCarpeta, campoNombreMazo, campoLista, campoIdea, campoSugerencia, campoCorreo }) if (c != IntPtr.Zero) DestroyWindow(c);
        campoClave = campoUrl = campoModelo = campoCarpeta = campoNombreMazo = campoLista = campoIdea = campoSugerencia = campoCorreo = IntPtr.Zero;
        colocados.Clear();
    }

    /// <summary>La casilla de la carpeta de instalación: la propuesta, que se puede sobrescribir.</summary>
    private static void PonerCampoCarpeta()
    {
        var x = S(ANCHO_PANEL + MARGEN + 8);
        yCarpetaPuesta = -1;
        campoCarpeta = CreateWindowEx(0, "EDIT", carpeta, WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL,
            x, S(yCampos + 30), S(ANCHO - MARGEN - 8) - x, S(24), ventana, (IntPtr)20, GetModuleHandle(null), IntPtr.Zero);
        // Con la letra pequeña: la ruta de salida es larga y así se lee entera.
        SendMessage(campoCarpeta, WM_SETFONT, fPeque, (IntPtr)1);
        SendMessage(campoCarpeta, EM_SETMARGINS, (IntPtr)3, (IntPtr)(S(4) | (S(4) << 16)));
    }

    /// <summary>La carpeta escrita vale si se puede crear y escribir en ella. Si vale, al último paso.</summary>
    private static void SeguirConCarpeta()
    {
        var escrita = Environment.ExpandEnvironmentVariables(TextoDe(campoCarpeta).Trim().Trim('"'));
        try
        {
            if (escrita.Length < 3 || !Path.IsPathFullyQualified(escrita)) throw new IOException();
            if (!deTaller)
            {
                Directory.CreateDirectory(escrita);
                var prueba = Path.Combine(escrita, ".mtgcorner-prueba");
                File.WriteAllText(prueba, "");
                File.Delete(prueba);
            }
            carpeta = escrita;
            avisoCampos = "";
            IrA(Paso.Hecho);
        }
        catch { avisoCampos = Textos.T("as_instalar_mal"); Repintar(); }
    }

    /// <summary>Dónde empiezan las casillas (a 96 ppp): lo fija el pintado, que sabe lo que mide el bocadillo.</summary>
    private static int yCampos = 170;

    // ── el pintado ────────────────────────────────────────────────────────

    private static IntPtr Figura(string t)
    {
        if (figuras.TryGetValue(t, out var img)) return img;
        img = IntPtr.Zero;
        try { if (figuraDe?.Invoke(t) is { } fichero && File.Exists(fichero)) GdipLoadImageFromFile(fichero, out img); } catch { img = IntPtr.Zero; }
        return figuras[t] = img;
    }

    /// <summary>Pinta una figura dentro de una caja, entera, centrada y apoyada abajo.</summary>
    private static void PintarFigura(IntPtr g, string t, int x, int y, int w, int h)
    {
        var img = Figura(t);
        if (img == IntPtr.Zero) return;
        GdipGetImageWidth(img, out var iw);
        GdipGetImageHeight(img, out var ih);
        if (iw == 0 || ih == 0) return;
        var k = Math.Min((double)w / iw, (double)h / ih);
        int dw = (int)(iw * k), dh = (int)(ih * k);
        GdipDrawImageRectI(g, img, x + (w - dw) / 2, y + h - dh, dw, dh);
    }

    /// <summary>Lo que mide una figura metida en una caja (sin deformarla).</summary>
    private static (int W, int H) MedidaDeFigura(string t, int w, int h)
    {
        var img = Figura(t);
        if (img == IntPtr.Zero) return (0, 0);
        GdipGetImageWidth(img, out var iw);
        GdipGetImageHeight(img, out var ih);
        if (iw == 0 || ih == 0) return (0, 0);
        var k = Math.Min((double)w / iw, (double)h / ih);
        return ((int)(iw * k), (int)(ih * k));
    }

    /// <summary>
    /// El ancho del panel del entrenador: el de siempre en la ventana pequeña;
    /// en una grande crece con ella (ahí va la carta que se mira, y el usuario
    /// la quería más grande: «hacer la columna del profesor más ancha»).
    /// </summary>
    private static int AnchoPanel(int W) => Math.Clamp(W * 27 / 100, S(ANCHO_PANEL), S(380));

    /// <summary>
    /// Con un mazo abierto el entrenador va ENTERO pero más pequeño, arriba, y debajo la carta que se mira (el usuario,
    /// 2027-01-01: de busto parecía que la carta lo tapaba, y en el inicio se le ve entero). Manda la carta, que va al
    /// ancho del panel: él se queda con el alto que a ella le sobra, entre un mínimo (ventana pequeña) y un máximo.
    /// </summary>
    private static int AltoDelEntrenadorConMazo(int W, int H)
        => Math.Clamp(H - S(16) - S(12) - S(BAJO_CARTA) - (AnchoPanel(W) - S(28)) * 680 / 488 - S(10), S(104), S(250));

    private static void Redondeado(IntPtr g, uint argb, int x, int y, int w, int h, int r)
    {
        GdipCreatePath(0, out var camino);
        var d = r * 2;
        GdipAddPathArcI(camino, x, y, d, d, 180, 90);
        GdipAddPathArcI(camino, x + w - d, y, d, d, 270, 90);
        GdipAddPathArcI(camino, x + w - d, y + h - d, d, d, 0, 90);
        GdipAddPathArcI(camino, x, y + h - d, d, d, 90, 90);
        GdipClosePathFigure(camino);
        GdipCreateSolidFill(argb, out var pincel);
        GdipFillPath(g, pincel, camino);
        GdipDeleteBrush(pincel);
        GdipDeletePath(camino);
    }

    private static void Triangulo(IntPtr g, uint argb, int x1, int y1, int x2, int y2, int x3, int y3)
    {
        GdipCreatePath(0, out var camino);
        GdipAddPathLineI(camino, x1, y1, x2, y2);
        GdipAddPathLineI(camino, x2, y2, x3, y3);
        GdipClosePathFigure(camino);
        GdipCreateSolidFill(argb, out var pincel);
        GdipFillPath(g, pincel, camino);
        GdipDeleteBrush(pincel);
        GdipDeletePath(camino);
    }

    private static int AltoDe(IntPtr hdc, IntPtr fuente, string texto, int ancho)
    {
        var antes = SelectObject(hdc, fuente);
        var r = new RECT { Right = ancho };
        DrawText(hdc, texto, -1, ref r, DT_WORDBREAK | DT_CALCRECT | DT_NOPREFIX);
        SelectObject(hdc, antes);
        return r.Bottom;
    }

    private static void Escribir(IntPtr hdc, IntPtr fuente, uint color, string texto, int x, int y, int w, int h, uint formato = DT_WORDBREAK)
    {
        var antes = SelectObject(hdc, fuente);
        SetTextColor(hdc, color);
        var r = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        DrawText(hdc, texto, -1, ref r, formato | DT_NOPREFIX);
        SelectObject(hdc, antes);
    }

    /// <summary>Un botón: en ámbar el principal, como una fila de la columna los demás. Apunta su zona.</summary>
    private static void Boton(IntPtr hdc, string rotulo, int x, int y, int w, int h, bool principal, Action alPulsar)
    {
        var r = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        var vivo = zonas.Count == bajoRaton;
        FillRect(hdc, ref r, principal ? pAmbar : vivo ? pCampoVivo : pCampo);
        if (principal && vivo) { var borde = new RECT { Left = x, Top = y + h - S(3), Right = x + w, Bottom = y + h }; FillRect(hdc, ref borde, pCampoVivo); }
        Escribir(hdc, fBoton, principal ? SOBRE_AMBAR : TEXTO, rotulo, x, y, w, h, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        zonas.Add(new Zona(r, alPulsar));
    }

    private static int AnchoDeBoton(IntPtr hdc, string rotulo)
    {
        var antes = SelectObject(hdc, fBoton);
        var r = new RECT();
        DrawText(hdc, rotulo, -1, ref r, DT_SINGLELINE | DT_CALCRECT | DT_NOPREFIX);
        SelectObject(hdc, antes);
        return Math.Max(S(110), r.Right + S(36));
    }

    private static void Pintar()
    {
        var pantalla = BeginPaint(ventana, out var ps);
        GetClientRect(ventana, out var cliente);
        int W = cliente.Right, H = cliente.Bottom;
        var hdc = CreateCompatibleDC(pantalla);
        var lienzo = CreateCompatibleBitmap(pantalla, W, H);
        var lienzoAnterior = SelectObject(hdc, lienzo);
        try
        {
            zonas.Clear();
            SetBkMode(hdc, 1);
            FillRect(hdc, ref cliente, pFondo);
            var anchoPanel = AnchoPanel(W);
            var panel = new RECT { Right = anchoPanel, Bottom = H };
            FillRect(hdc, ref panel, pPanel);
            var raya = new RECT { Right = W, Bottom = S(3) };
            FillRect(hdc, ref raya, pAmbar);

            var anfitrion = Anfitrion;
            var color = COLOR_DE[anfitrion];
            // El bocadillo, a la derecha del personaje; su alto, el de lo que dice.
            int bx = anchoPanel + S(MARGEN), bw = W - bx - S(MARGEN), relleno = S(16);
            var dice = LoQueDice();
            // En el mazo abierto el bocadillo mide siempre tres líneas: lo que dice cambia con cada carta que se pulsa y la lista no debe saltar.
            var bocadilloFijo = paso == Paso.Mazo;
            var altoTexto = bocadilloFijo ? AltoDe(hdc, fTexto, "Ag", bw) * 3 : AltoDe(hdc, fTexto, dice, bw - relleno * 2);
            int by = S(26), bh = altoTexto + relleno * 2 + S(20);

            GdipCreateFromHDC(hdc, out var g);
            GdipSetSmoothingMode(g, 4);      // con suavizado
            GdipSetInterpolationMode(g, 7);  // bicúbica de calidad
            // EL ENTRENADOR, SIEMPRE ARRIBA: el bocadillo le sale de la cabeza (el usuario, 2027-01-01; antes iba abajo y
            // el bocadillo salía de la nada, y con un mazo abierto aparecía y desaparecía según llegaba la foto de la carta).
            // Detrás, un foco de luz tenue de su color. Se mece: arriba y abajo unos píxeles, despacio.
            var mece = (int)Math.Round(Math.Sin(latido / 9.0) * S(4));
            var yNombre = -1;
            var zonaFigura = new RECT();
            GdipCreateSolidFill(Argb(color.R, color.G, color.B, 26), out var luz);
            if (paso == Paso.Mazo)
            {
                // Con un mazo abierto, entero pero pequeño: debajo va la carta que se mira, grande (AsistenteMazos.cs).
                var altoSuyo = AltoDelEntrenadorConMazo(W, H);
                var (anchoFigura, altoFigura) = MedidaDeFigura(anfitrion, anchoPanel - S(36), altoSuyo - S(10));
                var ladoLuz = Math.Min(anchoPanel - S(32), Math.Max(S(90), altoFigura));
                GdipFillEllipseI(g, luz, (anchoPanel - ladoLuz) / 2, S(16) + Math.Max(0, (altoFigura - ladoLuz) / 2), ladoLuz, ladoLuz);
                PintarFigura(g, anfitrion, S(18), S(16) + S(5) + mece, anchoPanel - S(36), altoFigura);
                // Lo que se pulsa es él y un poco de aire a los lados: el botón de cambiar le queda pegado, no en la otra punta del panel.
                var medio = Math.Max(anchoFigura, S(60)) / 2 + S(34);
                zonaFigura = new RECT { Left = Math.Max(S(18), anchoPanel / 2 - medio), Top = S(16), Right = Math.Min(anchoPanel - S(18), anchoPanel / 2 + medio), Bottom = S(16) + altoSuyo };
            }
            else
            {
                var (_, altoFigura) = MedidaDeFigura(anfitrion, anchoPanel - S(36), Math.Min(H - S(20) - S(enCasa ? 116 : 44), S(470)));
                var ladoLuz = Math.Min(anchoPanel - S(32), Math.Max(S(120), altoFigura));
                GdipFillEllipseI(g, luz, (anchoPanel - ladoLuz) / 2, S(20) + Math.Max(0, (altoFigura - ladoLuz) / 2), ladoLuz, ladoLuz);
                PintarFigura(g, anfitrion, S(18), S(20) + mece, anchoPanel - S(36), altoFigura);
                yNombre = S(20) + altoFigura + S(10);
                zonaFigura = new RECT { Left = S(18), Top = S(20), Right = anchoPanel - S(18), Bottom = S(20) + altoFigura };
            }
            GdipDeleteBrush(luz);
            // EL BOTÓN DE CAMBIAR DE ENTRENADOR, EN ÉL MISMO (el usuario, 2027-01-01: «como en Arena, un botón en el propio
            // profesor para poder cambiarlo»; antes era una tarjeta del inicio). Pulsar la figura hace lo mismo.
            var cambiable = enCasa && paso is Paso.Inicio or Paso.Mazos or Paso.Mazo or Paso.Guardar or Paso.Opciones or Paso.Nuevo or Paso.Pegar or Paso.Creador
                or Paso.Propuesta or Paso.Historial or Paso.Recomendados or Paso.Sugerir;
            var sobreFigura = false;
            var botonCambio = new RECT();
            if (cambiable)
            {
                sobreFigura = bajoRaton == zonas.Count || bajoRaton == zonas.Count + 1;
                var d = S(30);
                botonCambio = new RECT { Left = zonaFigura.Right - d - S(4), Top = zonaFigura.Bottom - d - S(4), Right = zonaFigura.Right - S(4), Bottom = zonaFigura.Bottom - S(4) };
                GdipCreateSolidFill(sobreFigura ? Argb(245, 158, 11) : Argb(71, 85, 105), out var aro);
                GdipFillEllipseI(g, aro, botonCambio.Left - S(2), botonCambio.Top - S(2), d + S(4), d + S(4));
                GdipDeleteBrush(aro);
                GdipCreateSolidFill(Argb(15, 21, 38), out var fondoDelBoton);
                GdipFillEllipseI(g, fondoDelBoton, botonCambio.Left, botonCambio.Top, d, d);
                GdipDeleteBrush(fondoDelBoton);
                zonas.Add(new Zona(zonaFigura, () => IrA(Paso.Entrenador)));
                zonas.Add(new Zona(botonCambio, () => IrA(Paso.Entrenador)));
            }
            Redondeado(g, Argb(238, 242, 246), bx, by, bw, bh, S(12));
            Triangulo(g, Argb(238, 242, 246), bx + S(2), by + S(30), bx - S(16), by + S(44), bx + S(2), by + S(56));
            // Las figuras para elegir entrenador, antes de soltar GDI+.
            var yContenido = by + bh + S(18);
            var tarjetas = new List<(string Tono, RECT R)>();
            if (paso == Paso.Entrenador)
            {
                var ancho = (bw - S(16) * 2) / 3;
                for (var i = 0; i < TONOS.Length; i++)
                {
                    var r = new RECT { Left = bx + i * (ancho + S(16)), Top = yContenido, Right = bx + i * (ancho + S(16)) + ancho, Bottom = H - S(64) };
                    tarjetas.Add((TONOS[i], r));
                    var vivo = i == bajoRaton;
                    var c = COLOR_DE[TONOS[i]];
                    Redondeado(g, vivo ? Argb(40, 52, 82) : Argb(26, 34, 54), r.Left, r.Top, ancho, r.Bottom - r.Top, S(8));
                    if (vivo) Redondeado(g, Argb(c.R, c.G, c.B), r.Left, r.Bottom - S(5), ancho, S(5), S(2));
                    PintarFigura(g, TONOS[i], r.Left + S(10), r.Top + S(12), ancho - S(20), r.Bottom - r.Top - S(52));
                }
            }
            GdipDeleteGraphics(g);

            // Quién habla, en su color, y lo que dice.
            Escribir(hdc, fNombre, Rgb(color.R * 2 / 3, color.G * 2 / 3, color.B * 2 / 3), Textos.T("tono_" + anfitrion).ToUpperInvariant(), bx + relleno, by + S(10), bw - relleno * 2, S(18), DT_SINGLELINE);
            Escribir(hdc, fTexto, TINTA, dice, bx + relleno, by + S(30), bw - relleno * 2, altoTexto + (bocadilloFijo ? 0 : S(4)),
                bocadilloFijo ? DT_WORDBREAK | DT_END_ELLIPSIS | DT_EDITCONTROL : DT_WORDBREAK);
            // Su nombre bajo la figura.
            // Con el ratón encima del personaje, lo que hace pulsarlo.
            if (yNombre >= 0) Escribir(hdc, fNombre, sobreFigura ? AMBAR : Rgb(color.R, color.G, color.B), (sobreFigura ? Textos.T("casa_cambiar_entrenador") : Textos.T("tono_" + anfitrion)).ToUpperInvariant(),
                0, yNombre, anchoPanel, S(18), DT_CENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            if (cambiable)
                Escribir(hdc, fTitulo, sobreFigura ? AMBAR : TEXTO, "\u21C4", botonCambio.Left, botonCambio.Top - S(1), botonCambio.Right - botonCambio.Left, botonCambio.Bottom - botonCambio.Top, DT_CENTER | DT_VCENTER | DT_SINGLELINE);

            int yBotones = H - S(56), altoBoton = S(38);
            void Fila(params (string Rotulo, bool Principal, Action Pulsar)[] botones) => FilaDeBotones(hdc, W, yBotones, altoBoton, botones);
            // «baja»: las filas de la ventana del programa, algo más bajas para que quepan cinco.
            void Opcion(ref int y, string titulo, string sub, Action pulsar, bool baja = false)
            {
                var alto = S(baja ? 50 : 66);
                var r = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + alto };
                var vivo = zonas.Count == bajoRaton;
                FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
                if (vivo) { var borde = new RECT { Left = bx, Top = y, Right = bx + S(4), Bottom = y + alto }; FillRect(hdc, ref borde, pAmbar); }
                Escribir(hdc, fTitulo, TEXTO, titulo, bx + S(18), y + S(baja ? 5 : 11), bw - S(36), S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
                Escribir(hdc, fPeque, TENUE, sub, bx + S(18), y + S(baja ? 27 : 36), bw - S(36), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
                zonas.Add(new Zona(r, pulsar));
                y += alto + S(baja ? 8 : 10);
            }
            // Una casilla de sí o no, con su rótulo.
            void Casilla(ref int y, string rotulo, bool marcada, Action pulsar)
            {
                var casilla = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + S(40) };
                var vivo = zonas.Count == bajoRaton;
                FillRect(hdc, ref casilla, vivo ? pCampoVivo : pCampo);
                var cuadro = new RECT { Left = bx + S(12), Top = y + S(11), Right = bx + S(30), Bottom = y + S(29) };
                FillRect(hdc, ref cuadro, marcada ? pAmbar : pFondo);
                if (marcada) Escribir(hdc, fTitulo, SOBRE_AMBAR, "✓", cuadro.Left, cuadro.Top - S(2), S(18), S(20), DT_CENTER | DT_SINGLELINE);
                Escribir(hdc, fTexto, TEXTO, rotulo, bx + S(42), y, bw - S(50), S(40), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                zonas.Add(new Zona(casilla, pulsar));
                y += S(48);
            }
            string Puntos() => new string('•', 1 + latido / 6 % 3);

            switch (paso)
            {
                case Paso.Bienvenida:
                {
                    var y = yContenido;
                    Opcion(ref y, Textos.T("as_op_chatgpt"), Textos.T("as_op_chatgpt_sub"), () => Elegir("chatgpt"), baja: enCasa);
                    Opcion(ref y, Textos.T("as_op_openrouter"), Textos.T("as_op_openrouter_sub"), () => Elegir("openrouter"), baja: enCasa);
                    Opcion(ref y, Textos.T("as_op_clave"), Textos.T("as_op_clave_sub"), () => Elegir("clave"), baja: enCasa);
                    // Desde la ventana del programa se puede volver sin conectar nada.
                    if (enCasa) Fila((Textos.T("as_atras"), false, AInicio));
                    break;
                }
                case Paso.YaConectada:
                    Fila((Textos.T("as_desconectar"), false, () => { if (!deTaller) Ia.Borrar(); IrA(Paso.Bienvenida); }),
                         (Textos.T("as_cambiar"), false, () => IrA(Paso.Bienvenida)),
                         (Textos.T("as_dejar"), true, () => { if (enCasa) AInicio(); else IrA(Paso.Entrenador); }));
                    break;
                case Paso.Navegador:
                    Escribir(hdc, fTitulo, AMBAR, Puntos(), bx, yContenido, bw, S(30), DT_SINGLELINE);
                    Fila((Textos.T("as_atras"), false, () => { cancelar?.Cancel(); cancelar = null; IrA(Paso.Bienvenida); }),
                         (Textos.T("as_abrir_otra_vez"), false, () => { if (urlNavegador.Length > 0) try { Process.Start(new ProcessStartInfo(urlNavegador) { UseShellExecute = true }); } catch { } }));
                    break;
                case Paso.Clave:
                {
                    yCampos = (int)Math.Round(yContenido / escala);
                    string[] rotulos = [Textos.T("as_campo_clave"), Textos.T("as_campo_direccion"), Textos.T("as_campo_modelo")];
                    for (var i = 0; i < 3; i++)
                    {
                        var fila = new RECT { Left = bx + S(144), Top = yContenido + S(i * 44), Right = bx + bw, Bottom = yContenido + S(i * 44 + 36) };
                        FillRect(hdc, ref fila, pCampo);
                        Escribir(hdc, fPeque, TENUE, rotulos[i], bx, yContenido + S(i * 44), S(140), S(36), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                    }
                    var casillas = new[] { campoClave, campoUrl, campoModelo };
                    for (var i = 0; i < 3; i++) Colocar(casillas[i], bx + S(150), yContenido + S(i * 44 + 6), bw - S(156), S(24));
                    if (avisoCampos.Length > 0) Escribir(hdc, fPeque, AMBAR, avisoCampos, bx, yContenido + S(3 * 44 + 2), bw, S(40));
                    Fila((Textos.T("as_atras"), false, () => IrA(Paso.Bienvenida)), (Textos.T("as_seguir"), true, SeguirConClave));
                    break;
                }
                case Paso.Cargando:
                case Paso.Probando:
                    Escribir(hdc, fTitulo, AMBAR, Puntos(), bx, yContenido, bw, S(30), DT_SINGLELINE);
                    break;
                case Paso.Modelos:
                {
                    var altoFila = S(32);
                    var caben = Math.Max(1, (yBotones - S(14) - yContenido) / altoFila);
                    desde = Math.Clamp(desde, 0, Math.Max(0, modelos.Count - caben));
                    for (var i = desde; i < Math.Min(modelos.Count, desde + caben); i++)
                    {
                        var y = yContenido + (i - desde) * altoFila;
                        var r = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + altoFila - S(2) };
                        var vivo = zonas.Count == bajoRaton;
                        FillRect(hdc, ref r, i == elegido ? pCampoVivo : vivo ? pCampo : pFondo);
                        if (i == elegido) { var marca = new RECT { Left = bx, Top = y, Right = bx + S(4), Bottom = y + altoFila - S(2) }; FillRect(hdc, ref marca, pAmbar); }
                        Escribir(hdc, i == elegido ? fTitulo : fTexto, TEXTO, modelos[i].Nombre, bx + S(14), y, bw - S(110), altoFila - S(2), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                        if (modelos[i].Gratis) Escribir(hdc, fPeque, Rgb(110, 231, 160), Textos.T("au_gratis"), bx + bw - S(96), y, S(84), altoFila - S(2), DT_VCENTER | DT_SINGLELINE | DT_RIGHT);
                        var cual = i;
                        zonas.Add(new Zona(r, () => { elegido = cual; Repintar(); }));
                    }
                    if (modelos.Count > caben)
                        Escribir(hdc, fPeque, TENUE, $"{Math.Min(modelos.Count, desde + caben)} / {modelos.Count}", bx, yBotones, S(120), altoBoton, DT_VCENTER | DT_SINGLELINE);
                    Fila((Textos.T("as_atras"), false, () => IrA(Paso.Bienvenida)),
                         (Textos.T("as_usar_modelo"), true, () => { if (elegido >= 0 && elegido < modelos.Count) Usar(modelos[elegido]); }));
                    break;
                }
                case Paso.Contesta:
                    Fila((Textos.T("as_seguir"), true, () =>
                    {
                        // La primera vez, a elegir entrenador; ya instalado, de vuelta a la ventana con la IA nueva.
                        if (!enCasa) { IrA(Paso.Entrenador); return; }
                        if (conexionNueva && !deTaller) Program.CasaConexionNueva();
                        AInicio();
                    }));
                    break;
                case Paso.Fallo:
                    Fila((Textos.T("as_otra_manera"), false, () => IrA(Paso.Bienvenida)),
                         (Textos.T("as_reintentar"), true, () => { if (Ia.Actual is not null && conexionNueva) Probar(); else if (servicio.Length > 0) Elegir(servicio); else IrA(Paso.Bienvenida); }));
                    break;
                case Paso.Entrenador:
                    foreach (var (t, r) in tarjetas)
                    {
                        var c = COLOR_DE[t];
                        Escribir(hdc, fTitulo, Rgb(c.R, c.G, c.B), Textos.T("tono_" + t), r.Left, r.Bottom - S(36), r.Right - r.Left, S(26), DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                        var cual = t;
                        zonas.Add(new Zona(r, () =>
                        {
                            tono = cual; avisoCampos = "";
                            // La primera vez se sigue hacia la instalación; después, se guarda y se vuelve.
                            if (!enCasa) { IrA(Paso.Instalar); return; }
                            if (!deTaller) Program.CasaPonerTono(cual);
                            AInicio();
                        }));
                    }
                    if (enCasa) Fila((Textos.T("as_atras"), false, AInicio));
                    break;
                case Paso.Instalar:
                {
                    yCampos = (int)Math.Round(yContenido / escala);
                    // La casilla se creó antes de saber lo que mide el bocadillo: se lleva a su sitio.
                    yCarpetaPuesta = yContenido;
                    Colocar(campoCarpeta, bx + S(8), yContenido + S(30), bw - S(16), S(24));
                    Escribir(hdc, fPeque, TENUE, Textos.T("as_campo_carpeta"), bx, yContenido, bw, S(22), DT_SINGLELINE);
                    var caja = new RECT { Left = bx, Top = yContenido + S(24), Right = bx + bw, Bottom = yContenido + S(60) };
                    FillRect(hdc, ref caja, pCampo);
                    if (avisoCampos.Length > 0) Escribir(hdc, fPeque, AMBAR, avisoCampos, bx, yContenido + S(68), bw, S(40));
                    Fila((Textos.T("as_atras"), false, () => IrA(Paso.Entrenador)), (Textos.T("as_seguir"), true, SeguirConCarpeta));
                    break;
                }
                case Paso.Instalando:
                    Escribir(hdc, fTitulo, AMBAR, Puntos(), bx, yContenido, bw, S(30), DT_SINGLELINE);
                    break;
                case Paso.Inicio:
                {
                    // La ventana del programa: seis tarjetas con su ilustración, y el entrenador elegido de anfitrión.
                    PintarInicio(hdc, bx, bw, yContenido, H);
                    break;
                }
                case Paso.Mazos:
                {
                    // Los mazos, cada uno con su cara: los propios y los vistos en Arena. La rueda los recorre.
                    PintarMazos(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                }
                case Paso.Mazo:
                    // El mazo carta a carta, por grupos, con sus combos y sinergias marcados (AsistenteMazos.cs).
                    PintarMazo(hdc, bx, bw, yContenido, yBotones, altoBoton, W, H);
                    break;
                case Paso.Nuevo:
                    PintarNuevo(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Pegar:
                    PintarPegar(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Creador:
                    PintarCreador(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Pensando:
                    PintarPensando(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Propuesta:
                    PintarPropuesta(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Nombre:
                    PintarNombre(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Sugerir:
                    PintarSugerir(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Historial:
                    PintarHistorial(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Recomendados:
                    PintarRecomendados(hdc, bx, bw, yContenido, yBotones, altoBoton, W);
                    break;
                case Paso.Guardar:
                {
                    var y = yContenido;
                    if (ocupado) { Escribir(hdc, fTitulo, AMBAR, Puntos(), bx, y, bw, S(30), DT_SINGLELINE); break; }
                    // Debajo de cada cosa, si ya está guardada en el programa y desde cuándo.
                    string Guardado(string que, string sub) => Program.CasaGuardadoEl(que) is { } cuando
                        ? sub + " \u00B7 " + Textos.T("guardar_fecha", cuando.ToString("g", System.Globalization.CultureInfo.CurrentCulture)) : sub + " \u00B7 " + Textos.T("guardar_aun_no");
                    Opcion(ref y, Textos.T("casa_op_todo"), Textos.T("casa_op_todo_sub"), () => Guardar("todo"), baja: true);
                    Opcion(ref y, Textos.T("casa_op_coleccion"), Guardado("coleccion", Textos.T("casa_op_coleccion_sub")), () => Guardar("coleccion"), baja: true);
                    Opcion(ref y, Textos.T("casa_op_mazos"), Guardado("mazos", Textos.T("casa_op_mis_mazos_sub")), () => Guardar("mazos"), baja: true);
                    Opcion(ref y, Textos.T("casa_op_comodines"), Guardado("comodines", Textos.T("casa_op_comodines_sub")), () => Guardar("comodines"), baja: true);
                    Fila((Textos.T("as_atras"), false, AInicio), (Textos.T("casa_abrir_carpeta"), false, () => { if (!deTaller) Program.CasaAbrirCarpeta(); }));
                    break;
                }
                case Paso.Opciones:
                {
                    var y = yContenido;
                    // La IA conectada: cambiarla o desconectarla (el usuario, 2027-01-01: «lo de mi IA lo pondría dentro de opciones»).
                    var filaIa = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + S(40) };
                    var iaViva = zonas.Count == bajoRaton;
                    FillRect(hdc, ref filaIa, iaViva ? pCampoVivo : pCampo);
                    Escribir(hdc, fTexto, TEXTO, Textos.T("casa_op_ia") + ": " + (Ia.Actual is { } conectada ? Ia.Resumen(conectada) : Textos.T("casa_op_ia_no_sub")), bx + S(14), y, bw - S(60), S(40), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                    Escribir(hdc, fTitulo, AMBAR, "\u203A", bx + bw - S(40), y, S(28), S(40), DT_VCENTER | DT_SINGLELINE | DT_CENTER);
                    zonas.Add(new Zona(filaIa, () => IrA(Ia.Actual is null ? Paso.Bienvenida : Paso.YaConectada)));
                    y += S(52);
                    Casilla(ref y, Textos.T("as_arranque"), opArranque, () => { opArranque = !opArranque; if (!deTaller) Program.CasaPonerArranque(opArranque); Repintar(); });
                    Casilla(ref y, Textos.T("casa_escritorio"), opEscritorio, () => { opEscritorio = !opEscritorio; if (!deTaller) Program.CasaPonerEnEscritorio(opEscritorio); Repintar(); });
                    // La página del constructor de mazos puede leer los mazos en este ordenador (ConexionWeb.cs).
                    Casilla(ref y, Textos.T("casa_web_lee"), opWeb, () => { opWeb = !opWeb; if (!deTaller) Program.CasaPonerWebLee(opWeb); Repintar(); });
                    // Cuándo hay consejo: cada turno, sólo al pedirlo o apagado. Cada pulsación pasa al siguiente.
                    var modo = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + S(40) };
                    var modoVivo = zonas.Count == bajoRaton;
                    FillRect(hdc, ref modo, modoVivo ? pCampoVivo : pCampo);
                    Escribir(hdc, fTexto, TEXTO, Program.CasaModoConsejo(), bx + S(14), y, bw - S(60), S(40), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                    Escribir(hdc, fTitulo, AMBAR, "›", bx + bw - S(40), y, S(28), S(40), DT_VCENTER | DT_SINGLELINE | DT_CENTER);
                    zonas.Add(new Zona(modo, () => { if (!deTaller) Program.CasaCambiarModo(); Repintar(); }));
                    y += S(52);
                    if (Program.CasaCarpeta() is { Length: > 0 } instalada) Escribir(hdc, fPeque, TENUE, Textos.T("casa_carpeta", instalada), bx, y, bw, S(40));
                    Escribir(hdc, fPeque, Rgb(100, 116, 139), "v" + Program.VersionPublica + " · mtgcorner.com", bx, yBotones, S(220), altoBoton, DT_VCENTER | DT_SINGLELINE);
                    Fila((Textos.T("as_atras"), false, AInicio), (Textos.T("casa_abrir_carpeta"), false, () => { if (!deTaller) Program.CasaAbrirCarpeta(); }));
                    break;
                }
                case Paso.Hecho:
                {
                    // Las casillas de arrancar con Windows y del acceso del escritorio, y las notas de su conexión.
                    var y = yContenido;
                    Casilla(ref y, Textos.T("as_arranque"), arranque, () => { arranque = !arranque; Repintar(); });
                    Casilla(ref y, Textos.T("casa_escritorio"), escritorio, () => { escritorio = !escritorio; Repintar(); });
                    y += S(6);
                    var nota = Ia.Actual is { Tipo: "chatgpt" } ? Textos.T("au_chatgpt_plan")
                        : Ia.Actual is { Tipo: "openrouter" } c && c.Modelo.EndsWith(":free", StringComparison.Ordinal) ? Textos.T("au_cupo_openrouter") : "";
                    if (nota.Length > 0) Escribir(hdc, fPeque, TENUE, nota, bx, y, bw, yBotones - y - S(8));
                    Fila((Textos.T("as_terminar"), true, Terminar));
                    break;
                }
            }
            // EL ENLACE A NUESTRA WEB, al pie de la columna del entrenador, en toda la ventana del programa (el usuario,
            // 2027-01-01). La barra de arriba, la del logotipo, es de Windows y no admite enlaces.
            // Y A SU LADO, «MENÚ»: de vuelta al inicio de un golpe desde cualquier pantalla, siempre en el mismo sitio
            // (el usuario, 2027-01-01: «por si estamos dentro de un camino de varios atrás»).
            var conMenu = enCasa && paso != Paso.Inicio;
            if (conMenu)
                Boton(hdc, Textos.T("casa_menu"), S(14), H - S(40), (anchoPanel - S(34)) / 2, S(30), false, () =>
                {
                    // A medio conectar una IA, se deja de esperar por ella.
                    if (paso < Paso.Inicio) { cancelar?.Cancel(); cancelar = null; }
                    AInicio();
                });
            if (enCasa && paso >= Paso.Inicio)
            {
                var filaWeb = new RECT { Left = conMenu ? anchoPanel / 2 + S(3) : S(14), Top = H - S(34), Right = anchoPanel - S(14), Bottom = H - S(8) };
                var webViva = zonas.Count == bajoRaton;
                Escribir(hdc, fPeque, webViva ? AMBAR : Rgb(100, 116, 139), "mtgcorner.com  \u203A", filaWeb.Left, filaWeb.Top, filaWeb.Right - filaWeb.Left, filaWeb.Bottom - filaWeb.Top, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                zonas.Add(new Zona(filaWeb, () => { if (!deTaller) Program.CasaAbrirEnlace("https://mtgcorner.com/"); }));
            }
            // «¿QUÉ MEJORARÍAS?», encima del menú y de la web (AsistenteSugerencias.cs). No con un mazo abierto: ahí la columna es
            // para la carta. Ni mientras su IA piensa, que irse a otra pantalla la dejaría a medias.
            if (enCasa && paso >= Paso.Inicio && paso is not (Paso.Mazo or Paso.Pensando or Paso.Nombre or Paso.Sugerir))
                Boton(hdc, Textos.T("sug_boton"), S(14), H - S(76), anchoPanel - S(28), S(30), false, ASugerir);
            // El pie, siempre: qué es y que no manda nada a nadie nuestro.
            // Sólo en la bienvenida, que no lleva botones abajo: en los demás pasos chocaría con ellos.
            if (paso == Paso.Bienvenida && !enCasa)
                Escribir(hdc, fPeque, Rgb(100, 116, 139), Textos.T("as_pie"), bx, H - S(44), bw, S(36), DT_WORDBREAK | DT_END_ELLIPSIS);
        }
        finally
        {
            BitBlt(pantalla, 0, 0, W, H, hdc, 0, 0, 0x00CC0020);
            SelectObject(hdc, lienzoAnterior);
            if (capturaEn is not null && latidosDeCaptura < 0) GuardarPng(lienzo, capturaEn);
            DeleteObject(lienzo);
            DeleteDC(hdc);
            EndPaint(ventana, ref ps);
        }
    }

    /// <summary>Lo que dice el personaje en cada paso.</summary>
    private static string LoQueDice() => mensaje.Length > 0 ? mensaje : paso switch
    {
        Paso.Bienvenida => Textos.T("as_bienvenida"),
        Paso.YaConectada => Textos.T("as_ya_conectada", Ia.Actual is { } c ? Ia.Resumen(c) : ""),
        Paso.Navegador => Textos.T("as_navegador"),
        Paso.Clave => Textos.T("as_clave"),
        Paso.Cargando => Textos.T("as_cargando_modelos"),
        Paso.Modelos => Textos.T("as_modelos"),
        Paso.Probando => Textos.T("as_probando"),
        Paso.Contesta => Textos.T("as_resultado", textoContesta),
        Paso.Fallo => Textos.T("as_fallo", textoFallo),
        Paso.Entrenador => Textos.T(enCasa ? "casa_entrenador" : "as_entrenador"),
        Paso.Instalar => Textos.T("as_instalar"),
        Paso.Instalando => Textos.T("as_instalando"),
        Paso.Inicio => Textos.T("casa_hola_" + tono),
        Paso.Mazos => Textos.T(mazos.Count == 0 ? "sup_mazos_no" : eligiendoBase ? "mazos_elige_dice" : "casa_mazos2"),
        Paso.Mazo => foco is not null && dichoFoco.Length > 0 ? dichoFoco : DelMazo(),
        Paso.Nuevo => Textos.T("nuevo_elige_dice"),
        Paso.Pegar => Textos.T("nuevo_dice"),
        Paso.Creador => DichoDelCreador(),
        Paso.Pensando => progreso,
        Paso.Propuesta => DichoDeLaPropuesta(),
        Paso.Nombre => DichoDelNombre(),
        Paso.Historial => DichoDelHistorial(),
        Paso.Recomendados => Textos.T("reco_dice"),
        Paso.Guardar => Textos.T(ocupado ? "casa_guardar_leyendo" : "casa_guardar"),
        Paso.Opciones => Textos.T("casa_opciones"),
        Paso.Sugerir => Textos.T(sugerenciaEnviada ? "sug_gracias" : "sug_dice"),
        _ => Textos.T("as_hecho_" + tono),
    };

    private static int ZonaEn(IntPtr lParam)
    {
        int x = (short)(lParam.ToInt64() & 0xFFFF), y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        for (var i = zonas.Count - 1; i >= 0; i--)
            if (x >= zonas[i].R.Left && x < zonas[i].R.Right && y >= zonas[i].R.Top && y < zonas[i].R.Bottom) return i;
        return -1;
    }

    private static IntPtr Procedimiento(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_PAINT:
                Pintar();
                return IntPtr.Zero;
            case WM_ERASEBKGND:
                return (IntPtr)1;
            case WM_TIMER:
                latido++;
                if (capturaEn is not null)
                {
                    // El taller sin ventana: al segundo y medio (o cuando lleguen los combos, las fichas y las imágenes pedidas), se pinta en el fichero y se acaba.
                    latidosDeCaptura++;
                    // Sin ventana a la vista no hay WM_PAINT: se pinta un par de veces en vacío para que se pidan las imágenes.
                    if (latidosDeCaptura is 3 or 14 or 40) Pintar();
                    var esperando = paso == Paso.Mazo && (estadoCombos == "buscando" || fichasEnCamino) || imagenesEnCamino > 0;
                    if (latidosDeCaptura >= 25 && (!esperando || latidosDeCaptura > 600))
                    {
                        latidosDeCaptura = -1;
                        Pintar();
                        DestroyWindow(hWnd);
                    }
                    return IntPtr.Zero;
                }
                Repintar();
                return IntPtr.Zero;
            case WM_APP:
                while (recados.TryDequeue(out var recado)) try { recado(); } catch { /* un recado roto no tira la ventana */ }
                Repintar();
                return IntPtr.Zero;
            case WM_APP + 1:
                // Otra copia del programa (la columna del juego) pide abrir un mazo aquí.
                try { AbrirPedido(); } catch { /* se queda donde estaba */ }
                Repintar();
                return IntPtr.Zero;
            case WM_SIZE:
                bajoRaton = -1;
                Repintar();
                return IntPtr.Zero;
            case WM_GETMINMAXINFO:
            {
                // El tamaño mínimo: el del asistente la primera vez; ya instalado, uno en el que cabe un mazo.
                if (escala <= 0 || ventana == IntPtr.Zero) break;
                GetClientRect(hWnd, out var dentro);
                GetWindowRect(hWnd, out var fuera);
                int marcoW = Math.Max(0, fuera.Right - fuera.Left - dentro.Right), marcoH = Math.Max(0, fuera.Bottom - fuera.Top - dentro.Bottom);
                int minW = S(enCasa ? ANCHO_MINIMO_CASA : ANCHO), minH = S(enCasa ? ALTO_MINIMO_CASA : ALTO);
                if (GetSystemMetrics(16) is > 0 and var cabeW) minW = Math.Min(minW, cabeW);
                if (GetSystemMetrics(17) is > 0 and var cabeH) minH = Math.Min(minH, cabeH);
                Marshal.WriteInt32(lParam, 24, minW + marcoW);
                Marshal.WriteInt32(lParam, 28, minH + marcoH);
                return IntPtr.Zero;
            }
            case WM_MOUSEMOVE:
            {
                var z = ZonaEn(lParam);
                if (z != bajoRaton) { bajoRaton = z; Repintar(); }
                return IntPtr.Zero;
            }
            case WM_SETCURSOR:
                if (bajoRaton >= 0 && (lParam.ToInt64() & 0xFFFF) == 1) { SetCursor(LoadCursor(IntPtr.Zero, (IntPtr)32649)); return (IntPtr)1; }   // la mano
                break;
            case WM_LBUTTONUP:
            {
                var z = ZonaEn(lParam);
                if (z >= 0 && z < zonas.Count) try { zonas[z].AlPulsar(); } catch { }
                return IntPtr.Zero;
            }
            case WM_MOUSEWHEEL:
            {
                var haciaArriba = (short)((wParam.ToInt64() >> 16) & 0xFFFF) > 0;
                if (paso == Paso.Modelos) desde += haciaArriba ? -2 : 2;
                else if (paso == Paso.Mazos) desdeMazo += haciaArriba ? -2 : 2;
                else if (paso == Paso.Mazo) desdeLinea += haciaArriba ? -3 : 3;
                else if (paso == Paso.Propuesta && cambioAmpliado < 0) desdeCambio += haciaArriba ? -1 : 1;
                else if (paso == Paso.Historial) desdePartida += haciaArriba ? -2 : 2;
                else return IntPtr.Zero;
                Repintar();
                return IntPtr.Zero;
            }
            case WM_KEYDOWN:
                // Intro: lo principal del paso. Las flechas, por la lista de modelos.
                if (paso == Paso.Modelos && wParam.ToInt64() is 0x26 or 0x28)
                {
                    elegido = Math.Clamp(elegido + (wParam.ToInt64() == 0x26 ? -1 : 1), 0, Math.Max(0, modelos.Count - 1));
                    if (elegido < desde) desde = elegido;
                    if (elegido > desde + 7) desde = elegido - 7;
                    Repintar();
                }
                else if (wParam.ToInt64() == 0x0D && paso == Paso.Modelos && elegido < modelos.Count) Usar(modelos[elegido]);
                // Esc: deja de mirar la carta.
                else if (wParam.ToInt64() == 0x1B && paso == Paso.Mazo && foco is { } mirada) Enfocar(mirada);
                else if (wParam.ToInt64() == 0x1B && paso == Paso.Propuesta && cambioAmpliado >= 0) { cambioAmpliado = -1; Repintar(); }
                return IntPtr.Zero;
            case WM_COMMAND:
                // La dirección del servicio se propone sola según cómo empieza la clave, mientras no se toque.
                if ((wParam.ToInt64() >> 16 & 0xFFFF) == EN_CHANGE)
                {
                    var id = (int)(wParam.ToInt64() & 0xFFFF);
                    if (id == 11 && GetFocusEs(campoUrl)) urlTocada = true;
                    if (id == 10 && !urlTocada && campoUrl != IntPtr.Zero) SetWindowText(campoUrl, Ia.UrlPorClave(TextoDe(campoClave)));
                }
                return IntPtr.Zero;
            case WM_CTLCOLOREDIT:
                SetTextColor(wParam, TEXTO);
                SetBkColor(wParam, CAMPO);
                return pCampo;
            case WM_CLOSE:
                DestroyWindow(hWnd);
                return IntPtr.Zero;
            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    private static bool GetFocusEs(IntPtr control) => control != IntPtr.Zero && GetFocus() == control;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string clase, string? titulo);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int modo);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("gdiplus.dll")] private static extern int GdipCreateBitmapFromHBITMAP(IntPtr hbm, IntPtr paleta, out IntPtr imagen);
    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)] private static extern int GdipSaveImageToFile(IntPtr imagen, string fichero, ref Guid codificador, IntPtr parametros);
    [DllImport("gdiplus.dll")] private static extern int GdipDisposeImage(IntPtr imagen);

    /// <summary>Guarda un mapa de bits de GDI como PNG (sólo lo usa el taller sin ventana).</summary>
    private static void GuardarPng(IntPtr mapa, string fichero)
    {
        try
        {
            if (GdipCreateBitmapFromHBITMAP(mapa, IntPtr.Zero, out var imagen) != 0) return;
            var png = new Guid("557CF406-1A04-11D3-9A73-0000F81EF32E");
            GdipSaveImageToFile(imagen, fichero, ref png, IntPtr.Zero);
            GdipDisposeImage(imagen);
        }
        catch { /* sin captura */ }
    }

    /// <summary>Si la ventana ya está abierta (en este proceso o en otro), la trae al frente y dice que sí: no hay dos.</summary>
    internal static bool AlFrente()
    {
        try
        {
            var abierta = FindWindow("MtgCornerAsistente", null);
            if (abierta == IntPtr.Zero) return false;
            if (IsIconic(abierta)) ShowWindow(abierta, 9);   // SW_RESTORE
            SetForegroundWindow(abierta);
            // Por si quien llama dejó pedido un mazo (la fila «Mejorar» de la columna): que lo recoja.
            PostMessage(abierta, WM_APP + 1, IntPtr.Zero, IntPtr.Zero);
            return true;
        }
        catch { return false; }
    }
}
