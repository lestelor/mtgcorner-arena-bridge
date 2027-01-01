namespace MtgCornerArenaBridge;

/// <summary>
/// DOS PANTALLAS DE LA VENTANA DEL PROGRAMA: EL HISTORIAL Y LOS MAZOS RECOMENDADOS.
///
/// Pedidas por el usuario el 2027-01-01, al quitar del inicio las tarjetas de
/// «Mi IA» (ahora en Opciones) y del entrenador (ahora se cambia pulsándolo):
///
///   · HISTORIAL: «cuántas victorias y derrotas con cada mazo y las insignias
///     que se van ganando si se juega a competitivo… muy sencillo, visualmente
///     atractivo». Cuatro tarjetas arriba (total con su anillo, hoy, racha y
///     rango con sus seis insignias), los mazos a la izquierda con su barra y
///     las últimas partidas a la derecha. Pulsar un mazo deja la pantalla sólo
///     con lo suyo. Los datos son de Historial.cs: de este ordenador.
///
///   · MAZOS RECOMENDADOS: «por tipo de juego… usando los de Moxfield y los
///     que más ganan». Se elige el formato y salen los que más ganan (de
///     mtgcorner.com, con su lista: se guardan y se abren aquí), los tuyos que
///     mejor te van (del historial), los populares de Moxfield (sólo enlaces:
///     se abren en su web, ver Program.CasaRecomendados) y seis estilos que tu
///     IA monta a tu medida con el creador. Lo que la web no sirva no sale: los
///     estilos están siempre.
/// </summary>
internal static partial class Asistente
{
    // ── piezas de dibujo ──────────────────────────────────────────────────

