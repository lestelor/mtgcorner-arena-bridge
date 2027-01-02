namespace MtgCornerArenaBridge;

/// <summary>
/// «¿QUÉ MEJORARÍAS?» (el usuario, 2027-01-02: «en el programa estaría bien un lugar para que puedan enviar comentarios de
/// qué cosas añadirían o mejorarían»). Un botón al pie de la columna del entrenador, en la ventana del programa y no durante
/// la partida; una casilla para escribir, el correo si quieren respuesta, y Enviar. Llega a la Gestión de mtgcorner.com.
///
/// ES LO ÚNICO DE LA PERSONA QUE SALE HACIA NUESTRA WEB, y sólo al pulsar Enviar. La pantalla dice exactamente qué se
/// manda: el texto, el correo si lo pone, la versión y el idioma (ver Program.CasaEnviarSugerencia).
/// </summary>
internal static partial class Asistente
{
    private const int TOPE_SUGERENCIA = 2000;
    private static IntPtr campoSugerencia, campoCorreo;
    /// <summary>Lo escrito sin enviar: si se va a otra pantalla y vuelve, sigue ahí.</summary>
    private static string sugerenciaEscrita = "", correoEscrito = "";
    private static bool sugerenciaEnviada;

    private static void ASugerir()
    {
        sugerenciaEnviada = false;
        IrA(Paso.Sugerir);
    }

    private static void PonerCamposDeSugerencia()
    {
        if (sugerenciaEnviada) return;
        var instancia = GetModuleHandle(null);
        campoSugerencia = CreateWindowEx(0, "EDIT", sugerenciaEscrita, WS_CHILD | WS_VISIBLE | WS_TABSTOP | WS_VSCROLL | ES_MULTILINE | ES_AUTOVSCROLL | ES_WANTRETURN, 0, 0, 10, 10, ventana, (IntPtr)40, instancia, IntPtr.Zero);
        campoCorreo = CreateWindowEx(0, "EDIT", correoEscrito, WS_CHILD | WS_VISIBLE | WS_TABSTOP | ES_AUTOHSCROLL, 0, 0, 10, 10, ventana, (IntPtr)41, instancia, IntPtr.Zero);
        foreach (var (c, tope) in new[] { (campoSugerencia, TOPE_SUGERENCIA), (campoCorreo, 200) })
        {
            SendMessage(c, WM_SETFONT, fTexto, (IntPtr)1);
            SendMessage(c, EM_SETMARGINS, (IntPtr)3, (IntPtr)(S(6) | (S(6) << 16)));
            SendMessage(c, 0xC5 /* EM_LIMITTEXT */, (IntPtr)tope, IntPtr.Zero);
        }
        try { SetWindowTheme(campoSugerencia, "DarkMode_Explorer", null); } catch { /* la barra de siempre */ }
        SetFocus(campoSugerencia);
    }

    /// <summary>Antes de quitar las casillas, se guarda lo escrito.</summary>
    private static void RecordarSugerencia()
    {
        if (campoSugerencia != IntPtr.Zero && !sugerenciaEnviada) sugerenciaEscrita = TextoDe(campoSugerencia);
        if (campoCorreo != IntPtr.Zero) correoEscrito = TextoDe(campoCorreo);
    }

    private static void EnviarSugerencia()
    {
        if (ocupado) return;
        var texto = TextoDe(campoSugerencia);
        var correo = TextoDe(campoCorreo);
        if (texto.Length < 3) { mensaje = Textos.T("sug_vacia"); Repintar(); return; }
        if (correo.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(correo, @"^[^\s@<>""]+@[^\s@<>""]+\.[^\s@<>""]{2,}$")) { mensaje = Textos.T("sug_correo_mal"); Repintar(); return; }
        ocupado = true;
        mensaje = Textos.T("sug_enviando");
        Repintar();
        _ = Task.Run(async () =>
        {
            var bien = deTaller || await Program.CasaEnviarSugerencia(texto, correo.Length > 0 ? correo : null, CancellationToken.None);
            Publicar(() =>
            {
                ocupado = false;
                if (bien)
                {
                    sugerenciaEscrita = "";
                    // Si mientras tanto se ha ido a otra pantalla, no se le saca de ella.
                    if (paso != Paso.Sugerir) return;
                    sugerenciaEnviada = true;
                    QuitarCampos();
                    mensaje = Textos.T("sug_gracias");
                }
                else if (paso == Paso.Sugerir) mensaje = Textos.T("sug_fallo");
                Repintar();
            });
        });
    }

    private static void PintarSugerir(IntPtr hdc, int bx, int bw, int y0, int yBotones, int altoBoton, int W)
    {
        if (sugerenciaEnviada)
        {
            FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("sug_otra"), false, ASugerir), (Textos.T("casa_menu"), true, AInicio));
            return;
        }
        // De abajo arriba: los botones, qué se manda, el correo, y lo que queda es para escribir.
        var nota = Textos.T("sug_nota");
        int altoNota = AltoDe(hdc, fPeque, nota, bw), yNota = yBotones - S(12) - altoNota;
        int yCorreo = yNota - S(12) - S(36), anchoRotulo = Math.Min(bw / 2, AnchoDe(hdc, fPeque, Textos.T("sug_correo")) + S(14));
        Escribir(hdc, fPeque, TENUE, nota, bx, yNota, bw, altoNota + S(2), DT_WORDBREAK);
        Escribir(hdc, fPeque, TENUE, Textos.T("sug_correo"), bx, yCorreo, anchoRotulo, S(36), DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        Caja(hdc, bx + anchoRotulo, yCorreo, bw - anchoRotulo, S(36), CAMPO);
        Colocar(campoCorreo, bx + anchoRotulo + S(8), yCorreo + S(6), bw - anchoRotulo - S(16), S(24));
        var alto = Math.Max(S(60), yCorreo - S(10) - y0);
        Caja(hdc, bx, y0, bw, alto, CAMPO);
        Colocar(campoSugerencia, bx + S(8), y0 + S(8), bw - S(12), alto - S(16));
        if (ocupado) Escribir(hdc, fTitulo, AMBAR, new string('\u2022', 1 + latido / 6 % 3), bx, yBotones, S(80), altoBoton, DT_VCENTER | DT_SINGLELINE);
        FilaDeBotones(hdc, W, yBotones, altoBoton, (Textos.T("as_atras"), false, AInicio), (Textos.T("sug_enviar"), true, EnviarSugerencia));
    }
}
