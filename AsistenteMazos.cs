using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace MtgCornerArenaBridge;

/// <summary>
/// LA VENTANA DEL PROGRAMA, SEGUNDA PARTE (2.1.0, cuarta tanda, 2027-01-01):
/// el inicio con sus ilustraciones, la lista de mazos con su cara, EL MAZO
/// CARTA A CARTA y el creador con la IA de cada uno.
///
/// El usuario, con la tercera tanda delante: «que la ventana se pueda
/// maximizar, que cuando se selecciona un mazo salgan las cartas ordenadas por
/// grupos... y que diga qué cartas pueden hacer combos o sinergias al
/// seleccionar una de las cartas y que salgan marcadas con algo que las
/// identifique... pon logos de las tiendas... la posibilidad de seleccionar
/// varias para copiar o de crear un mazo nuevo pegando cartas y luego lanzando
/// el creador de mazos... que sea fácil de usar, muy fácil». Y del menú: «haz
/// que las opciones sean menos IA... puedes poner imágenes en cada selección».
///
/// CÓMO SE USA EL MAZO, que es lo que manda en el diseño:
///  · PULSAR una carta la enseña a la izquierda y MARCA en la lista las que
///    hacen combo con ella (verde: el combo está entero; ámbar: falta una
///    carta) y las que hacen sinergia (azul). El entrenador lo cuenta.
///  · LA CASILLA de cada carta la elige: con cartas elegidas, «copiar» y las
///    tiendas van sólo con ésas.
///  · Las cartas que al mazo le FALTAN para un combo son un grupo más de la
///    lista (el usuario: «si se marcan las cartas que están cerca de un combo,
///    ¿esta lista ya no hace falta?»): la lista aparte de combos desaparece.
///
/// Lo que hace cada botón está en Mazos.cs y Casa.cs; aquí sólo se pinta.
/// </summary>
internal static partial class Asistente
{
    // ── GDI+ que sólo usa esta parte ──────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)] private struct GpRect { public int X, Y, W, H; }
    [DllImport("gdiplus.dll")] private static extern int GdipDrawImageRectRectI(IntPtr g, IntPtr imagen, int dx, int dy, int dw, int dh, int sx, int sy, int sw, int sh, int unidad, IntPtr atributos, IntPtr aviso, IntPtr datos);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateBitmapFromScan0(int w, int h, int paso, int formato, IntPtr datos, out IntPtr mapa);
    [DllImport("gdiplus.dll")] private static extern int GdipGetImageGraphicsContext(IntPtr imagen, out IntPtr g);
    [DllImport("gdiplus.dll")] private static extern int GdipCreateLineBrushFromRectI(ref GpRect r, uint color1, uint color2, int modo, int envoltura, out IntPtr pincel);
    [DllImport("gdiplus.dll")] private static extern int GdipFillRectangleI(IntPtr g, IntPtr pincel, int x, int y, int w, int h);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr hWnd, string? aplicacion, string? ids);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);

    private const uint ES_MULTILINE = 0x4, ES_AUTOVSCROLL = 0x40, ES_WANTRETURN = 0x1000, WS_VSCROLL = 0x00200000, EM_SETSEL = 0xB1, WM_PASTE = 0x302;
    private static readonly uint AZUL = Rgb(56, 189, 248);

    // ── utilidades de pintar ──────────────────────────────────────────────

    private static readonly Dictionary<uint, IntPtr> pinceles = new();
    private static IntPtr Pincel(uint color)
    {
        if (!pinceles.TryGetValue(color, out var p)) pinceles[color] = p = CreateSolidBrush(color);
        return p;
    }

    private static void Caja(IntPtr hdc, int x, int y, int w, int h, uint color)
    {
        var r = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        FillRect(hdc, ref r, Pincel(color));
    }

    private static int AnchoDe(IntPtr hdc, IntPtr fuente, string texto)
    {
        var antes = SelectObject(hdc, fuente);
        var r = new RECT();
        DrawText(hdc, texto, -1, ref r, DT_SINGLELINE | DT_CALCRECT | DT_NOPREFIX);
        SelectObject(hdc, antes);
        return r.Right;
    }

    /// <summary>La fila de botones de abajo, de derecha a izquierda: el principal, pegado al borde.</summary>
    private static void FilaDeBotones(IntPtr hdc, int W, int yBotones, int altoBoton, params (string Rotulo, bool Principal, Action Pulsar)[] botones)
    {
        // Si no caben a su ancho (ventana estrecha y cinco botones), se aprietan: primero el relleno, luego todos por igual.
        var anchos = botones.Select(b => AnchoDeBoton(hdc, b.Rotulo)).ToArray();
        var sitio = W - S(MARGEN) - (AnchoPanel(W) + S(MARGEN)) - S(10) * Math.Max(0, botones.Length - 1);
        if (anchos.Sum() > sitio)
        {
            anchos = botones.Select(b => AnchoDe(hdc, fBoton, b.Rotulo) + S(22)).ToArray();
            var total = anchos.Sum();
            if (total > sitio && total > 0) anchos = anchos.Select(a => a * sitio / total).ToArray();
        }
        var x = W - S(MARGEN);
        for (var i = botones.Length - 1; i >= 0; i--)
        {
            x -= anchos[i];
            Boton(hdc, botones[i].Rotulo, x, yBotones, anchos[i], altoBoton, botones[i].Principal, botones[i].Pulsar);
            x -= S(10);
        }
    }

    // ── las imágenes: ilustraciones, fotos de carta y logos ───────────────

    /// <summary>La ilustración recortada y la foto entera de cada carta, ya en disco, por su nombre.</summary>
    private static readonly ConcurrentDictionary<string, string> artes = new(StringComparer.OrdinalIgnoreCase), fotos = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, bool> pedidas = new(StringComparer.OrdinalIgnoreCase);
    private static int imagenesEnCamino;

    /// <summary>Pide (una sola vez cada una) las imágenes de unas cartas; según llegan, se repinta.</summary>
    private static void PedirImagenes(IEnumerable<string?> nombres, bool entera)
    {
        var faltan = nombres.Where(n => n is { Length: > 0 }).Select(n => n!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => pedidas.TryAdd((entera ? "F|" : "A|") + n, true)).ToList();
        if (faltan.Count == 0) return;
        Interlocked.Increment(ref imagenesEnCamino);
        _ = Task.Run(async () =>
        {
            try
            {
                await Program.CasaImagenes(faltan, entera, (nombre, fichero) => { (entera ? fotos : artes)[nombre] = fichero; Publicar(() => { }); }, CancellationToken.None);
            }
            catch { /* esas se quedan sin imagen */ }
            finally { Interlocked.Decrement(ref imagenesEnCamino); Publicar(() => { }); }
        });
    }

    /// <summary>
    /// Las imágenes ya puestas a su tamaño: escalar una foto con calidad en
    /// cada repintado (la ventana se repinta dieciséis veces por segundo, por el
    /// vaivén del entrenador) sería gastar procesador para nada. Se escalan una
    /// vez y luego se vuelcan tal cual.
    /// </summary>
    private static readonly Dictionary<(string Fichero, int W, int H, bool Cubrir), IntPtr> ajustadas = new();

    private static IntPtr Ajustada(string fichero, int w, int h, bool cubrir)
    {
        if (w < 2 || h < 2) return IntPtr.Zero;
        var clave = (fichero, w, h, cubrir);
        if (ajustadas.TryGetValue(clave, out var ya)) return ya;
        if (ajustadas.Count > 160)
        {
            foreach (var v in ajustadas.Values) if (v != IntPtr.Zero) GdipDisposeImage(v);
            ajustadas.Clear();
        }
        IntPtr hecha = IntPtr.Zero, original = IntPtr.Zero;
        try
        {
            if (File.Exists(fichero) && GdipLoadImageFromFile(fichero, out original) == 0 && original != IntPtr.Zero)
            {
                GdipGetImageWidth(original, out var iw);
                GdipGetImageHeight(original, out var ih);
                // 0xE200B: 32 bits con el alfa ya multiplicado, que es como más deprisa se vuelca.
                if (iw > 0 && ih > 0 && GdipCreateBitmapFromScan0(w, h, 0, 0x000E200B, IntPtr.Zero, out hecha) == 0 && GdipGetImageGraphicsContext(hecha, out var g) == 0)
                {
                    GdipSetInterpolationMode(g, 7);
                    if (cubrir)
                    {
                        // Llena la caja entera y recorta lo que sobra; de alto, algo más de arriba (ahí suelen estar las caras).
                        var k = Math.Max((double)w / iw, (double)h / ih);
                        int sw = Math.Min((int)iw, (int)Math.Round(w / k)), sh = Math.Min((int)ih, (int)Math.Round(h / k));
                        GdipDrawImageRectRectI(g, original, -1, -1, w + 2, h + 2, ((int)iw - sw) / 2, (int)(((int)ih - sh) * 0.3), sw, sh, 2, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    }
                    else
                    {
                        var k = Math.Min((double)w / iw, (double)h / ih);
                        int dw = Math.Max(1, (int)(iw * k)), dh = Math.Max(1, (int)(ih * k));
                        GdipDrawImageRectI(g, original, (w - dw) / 2, (h - dh) / 2, dw, dh);
                    }
                    GdipDeleteGraphics(g);
                }
            }
        }
        catch { hecha = IntPtr.Zero; }
        finally { if (original != IntPtr.Zero) GdipDisposeImage(original); }
        return ajustadas[clave] = hecha;
    }

    /// <summary>Pinta una imagen en su caja: llenándola entera (recortada) o entera dentro de ella. false si no se pudo.</summary>
    private static bool PintarImagen(IntPtr hdc, string? fichero, int x, int y, int w, int h, bool cubrir)
    {
        if (fichero is null) return false;
        var img = Ajustada(fichero, w, h, cubrir);
        if (img == IntPtr.Zero || GdipCreateFromHDC(hdc, out var g) != 0) return false;
        GdipDrawImageRectI(g, img, x, y, w, h);
        GdipDeleteGraphics(g);
        return true;
    }

    /// <summary>Un velo en degradado de arriba abajo (para que el rótulo se lea encima de una ilustración).</summary>
    private static void Velo(IntPtr hdc, int x, int y, int w, int h, uint arriba, uint abajo)
    {
        if (w < 1 || h < 1 || GdipCreateFromHDC(hdc, out var g) != 0) return;
        var r = new GpRect { X = x, Y = y - 1, W = w, H = h + 2 };
        if (GdipCreateLineBrushFromRectI(ref r, arriba, abajo, 1, 0, out var pincel) == 0)
        {
            GdipFillRectangleI(g, pincel, x, y, w, h);
            GdipDeleteBrush(pincel);
        }
        GdipDeleteGraphics(g);
    }

    private static void Marco(IntPtr hdc, int x, int y, int w, int h, int grosor, uint color)
    {
        Caja(hdc, x, y, w, grosor, color);
        Caja(hdc, x, y + h - grosor, w, grosor, color);
        Caja(hdc, x, y, grosor, h, color);
        Caja(hdc, x + w - grosor, y, grosor, h, color);
    }

    // ── el inicio: seis tarjetas con su ilustración ───────────────────────

    // La ilustración de cada tarjeta es la de una carta (se pide a Scryfall una vez y se queda en disco).
    private const string ARTE_MAZOS = "Archivist of Oghma", ARTE_NUEVO = "Fabricate", ARTE_GUARDAR = "Scroll Rack", ARTE_IA = "Thought Monitor", ARTE_OPCIONES = "Unwinding Clock",
        ARTE_PEGAR = "Spellbook";

    private static void PintarInicio(IntPtr hdc, int bx, int bw, int y0, int H)
    {
        // «Mis mazos» lleva la cara del último mazo que se ha jugado en Arena.
        var cara = (mazos.FirstOrDefault(m => !m.Propio) ?? mazos.FirstOrDefault())?.Cara;
        PedirImagenes([cara, ARTE_MAZOS, ARTE_NUEVO, ARTE_GUARDAR, ARTE_OPCIONES, ARTE_HISTORIAL, ARTE_RECOMENDADOS], entera: false);
        // La del historial cuenta lo que se lleva jugado.
        int jugadas = historial.Partidas.Count, ganadasEnTotal = historial.Partidas.Count(p => p.Gane);
        var subHistorial = jugadas == 0 ? Textos.T("casa_t_historial") : Textos.T("hist_n_partidas", jugadas) + $" \u00B7 {ganadasEnTotal} - {jugadas - ganadasEnTotal}";
        var tarjetas = new (string Titulo, string Sub, string? Arte, string? Figura, Action Pulsar)[]
        {
            (Textos.T("casa_op_mazos"), Textos.T("casa_t_mazos", cuantosMazos), cara is not null && artes.ContainsKey(cara) ? cara : ARTE_MAZOS, null, () => { eligiendoBase = false; AMazos(); }),
            (Textos.T("casa_op_nuevo"), Textos.T("casa_t_nuevo"), ARTE_NUEVO, null, () => ANuevo(Paso.Inicio)),
            // La IA vive ahora en Opciones y el entrenador se cambia pulsándolo (el usuario, 2027-01-01); en su sitio,
            // los mazos recomendados y el historial de partidas (AsistenteHistorial.cs).
            (Textos.T("casa_op_recomendados"), Textos.T("casa_t_recomendados"), ARTE_RECOMENDADOS, null, ARecomendados),
            (Textos.T("casa_op_historial"), subHistorial, ARTE_HISTORIAL, null, () => AHistorial()),
            (Textos.T("casa_op_guardar"), Textos.T("casa_op_todo_sub"), ARTE_GUARDAR, null, () => IrA(Paso.Guardar)),
            (Textos.T("casa_op_opciones"), Textos.T("casa_t_opciones"), ARTE_OPCIONES, null, AOpciones),
        };
        int columnas = 3, hueco = S(12), yFin = H - S(40);
        int tw = (bw - hueco * (columnas - 1)) / columnas, th = (yFin - y0 - hueco) / 2;
        for (var i = 0; i < tarjetas.Length; i++)
        {
            var t = tarjetas[i];
            int x = bx + i % columnas * (tw + hueco), y = y0 + i / columnas * (th + hueco);
            var r = new RECT { Left = x, Top = y, Right = x + tw, Bottom = y + th };
            var vivo = zonas.Count == bajoRaton;
            FillRect(hdc, ref r, pCampo);
            if (t.Figura is { } figura)
            {
                // El entrenador elegido, en persona, sobre su color.
                var c = COLOR_DE[figura];
                Caja(hdc, x, y, tw, th, Rgb(c.R / 5 + 10, c.G / 5 + 12, c.B / 5 + 20));
                if (GdipCreateFromHDC(hdc, out var g) == 0)
                {
                    GdipSetInterpolationMode(g, 7);
                    PintarFigura(g, figura, x + tw / 8, y + S(10), tw * 3 / 4, th - S(10));
                    GdipDeleteGraphics(g);
                }
            }
            else if (t.Arte is { } carta && artes.TryGetValue(carta, out var fichero)) PintarImagen(hdc, fichero, x, y, tw, th, cubrir: true);
            // Oscuro abajo, donde va el rótulo; con el ratón encima, la ilustración se ve más.
            Velo(hdc, x, y, tw, th, Argb(9, 13, 24, vivo ? 0 : 50), Argb(9, 13, 24, 245));
            if (vivo) Marco(hdc, x, y, tw, th, S(3), AMBAR);
            Escribir(hdc, fTitulo, Rgb(255, 255, 255), t.Titulo, x + S(14), y + th - S(52), tw - S(28), S(24), DT_SINGLELINE | DT_END_ELLIPSIS);
            Escribir(hdc, fPeque, Rgb(203, 213, 225), t.Sub, x + S(14), y + th - S(28), tw - S(28), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
            zonas.Add(new Zona(r, t.Pulsar));
        }
        Escribir(hdc, fPeque, Rgb(100, 116, 139), "v" + Program.VersionPublica + " \u00B7 mtgcorner.com \u00B7 " + Textos.T("casa_credito_arte"), bx, H - S(28), bw, S(18), DT_SINGLELINE | DT_RIGHT | DT_END_ELLIPSIS);
    }

    // ── la lista de mazos, cada uno con su cara ───────────────────────────

    private static void PintarMazos(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        PedirImagenes(mazos.Select(m => m.Cara), entera: false);
        var altoFila = S(52);
        int alto = altoFila - S(4), anchoFoto = alto * 3 / 2;
        var caben = Math.Max(1, (yBotones - S(10) - y0) / altoFila);
        // La primera fila no es un mazo: es «Nuevo mazo». Eligiendo el mazo de partida para el creador, no sale.
        var extra = eligiendoBase ? 0 : 1;
        var total = mazos.Count + extra;
        desdeMazo = Math.Clamp(desdeMazo, 0, Math.Max(0, total - caben));
        for (var k = desdeMazo; k < Math.Min(total, desdeMazo + caben); k++)
        {
            var y = y0 + (k - desdeMazo) * altoFila;
            var r = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + alto };
            var vivo = zonas.Count == bajoRaton;
            FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
            int xt = bx + anchoFoto + S(14), wt = bw - anchoFoto - S(28);
            if (extra == 1 && k == 0)
            {
                Caja(hdc, bx, y, anchoFoto, alto, AMBAR);
                Escribir(hdc, fTitulo, SOBRE_AMBAR, "+", bx, y, anchoFoto, alto, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                Escribir(hdc, fTitulo, AMBAR, Textos.T("casa_op_nuevo"), xt, y + S(5), wt, S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
                Escribir(hdc, fPeque, TENUE, Textos.T("casa_t_nuevo"), xt, y + S(26), wt, S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
                zonas.Add(new Zona(r, () => ANuevo(Paso.Mazos)));
                continue;
            }
            var m = mazos[k - extra];
            if (!(m.Cara is { } cara && artes.TryGetValue(cara, out var fichero) && PintarImagen(hdc, fichero, bx, y, anchoFoto, alto, cubrir: true)))
                Caja(hdc, bx, y, anchoFoto, alto, FONDO);
            if (vivo) Caja(hdc, bx, y, S(4), alto, AMBAR);
            var formato = Program.CasaNombreDeFormato(m.Formato);
            Escribir(hdc, fTitulo, TEXTO, m.Nombre, xt, y + S(5), wt - S(70), S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
            Escribir(hdc, fPeque, TENUE, (formato.Length > 0 ? formato + " \u00B7 " : "") + Textos.T("casa_n_cartas", m.Cartas), xt, y + S(26), wt - S(70), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
            Escribir(hdc, fNombre, m.Propio ? AMBAR : Rgb(100, 116, 139), m.Propio ? Textos.T("mazo_tuyo").ToUpperInvariant() : "ARENA", bx + bw - S(84), y, S(70), alto, DT_VCENTER | DT_SINGLELINE | DT_RIGHT);
            var cual = k - extra;
            // Eligiendo el mazo de partida: se abre y, de ahí, derecho al creador.
            zonas.Add(new Zona(r, () => { var paraElCreador = eligiendoBase; AbrirMazo(cual); if (paraElCreador && abierto is not null) ACreador(); }));
        }
        if (total > caben)
            Escribir(hdc, fPeque, TENUE, $"{Math.Min(total, desdeMazo + caben) - extra} / {mazos.Count}", bx, yBotones, S(120), altoBoton, DT_VCENTER | DT_SINGLELINE);
        FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), false, () => { if (eligiendoBase) { eligiendoBase = false; IrA(Paso.Nuevo); } else AInicio(); }));
    }

    // ── el mazo abierto ───────────────────────────────────────────────────

    private static Program.MazoAbierto? abierto;
    /// <summary>Se está eligiendo, en la lista de mazos, el mazo del que partirá el creador («Mazo nuevo», a partir de un mazo mío).</summary>
    private static bool eligiendoBase;
    /// <summary>La carta que se está mirando (la pulsada): sus compañeras salen marcadas.</summary>
    private static string? foco;
    /// <summary>Las cartas con la casilla marcada: copiar y comprar van sólo con ellas.</summary>
    private static readonly HashSet<string> elegidas = new(StringComparer.OrdinalIgnoreCase);
    private static int desdeLinea, desdeCambio;
    /// <summary>El cambio cuyas dos cartas se están viendo en grande, o -1.</summary>
    private static int cambioAmpliado = -1;
    private static Dictionary<string, MazoLocal.Ficha> fichasMazo = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>De la carta mirada: sus compañeras de combo (2, el combo está entero; 1, falta una carta) y de sinergia.</summary>
    private static readonly Dictionary<string, int> relCombo = new(), puntosCombo = new();
    private static readonly HashSet<string> relSin = new();
    private static string dichoFoco = "", paginaDeCombo = "";
    private static bool borrando, fichasEnCamino;
    private static (int Cartas, int SoloArena, double Usd) compra;

    /// <summary>Un nombre para casar cartas entre Arena, Scryfall y Commander Spellbook: la cara de delante, sin la «A-» de las rebalanceadas, en minúsculas.</summary>
    private static string Clave(string nombre)
    {
        var n = nombre.Split(" // ")[0].Trim();
        if (n.StartsWith("A-", StringComparison.Ordinal)) n = n[2..];
        return n.Replace('\u2019', '\'').ToLowerInvariant();
    }

    private static string Corto(string texto, int tope = 90) => texto.Length > tope ? texto[..tope].TrimEnd() + "\u2026" : texto;

    /// <summary>
    /// Abre un mazo de la lista. Sus cartas y sus sinergias salen al momento (de
    /// la base de Arena); sus combos (Commander Spellbook) y sus fichas de
    /// Scryfall (precios, fotos, formato) llegan después con un recado.
    /// </summary>
    private static void AbrirMazo(int indice, string? carta = null)
    {
        if (indice < 0 || indice >= mazos.Count) return;
        eligiendoBase = false;
        mazoElegido = indice;
        if (historial.Partidas.Count == 0) historial = Historial.Leer();
        abierto = Program.CasaAbrir(indice);
        foco = null; elegidas.Clear(); desdeLinea = 0; borrando = false;
        combosListos = combosAUna = null;
        estadoCombos = abierto is null ? "fallo" : "buscando";
        fichasEnCamino = abierto is not null;
        fichasMazo = new(StringComparer.OrdinalIgnoreCase);
        Relacionar();
        Recontar();
        IrA(Paso.Mazo);
        if (abierto is null) return;
        cancelar?.Cancel();
        var cts = cancelar = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var nombres = abierto.Cartas.Select(c => c.Nombre).ToArray();
        _ = Task.Run(async () =>
        {
            (List<MazoLocal.ComboDelMazo> Listos, List<MazoLocal.ComboDelMazo> AUna)? hallados = null;
            try { hallados = await Program.CasaCombos(indice, cts.Token); } catch { /* sin combos */ }
            Publicar(() =>
            {
                if (cancelar != cts || mazoElegido != indice) return;
                if (hallados is { } ok) { combosListos = ok.Listos; combosAUna = ok.AUna; estadoCombos = "ok"; }
                else estadoCombos = "fallo";
                Relacionar();
            });
        });
        _ = Task.Run(async () =>
        {
            Dictionary<string, MazoLocal.Ficha>? fichas = null;
            try { fichas = await Program.CasaFichas(nombres, cts.Token); } catch { /* sin fichas: sin precios */ }
            Publicar(() =>
            {
                if (cancelar != cts || mazoElegido != indice || abierto is null) return;
                fichasEnCamino = false;
                if (fichas is null) return;
                fichasMazo = fichas;
                abierto = Program.CasaConFichas(abierto, fichas);
                Recontar();
            });
        });
        if (carta is { Length: > 0 } && abierto.Cartas.FirstOrDefault(c => c.Nombre.Contains(carta, StringComparison.OrdinalIgnoreCase)) is { } pedida) Enfocar(pedida.Nombre);
    }

    /// <summary>Con la carta mirada (o sin ninguna): a cuáles marca y lo que dice de ella el entrenador.</summary>
    private static void Relacionar()
    {
        relCombo.Clear(); relSin.Clear(); puntosCombo.Clear();
        dichoFoco = ""; paginaDeCombo = "";
        if (abierto is not { } m) return;
        // Los puntos de cada carta, sin mirar ninguna: verde si entra en un combo que el mazo lleva entero; ámbar si en uno al que le falta una carta.
        foreach (var c in combosListos ?? []) foreach (var p in c.Piezas) puntosCombo[Clave(p)] = 2;
        foreach (var c in combosAUna ?? [])
            foreach (var p in c.Piezas)
                if (c.Falta is null || Clave(p) != Clave(c.Falta)) puntosCombo.TryAdd(Clave(p), 1);
        if (foco is null) return;

        var kf = Clave(foco);
        var esDelMazo = m.Cartas.Any(c => Clave(c.Nombre) == kf);
        var frases = new List<string>();
        var enteros = (combosListos ?? []).Where(c => c.Piezas.Any(p => Clave(p) == kf)).ToList();
        foreach (var c in enteros) foreach (var p in c.Piezas) if (Clave(p) != kf) relCombo[Clave(p)] = 2;
        if (enteros.Count > 0)
        {
            frases.Add(Textos.T("mazo_foco_combo", string.Join(" + ", enteros[0].Piezas.Where(p => Clave(p) != kf)), Corto(enteros[0].Resultado))
                + (enteros.Count > 1 ? " " + Textos.T("mazo_foco_mas", enteros.Count - 1) : ""));
            paginaDeCombo = enteros[0].Url;
        }
        var casi = (combosAUna ?? []).Where(c => c.Piezas.Any(p => Clave(p) == kf)).ToList();
        foreach (var c in casi) foreach (var p in c.Piezas) if (Clave(p) != kf) relCombo.TryAdd(Clave(p), 1);
        if (casi.Count > 0)
        {
            var otras = string.Join(" + ", casi[0].Piezas.Where(p => Clave(p) != kf && (casi[0].Falta is null || Clave(p) != Clave(casi[0].Falta!))));
            frases.Add((esDelMazo ? Textos.T("mazo_foco_casi", casi[0].Falta ?? "", Corto(casi[0].Resultado)) : Textos.T("mazo_foco_falta", otras, Corto(casi[0].Resultado)))
                + (casi.Count > 1 ? " " + Textos.T("mazo_foco_mas", casi.Count - 1) : ""));
            if (paginaDeCombo.Length == 0) paginaDeCombo = casi[0].Url;
        }
        if (m.Sinergias.TryGetValue(foco, out var sinergias))
        {
            foreach (var s in sinergias) relSin.Add(Clave(s.Con));
            foreach (var g in sinergias.GroupBy(s => s.Regla).Take(2))
                frases.Add(Textos.T("mazo_foco_sinergia", Program.CasaRegla(g.Key), string.Join(", ", g.Select(s => s.Con).Take(4)) + (g.Count() > 4 ? "\u2026" : "")));
        }
        dichoFoco = foco + ". " + (frases.Count > 0 ? string.Join(" ", frases) : Textos.T("mazo_foco_nada"));
    }

    /// <summary>Lo que iría a la compra (el mazo entero o las elegidas) y lo que cuesta, con los precios que hayan llegado.</summary>
    private static void Recontar()
    {
        if (abierto is null) { compra = (0, 0, 0); return; }
        try
        {
            var (lista, soloArena) = Program.CasaCompra(mazoElegido, elegidas.Count > 0 ? elegidas.ToArray() : null);
            var usd = lista.Sum(c => fichasMazo.TryGetValue(c.Nombre, out var f) && f.Usd is { } precio ? precio * c.N : 0);
            compra = (lista.Sum(c => c.N), soloArena, usd);
        }
        catch { compra = (0, 0, 0); }
    }

    private static void Enfocar(string nombre)
    {
        foco = string.Equals(foco, nombre, StringComparison.OrdinalIgnoreCase) ? null : nombre;
        mensaje = ""; borrando = false;
        Relacionar();
        if (foco is not null) PedirImagenes([foco], entera: true);
        Repintar();
    }

    private static void Marcar(string nombre)
    {
        if (!elegidas.Remove(nombre)) elegidas.Add(nombre);
        mensaje = ""; borrando = false;
        Recontar();
        Repintar();
    }

    private static void CopiarMazo(bool soloElegidas)
    {
        var n = soloElegidas ? elegidas.Count : 0;
        var bien = deTaller || Program.CasaCopiarCartas(mazoElegido, n > 0 ? elegidas.ToArray() : null);
        mensaje = !bien ? Textos.T("casa_no_pude") : n > 0 ? Textos.T("mazo_copiadas", n) : Textos.T("casa_mazo_copiado");
        Repintar();
    }

    private static void Comprar(string tienda, string nombre)
    {
        var bien = deTaller || Program.CasaComprar(mazoElegido, tienda, elegidas.Count > 0 ? elegidas.ToArray() : null);
        mensaje = bien ? Textos.T("casa_comprar_abierto", nombre) : Textos.T("casa_no_pude");
        Repintar();
    }

    /// <summary>La carta que se mira, en una tienda y con nuestra campaña (el usuario, 2027-01-01: «en lugar de ir a Scryfall, ¿por qué no vamos a la tienda?»).</summary>
    private static void ComprarCarta(string tienda, string nombreTienda, string carta)
    {
        var bien = deTaller || Program.CasaComprarCarta(carta, tienda);
        mensaje = bien ? Textos.T("carta_comprar_abierta", nombreTienda, carta) : Textos.T("casa_no_pude");
        Repintar();
    }

    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")] private static extern bool AppendMenu(IntPtr menu, uint opciones, UIntPtr id, string texto);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu, uint opciones, int x, int y, int reservado, IntPtr hWnd, IntPtr marco);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", EntryPoint = "GetCursorPos")] private static extern bool DondeElRaton(out POINT p);

    /// <summary>
    /// El desplegable de los formatos (el usuario, 2027-01-01: «debería salir un
    /// desplegable en lugar de ir cambiando entre opciones»). null si se cierra
    /// sin elegir. Mientras está abierto la ventana sigue atendiendo recados.
    /// </summary>
    private static string? ElegirFormato(string actual)
    {
        const uint MF_CHECKED = 0x8, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100;
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return null;
        try
        {
            var todos = Program.FORMATOS_DE_MAZO;
            for (var i = 0; i < todos.Length; i++) AppendMenu(menu, todos[i].Id == actual ? MF_CHECKED : 0, (UIntPtr)(uint)(i + 1), todos[i].Nombre);
            DondeElRaton(out var p);
            var elegido = TrackPopupMenu(menu, TPM_NONOTIFY | TPM_RETURNCMD, p.X, p.Y, 0, ventana, IntPtr.Zero);
            return elegido > 0 && elegido <= todos.Length ? todos[elegido - 1].Id : null;
        }
        finally { DestroyMenu(menu); }
    }

    private static void CambiarFormato()
    {
        if (abierto is null || ElegirFormato(abierto.Formato) is not { } cual) return;
        // Con el menú abierto han podido llegar las fichas del mazo: se cambia el de ahora, no el de antes.
        if (abierto is not { } m || m.Formato == cual) return;
        if (!deTaller) Program.CasaPonerFormato(m.Indice, cual);
        abierto = m with { Formato = cual };
        Repintar();
    }

    /// <summary>Los formatos de Arena, todos a la vista y el elegido en ámbar; en dos filas si no caben. Devuelve dónde acaba.</summary>
    private static int FilaDeFormatos(IntPtr hdc, int bx, int bw, int y, string actual, Action<string> elegir)
    {
        int alto = S(30), x = bx;
        foreach (var f in Program.FORMATOS_DE_MAZO)
        {
            var ancho = AnchoDe(hdc, fBoton, f.Nombre) + S(26);
            if (x + ancho > bx + bw) { x = bx; y += alto + S(6); }
            var r = new RECT { Left = x, Top = y, Right = x + ancho, Bottom = y + alto };
            var esEste = f.Id == actual;
            var vivo = zonas.Count == bajoRaton;
            FillRect(hdc, ref r, esEste ? pAmbar : vivo ? pCampoVivo : pCampo);
            Escribir(hdc, fBoton, esEste ? SOBRE_AMBAR : TEXTO, f.Nombre, x, y, ancho, alto, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            var cual = f.Id;
            zonas.Add(new Zona(r, () => elegir(cual)));
            x += ancho + S(6);
        }
        return y + alto;
    }

    private static void BorrarMazo()
    {
        if (abierto is not { Propio: true } m) return;
        if (!borrando) { borrando = true; mensaje = Textos.T("mazo_borrar_seguro", m.Nombre); Repintar(); return; }
        borrando = false;
        if (!deTaller) Program.CasaBorrarMazo(m.Indice);
        AMazos();
    }

    private static string NombreDelMazo => abierto?.Nombre ?? (mazoElegido >= 0 && mazoElegido < mazos.Count ? mazos[mazoElegido].Nombre : "");

    /// <summary>Lo que se dice de un mazo cuando no se mira ninguna carta: cómo se usa la lista y lo que se sabe de sus combos.</summary>
    private static string DelMazo()
    {
        var (enteros, casi) = (combosListos?.Count ?? 0, combosAUna?.Count ?? 0);
        var combos = estadoCombos switch
        {
            "buscando" => Textos.T("casa_combos_buscando"),
            "ok" when enteros > 0 && casi > 0 => Textos.T("casa_combos_hay", enteros, casi),
            "ok" when enteros > 0 => Textos.T("casa_combos_solo", enteros),
            "ok" when casi > 0 => Textos.T("casa_combos_casi", casi),
            "ok" => Textos.T("casa_combos_ninguno"),
            _ => Textos.T("casa_combos_fallo"),
        };
        return Textos.T("mazo_resumen", NombreDelMazo, abierto?.Total ?? 0) + " " + combos;
    }

    /// <summary>Una línea de la lista del mazo: la cabecera de un grupo, una carta (del mazo o de las que le faltan) o un hueco.</summary>
    private sealed record Linea(string? Grupo, int Cuenta, Program.CartaVista? Carta, bool Falta);

    /// <summary>El mazo repartido en columnas: un grupo detrás de otro (criaturas, conjuros... tierras) y, al final, las cartas que le faltan para un combo.</summary>
    private static List<List<Linea>> ColumnasDelMazo(Program.MazoAbierto m, int columnas)
    {
        var bloques = new List<List<Linea>>();
        foreach (var grupo in Program.GRUPOS_DE_MAZO)
        {
            var cartas = m.Cartas.Where(c => c.Grupo == grupo).OrderBy(c => grupo == "tierras" ? 0 : c.Cmc).ThenBy(c => c.Nombre, StringComparer.OrdinalIgnoreCase).ToList();
            if (cartas.Count == 0) continue;
            var bloque = new List<Linea> { new(grupo, cartas.Sum(c => c.N), null, false) };
            bloque.AddRange(cartas.Select(c => new Linea(null, 0, c, false)));
            bloques.Add(bloque);
        }
        var enElMazo = m.Cartas.Select(c => Clave(c.Nombre)).ToHashSet();
        var faltan = (combosAUna ?? []).Select(c => c.Falta).Where(f => f is { Length: > 0 } && !enElMazo.Contains(Clave(f))).Select(f => f!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        if (faltan.Count > 0)
        {
            var bloque = new List<Linea> { new("faltan", faltan.Count, null, true) };
            bloque.AddRange(faltan.Select(f => new Linea(null, 0, new Program.CartaVista(1, f, 0, "faltan", "", 0, 0, true, false, ""), true)));
            bloques.Add(bloque);
        }
        var meta = Math.Ceiling((bloques.Sum(b => b.Count) + bloques.Count) / (double)columnas);
        var salida = new List<List<Linea>> { new() };
        foreach (var b in bloques)
        {
            var actual = salida[^1];
            // Un bloque de nada (el comandante: su cabecera y él) no se queda con una columna para él solo: sigue con el siguiente.
            if (actual.Count > 3 && salida.Count < columnas && actual.Count + b.Count > meta * 1.15) salida.Add(actual = []);
            if (actual.Count > 0) actual.Add(new Linea(null, 0, null, false));
            actual.AddRange(b);
        }
        return salida;
    }

    private static readonly Dictionary<uint, IntPtr> pincelesGdi = new();
    private static IntPtr PincelGdi(uint argb)
    {
        if (!pincelesGdi.TryGetValue(argb, out var p)) { GdipCreateSolidFill(argb, out p); pincelesGdi[argb] = p; }
        return p;
    }

    /// <summary>El color de cada símbolo de maná (el de su círculo) y lo que lleva escrito dentro (los números y la X).</summary>
    private static (uint Argb, string Texto) Simbolo(string s)
    {
        var letra = s.Split('/')[0].ToUpperInvariant();
        return letra switch
        {
            "W" => (Argb(248, 244, 214), ""), "U" => (Argb(150, 205, 245), ""), "B" => (Argb(168, 158, 170), ""),
            "R" => (Argb(240, 140, 120), ""), "G" => (Argb(140, 205, 150), ""), "C" => (Argb(203, 213, 225), ""),
            _ => (Argb(148, 163, 184), letra.Length <= 2 ? letra : ""),
        };
    }

    private static void PintarMazo(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W, int H)
    {
        if (abierto is not { } m)
        {
            FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), false, AMazos));
            return;
        }

        // ── arriba: el formato (se cambia pulsándolo), el tamaño, el comandante y los combos ──
        int altoChip = S(26), x = bx;
        void Chip(string texto, uint tinta, Action? pulsar)
        {
            var ancho = AnchoDe(hdc, fPeque, texto) + S(20);
            if (x + ancho > bx + bw) return;
            var r = new RECT { Left = x, Top = y0, Right = x + ancho, Bottom = y0 + altoChip };
            var vivo = pulsar is not null && zonas.Count == bajoRaton;
            FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
            Escribir(hdc, fPeque, tinta, texto, x, y0, ancho, altoChip, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            if (pulsar is not null) zonas.Add(new Zona(r, pulsar));
            x += ancho + S(6);
        }
        var formato = Program.CasaNombreDeFormato(m.Formato);
        Chip((formato.Length > 0 ? formato : Textos.T("mazo_formato")) + "  \u25BE", formato.Length > 0 ? TEXTO : AMBAR, CambiarFormato);
        // El nombre, sólo el de los mazos del programa: los de Arena se llaman como en el juego.
        if (m.Propio) Chip(Textos.T("mazo_renombrar"), TEXTO, () => ANombrar(m.Indice, nuevo: false, Paso.Mazo));
        Chip(Textos.T("casa_n_cartas", m.Total), TENUE, null);
        if (m.Comandante is { } comandante) Chip("\u2605 " + comandante, Rgb(252, 211, 77), () => Enfocar(comandante));
        // Su historial: lo que lleva ganado y perdido en Arena, y el salto a sus partidas (el usuario, 2027-01-01).
        var (ganadasDelMazo, perdidasDelMazo) = MarcadorDe(m.Nombre);
        var conPartidas = ganadasDelMazo + perdidasDelMazo > 0;
        Chip(Textos.T("casa_op_historial") + (conPartidas ? $"  {ganadasDelMazo} - {perdidasDelMazo}" : "") + "  \u203A", conPartidas ? TEXTO : TENUE, () => AHistorial(m.Nombre, desdeMazo: true));
        // Las elegidas, con su aspa para soltarlas todas.
        if (elegidas.Count > 0) Chip(Textos.T("mazo_elegidas_chip", elegidas.Count) + "  \u2715", AMBAR, () => { elegidas.Clear(); mensaje = ""; Recontar(); Repintar(); });
        if (estadoCombos == "buscando") Chip(Textos.T("mazo_chip_buscando") + " " + new string('\u2022', 1 + latido / 6 % 3), TENUE, null);
        // La leyenda de las marcas, a la derecha, si cabe.
        var leyenda = new (string Texto, uint Color)[] { (Textos.T("mazo_leyenda_combo"), VERDE), (Textos.T("mazo_leyenda_casi"), AMBAR), (Textos.T("mazo_leyenda_sinergia"), AZUL) };
        var anchoLeyenda = leyenda.Sum(l => AnchoDe(hdc, fPeque, "\u25CF " + l.Texto) + S(14));
        if (x + anchoLeyenda <= bx + bw)
        {
            var xl = bx + bw - anchoLeyenda + S(14);
            foreach (var l in leyenda)
            {
                var ancho = AnchoDe(hdc, fPeque, "\u25CF " + l.Texto);
                Escribir(hdc, fPeque, l.Color, "\u25CF", xl, y0, S(14), altoChip, DT_VCENTER | DT_SINGLELINE);
                Escribir(hdc, fPeque, TENUE, l.Texto, xl + AnchoDe(hdc, fPeque, "\u25CF "), y0, ancho, altoChip, DT_VCENTER | DT_SINGLELINE);
                xl += ancho + S(14);
            }
        }

        // ── la lista, por grupos y en columnas ──
        int yLista = y0 + altoChip + S(10), yCompra = yBotones - S(48), altoLinea = S(22);
        var visibles = Math.Max(1, (yCompra - S(8) - yLista) / altoLinea);
        var columnas = Math.Clamp(bw / S(205), 1, 6);
        var hueco = S(14);
        var anchoCol = (bw - hueco * (columnas - 1)) / columnas;
        var reparto = ColumnasDelMazo(m, columnas);
        var masLarga = reparto.Max(c => c.Count);
        desdeLinea = Math.Clamp(desdeLinea, 0, Math.Max(0, masLarga - visibles));
        var kf = foco is null ? null : Clave(foco);
        var pips = new List<(int X, int Y, uint Argb, string Texto)>();
        var puntos = new List<(int X, int Y, uint Argb)>();
        for (var c = 0; c < reparto.Count; c++)
        {
            var x0 = bx + c * (anchoCol + hueco);
            for (var i = desdeLinea; i < Math.Min(reparto[c].Count, desdeLinea + visibles); i++)
            {
                var l = reparto[c][i];
                var y = yLista + (i - desdeLinea) * altoLinea;
                if (l.Grupo is { } grupo)
                {
                    Escribir(hdc, fNombre, l.Falta ? AMBAR : TENUE, (Textos.T("grupo_" + grupo) + "  " + l.Cuenta).ToUpperInvariant(), x0 + S(4), y, anchoCol - S(8), altoLinea - S(4), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                    Caja(hdc, x0, y + altoLinea - S(3), anchoCol, 1, l.Falta ? Rgb(120, 84, 14) : CAMPO);
                    continue;
                }
                if (l.Carta is not { } carta) continue;
                var k = Clave(carta.Nombre);
                var esFoco = k == kf;
                var nivel = relCombo.GetValueOrDefault(k);
                var sinergia = relSin.Contains(k);
                var r = new RECT { Left = x0, Top = y, Right = x0 + anchoCol, Bottom = y + altoLinea - 1 };
                // La fila y su casilla son dos zonas seguidas: el ratón puede estar en cualquiera.
                var vivo = bajoRaton >= 0 && (zonas.Count == bajoRaton || zonas.Count + 1 == bajoRaton);
                var fondo = esFoco ? CAMPO_VIVO : nivel == 2 ? Rgb(18, 58, 44) : nivel == 1 ? Rgb(70, 50, 14) : sinergia ? Rgb(16, 50, 78) : vivo ? CAMPO : FONDO;
                if (fondo != FONDO) FillRect(hdc, ref r, Pincel(fondo));
                if (esFoco || nivel > 0 || sinergia) Caja(hdc, x0, y, S(3), altoLinea - 1, esFoco ? Rgb(255, 255, 255) : nivel == 2 ? VERDE : nivel == 1 ? AMBAR : AZUL);
                // La casilla.
                var marcada = elegidas.Contains(carta.Nombre);
                int lado = S(12), cx = x0 + S(8), cy = y + (altoLinea - 1 - lado) / 2;
                Caja(hdc, cx, cy, lado, lado, marcada ? AMBAR : Rgb(71, 85, 105));
                if (marcada) Escribir(hdc, fNombre, SOBRE_AMBAR, "\u2713", cx - S(1), cy - S(2), lado + S(2), lado + S(4), DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                else Caja(hdc, cx + 1, cy + 1, lado - 2, lado - 2, fondo);
                // Cuántas y cuál. Con una carta mirada, las que no tienen que ver se apagan.
                var apagada = kf is not null && !esFoco && nivel == 0 && !sinergia;
                var tinta = apagada ? Rgb(100, 116, 139) : l.Falta ? Rgb(252, 211, 77) : carta.EnArena ? TEXTO : TENUE;
                Escribir(hdc, fPeque, l.Falta ? AMBAR : apagada ? Rgb(71, 85, 105) : TENUE, l.Falta ? "+" : carta.N.ToString(), x0 + S(22), y, S(20), altoLinea - 1, DT_VCENTER | DT_SINGLELINE | DT_RIGHT);
                // A la derecha: el coste y, antes, los puntos (combo, sinergia).
                var derecha = x0 + anchoCol - S(5);
                var simbolos = System.Text.RegularExpressions.Regex.Matches(carta.Coste.Split(" // ")[0], @"\{([^}]+)\}").Select(s => s.Groups[1].Value).ToList();
                for (var s = Math.Min(simbolos.Count, 7) - 1; s >= 0; s--)
                {
                    derecha -= S(14);
                    var (color, dentro) = Simbolo(simbolos[s]);
                    pips.Add((derecha, y + (altoLinea - 1 - S(13)) / 2, apagada ? Argb(71, 85, 105) : color, dentro));
                }
                if (!carta.EnArena && !l.Falta)
                {
                    var ancho = AnchoDe(hdc, fNombre, Textos.T("mazo_papel")) + S(4);
                    derecha -= ancho;
                    Escribir(hdc, fNombre, Rgb(100, 116, 139), Textos.T("mazo_papel"), derecha, y, ancho, altoLinea - 1, DT_VCENTER | DT_SINGLELINE | DT_RIGHT);
                }
                if (!l.Falta && m.Sinergias.ContainsKey(carta.Nombre)) { derecha -= S(11); puntos.Add((derecha, y + (altoLinea - 1 - S(7)) / 2, Argb(56, 189, 248))); }
                if (!l.Falta && puntosCombo.TryGetValue(k, out var pc)) { derecha -= S(11); puntos.Add((derecha, y + (altoLinea - 1 - S(7)) / 2, pc == 2 ? Argb(110, 231, 160) : Argb(245, 158, 11))); }
                Escribir(hdc, fPeque, tinta, carta.Nombre, x0 + S(48), y, Math.Max(S(20), derecha - S(6) - (x0 + S(48))), altoLinea - 1, DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                var nombre = carta.Nombre;
                zonas.Add(new Zona(r, () => Enfocar(nombre)));
                zonas.Add(new Zona(new RECT { Left = x0, Top = y, Right = x0 + S(26), Bottom = y + altoLinea - 1 }, () => Marcar(nombre)));
            }
        }
        if ((pips.Count > 0 || puntos.Count > 0) && GdipCreateFromHDC(hdc, out var lienzoGdi) == 0)
        {
            GdipSetSmoothingMode(lienzoGdi, 4);
            foreach (var p in pips) GdipFillEllipseI(lienzoGdi, PincelGdi(p.Argb), p.X, p.Y, S(13), S(13));
            foreach (var p in puntos) GdipFillEllipseI(lienzoGdi, PincelGdi(p.Argb), p.X, p.Y, S(7), S(7));
            GdipDeleteGraphics(lienzoGdi);
        }
        foreach (var p in pips)
            if (p.Texto.Length > 0) Escribir(hdc, fMini, TINTA, p.Texto, p.X, p.Y, S(13), S(13), DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        // Si no cabe entera: una barra fina a la derecha dice por dónde se va (la rueda la mueve).
        if (masLarga > visibles)
        {
            int alto = visibles * altoLinea, xb = bx + bw + S(7);
            Caja(hdc, xb, yLista, S(3), alto, CAMPO);
            Caja(hdc, xb, yLista + alto * desdeLinea / masLarga, S(3), Math.Max(S(16), alto * visibles / masLarga), Rgb(100, 116, 139));
        }

        // ── comprar en papel, el mazo o las elegidas: las tres tiendas con su logotipo ──
        var n = elegidas.Count;
        var titulo = n > 0 ? Textos.T("mazo_comprar_elegidas", n) : Textos.T("mazo_comprar");
        var detalle = compra.Cartas == 0 ? Textos.T("mazo_nada_que_comprar")
            : Textos.T("casa_n_cartas", compra.Cartas) + (compra.Usd >= 1 ? " \u00B7 \u2248 $" + compra.Usd.ToString("0") : "") + (compra.SoloArena > 0 ? " \u00B7 " + Textos.T("casa_comprar_digitales", compra.SoloArena) : "");
        var anchoTitulo = Math.Max(AnchoDe(hdc, fTitulo, titulo), AnchoDe(hdc, fPeque, detalle)) + S(16);
        var conNombre = bw - anchoTitulo >= 3 * S(136) + 2 * S(8);
        var anchoTienda = conNombre ? Math.Min(S(168), (bw - anchoTitulo - 2 * S(8)) / 3) : S(48);
        var xTienda = bx + bw - 3 * anchoTienda - 2 * S(8);
        // El rótulo también se pulsa (el usuario lo pulsó el 2027-01-01 y «no hacía nada»): abre la primera tienda.
        var zonaTitulo = new RECT { Left = bx, Top = yCompra - S(2), Right = Math.Min(xTienda - S(8), bx + anchoTitulo + S(14)), Bottom = yCompra + S(38) };
        var tituloVivo = compra.Cartas > 0 && zonas.Count == bajoRaton;
        Escribir(hdc, fTitulo, tituloVivo ? AMBAR : TEXTO, titulo + (compra.Cartas > 0 ? "  \u203A" : ""), bx, yCompra - S(1), xTienda - bx - S(8), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
        Escribir(hdc, fPeque, TENUE, detalle, bx, yCompra + S(19), xTienda - bx - S(8), S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
        if (compra.Cartas > 0) zonas.Add(new Zona(zonaTitulo, () => Comprar("tcg", "TCGplayer")));
        string[] tiendas = ["tcg", "ck", "mp"], nombresTienda = ["TCGplayer", "Card Kingdom", "Mana Pool"];
        for (var k = 0; k < 3; k++)
        {
            var (tienda, nombreTienda) = (tiendas[k], nombresTienda[k]);
            var xt = xTienda + k * (anchoTienda + S(8));
            var r = new RECT { Left = xt, Top = yCompra, Right = xt + anchoTienda, Bottom = yCompra + S(38) };
            var vivo = compra.Cartas > 0 && zonas.Count == bajoRaton;
            FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
            // El logotipo, sobre una ficha blanca: así se reconocen los tres igual de bien.
            int lado = S(28), xl = conNombre ? xt + S(8) : xt + (anchoTienda - lado) / 2, yl = yCompra + S(5);
            Caja(hdc, xl, yl, lado, lado, Rgb(255, 255, 255));
            PintarImagen(hdc, Program.CasaLogo(tienda), xl + S(3), yl + S(3), lado - S(6), lado - S(6), cubrir: false);
            if (conNombre) Escribir(hdc, fBoton, compra.Cartas > 0 ? TEXTO : Rgb(100, 116, 139), nombreTienda, xl + lado + S(8), yCompra, anchoTienda - lado - S(20), S(38), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            if (vivo) Caja(hdc, xt, yCompra + S(35), anchoTienda, S(3), AMBAR);
            if (compra.Cartas > 0) zonas.Add(new Zona(r, () => Comprar(tienda, nombreTienda)));
        }

        // ── a la izquierda, bajo el entrenador: la carta que se mira (sin mirar ninguna, la cara del mazo), GRANDE, y dónde comprarla ──
        // El usuario, 2027-01-01: «la carta podría ser más grande», «en lugar de ir a Scryfall, a la tienda con nuestra campaña».
        var anchoPanel = AnchoPanel(W);
        var mirada = foco ?? m.Comandante ?? (mazoElegido >= 0 && mazoElegido < mazos.Count ? mazos[mazoElegido].Cara : null);
        if (mirada is { Length: > 0 })
        {
            PedirImagenes([mirada], entera: true);
            // Debajo de la carta: el rótulo con su precio, las tres tiendas y «Ver el combo». Ese sitio se guarda siempre, para que la carta no salte.
            int anchoUtil = anchoPanel - S(28), yCarta = S(16) + AltoDelEntrenadorConMazo(W, H) + S(12), bajo = S(BAJO_CARTA);
            int ph = Math.Min(anchoUtil * 680 / 488, H - yCarta - bajo), pw = ph * 488 / 680, px = (anchoPanel - pw) / 2;
            if (ph >= S(140))
            {
                var cual = mirada;
                var zonaCarta = new RECT { Left = px, Top = yCarta, Right = px + pw, Bottom = yCarta + ph };
                if (!(fotos.TryGetValue(mirada, out var foto) && PintarImagen(hdc, foto, px, yCarta, pw, ph, cubrir: false)))
                {
                    // Mientras llega la foto, su hueco con el nombre.
                    Caja(hdc, px, yCarta, pw, ph, CAMPO);
                    Escribir(hdc, fPeque, TENUE, mirada, px + S(12), yCarta + S(12), pw - S(24), S(60));
                }
                // La carta también se pulsa: a la primera tienda.
                zonas.Add(new Zona(zonaCarta, () => ComprarCarta("tcg", "TCGplayer", cual)));
                var yb = yCarta + ph + S(8);
                var precio = fichasMazo.TryGetValue(mirada, out var ficha) && ficha.Usd is { } usd ? "$" + usd.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "";
                Escribir(hdc, fPeque, TENUE, Textos.T("mazo_comprar_carta"), S(14), yb, anchoUtil - S(64), S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
                if (precio.Length > 0) Escribir(hdc, fPeque, TEXTO, precio, S(14), yb, anchoUtil, S(18), DT_SINGLELINE | DT_RIGHT);
                yb += S(22);
                var anchoLogo = (anchoUtil - 2 * S(6)) / 3;
                for (var k = 0; k < 3; k++)
                {
                    var (tienda, nombreTienda) = (tiendas[k], nombresTienda[k]);
                    var xt = S(14) + k * (anchoLogo + S(6));
                    var r = new RECT { Left = xt, Top = yb, Right = xt + anchoLogo, Bottom = yb + S(36) };
                    var vivo = zonas.Count == bajoRaton;
                    FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
                    int lado = S(26), xl = xt + (anchoLogo - lado) / 2;
                    Caja(hdc, xl, yb + S(5), lado, lado, Rgb(255, 255, 255));
                    PintarImagen(hdc, Program.CasaLogo(tienda), xl + S(3), yb + S(8), lado - S(6), lado - S(6), cubrir: false);
                    if (vivo) Caja(hdc, xt, yb + S(33), anchoLogo, S(3), AMBAR);
                    zonas.Add(new Zona(r, () => ComprarCarta(tienda, nombreTienda, cual)));
                }
                yb += S(42);
                if (foco is not null && paginaDeCombo.Length > 0)
                {
                    var combo = paginaDeCombo;
                    Boton(hdc, Textos.T("mazo_ver_combo"), S(14), yb, anchoUtil, S(30), false, () => AbrirEnNavegador(combo));
                }
            }
        }

        // ── abajo: copiar y mejorar ──
        var botones = new List<(string Rotulo, bool Principal, Action Pulsar)> { (Textos.T("as_atras"), false, AMazos) };
        // Con cartas elegidas, «Copiar las N elegidas» además de «Copiar para Arena», que está siempre (el usuario, 2027-01-01);
        // las elegidas se sueltan con el aspa de arriba, y borrar el mazo espera a que no haya ninguna.
        if (m.Propio && n == 0) botones.Add((Textos.T("mazo_borrar"), false, BorrarMazo));
        if (n > 0) botones.Add((Textos.T("mazo_copiar_elegidas", n), false, () => CopiarMazo(soloElegidas: true)));
        botones.Add((Textos.T("mazo_copiar"), false, () => CopiarMazo(soloElegidas: false)));
        // Un solo «Mejorarlo» (el usuario, 2027-01-01: con el de la web al lado «es un poco duplicado»). La web se ofrece dentro.
        botones.Add((Textos.T("mazo_mejorar"), true, ACreador));
        FilaDeBotones(hdc, W, yBotones, altoBoton, botones.ToArray());
    }

    // ── un mazo nuevo: pegar una lista o contar una idea ──────────────────

    private static IntPtr campoNombreMazo, campoLista, campoIdea;
    private static string ideaSuelta = "", listaSuelta = "", nombreSuelto = "";
    private static Paso vuelveA = Paso.Inicio;
    private static readonly Dictionary<IntPtr, (int X, int Y, int W, int H)> colocados = new();

    /// <summary>Lleva una casilla de texto a su sitio (sólo si ha cambiado: la ventana se puede estirar).</summary>
    private static void Colocar(IntPtr campo, int x, int y, int w, int h)
    {
        if (campo == IntPtr.Zero) return;
        if (colocados.TryGetValue(campo, out var ya) && ya == (x, y, w, h)) return;
        colocados[campo] = (x, y, w, h);
        SetWindowPos(campo, IntPtr.Zero, x, y, Math.Max(10, w), Math.Max(10, h), 0x0014);
    }

    private static void ANuevo(Paso desde)
    {
        vuelveA = desde;
        listaSuelta = "";
        eligiendoBase = false;
        IrA(Paso.Nuevo);
    }

    /// <summary>Desde cero: el creador sin mazo de partida, con la idea por escribir.</summary>
    private static void ADesdeCero()
    {
        abierto = null; mazoElegido = -1; ideaSuelta = ""; nombreSuelto = "";
        ACreador();
    }

    /// <summary>A partir de un mazo mío: a la lista de mazos, a elegir cuál; al pulsarlo se abre el creador con él.</summary>
    private static void AElegirBase()
    {
        eligiendoBase = true;
        AMazos();
    }

    private static void PonerCamposDeMazo()
    {
        var instancia = GetModuleHandle(null);
        campoNombreMazo = CreateWindowEx(0, "EDIT", "", WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL, 0, 0, 10, 10, ventana, (IntPtr)30, instancia, IntPtr.Zero);
        campoLista = CreateWindowEx(0, "EDIT", listaSuelta, WS_CHILD | WS_VISIBLE | WS_TABSTOP | WS_VSCROLL | ES_MULTILINE | ES_AUTOVSCROLL | ES_WANTRETURN, 0, 0, 10, 10, ventana, (IntPtr)31, instancia, IntPtr.Zero);
        foreach (var c in new[] { campoNombreMazo, campoLista })
        {
            SendMessage(c, WM_SETFONT, fTexto, (IntPtr)1);
            SendMessage(c, EM_SETMARGINS, (IntPtr)3, (IntPtr)(S(6) | (S(6) << 16)));
        }
        try { SetWindowTheme(campoLista, "DarkMode_Explorer", null); } catch { /* la barra de siempre */ }
        SetFocus(campoLista);
    }

    private static void PegarEnLista()
    {
        if (campoLista == IntPtr.Zero) return;
        SetFocus(campoLista);
        SendMessage(campoLista, EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
        SendMessage(campoLista, WM_PASTE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Guarda lo pegado como mazo propio y lo abre. Si no había ni una carta, era una idea: al creador con ella.</summary>
    private static void GuardarNuevo()
    {
        if (ocupado) return;
        var texto = TextoDe(campoLista);
        var nombre = TextoDe(campoNombreMazo);
        if (texto.Length < 3) { mensaje = Textos.T("nuevo_vacio"); Repintar(); return; }
        if (deTaller) { mensaje = Textos.T("nuevo_guardado", nombre.Length > 0 ? nombre : Textos.T("nuevo_sin_nombre"), 60); Repintar(); return; }
        ocupado = true;
        mensaje = Textos.T("nuevo_leyendo");
        Repintar();
        _ = Task.Run(async () =>
        {
            Program.MazoNuevo r;
            try { r = await Program.CasaNuevoMazo(nombre, texto, CancellationToken.None); }
            catch { r = new Program.MazoNuevo(-1, 0, [], false); }
            Publicar(() =>
            {
                ocupado = false;
                if (r.Indice >= 0)
                {
                    mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
                    AbrirMazo(r.Indice);
                    mensaje = Textos.T("nuevo_guardado", NombreDelMazo, r.Cartas) + (r.Desconocidas.Count > 0 ? " " + Textos.T("nuevo_desconocidas", string.Join(", ", r.Desconocidas.Take(6))) : "");
                }
                else if (r.EsIdea)
                {
                    // No era una lista: es una idea, y el mazo entero lo monta su IA.
                    ideaSuelta = texto.Replace("\r", " ").Replace("\n", " ").Trim();
                    listaSuelta = texto;
                    nombreSuelto = nombre;
                    abierto = null; mazoElegido = -1;
                    ACreador();
                }
                else mensaje = Textos.T("nuevo_nada");
            });
        });
    }

    /// <summary>
    /// «MAZO NUEVO»: TRES MANERAS DE EMPEZAR, cada una con su ilustración (el
    /// usuario, 2027-01-01: «al darle a mazo nuevo esperaba que saliese el
    /// constructor de mazos, similar al de la web, para crear un mazo desde
    /// cero o poniendo un mazo de referencia para mejorarlo»). Antes salía
    /// derecho la casilla de pegar una lista.
    /// </summary>
    private static void PintarNuevo(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        var cara = (mazos.FirstOrDefault(m => !m.Propio) ?? mazos.FirstOrDefault())?.Cara;
        PedirImagenes([cara, ARTE_NUEVO, ARTE_MAZOS, ARTE_PEGAR], entera: false);
        var tarjetas = new (string Titulo, string Sub, string? Arte, Action Pulsar)[]
        {
            (Textos.T("nuevo_op_cero"), Textos.T("nuevo_op_cero_sub"), ARTE_NUEVO, ADesdeCero),
            (Textos.T("nuevo_op_mazo"), Textos.T("nuevo_op_mazo_sub"), cara is not null && artes.ContainsKey(cara) ? cara : ARTE_MAZOS, AElegirBase),
            (Textos.T("nuevo_op_pegar"), Textos.T("nuevo_op_pegar_sub"), ARTE_PEGAR, () => IrA(Paso.Pegar)),
        };
        int hueco = S(12), tw = (bw - hueco * 2) / 3, th = Math.Min(yBotones - S(16) - y0, S(360));
        for (var i = 0; i < tarjetas.Length; i++)
        {
            var t = tarjetas[i];
            int x = bx + i * (tw + hueco), y = y0;
            var r = new RECT { Left = x, Top = y, Right = x + tw, Bottom = y + th };
            var vivo = zonas.Count == bajoRaton;
            FillRect(hdc, ref r, pCampo);
            if (t.Arte is { } carta && artes.TryGetValue(carta, out var fichero)) PintarImagen(hdc, fichero, x, y, tw, th, cubrir: true);
            // Oscuro abajo, donde va el rótulo; con el ratón encima, la ilustración se ve más.
            Velo(hdc, x, y, tw, th, Argb(9, 13, 24, vivo ? 0 : 50), Argb(9, 13, 24, 245));
            if (vivo) Marco(hdc, x, y, tw, th, S(3), AMBAR);
            Escribir(hdc, fTitulo, Rgb(255, 255, 255), t.Titulo, x + S(14), y + th - S(76), tw - S(28), S(24), DT_SINGLELINE | DT_END_ELLIPSIS);
            Escribir(hdc, fPeque, Rgb(203, 213, 225), t.Sub, x + S(14), y + th - S(50), tw - S(28), S(40), DT_WORDBREAK | DT_END_ELLIPSIS | DT_EDITCONTROL);
            zonas.Add(new Zona(r, t.Pulsar));
        }
        FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), false, () => { if (vuelveA == Paso.Mazos) AMazos(); else AInicio(); }));
    }

    /// <summary>Pegar una lista (la que exporta Arena, o una carta por línea), con su nombre.</summary>
    private static void PintarPegar(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        Escribir(hdc, fPeque, TENUE, Textos.T("nuevo_nombre"), bx, y0, S(110), S(36), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        Caja(hdc, bx + S(114), y0, bw - S(114), S(36), CAMPO);
        Colocar(campoNombreMazo, bx + S(122), y0 + S(6), bw - S(130), S(24));
        int yl = y0 + S(46), alto = yBotones - S(14) - yl;
        Caja(hdc, bx, yl, bw, alto, CAMPO);
        Colocar(campoLista, bx + S(8), yl + S(8), bw - S(12), alto - S(16));
        if (ocupado) Escribir(hdc, fTitulo, AMBAR, new string('\u2022', 1 + latido / 6 % 3), bx, yBotones, S(80), altoBoton, DT_VCENTER | DT_SINGLELINE);
        FilaDeBotones(hdc, W, yBotones, altoBoton,
            (Textos.T("as_atras"), false, () => IrA(Paso.Nuevo)),
            (Textos.T("nuevo_pegar"), false, PegarEnLista),
            (Textos.T("as_seguir"), true, GuardarNuevo));
    }

    // ── el creador, con la IA de cada uno ─────────────────────────────────

    private static string creadorFormato = "brawl", progreso = "";
    private static bool creadorComodines = true;
    private static CancellationTokenSource? cancelarCreador;
    private static Program.Propuesta? propuesta;
    private static bool[] aceptados = [];
    private static int[]? comodinesVistos;
    /// <summary>Cuántos se dejan gastar de cada tipo (comunes, infrecuentes, raros, míticos). De salida, todos los que hay. Null: no se sabe cuántos hay.</summary>
    private static int[]? comodinesTope;

    /// <summary>A las opciones del creador: con el mazo abierto, para mejorarlo; sin mazo, con la idea escrita.</summary>
    private static void ACreador()
    {
        creadorDesde = Paso.Nuevo;
        if (abierto is { } m) { creadorFormato = Program.FormatoPorId(m.Formato) is not null ? m.Formato : m.Total >= 90 ? "brawl" : "historic"; ideaSuelta = deTaller ? "" : Program.CasaIdeaDe(mazoElegido) ?? ""; }
        else
        {
            var baja = ideaSuelta.ToLowerInvariant();
            creadorFormato = baja.Contains("standard brawl") ? "standardbrawl" : baja.Contains("brawl") || baja.Contains("commander") || baja.Contains("comandante") ? "brawl"
                : Program.FORMATOS_DE_MAZO.FirstOrDefault(f => baja.Contains(f.Nombre.ToLowerInvariant()))?.Id ?? "standard";
        }
        comodinesVistos = deTaller ? [115, 86, 5, 7] : Program.CasaComodines();
        comodinesTope = comodinesVistos?.ToArray();
        IrA(Paso.Creador);
    }

    private static void PonerCampoIdea()
    {
        // Sin mazo de partida la idea lo es todo: una casilla de varias líneas.
        var estilo = abierto is null ? WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_MULTILINE | ES_AUTOVSCROLL : WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL;
        campoIdea = CreateWindowEx(0, "EDIT", ideaSuelta, estilo, 0, 0, 10, 10, ventana, (IntPtr)32, GetModuleHandle(null), IntPtr.Zero);
        if (abierto is null) SetFocus(campoIdea);
        SendMessage(campoIdea, WM_SETFONT, fTexto, (IntPtr)1);
        SendMessage(campoIdea, EM_SETMARGINS, (IntPtr)3, (IntPtr)(S(6) | (S(6) << 16)));
    }

    private static void PedirPropuesta()
    {
        if (Ia.Actual is null && !deTaller) { IrA(Paso.Bienvenida); return; }
        var idea = TextoDe(campoIdea);
        ideaSuelta = idea;   // en blanco también vale: elige la IA (el usuario, 2027-01-01)
        var nombre = abierto is null ? nombreSuelto : "";   // el que se escribió al pegar la idea, si hubo; el nombre se pregunta al acabar
        cancelarCreador?.Cancel();
        var cts = cancelarCreador = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        progreso = Textos.T("creador_leyendo");
        lock (pensado) pensado.Clear();
        var (indice, formato, comodines, tope) = (abierto?.Indice ?? -1, creadorFormato, creadorComodines, comodinesTope?.ToArray());
        IrA(Paso.Pensando);
        if (deTaller) return;
        _ = Task.Run(async () =>
        {
            Program.Propuesta p;
            try { p = await Program.CasaProponer(indice, formato, idea, comodines, t => { progreso = t; Publicar(() => { }); }, cts.Token, AlRazonar, nombre, tope); }
            catch (OperationCanceledException) { p = new Program.Propuesta(false, Textos.T("ia_error_red"), [], -1, [], false); }
            catch (ErrorIa e) { p = new Program.Propuesta(false, Textos.T(Ia.TextoDeError(e)), [], -1, [], false); }
            catch (Exception e) { p = new Program.Propuesta(false, e.Message, [], -1, [], false); }
            Publicar(() =>
            {
                if (cancelarCreador != cts || cts.IsCancellationRequested && !p.Bien) return;
                var notas = (p.Descartadas.Count > 0 ? " " + Textos.T("creador_descartadas", string.Join(", ", p.Descartadas.Take(4))) + (p.Descartadas.Count > 4 ? "\u2026" : "") : "")
                    + (p.Bien && !p.ConColeccion ? " " + Textos.T("creador_sin_coleccion") : "");
                if (!p.Bien) { IrA(Paso.Creador); mensaje = p.Dicho; }
                else if (p.MazoNuevo >= 0)
                {
                    // Un mazo entero. Ya está guardado (si se cierra la ventana no se pierde); se pregunta el nombre y si lo quiere.
                    mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
                    ANombrar(p.MazoNuevo, nuevo: true, Paso.Creador, Corto(p.Dicho, 260) + notas);
                }
                else
                {
                    propuesta = p with { Dicho = Corto(p.Dicho, 240) + notas };
                    aceptados = Enumerable.Repeat(true, p.Cambios.Count).ToArray();
                    desdeCambio = 0;
                    cambioAmpliado = -1;
                    IrA(Paso.Propuesta);
                }
                SetForegroundWindow(ventana);
            });
        });
    }

    /// <summary>Con los cambios aceptados, un mazo nuevo (el de partida no se toca); se le pone nombre y se abre.</summary>
    private static void GuardarPropuesta()
    {
        if (propuesta is not { } p || abierto is null) return;
        var elegidos = p.Cambios.Where((_, i) => i < aceptados.Length && aceptados[i]).ToList();
        if (elegidos.Count == 0) { mensaje = Textos.T("creador_ninguno"); Repintar(); return; }
        if (deTaller) { ANombrar(mazoElegido, nuevo: true, Paso.Propuesta); return; }
        var nuevo = Program.CasaAplicarCambios(abierto.Indice, elegidos);
        if (nuevo < 0) { mensaje = Textos.T("casa_no_pude"); Repintar(); return; }
        mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
        ANombrar(nuevo, nuevo: true, Paso.Propuesta);
    }

    // ── el nombre de un mazo: al acabar de crearlo, o cuando se quiera ────
    //
    // El usuario (2027-01-01): «se debería poder cambiar el nombre de los
    // mazos... preguntar cuando acaba si se quiere guardar y el nombre que se
    // le quiere dar, con un nombre por defecto, que puede ser el nombre del
    // mazo sobre el que está construido». El mazo recién hecho ya está
    // guardado cuando se pregunta: costó unos minutos de IA, y así no se
    // pierde si se cierra la ventana. «No guardarlo» lo borra.

    /// <summary>A qué mazo se le pone nombre, si está recién creado, a dónde se vuelve sin guardarlo y lo que hay que decir al abrirlo.</summary>
    private static (int Indice, bool Nuevo, Paso Vuelta, string Dicho) nombrando = (-1, false, Paso.Mazo, "");

    private static void ANombrar(int indice, bool nuevo, Paso vuelta, string dicho = "")
    {
        if (indice < 0 || indice >= mazos.Count) return;
        nombrando = (indice, nuevo, vuelta, dicho);
        IrA(Paso.Nombre);
    }

    private static void PonerCampoNombre()
    {
        var actual = nombrando.Indice >= 0 && nombrando.Indice < mazos.Count ? mazos[nombrando.Indice].Nombre : "";
        campoNombreMazo = CreateWindowEx(0, "EDIT", actual, WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL, 0, 0, 10, 10, ventana, (IntPtr)30, GetModuleHandle(null), IntPtr.Zero);
        SendMessage(campoNombreMazo, WM_SETFONT, fTexto, (IntPtr)1);
        SendMessage(campoNombreMazo, EM_SETMARGINS, (IntPtr)3, (IntPtr)(S(6) | (S(6) << 16)));
        SendMessage(campoNombreMazo, 0xC5 /* EM_LIMITTEXT */, (IntPtr)60, IntPtr.Zero);
        SetFocus(campoNombreMazo);
        // Seleccionado entero: se escribe encima, o Intro para dejar el propuesto.
        SendMessage(campoNombreMazo, EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));
    }

    private static string DichoDelNombre()
    {
        if (nombrando.Indice < 0 || nombrando.Indice >= mazos.Count) return "";
        var mazo = mazos[nombrando.Indice];
        return nombrando.Nuevo ? Textos.T("nombre_dice_nuevo", mazo.Cartas) : Textos.T("nombre_dice", mazo.Nombre);
    }

    private static void PintarNombre(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        Escribir(hdc, fPeque, TENUE, Textos.T("nuevo_nombre"), bx, y0, bw, S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
        Caja(hdc, bx, y0 + S(24), bw, S(40), CAMPO);
        Colocar(campoNombreMazo, bx + S(8), y0 + S(32), bw - S(16), S(24));
        FilaDeBotones(hdc, W, yBotones, altoBoton,
            (Textos.T(nombrando.Nuevo ? "nombre_no_guardar" : "as_atras"), false, DejarNombre),
            (Textos.T("nombre_guardar"), true, GuardarNombre));
    }

    private static void GuardarNombre()
    {
        var (indice, nuevo, _, dicho) = nombrando;
        var nombre = TextoDe(campoNombreMazo);
        if (deTaller) { IrA(Paso.Mazo); mensaje = Textos.T("creador_guardado", nombre); Repintar(); return; }
        var i = Program.CasaRenombrar(indice, nombre);
        if (i < 0) { mensaje = Textos.T("casa_no_pude"); Repintar(); return; }
        mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
        if (!nuevo && abierto is { } m)
        {
            // Sólo cambia cómo se llama: sigue abierto, con sus combos y sus precios.
            abierto = m with { Nombre = mazos[i].Nombre, Indice = i };
            mazoElegido = i;
            IrA(Paso.Mazo);
            return;
        }
        AbrirMazo(i);
        mensaje = dicho.Length > 0 ? dicho : Textos.T("creador_guardado", NombreDelMazo);
        Repintar();
    }

    /// <summary>Sin guardarlo: el recién hecho se borra y se vuelve a la idea o a los cambios, por si se quiere pedir otra cosa. En uno de antes, no cambia nada.</summary>
    private static void DejarNombre()
    {
        var (indice, nuevo, vuelta, _) = nombrando;
        if (nuevo && !deTaller)
        {
            Program.CasaBorrarMazo(indice);
            mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
            // Al quitar el de arriba, el mazo de partida vuelve a su sitio en la lista.
            if (abierto is { } partida)
            {
                var suSitio = Program.CasaIndiceDe(partida.Nombre);
                abierto = partida with { Indice = suSitio };
                mazoElegido = suSitio;
            }
        }
        IrA(vuelta);
    }

    private static void PropuestaDePrueba()
    {
        if (abierto is not { } m) return;
        var hechizos = m.Cartas.Where(c => c.Grupo is not ("tierras" or "comandante")).OrderByDescending(c => c.Cmc).Select(c => c.Nombre).ToList();
        string[] entran = ["Mindslaver", "Spore Frog", "Eternal Witness", "Ramunap Excavator", "Seal of Primordium"];
        string[] razones = ["Locks the game with your commander: the combo you are one card away from.", "Comes back every turn from the graveyard.",
            "Returns your best spell; more graveyard value.", "Replays lands from the graveyard: synergy with your self-mill.", "Cheap answer you can recast from the graveyard."];
        var cambios = hechizos.Take(5).Select((sale, i) => new Program.CambioDeMazo(sale, entran[i], razones[i], i == 0 ? 5 : i == 2 ? 4 : 3, i is 1 or 4)).ToList();
        propuesta = new Program.Propuesta(true, "Five swaps: first the combo you were missing, then more cards that work from the graveyard.", cambios, -1, [], true);
        aceptados = Enumerable.Repeat(true, cambios.Count).ToArray();
        if (aceptados.Length > 3) aceptados[3] = false;
        desdeCambio = 0;
        cambioAmpliado = Environment.GetEnvironmentVariable("MTGCORNER_AMPLIADA") == "1" ? 0 : -1;   // el taller: las dos cartas en grande
        IrA(Paso.Propuesta);
    }

    private static string DichoDelCreador()
    {
        if (Ia.Actual is null && !deTaller) return Textos.T("creador_sin_ia");
        if (abierto is not { } m) return Textos.T("creador_dice_idea");
        var formato = Program.FormatoPorId(creadorFormato);
        return m.Total < (formato?.Cartas ?? 60) * 0.6 ? Textos.T("creador_dice_completar", m.Nombre) : Textos.T("creador_dice", m.Nombre);
    }

    private static string DichoDeLaPropuesta()
    {
        if (propuesta is not { } p) return "";
        // Los comodines que piden los cambios aceptados, por rareza.
        var gasto = p.Cambios.Where((c, i) => i < aceptados.Length && aceptados[i] && !c.LaTengo).GroupBy(c => c.Rareza).OrderByDescending(g => g.Key)
            .Select(g => g.Count() + " " + Textos.T("rar_" + g.Key)).ToList();
        return p.Dicho + (gasto.Count > 0 ? " " + Textos.T("creador_gasto", string.Join(", ", gasto)) : "");
    }

    private static void PintarCreador(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        var y = y0;
        // El formato, todos a la vista (antes había que pulsar hasta que saliera el tuyo).
        y = FilaDeFormatos(hdc, bx, bw, y, creadorFormato, cual => { creadorFormato = cual; Repintar(); }) + S(12);
        // Los comodines: si puede proponer cartas que no se tienen.
        var rc = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + S(40) };
        var vivoC = zonas.Count == bajoRaton;
        FillRect(hdc, ref rc, vivoC ? pCampoVivo : pCampo);
        Caja(hdc, bx + S(12), y + S(11), S(18), S(18), creadorComodines ? AMBAR : FONDO);
        if (creadorComodines) Escribir(hdc, fTitulo, SOBRE_AMBAR, "\u2713", bx + S(12), y + S(9), S(18), S(20), DT_CENTER | DT_SINGLELINE);
        var rotulo = Textos.T(comodinesVistos is null ? "creador_comodines_no" : creadorComodines ? "creador_comodines_tope" : "creador_comodines");
        Escribir(hdc, fTexto, TEXTO, rotulo, bx + S(42), y, bw - S(50), S(40), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        zonas.Add(new Zona(rc, () => { creadorComodines = !creadorComodines; Repintar(); }));
        y += S(46);
        if (creadorComodines && comodinesVistos is { } hay && comodinesTope is { } tope) y = FilaDeTopes(hdc, bx, bw, y, hay, tope);
        y += S(6);
        // Lo que se le quiera decir además.
        // Sin mazo de partida la idea lo es todo: su casilla, más alta, y debajo unos ejemplos. El nombre se pregunta al acabar.
        var altoIdea = abierto is null ? Math.Clamp(yBotones - S(12) - (y + S(22)), S(40), S(84)) : S(36);
        Escribir(hdc, fPeque, TENUE, Textos.T(abierto is null ? "creador_idea_cero" : "creador_idea"), bx, y, bw, S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
        Caja(hdc, bx, y + S(22), bw, altoIdea, CAMPO);
        Colocar(campoIdea, bx + S(8), y + S(28), bw - S(16), altoIdea - S(12));
        if (abierto is null && y + S(22) + altoIdea + S(8) + S(40) < yBotones)
            Escribir(hdc, fPeque, Rgb(100, 116, 139), Textos.T("creador_ejemplos"), bx, y + S(22) + altoIdea + S(8), bw, S(40));
        var sinIa = Ia.Actual is null && !deTaller;
        var botones = new List<(string Rotulo, bool Principal, Action Pulsar)> { (Textos.T("as_atras"), false, () => { if (abierto is not null) IrA(Paso.Mazo); else IrA(creadorDesde); }) };
        // La web, en una línea: allí vale cualquier IA, sin conectarla aquí, y la página se abre con el mazo ya puesto (ConexionWeb.cs).
        if (abierto is not null && Program.CasaConstructor && y + S(22) + altoIdea + S(40) < yBotones)
        {
            var enWeb = new RECT { Left = bx, Top = yBotones - S(36), Right = bx + bw, Bottom = yBotones - S(8) };
            Escribir(hdc, fPeque, zonas.Count == bajoRaton ? AMBAR : TEXTO, Textos.T("creador_en_la_web"), enWeb.Left, enWeb.Top, bw, enWeb.Bottom - enWeb.Top, DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            zonas.Add(new Zona(enWeb, Mejorar));
        }
        botones.Add((Textos.T(sinIa ? "creador_conectar" : "creador_pedir"), true, () => { if (sinIa) IrA(Paso.Bienvenida); else PedirPropuesta(); }));
        FilaDeBotones(hdc, W, yBotones, altoBoton, botones.ToArray());
    }

    /// <summary>
    /// CUÁNTOS COMODINES DEJA GASTAR, DE CADA TIPO (el usuario, 2027-01-01:
    /// «para que use menos de alguno y no gastar todos»): cuatro casillas con su
    /// menos y su más, del más valioso al que menos. En el número, de todos a
    /// ninguno y al revés. Nunca más de los que hay.
    /// </summary>
    private static int FilaDeTopes(IntPtr hdc, int bx, int bw, int y, int[] hay, int[] tope)
    {
        int alto = S(44), hueco = S(6), ancho = (bw - hueco * 3) / 4, lado = S(30);
        for (var i = 3; i >= 0; i--)
        {
            var tipo = i;
            var x = bx + (3 - i) * (ancho + hueco);
            Caja(hdc, x, y, ancho, alto, CAMPO);
            void Parte(string dice, int px, int pw, bool puede, Action pulsar)
            {
                var r = new RECT { Left = px, Top = y, Right = px + pw, Bottom = y + alto };
                if (zonas.Count == bajoRaton) FillRect(hdc, ref r, pCampoVivo);
                if (dice.Length > 0) Escribir(hdc, fTitulo, puede ? AMBAR : Rgb(100, 116, 139), dice, px, y, pw, alto, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                zonas.Add(new Zona(r, () => { pulsar(); Repintar(); }));
            }
            Parte("\u2212", x, lado, tope[tipo] > 0, () => tope[tipo] = Math.Max(0, tope[tipo] - 1));
            Parte("", x + lado, ancho - lado * 2, true, () => tope[tipo] = tope[tipo] > 0 ? 0 : hay[tipo]);
            Parte("+", x + ancho - lado, lado, tope[tipo] < hay[tipo], () => tope[tipo] = Math.Min(hay[tipo], tope[tipo] + 1));
            Escribir(hdc, fTitulo, TEXTO, tope[tipo].ToString(), x + lado, y + S(3), ancho - lado * 2, S(22), DT_CENTER | DT_SINGLELINE);
            Escribir(hdc, fPeque, TENUE, Textos.T("rar_" + (tipo + 2)), x + lado, y + S(23), ancho - lado * 2, S(18), DT_CENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        }
        return y + alto;
    }

    /// <summary>Lo que la IA va pensando mientras prepara la propuesta, según llega (ver Ia.Preguntar, alRazonar).</summary>
    private static readonly System.Text.StringBuilder pensado = new();

    private static void AlRazonar(string trozo)
    {
        lock (pensado)
        {
            pensado.Append(trozo);
            if (pensado.Length > 9000) pensado.Remove(0, pensado.Length - 6000);
        }
    }

    /// <summary>El taller: unas líneas de mentira, para ver cómo queda.</summary>
    private static void PensadoDePrueba()
    {
        lock (pensado)
        {
            pensado.Clear();
            pensado.Append("**Reading the deck**\n\nMuldrotha wants permanents that go to the graveyard and come back. The list already mills itself, so the first swaps should close the combo it is one card away from.\n\n"
                + "**Picking the swaps**\n\nMindslaver with Muldrotha locks the opponent out of the game. It costs a mythic wildcard and the player has five. Spore Frog and Eternal Witness are cheap and come back every turn. "
                + "I will take out the two most expensive spells that do nothing from the graveyard.");
        }
    }

    /// <summary>
    /// MIENTRAS LA IA PIENSA, SE VE LO QUE VA PENSANDO (el usuario, 2027-01-01:
    /// «dice "tu IA está pensando"; podría salir lo que va pensando, como
    /// hacemos con el creador de mazos de la web»). Se enseña el final, que es
    /// lo último que ha pensado; un modelo que no lo cuenta deja sólo los puntos.
    /// </summary>
    private static void PintarPensando(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        string texto;
        lock (pensado) texto = pensado.ToString();
        texto = System.Text.RegularExpressions.Regex.Replace(texto.Replace("**", ""), @"\n{3,}", "\n\n").Trim();
        int yCaja = y0 + S(38), altoCaja = yBotones - S(14) - yCaja;
        if (texto.Length > 0 && altoCaja > S(70))
        {
            Escribir(hdc, fNombre, TENUE, Textos.T("creador_piensa_titulo").ToUpperInvariant(), bx, yCaja, bw, S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
            Caja(hdc, bx, yCaja + S(22), bw, altoCaja - S(22), CAMPO);
            Caja(hdc, bx, yCaja + S(22), S(3), altoCaja - S(22), Rgb(71, 85, 105));
            int ancho = bw - S(32), alto = altoCaja - S(22) - S(24);
            // Sólo el final que cabe: lo último que ha pensado.
            var cola = texto.Length > 2400 ? texto[^2400..] : texto;
            while (cola.Length > 200 && AltoDe(hdc, fPeque, cola, ancho) > alto)
            {
                var corte = cola.IndexOf(' ', cola.Length / 6);
                if (corte < 0) break;
                cola = cola[(corte + 1)..];
            }
            if (cola.Length < texto.Length) cola = "\u2026 " + cola.TrimStart();
            Escribir(hdc, fPeque, Rgb(203, 213, 225), cola, bx + S(16), yCaja + S(34), ancho, alto);
        }
        Escribir(hdc, fTitulo, AMBAR, new string('\u2022', 1 + latido / 6 % 3), bx, y0, bw, S(30), DT_SINGLELINE);
        FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("creador_cancelar"), false, () => { cancelarCreador?.Cancel(); cancelarCreador = null; IrA(Paso.Creador); }));
    }

    private static void PintarPropuesta(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        if (propuesta is not { } p) { FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), false, () => IrA(Paso.Mazo))); return; }
        if (cambioAmpliado >= 0 && cambioAmpliado < p.Cambios.Count) { PintarCambioAmpliado(hdc, bx, bw, y0, yBotones, altoBoton, W, p.Cambios[cambioAmpliado]); return; }
        // LAS DOS CARTAS DE CADA CAMBIO, EN PEQUEÑO (el usuario, 2027-01-01: «para ver cuál es la que quitas y la que pones...
        // que el clic se haga en las miniaturas, y que se pueda seguir desactivando por separado»): la fila acepta o descarta
        // el cambio y las miniaturas, encima, enseñan las cartas en grande. En una ventana muy baja, sólo la fila.
        int altoMini = S(112), anchoMini = altoMini * 488 / 680, altoFila = S(54) + altoMini + S(10);
        var conMinis = yBotones - S(10) - y0 >= altoFila;
        if (conMinis) PedirImagenes(p.Cambios.SelectMany(x => new string?[] { x.Sale, x.Entra }), entera: true); else altoFila = S(54);
        var caben = Math.Max(1, (yBotones - S(10) - y0) / altoFila);
        desdeCambio = Math.Clamp(desdeCambio, 0, Math.Max(0, p.Cambios.Count - caben));
        var mitad = (bw - S(56)) / 2;
        for (var i = desdeCambio; i < Math.Min(p.Cambios.Count, desdeCambio + caben); i++)
        {
            var c = p.Cambios[i];
            var y = y0 + (i - desdeCambio) * altoFila;
            var r = new RECT { Left = bx, Top = y, Right = bx + bw, Bottom = y + altoFila - S(4) };
            var vivo = zonas.Count == bajoRaton;
            var si = i < aceptados.Length && aceptados[i];
            FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
            Caja(hdc, bx, y, S(4), altoFila - S(4), si ? VERDE : Rgb(71, 85, 105));
            Caja(hdc, bx + S(16), y + S(16), S(18), S(18), si ? AMBAR : FONDO);
            if (si) Escribir(hdc, fTitulo, SOBRE_AMBAR, "\u2713", bx + S(16), y + S(14), S(18), S(20), DT_CENTER | DT_SINGLELINE);
            // Arriba, la que sale y la que entra; debajo, por qué.
            var comodin = c.LaTengo ? "" : Textos.T("creador_comodin", Textos.T("rar_" + c.Rareza));
            var anchoComodin = comodin.Length > 0 ? AnchoDe(hdc, fNombre, comodin.ToUpperInvariant()) + S(22) : 0;
            Escribir(hdc, fBoton, si ? Rgb(252, 165, 165) : Rgb(100, 116, 139), "\u2212 " + c.Sale, bx + S(46), y + S(4), mitad - S(8), S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
            Escribir(hdc, fBoton, si ? VERDE : Rgb(100, 116, 139), "+ " + c.Entra, bx + S(46) + mitad, y + S(4), mitad - anchoComodin, S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
            if (comodin.Length > 0) Escribir(hdc, fNombre, AMBAR, comodin.ToUpperInvariant(), bx + bw - anchoComodin - S(12), y + S(6), anchoComodin, S(18), DT_SINGLELINE | DT_RIGHT);
            Escribir(hdc, fPeque, si ? TENUE : Rgb(71, 85, 105), c.PorQue, bx + S(46), y + S(27), bw - S(56), S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
            var cual = i;
            zonas.Add(new Zona(r, () => { if (cual < aceptados.Length) aceptados[cual] = !aceptados[cual]; mensaje = ""; Repintar(); }));
            if (!conMinis) continue;
            // Detrás de la fila en la lista de zonas: donde coinciden, manda la miniatura.
            Miniatura(c.Sale, bx + S(46));
            Escribir(hdc, fTitulo, si ? AMBAR : Rgb(100, 116, 139), "\u2192", bx + S(46) + anchoMini, y + S(50), mitad - anchoMini, altoMini, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            Miniatura(c.Entra, bx + S(46) + mitad);

            void Miniatura(string carta, int x)
            {
                var ym = y + S(50);
                if (zonas.Count == bajoRaton) Caja(hdc, x - S(3), ym - S(3), anchoMini + S(6), altoMini + S(6), AMBAR);
                PintarCarta(hdc, carta, x, ym, anchoMini, altoMini);
                zonas.Add(new Zona(new RECT { Left = x, Top = ym, Right = x + anchoMini, Bottom = ym + altoMini }, () => { cambioAmpliado = cual; mensaje = ""; Repintar(); }));
            }
        }
        if (p.Cambios.Count > caben)
            Escribir(hdc, fPeque, TENUE, $"{Math.Min(p.Cambios.Count, desdeCambio + caben)} / {p.Cambios.Count}", bx, yBotones, S(120), altoBoton, DT_VCENTER | DT_SINGLELINE);
        FilaDeBotones(hdc, W, yBotones, altoBoton,
            (Textos.T("as_atras"), false, () => IrA(Paso.Mazo)),
            (Textos.T("creador_guardar", aceptados.Count(a => a)), true, GuardarPropuesta));
    }

    /// <summary>La foto de una carta o, mientras llega, su hueco con el nombre.</summary>
    private static void PintarCarta(IntPtr hdc, string carta, int x, int y, int w, int h)
    {
        if (fotos.TryGetValue(carta, out var foto) && PintarImagen(hdc, foto, x, y, w, h, cubrir: false)) return;
        Caja(hdc, x, y, w, h, FONDO);
        Escribir(hdc, fPeque, TENUE, carta, x + S(6), y + S(6), w - S(12), h - S(12));
    }

    /// <summary>Un cambio en grande: la que sale a la izquierda y la que entra a la derecha. Con un clic en cualquier parte, Esc o «Atrás», se vuelve a la lista.</summary>
    private static void PintarCambioAmpliado(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W, Program.CambioDeMazo c)
    {
        static void Cerrar() { cambioAmpliado = -1; Repintar(); }
        PedirImagenes([c.Sale, c.Entra], entera: true);
        int hueco = S(24), columna = (bw - hueco) / 2, yCarta = y0 + S(30);
        var h = Math.Min(yBotones - S(14) - yCarta, columna * 680 / 488);
        var w = h * 488 / 680;
        for (var i = 0; i < 2; i++)
        {
            var x = bx + i * (columna + hueco) + (columna - w) / 2;
            Escribir(hdc, fTitulo, i == 0 ? Rgb(252, 165, 165) : VERDE, (i == 0 ? "\u2212 " + c.Sale : "+ " + c.Entra), bx + i * (columna + hueco), y0, columna, S(24), DT_CENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            PintarCarta(hdc, i == 0 ? c.Sale : c.Entra, x, yCarta, w, h);
        }
        Escribir(hdc, fTitulo, AMBAR, "\u2192", bx + columna - S(6), yCarta, hueco + S(12), h, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        zonas.Add(new Zona(new RECT { Left = bx, Top = y0, Right = bx + bw, Bottom = yBotones - S(6) }, Cerrar));
        FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), true, Cerrar));
    }

    // ── el recado de la columna: abrir un mazo ────────────────────────────

    /// <summary>La columna del juego pidió abrir un mazo (su fila «Mejorar» o una carta de la biblioteca): se abre aquí.</summary>
    private static void AbrirPedido()
    {
        if (!enCasa || Program.CasaMazoPedido() is not { } pedido) return;
        mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
        var indice = Program.CasaIndiceDe(pedido.Mazo);
        if (indice < 0) { AMazos(); return; }
        AbrirMazo(indice, pedido.Carta);
    }

    /// <summary>El tamaño de la ventana del programa (más grande que el asistente de la primera vez), sin salirse de la pantalla.</summary>
    private static (int W, int H) TamanoDeCasa()
    {
        int w = S(ANCHO_CASA), h = S(ALTO_CASA);
        // Para el taller: MTGCORNER_TAMANO=1536x864 prueba otro tamaño (el de una ventana maximizada, por ejemplo).
        if (deTaller && Environment.GetEnvironmentVariable("MTGCORNER_TAMANO")?.Split('x') is { Length: 2 } t && int.TryParse(t[0], out var tw) && int.TryParse(t[1], out var th)) return (S(tw), S(th));
        int maxW = GetSystemMetrics(16), maxH = GetSystemMetrics(17);
        if (maxW > 0) w = Math.Min(w, maxW - S(24));
        if (maxH > 0) h = Math.Min(h, maxH - S(24));
        return (Math.Max(w, S(ANCHO)), Math.Max(h, S(ALTO)));
    }

    /// <summary>Al acabar la primera vez, la ventana crece a su tamaño de siempre (si no se ha maximizado ya).</summary>
    private static void CrecerACasa()
    {
        if (capturaEn is not null || ventana == IntPtr.Zero || IsZoomed(ventana)) return;
        GetClientRect(ventana, out var dentro);
        var (w, h) = TamanoDeCasa();
        if (dentro.Right >= w - 4 && dentro.Bottom >= h - 4) return;
        GetWindowRect(ventana, out var fuera);
        int ancho = fuera.Right - fuera.Left - dentro.Right + w, alto = fuera.Bottom - fuera.Top - dentro.Bottom + h;
        SetWindowPos(ventana, IntPtr.Zero, Math.Max(0, (GetSystemMetrics(0) - ancho) / 2), Math.Max(0, (GetSystemMetrics(1) - alto) / 2), ancho, alto, 0x0014);
    }
}