    private static IntPtr fGrande;
    /// <summary>La letra de las cifras grandes de las tarjetas.</summary>
    private static IntPtr Grande() => fGrande != IntPtr.Zero ? fGrande : fGrande = CreateFont(-S(26), 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

    /// <summary>Un tramo de anillo: desde un ángulo (en grados, 0 a la derecha, hacia abajo) y lo que barre.</summary>
    private static void Arco(IntPtr g, uint argb, int cx, int cy, int radio, int grosor, float desde, float barrido)
    {
        if (barrido <= 0.5f) return;
        if (barrido > 359.9f) barrido = 359.9f;
        var dentro = radio - grosor;
        GdipCreatePath(0, out var camino);
        GdipAddPathArcI(camino, cx - radio, cy - radio, radio * 2, radio * 2, desde, barrido);
        GdipAddPathArcI(camino, cx - dentro, cy - dentro, dentro * 2, dentro * 2, desde + barrido, -barrido);
        GdipClosePathFigure(camino);
        GdipCreateSolidFill(argb, out var pincel);
        GdipFillPath(g, pincel, camino);
        GdipDeleteBrush(pincel);
        GdipDeletePath(camino);
    }

    private static void Poligono(IntPtr g, uint argb, params (int X, int Y)[] p)
    {
        GdipCreatePath(0, out var camino);
        for (var i = 0; i + 1 < p.Length; i++) GdipAddPathLineI(camino, p[i].X, p[i].Y, p[i + 1].X, p[i + 1].Y);
        GdipClosePathFigure(camino);
        GdipCreateSolidFill(argb, out var pincel);
        GdipFillPath(g, pincel, camino);
        GdipDeleteBrush(pincel);
        GdipDeletePath(camino);
    }

    /// <summary>Una insignia de rango: un escudo con su gema. Apagada si aún no se ha ganado.</summary>
    private static void Insignia(IntPtr g, int x, int y, int lado, (int R, int G, int B) c, bool ganada)
    {
        (int, int) P(double fx, double fy) => (x + (int)Math.Round(lado * fx), y + (int)Math.Round(lado * fy));
        var borde = ganada ? Argb(c.R * 5 / 9, c.G * 5 / 9, c.B * 5 / 9) : Argb(40, 52, 82);
        var cuerpo = ganada ? Argb(c.R, c.G, c.B) : Argb(30, 41, 59);
        var gema = ganada ? Argb((c.R + 510) / 3, (c.G + 510) / 3, (c.B + 510) / 3) : Argb(51, 65, 85);
        Poligono(g, borde, P(.06, .04), P(.94, .04), P(.94, .56), P(.5, 1), P(.06, .56));
        Poligono(g, cuerpo, P(.18, .16), P(.82, .16), P(.82, .52), P(.5, .84), P(.18, .52));
        Poligono(g, gema, P(.5, .26), P(.67, .46), P(.5, .68), P(.33, .46));
    }

    // ── el historial ──────────────────────────────────────────────────────

    private static Historial.Todo historial = new([], null, null);
    /// <summary>El mazo elegido en el historial (sólo se ven sus partidas), o null: todos.</summary>
    private static string? mazoDelHistorial;
    /// <summary>Se llegó al historial desde un mazo abierto: «Atrás» vuelve a él.</summary>
    private static bool historialDesdeMazo;
    private static int desdePartida;

    private static readonly string[] CLASES = ["Bronze", "Silver", "Gold", "Platinum", "Diamond", "Mythic"];
    private static readonly (int R, int G, int B)[] COLOR_DE_CLASE = [(190, 120, 60), (176, 190, 205), (234, 179, 8), (45, 212, 191), (96, 165, 250), (249, 115, 22)];
    private static readonly uint ROJO = Rgb(248, 113, 113);

    /// <summary>Lo guardado, ya; y en segundo plano, lo que Arena haya escrito desde entonces.</summary>
    private static void CargarHistorial()
    {
        var guardado = Historial.Leer();
        if (deTaller)
        {
            // El taller sólo lee: con un historial vacío, uno de mentira para ver la pantalla.
            historial = guardado.Partidas.Count > 0 ? guardado : HistorialDePrueba();
            return;
        }
        historial = guardado;
        _ = Task.Run(() =>
        {
            try
            {
                Historial.PonerseAlDia();
                var t = Historial.Leer();
                Publicar(() => historial = t);
            }
            catch { /* se queda con lo guardado */ }
        });
    }

    private static Historial.Todo HistorialDePrueba()
    {
        var ahora = DateTime.Now;
        var lista = new List<Historial.Partida>();
        string[] nombres = ["Muldrotha Graveyard Value", "Mono-White Auras", "Izzet Prowess"];
        string[] colas = ["Play_Brawl_Historic", "Ladder", "Ladder"];
        var azar = new Random(7);
        for (var i = 0; i < 46; i++)
        {
            var k = i % 5 < 3 ? 0 : i % 5 - 2;
            lista.Add(new Historial.Partida("prueba-" + i, ahora.AddHours(-(46 - i) * 5.3), nombres[k], colas[k], k == 0 ? "historicbrawl" : "standard",
                azar.Next(100) < (k == 0 ? 62 : k == 1 ? 45 : 55), k == 0 ? null : "Gold", k == 0 ? null : 3));
        }
        return new Historial.Todo(lista, "Gold", 3);
    }

    private static void AHistorial(string? mazo = null, bool desdeMazo = false)
    {
        mazoDelHistorial = mazo;
        historialDesdeMazo = desdeMazo;
        desdePartida = 0;
        CargarHistorial();
        IrA(Paso.Historial);
    }

    private static bool EsDelMazo(Historial.Partida p, string mazo) => string.Equals(p.Mazo ?? "", mazo, StringComparison.OrdinalIgnoreCase);

    private static (int Ganadas, int Perdidas) MarcadorDe(string mazo)
    {
        int g = 0, d = 0;
        foreach (var p in historial.Partidas)
            if (EsDelMazo(p, mazo)) { if (p.Gane) g++; else d++; }
        return (g, d);
    }

    /// <summary>El mazo guardado en el programa con ese nombre (el de Arena antes que una copia propia), o -1.</summary>
    private static int IndiceDeMazo(string nombre)
    {
        var propio = -1;
        for (var i = 0; i < mazos.Count; i++)
        {
            if (!string.Equals(mazos[i].Nombre, nombre, StringComparison.OrdinalIgnoreCase)) continue;
            if (!mazos[i].Propio) return i;
            if (propio < 0) propio = i;
        }
        return propio;
    }

    private static string Porcentaje(int ganadas, int perdidas) => ganadas + perdidas == 0 ? "" : (int)Math.Round(100.0 * ganadas / (ganadas + perdidas)) + " %";

    private static string DichoDelHistorial()
    {
        if (historial.Partidas.Count == 0) return Textos.T("hist_dice_vacio");
        if (mazoDelHistorial is { } m)
        {
            var (g, d) = MarcadorDe(m);
            return Textos.T("hist_dice_mazo", m.Length > 0 ? m : Textos.T("hist_sin_mazo"), g, d);
        }
        return Textos.T("hist_dice");
    }

    private static void PintarHistorial(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        var todas = historial.Partidas;
        var vistas = mazoDelHistorial is { } filtro ? todas.Where(p => EsDelMazo(p, filtro)).ToList() : todas;
        int ganadas = vistas.Count(p => p.Gane), perdidas = vistas.Count - ganadas;
        var deHoy = vistas.Where(p => p.Cuando.Date == DateTime.Today).ToList();
        var hoyGanadas = deHoy.Count(p => p.Gane);
        // La racha: cuántas seguidas, contando desde la última, con el mismo resultado.
        var racha = 0;
        var rachaGana = false;
        for (var i = vistas.Count - 1; i >= 0; i--)
        {
            if (racha == 0) rachaGana = vistas[i].Gane;
            else if (vistas[i].Gane != rachaGana) break;
            racha++;
        }
        // El rango: el último visto y, para las insignias, el más alto que conste.
        var claseActual = Array.IndexOf(CLASES, historial.Clase ?? "");
        var claseMasAlta = Math.Max(claseActual, todas.Count == 0 ? -1 : todas.Max(p => Array.IndexOf(CLASES, p.Clase ?? "")));

        // ── arriba: cuatro tarjetas ──
        int hueco = S(12), altoT = S(100), anchoT = (bw - hueco * 3) / 4;
        int X(int i) => bx + i * (anchoT + hueco);
        string[] titulos = [Textos.T("hist_t_partidas"), Textos.T("hist_t_hoy"), Textos.T("hist_t_racha"), Textos.T("hist_t_rango")];
        for (var i = 0; i < 4; i++) Caja(hdc, X(i), y0, anchoT, altoT, CAMPO);

        int radio = S(27), cx = X(0) + S(14) + radio, cy = y0 + S(34) + radio;
        var ladoInsignia = Math.Clamp((anchoT - S(28) - S(5) * 5) / 6, S(14), S(32));
        if (GdipCreateFromHDC(hdc, out var g) == 0)
        {
            GdipSetSmoothingMode(g, 4);
            // El anillo del total: lo ganado en verde sobre lo perdido.
            Arco(g, ganadas + perdidas > 0 ? Argb(127, 45, 55) : Argb(51, 65, 85), cx, cy, radio, S(7), 0, 360);
            if (ganadas > 0) Arco(g, Argb(110, 231, 160), cx, cy, radio, S(7), -90, 360f * ganadas / (ganadas + perdidas));
            // Las seis insignias: encendidas hasta la clase más alta alcanzada.
            for (var i = 0; i < CLASES.Length; i++)
                Insignia(g, X(3) + S(14) + i * (ladoInsignia + S(5)), y0 + S(34), ladoInsignia, COLOR_DE_CLASE[i], i <= claseMasAlta);
            GdipDeleteGraphics(g);
        }
        for (var i = 0; i < 4; i++)
            Escribir(hdc, fNombre, TENUE, titulos[i].ToUpperInvariant(), X(i) + S(14), y0 + S(10), anchoT - S(28), S(16), DT_SINGLELINE | DT_END_ELLIPSIS);
        // Total.
        Escribir(hdc, fNombre, TEXTO, Porcentaje(ganadas, perdidas), cx - radio, cy - S(9), radio * 2, S(18), DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        int xTotal = cx + radio + S(14), wTotal = X(0) + anchoT - xTotal - S(8);
        // En una ventana estrecha el marcador no cabe junto al anillo con la letra grande: va con la normal.
        var marcador = $"{ganadas} - {perdidas}";
        Escribir(hdc, AnchoDe(hdc, Grande(), marcador) <= wTotal ? Grande() : fTitulo, TEXTO, marcador, xTotal, y0 + S(34), wTotal, S(34), DT_SINGLELINE | DT_VCENTER);
        // Y la cuenta de partidas, si tampoco cabe entera, se queda en el número.
        var cuantas = Textos.T("hist_n_partidas", vistas.Count);
        Escribir(hdc, fPeque, TENUE, AnchoDe(hdc, fPeque, cuantas) <= wTotal ? cuantas : vistas.Count.ToString(), xTotal, y0 + S(70), wTotal, S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
        // Hoy.
        Escribir(hdc, Grande(), TEXTO, $"{hoyGanadas} - {deHoy.Count - hoyGanadas}", X(1) + S(14), y0 + S(34), anchoT - S(28), S(34), DT_SINGLELINE);
        Escribir(hdc, fPeque, TENUE, Textos.T("hist_n_partidas", deHoy.Count), X(1) + S(14), y0 + S(70), anchoT - S(28), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
        // Racha.
        Escribir(hdc, Grande(), racha == 0 ? TENUE : rachaGana ? VERDE : ROJO, racha.ToString(), X(2) + S(14), y0 + S(34), anchoT - S(28), S(34), DT_SINGLELINE);
        if (racha > 0)
            Escribir(hdc, fPeque, TENUE, Textos.T(rachaGana ? "hist_racha_gana" : "hist_racha_pierde"), X(2) + S(14), y0 + S(70), anchoT - S(28), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);
        // Rango.
        var rango = claseActual >= 0 ? Textos.T("clase_" + CLASES[claseActual].ToLowerInvariant()) + (historial.Nivel is { } nivel && claseActual < 5 ? " " + nivel : "") : Textos.T("hist_sin_rango");
        Escribir(hdc, fPeque, claseActual >= 0 ? TEXTO : TENUE, rango, X(3) + S(14), y0 + S(70), anchoT - S(28), S(20), DT_SINGLELINE | DT_END_ELLIPSIS);

        // ── debajo: los mazos a la izquierda, las últimas partidas a la derecha ──
        int y1 = y0 + altoT + S(16), yFilas = y1 + S(24);
        int wl = (bw - S(18)) * 54 / 100, xr = bx + wl + S(18), wr = bw - wl - S(18);
        Escribir(hdc, fNombre, TENUE, Textos.T("hist_por_mazo").ToUpperInvariant(), bx, y1, wl - S(140), S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
        if (mazoDelHistorial is not null)
        {
            // Con un mazo elegido, cómo volver a verlos todos.
            var rTodos = new RECT { Left = bx + wl - S(140), Top = y1 - S(2), Right = bx + wl, Bottom = y1 + S(20) };
            var vivoTodos = zonas.Count == bajoRaton;
            Escribir(hdc, fNombre, vivoTodos ? TEXTO : AMBAR, "\u2715  " + Textos.T("hist_todos").ToUpperInvariant(), rTodos.Left, y1, S(140), S(18), DT_SINGLELINE | DT_RIGHT);
            zonas.Add(new Zona(rTodos, () => { mazoDelHistorial = null; desdePartida = 0; Repintar(); }));
        }
        Escribir(hdc, fNombre, TENUE, Textos.T("hist_ultimas").ToUpperInvariant(), xr, y1, wr, S(18), DT_SINGLELINE | DT_END_ELLIPSIS);

        int altoFila = S(48), alto = altoFila - S(4), anchoFoto = alto * 3 / 2;
        var caben = Math.Max(1, (yBotones - S(10) - yFilas) / altoFila);
        var porMazo = todas.GroupBy(p => p.Mazo ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(grupo => (Nombre: grupo.Key, Ganadas: grupo.Count(p => p.Gane), Perdidas: grupo.Count(p => !p.Gane), Ultima: grupo.Max(p => p.Cuando)))
            .OrderByDescending(m => m.Ganadas + m.Perdidas).ThenByDescending(m => m.Ultima).Take(caben).ToList();
        var caras = porMazo.Select(m => IndiceDeMazo(m.Nombre) is var k && k >= 0 ? mazos[k].Cara : null).ToList();
        PedirImagenes(caras, entera: false);
        for (var i = 0; i < porMazo.Count; i++)
        {
            var m = porMazo[i];
            var y = yFilas + i * altoFila;
            var r = new RECT { Left = bx, Top = y, Right = bx + wl, Bottom = y + alto };
            var vivo = zonas.Count == bajoRaton;
            var elegidoAqui = mazoDelHistorial is not null && string.Equals(mazoDelHistorial, m.Nombre, StringComparison.OrdinalIgnoreCase);
            FillRect(hdc, ref r, vivo || elegidoAqui ? pCampoVivo : pCampo);
            if (!(caras[i] is { } cara && artes.TryGetValue(cara, out var fichero) && PintarImagen(hdc, fichero, bx, y, anchoFoto, alto, cubrir: true)))
            {
                Caja(hdc, bx, y, anchoFoto, alto, FONDO);
                Escribir(hdc, fTitulo, TENUE, m.Nombre.Length > 0 ? m.Nombre[..1].ToUpperInvariant() : "?", bx, y, anchoFoto, alto, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            }
            if (elegidoAqui) Caja(hdc, bx, y, S(4), alto, AMBAR);
            int xt = bx + anchoFoto + S(12), wt = wl - anchoFoto - S(24);
            Escribir(hdc, fTitulo, TEXTO, m.Nombre.Length > 0 ? m.Nombre : Textos.T("hist_sin_mazo"), xt, y + S(4), wt - S(82), S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
            // Su barra: lo ganado en verde, lo perdido en rojo apagado.
            int wb = Math.Max(S(40), Math.Min(S(170), wt - S(96))), total = m.Ganadas + m.Perdidas;
            Caja(hdc, xt, y + S(31), wb, S(6), Rgb(127, 45, 55));
            if (m.Ganadas > 0) Caja(hdc, xt, y + S(31), Math.Max(S(2), wb * m.Ganadas / total), S(6), VERDE);
            Escribir(hdc, fTitulo, TEXTO, $"{m.Ganadas} - {m.Perdidas}", bx + wl - S(90), y + S(4), S(80), S(22), DT_SINGLELINE | DT_RIGHT);
            Escribir(hdc, fPeque, TENUE, Porcentaje(m.Ganadas, m.Perdidas), bx + wl - S(90), y + S(24), S(80), S(18), DT_SINGLELINE | DT_RIGHT);
            var cual = m.Nombre;
            zonas.Add(new Zona(r, () => { mazoDelHistorial = elegidoAqui ? null : cual; desdePartida = 0; Repintar(); }));
        }

        if (todas.Count == 0)
            Escribir(hdc, fPeque, TENUE, Textos.T("hist_vacio"), xr, yFilas, wr, S(60));
        var altoPartida = S(30);
        var cabenPartidas = Math.Max(1, (yBotones - S(10) - yFilas) / altoPartida);
        desdePartida = Math.Clamp(desdePartida, 0, Math.Max(0, vistas.Count - cabenPartidas));
        for (var i = 0; i < Math.Min(cabenPartidas, vistas.Count - desdePartida); i++)
        {
            var p = vistas[vistas.Count - 1 - desdePartida - i];
            var y = yFilas + i * altoPartida;
            Caja(hdc, xr, y, wr, altoPartida - S(3), CAMPO);
            Caja(hdc, xr, y, S(4), altoPartida - S(3), p.Gane ? VERDE : ROJO);
            Escribir(hdc, fNombre, p.Gane ? VERDE : ROJO, Textos.T(p.Gane ? "hist_victoria" : "hist_derrota").ToUpperInvariant(), xr + S(14), y, S(78), altoPartida - S(3), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            var cola = Historial.NombreDeEvento(p.Evento, p.Formato) + (Historial.Clasificatoria(p.Evento) ? " \u00B7 " + Textos.T("hist_clasificatoria") : "");
            var que = mazoDelHistorial is null ? (p.Mazo is { Length: > 0 } nombre ? nombre : Textos.T("hist_sin_mazo")) + (cola.Length > 0 ? " \u00B7 " + cola : "") : cola;
            Escribir(hdc, fPeque, TEXTO, que, xr + S(96), y, wr - S(96) - S(80), altoPartida - S(3), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            // Hoy, la hora; antes, el día y el mes en cifras y en el orden de cada idioma (el programa no lleva nombres de mes).
            var cuando = p.Cuando.Date == DateTime.Today ? p.Cuando.ToString("HH:mm") : p.Cuando.ToString(Textos.Idioma is "en" or "ja" or "zh" ? "M/d" : "d/M");
            Escribir(hdc, fPeque, TENUE, cuando, xr + wr - S(78), y, S(70), altoPartida - S(3), DT_VCENTER | DT_SINGLELINE | DT_RIGHT);
        }

        var botones = new List<(string Rotulo, bool Principal, Action Pulsar)>
        {
            (Textos.T("as_atras"), false, () => { if (historialDesdeMazo && abierto is not null) IrA(Paso.Mazo); else AInicio(); }),
        };
        if (!historialDesdeMazo && mazoDelHistorial is { } elegidoAhora && IndiceDeMazo(elegidoAhora) is var indice && indice >= 0)
            botones.Add((Textos.T("hist_abrir_mazo"), true, () => AbrirMazo(indice)));
        FilaDeBotones(hdc, W, yBotones, altoBoton, botones.ToArray());
    }

    // ── los mazos recomendados ────────────────────────────────────────────

    private static string recoFormato = "standard";
    private static readonly Dictionary<string, Program.Recomendados?> recoDe = new();
    private static readonly HashSet<string> recoPedidos = new();
    /// <summary>A dónde vuelve «Atrás» desde el creador sin mazo de partida: a «Mazo nuevo» o a los recomendados.</summary>
    private static Paso creadorDesde = Paso.Nuevo;

    // Las ilustraciones de las dos tarjetas nuevas del inicio y de los seis estilos (cartas de Scryfall, como las demás).
    private const string ARTE_HISTORIAL = "Trophy Mage", ARTE_RECOMENDADOS = "Mystical Tutor";
    private static readonly (string Clave, string Arte)[] ESTILOS =
    [
        ("agresivo", "Monastery Swiftspear"), ("medio", "Siege Rhino"), ("control", "Absorb"),
        ("combo", "Splinter Twin"), ("rampa", "Cultivate"), ("tempo", "Delver of Secrets"),
    ];

    private static void ARecomendados()
    {
        if (historial.Partidas.Count == 0) historial = Historial.Leer();
        // El tipo de juego de lo último que se ha jugado; si no, el del primer mazo con formato; si no, Standard.
        var ultima = historial.Partidas.LastOrDefault(p => Historial.FormatoDeEvento(p.Evento, p.Formato) is not null);
        recoFormato = (ultima is null ? null : Historial.FormatoDeEvento(ultima.Evento, ultima.Formato))
            ?? mazos.Select(m => m.Formato).FirstOrDefault(f => Program.FormatoPorId(f) is not null) ?? "standard";
        PedirRecomendados(recoFormato);
        IrA(Paso.Recomendados);
    }

    private static void PedirRecomendados(string formato)
    {
        // El taller no llama a la web: sólo lee el fichero de prueba, si se le da uno.
        if (deTaller && Environment.GetEnvironmentVariable("MTGCORNER_RECOMENDADOS") is not { Length: > 0 }) return;
        if (!recoPedidos.Add(formato)) return;
        _ = Task.Run(async () =>
        {
            Program.Recomendados? r = null;
            try
            {
                using var tope = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                r = await Program.CasaRecomendados(formato, tope.Token);
            }
            catch { /* sin respuesta: la pantalla sigue con lo suyo */ }
            Publicar(() => recoDe[formato] = r);
        });
    }

    /// <summary>Un mazo de los que más ganan: su lista se guarda en el programa y se abre (o, sin lista, su enlace).</summary>
    private static void AbrirGanador(Program.MazoGanador g)
    {
        if (g.Lista is not { Length: > 0 } lista)
        {
            if (g.Enlace is { } enlace && !deTaller) Program.CasaAbrirEnlace(enlace);
            return;
        }
        if (ocupado) return;
        // Ya guardado antes con ese nombre: se abre el guardado.
        if (IndiceDeMazo(g.Nombre) is var ya && ya >= 0) { AbrirMazo(ya); return; }
        if (deTaller) { mensaje = Textos.T("nuevo_guardado", g.Nombre, 60); Repintar(); return; }
        ocupado = true;
        mensaje = Textos.T("nuevo_leyendo");
        Repintar();
        _ = Task.Run(async () =>
        {
            Program.MazoNuevo r;
            try { r = await Program.CasaNuevoMazo(g.Nombre, lista, CancellationToken.None); }
            catch { r = new Program.MazoNuevo(-1, 0, [], false); }
            Publicar(() =>
            {
                ocupado = false;
                if (r.Indice < 0) { mensaje = Textos.T("nuevo_nada"); return; }
                mazos = Program.CasaMazos(); cuantosMazos = mazos.Count;
                AbrirMazo(r.Indice);
                mensaje = Textos.T("nuevo_guardado", NombreDelMazo, r.Cartas) + (r.Desconocidas.Count > 0 ? " " + Textos.T("nuevo_desconocidas", string.Join(", ", r.Desconocidas.Take(6))) : "");
            });
        });
    }

    /// <summary>Al creador, sin mazo de partida, con el formato y la idea ya puestos (un estilo de los recomendados).</summary>
    private static void ACreadorCon(string formato, string idea)
    {
        abierto = null; mazoElegido = -1;
        ideaSuelta = idea;
        comodinesVistos = deTaller ? [115, 86, 5, 7] : Program.CasaComodines();
        creadorFormato = formato;
        creadorDesde = Paso.Recomendados;
        IrA(Paso.Creador);
    }

    private static void PintarRecomendados(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        // ── el tipo de juego ──
        int altoChip = S(30), x = bx, yChip = y0;
        foreach (var f in Program.FORMATOS_DE_MAZO)
        {
            var ancho = AnchoDe(hdc, fBoton, f.Nombre) + S(26);
            if (x + ancho > bx + bw) { x = bx; yChip += altoChip + S(6); }
            var r = new RECT { Left = x, Top = yChip, Right = x + ancho, Bottom = yChip + altoChip };
            var esEste = f.Id == recoFormato;
            var vivo = zonas.Count == bajoRaton;
            FillRect(hdc, ref r, esEste ? pAmbar : vivo ? pCampoVivo : pCampo);
            Escribir(hdc, fBoton, esEste ? SOBRE_AMBAR : TEXTO, f.Nombre, x, yChip, ancho, altoChip, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
            var cual = f.Id;
            zonas.Add(new Zona(r, () => { recoFormato = cual; mensaje = ""; PedirRecomendados(cual); Repintar(); }));
            x += ancho + S(6);
        }
        var y = yChip + altoChip + S(16);

        var datos = recoDe.GetValueOrDefault(recoFormato);
        var ganadores = datos?.Ganadores ?? [];
        var deMoxfield = datos?.Moxfield ?? [];
        // Los tuyos que mejor te van en este tipo de juego: con tres partidas o más y ganando al menos la mitad
        // (un mazo que pierde más de lo que gana no es una recomendación).
        var mios = historial.Partidas.Where(p => p.Mazo is { Length: > 0 } && Historial.FormatoDeEvento(p.Evento, p.Formato) == recoFormato)
            .GroupBy(p => p.Mazo!, StringComparer.OrdinalIgnoreCase)
            .Select(grupo => (Nombre: grupo.Key, Ganadas: grupo.Count(p => p.Gane), Perdidas: grupo.Count(p => !p.Gane)))
            .Where(m => m.Ganadas + m.Perdidas >= 3 && m.Ganadas >= m.Perdidas).OrderByDescending(m => (double)m.Ganadas / (m.Ganadas + m.Perdidas)).ThenByDescending(m => m.Ganadas).Take(3).ToList();
        var hayListas = ganadores.Count + deMoxfield.Count + mios.Count > 0;
        var carasMias = mios.Select(m => IndiceDeMazo(m.Nombre) is var k && k >= 0 ? mazos[k].Cara : null).ToList();
        PedirImagenes(ESTILOS.Select(e => (string?)e.Arte).Concat(ganadores.Select(m => m.Cara)).Concat(deMoxfield.Select(m => m.Cara)).Concat(carasMias), entera: false);

        // ── las listas, arriba; debajo, siempre, seis estilos que monta tu IA con lo que quede de pantalla ──
        var huecoE = S(10);
        var finDeListas = y;

        if (hayListas)
        {
            // Las listas dejan sitio, como poco, para una fila de estilos.
            int altoFila = S(48), alto = altoFila - S(4), anchoFoto = alto * 3 / 2, limite = yBotones - S(14) - S(122) - S(12);
            void Cabecera(int cx, int cw, ref int cy, string titulo, string? logo)
            {
                if (cy + S(22) + altoFila > limite) return;
                var sangria = 0;
                if (logo is not null && PintarImagen(hdc, logo, cx, cy - S(1), S(18), S(18), cubrir: false)) sangria = S(24);
                Escribir(hdc, fNombre, TENUE, titulo.ToUpperInvariant(), cx + sangria, cy, cw - sangria, S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
                cy += S(24);
            }
            void Fila(int cx, int cw, ref int cy, string? cara, string titulo, string sub, string derecha, Action pulsar)
            {
                if (cy + alto > limite) return;
                var r = new RECT { Left = cx, Top = cy, Right = cx + cw, Bottom = cy + alto };
                var vivo = zonas.Count == bajoRaton;
                FillRect(hdc, ref r, vivo ? pCampoVivo : pCampo);
                if (!(cara is not null && artes.TryGetValue(cara, out var fichero) && PintarImagen(hdc, fichero, cx, cy, anchoFoto, alto, cubrir: true)))
                {
                    Caja(hdc, cx, cy, anchoFoto, alto, FONDO);
                    Escribir(hdc, fTitulo, TENUE, titulo.Length > 0 ? titulo[..1].ToUpperInvariant() : "?", cx, cy, anchoFoto, alto, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                }
                if (vivo) Caja(hdc, cx, cy, S(4), alto, AMBAR);
                int xt = cx + anchoFoto + S(12), wt = cw - anchoFoto - S(24);
                var anchoDerecha = derecha.Length > 0 ? AnchoDe(hdc, fTitulo, derecha) + S(12) : 0;
                Escribir(hdc, fTitulo, TEXTO, titulo, xt, cy + S(4), wt - anchoDerecha, S(22), DT_SINGLELINE | DT_END_ELLIPSIS);
                Escribir(hdc, fPeque, TENUE, sub, xt, cy + S(24), wt - anchoDerecha, S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
                if (derecha.Length > 0) Escribir(hdc, fTitulo, AMBAR, derecha, cx + cw - anchoDerecha - S(10), cy, anchoDerecha, alto, DT_VCENTER | DT_SINGLELINE | DT_RIGHT);
                zonas.Add(new Zona(r, pulsar));
                cy += altoFila;
            }
            string Redondo(double v) => ((int)Math.Round(v)).ToString();

            var dosColumnas = deMoxfield.Count > 0 && ganadores.Count + mios.Count > 0;
            int wl = dosColumnas ? (bw - S(18)) * 56 / 100 : bw, xr = dosColumnas ? bx + wl + S(18) : bx, wr = dosColumnas ? bw - wl - S(18) : bw;
            var yl = y;
            if (ganadores.Count > 0)
            {
                Cabecera(bx, wl, ref yl, Textos.T("reco_ganan"), null);
                foreach (var m in ganadores)
                {
                    var trozos = new List<string>();
                    if (m.Cuota is { } cuota) trozos.Add(Textos.T("reco_cuota", Redondo(cuota)));
                    if (m.Fuente is { } fuente) trozos.Add(fuente);
                    var este = m;
                    Fila(bx, wl, ref yl, m.Cara, m.Nombre, string.Join(" \u00B7 ", trozos), m.Victorias is { } victorias ? Redondo(victorias) + " %" : "\u203A", () => AbrirGanador(este));
                }
                yl += S(8);
            }
            if (mios.Count > 0)
            {
                Cabecera(bx, wl, ref yl, Textos.T("reco_tuyos"), null);
                for (var i = 0; i < mios.Count; i++)
                {
                    var m = mios[i];
                    var nombre = m.Nombre;
                    Fila(bx, wl, ref yl, carasMias[i], m.Nombre, $"{m.Ganadas} - {m.Perdidas}", Porcentaje(m.Ganadas, m.Perdidas),
                        () => { if (IndiceDeMazo(nombre) is var k && k >= 0) AbrirMazo(k); else AHistorial(nombre); });
                }
            }
            finDeListas = Math.Max(finDeListas, yl);
            if (deMoxfield.Count > 0)
            {
                var ym = y;
                Cabecera(xr, wr, ref ym, Textos.T("reco_moxfield"), Program.CasaLogo("mox"));
                foreach (var m in deMoxfield)
                {
                    var enlace = m.Enlace;
                    var sub = string.Join(" \u00B7 ", new[] { m.Autor, m.Gustan is { } gustan ? "\u2665 " + gustan : null }.Where(t => t is { Length: > 0 }));
                    Fila(xr, wr, ref ym, m.Cara, m.Nombre, sub, "\u203A", () => { if (!deTaller) Program.CasaAbrirEnlace(enlace); });
                }
                if (ym + S(18) <= limite) Escribir(hdc, fPeque, Rgb(100, 116, 139), Textos.T("reco_moxfield_nota"), xr, ym + S(2), wr, S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
                finDeListas = Math.Max(finDeListas, ym + S(24));
            }
        }

        var yEstilos = finDeListas > y ? finDeListas + S(14) : y;
        var sitio = yBotones - S(14) - yEstilos;
        // Con sitio, dos filas de tres con su explicación; si no, una fila de seis con el nombre.
        var dosFilas = sitio - S(24) >= S(250);
        var altoEstilos = Math.Min(sitio, dosFilas ? S(440) : S(230));
        Escribir(hdc, fNombre, TENUE, Textos.T("reco_estilos").ToUpperInvariant(), bx, yEstilos, bw, S(18), DT_SINGLELINE | DT_END_ELLIPSIS);
        int columnas = dosFilas ? 3 : 6, filas = dosFilas ? 2 : 1;
        int tw = (bw - huecoE * (columnas - 1)) / columnas, th = (altoEstilos - S(24) - huecoE * (filas - 1)) / filas;
        for (var i = 0; i < ESTILOS.Length; i++)
        {
            var (clave, arte) = ESTILOS[i];
            int tx = bx + i % columnas * (tw + huecoE), ty = yEstilos + S(24) + i / columnas * (th + huecoE);
            var r = new RECT { Left = tx, Top = ty, Right = tx + tw, Bottom = ty + th };
            var vivo = zonas.Count == bajoRaton;
            FillRect(hdc, ref r, pCampo);
            if (artes.TryGetValue(arte, out var fichero)) PintarImagen(hdc, fichero, tx, ty, tw, th, cubrir: true);
            Velo(hdc, tx, ty, tw, th, Argb(9, 13, 24, vivo ? 0 : 60), Argb(9, 13, 24, 245));
            if (vivo) Marco(hdc, tx, ty, tw, th, S(3), AMBAR);
            var titulo = Textos.T("estilo_" + clave);
            var sub = Textos.T("estilo_" + clave + "_sub");
            if (!dosFilas)
                Escribir(hdc, fTitulo, Rgb(255, 255, 255), titulo, tx + S(10), ty + th - S(30), tw - S(20), S(24), DT_SINGLELINE | DT_END_ELLIPSIS);
            else
            {
                Escribir(hdc, fTitulo, Rgb(255, 255, 255), titulo, tx + S(14), ty + th - S(70), tw - S(28), S(24), DT_SINGLELINE | DT_END_ELLIPSIS);
                Escribir(hdc, fPeque, Rgb(203, 213, 225), sub, tx + S(14), ty + th - S(46), tw - S(28), S(38), DT_WORDBREAK | DT_END_ELLIPSIS | DT_EDITCONTROL);
            }
            var idea = titulo + ": " + sub;
            zonas.Add(new Zona(r, () => ACreadorCon(recoFormato, idea)));
        }

        FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), false, AInicio));
    }
}
