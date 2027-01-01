using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>Un fallo de la IA con un código que el programa sabe explicar (ver <see cref="Ia.TextoDeError"/>).</summary>
internal sealed class ErrorIa(string codigo, string detalle = "") : Exception($"{codigo}: {detalle}")
{
    /// <summary>caducada, saldo, cupo, no_elegible, region, cortada, vacia, red, sin_conexion u otro.</summary>
    public string Codigo { get; } = codigo;
    public string Detalle { get; } = detalle;
}

/// <summary>
/// LA IA DE LA PERSONA (versión autónoma, 2026-12-31; ver AUTONOMO.md).
///
/// El programa ya no pregunta a nuestra web: pregunta a la IA que conecta quien
/// lo usa, de una de tres maneras. Las tres acaban en lo mismo,
/// <see cref="Preguntar"/>: un mensaje y, de vuelta, el texto.
///
///  · «chatgpt»: Continue with ChatGPT. Usa su plan de pago, sin claves
///    (developers.openai.com/siwc/token-sharing-open-source). Entrada por el
///    navegador con vuelta a http://127.0.0.1:puerto/auth/callback.
///  · «openrouter»: su cuenta de OpenRouter, con modelos gratis. Entrada por el
///    navegador con vuelta a http://localhost:puerto/callback.
///  · «clave»: una clave pegada y la dirección de un servicio con el formato de
///    OpenAI (/chat/completions).
///
/// LO QUE SE GUARDA, en %AppData%\MtgCornerArenaBridge\ia.dat, cifrado con la
/// protección de datos de Windows (DPAPI, CryptProtectData): sólo lo abre la
/// misma cuenta de Windows en el mismo ordenador. Nada sale a ningún servidor
/// nuestro.
/// </summary>
internal static class Ia
{
    internal sealed record Conexion(string Tipo, string Modelo, string? Clave = null, string? Url = null,
        string? ClientId = null, string? IdToken = null, string? Refresh = null, DateTime? Caduca = null, string[]? Reserva = null);

    internal sealed record Modelo(string Id, string Nombre, bool Gratis);

    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim renovando = new(1, 1);
    private static Conexion? actual;
    private static bool leida;
    private static DateTime selloLeido = DateTime.MinValue;

    private const string OPENROUTER = "https://openrouter.ai/api/v1";
    private const string OPENAI = "https://api.openai.com/v1";
    private const string OPENAI_AUTH = "https://auth.openai.com";
    private const string NOMBRE_PROGRAMA = "MTG Corner Arena Companion";

    private static string Carpeta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MtgCornerArenaBridge");
    private static string Fichero => Path.Combine(Carpeta, "ia.dat");
    /// <summary>Lo de ChatGPT que no es secreto y tiene que durar aunque se desconecte: el identificador de este ordenador y el que nos dio OpenAI.</summary>
    private static string FicheroChatGpt => Path.Combine(Carpeta, "ia-chatgpt.json");

    // ── guardar, cifrado con Windows ──────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)] private struct BLOB { public int cb; public IntPtr p; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool CryptProtectData(ref BLOB entrada, string? descripcion, IntPtr entropia, IntPtr reservado, IntPtr aviso, int flags, out BLOB salida);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool CryptUnprotectData(ref BLOB entrada, IntPtr descripcion, IntPtr entropia, IntPtr reservado, IntPtr aviso, int flags, out BLOB salida);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);

    private static byte[]? Dpapi(byte[] datos, bool cifrar)
    {
        var mano = GCHandle.Alloc(datos, GCHandleType.Pinned);
        try
        {
            var entrada = new BLOB { cb = datos.Length, p = mano.AddrOfPinnedObject() };
            BLOB salida;
            var bien = cifrar ? CryptProtectData(ref entrada, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out salida)
                              : CryptUnprotectData(ref entrada, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out salida);
            if (!bien) return null;
            try { var r = new byte[salida.cb]; Marshal.Copy(salida.p, r, 0, salida.cb); return r; }
            finally { LocalFree(salida.p); }
        }
        finally { mano.Free(); }
    }

    /// <summary>La conexión guardada, o null si no hay ninguna.</summary>
    internal static Conexion? Actual
    {
        get
        {
            // La ventana de configuración es otro proceso: si el fichero ha
            // cambiado desde la última lectura, se vuelve a leer.
            DateTime sello;
            try { sello = File.Exists(Fichero) ? File.GetLastWriteTimeUtc(Fichero) : DateTime.MinValue; } catch { sello = selloLeido; }
            if (leida && sello == selloLeido) return actual;
            try
            {
                actual = sello != DateTime.MinValue && Dpapi(File.ReadAllBytes(Fichero), cifrar: false) is { } claro
                    ? JsonSerializer.Deserialize<Conexion>(claro, Json) : null;
            }
            catch { actual = null; }
            leida = true;
            selloLeido = sello;
            return actual;
        }
    }

    internal static void Guardar(Conexion c)
    {
        actual = c; leida = true;
        try
        {
            Directory.CreateDirectory(Carpeta);
            if (Dpapi(JsonSerializer.SerializeToUtf8Bytes(c, Json), cifrar: true) is not { } cifrado) return;
            // Entero o nada: a un fichero aparte y luego en su sitio.
            var temporal = Fichero + ".tmp";
            File.WriteAllBytes(temporal, cifrado);
            File.Move(temporal, Fichero, overwrite: true);
            selloLeido = File.GetLastWriteTimeUtc(Fichero);
        }
        catch { /* sin disco: vale para esta sesión */ }
    }

    internal static void Borrar()
    {
        actual = null; leida = true;
        try { File.Delete(Fichero); } catch { }
        selloLeido = DateTime.MinValue;
    }

    /// <summary>Con qué está conectada, para enseñarlo: «OpenRouter · modelo».</summary>
    internal static string Resumen(Conexion c) =>
        (c.Tipo == "chatgpt" ? "ChatGPT" : c.Tipo == "openrouter" ? "OpenRouter" : new Uri(c.Url ?? OPENAI).Host) + " · " + c.Modelo.Replace(":free", "");

    // ── la vuelta del navegador ───────────────────────────────────────────

    private static string Aleatorio(int bytes = 32) => Base64Url(RandomNumberGenerator.GetBytes(bytes));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] DeBase64Url(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    private static string Reto(string verificador) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));

    private static void AbrirNavegador(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* la dirección se enseña en la ventana */ }
    }

    /// <summary>
    /// Espera en un puerto local a que el navegador vuelva a <paramref name="ruta"/>
    /// y devuelve sus parámetros. Un escuchador de TCP a pelo: HttpListener pide
    /// permisos según cómo esté el sistema, y aquí sólo hay que leer una línea.
    /// </summary>
    private static async Task<Dictionary<string, string>> EsperarVuelta(TcpListener escucha, string ruta, CancellationToken ct)
    {
        while (true)
        {
            using var cliente = await escucha.AcceptTcpClientAsync(ct);
            using var flujo = cliente.GetStream();
            var buffer = new byte[8192];
            var n = await flujo.ReadAsync(buffer, ct);
            var primera = Encoding.ASCII.GetString(buffer, 0, n).Split('\n')[0];
            var m = Regex.Match(primera, @"^GET (\S+) HTTP");
            var destino = m.Success ? m.Groups[1].Value : "";
            var esLaVuelta = destino.StartsWith(ruta, StringComparison.Ordinal);
            var cuerpo = esLaVuelta
                ? "<!doctype html><meta charset=utf-8><title>MTG Corner</title><body style=\"font-family:Segoe UI,sans-serif;background:#16120e;color:#f4ecdc;text-align:center;padding-top:18vh\"><h2>MTG Corner Arena Companion</h2><p>Done. You can close this tab and go back to the program.</p>"
                : "";
            var respuesta = Encoding.UTF8.GetBytes($"HTTP/1.1 {(esLaVuelta ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(cuerpo)}\r\nConnection: close\r\n\r\n{cuerpo}");
            await flujo.WriteAsync(respuesta, ct);
            if (!esLaVuelta) continue;   // el icono de la pestaña y compañía
            var parametros = new Dictionary<string, string>();
            var i = destino.IndexOf('?');
            if (i >= 0)
                foreach (var par in destino[(i + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = par.Split('=', 2);
                    parametros[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
                }
            return parametros;
        }
    }

    // ── OpenRouter ────────────────────────────────────────────────────────

    /// <summary>
    /// Conecta la cuenta de OpenRouter: abre el navegador, espera la vuelta y
    /// canjea el código por una clave (no caduca). <paramref name="alAbrir"/>
    /// recibe la dirección, por si el navegador no se abre solo.
    /// </summary>
    internal static async Task<string> ClaveDeOpenRouter(Action<string> alAbrir, CancellationToken ct)
    {
        var verificador = Aleatorio();
        var estado = Aleatorio(16);
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        try
        {
            var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
            var vuelta = $"http://localhost:{puerto}/callback?state={estado}";
            var url = $"https://openrouter.ai/auth?callback_url={Uri.EscapeDataString(vuelta)}&code_challenge={Reto(verificador)}&code_challenge_method=S256&key_label={Uri.EscapeDataString("MTG Corner Arena")}";
            alAbrir(url);
            AbrirNavegador(url);
            var p = await EsperarVuelta(escucha, "/callback", ct);
            if (p.GetValueOrDefault("state") != estado || p.GetValueOrDefault("code") is not { Length: > 0 } codigo) throw new ErrorIa("otro", "the browser came back without a valid code");
            using var r = await http.PostAsync($"{OPENROUTER}/auth/keys",
                new StringContent(JsonSerializer.Serialize(new { code = codigo, code_verifier = verificador, code_challenge_method = "S256" }), Encoding.UTF8, "application/json"), ct);
            if (!r.IsSuccessStatusCode) throw new ErrorIa("otro", $"OpenRouter {(int)r.StatusCode}");
            return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))?["key"]?.GetValue<string>() ?? throw new ErrorIa("otro", "OpenRouter returned no key");
        }
        finally { escucha.Stop(); }
    }

    // Los mismos filtros que el constructor de mazos de la web (lib/iaVisitante.ts).
    private static readonly Regex NO_VALEN = new(@"batch|:tee|:nitro|image|banana|audio|voice|tts|lyria|omni|embed|rerank|coder|code|cyber|legal|guard|safety|toolcall|pixtral|vision|-vl|nano|lfm|search|deep-research|\b[1-9](\.\d)?b\b|\b1\d(\.\d)?b\b", RegexOptions.IgnoreCase);
    private static readonly string[] GRATIS_PRIMERO = ["glm-latest", "glm-", "nemotron.*ultra", "kimi", "deepseek", "qwen", "intellect"];
    private static readonly string[] FAMILIAS = ["anthropic", "openai", "google", "deepseek", "moonshotai", "z-ai", "qwen", "mistralai", "x-ai"];

    /// <summary>Los modelos de OpenRouter que sirven: primero los gratis que mejor siguen el encargo, luego unos pocos de pago baratos.</summary>
    internal static async Task<List<Modelo>> ModelosDeOpenRouter(CancellationToken ct)
    {
        var datos = JsonNode.Parse(await http.GetStringAsync($"{OPENROUTER}/models", ct))?["data"]?.AsArray() ?? [];
        var valen = datos.Where(m => m is not null).Select(m => m!)
            .Where(m => (m["context_length"]?.GetValue<double>() ?? 0) >= 32000
                && m["id"]?.GetValue<string>() is { } id && !NO_VALEN.IsMatch(id) && !id.StartsWith("openrouter/", StringComparison.Ordinal)
                && string.Join(",", m["architecture"]?["output_modalities"]?.AsArray().Select(x => x?.GetValue<string>()) ?? ["text"]) == "text")
            .Select(m => (Id: m["id"]!.GetValue<string>(), Nombre: m["name"]?.GetValue<string>() ?? m["id"]!.GetValue<string>(),
                Creado: m["created"]?.GetValue<double>() ?? 0, Precio: double.TryParse(m["pricing"]?["completion"]?.GetValue<string>(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pr) ? pr : -1))
            .ToList();
        int Puesto(string id) { var i = Array.FindIndex(GRATIS_PRIMERO, r => Regex.IsMatch(id, r)); return i < 0 ? 99 : i; }
        var vistos = new HashSet<string>();
        var gratis = valen.Where(m => m.Id.EndsWith(":free", StringComparison.Ordinal)).OrderBy(m => Puesto(m.Id)).ThenByDescending(m => m.Creado)
            .Where(m => vistos.Add(Regex.Replace(Regex.Replace(m.Nombre, @"latest|[\d.]+|\(free\)", "", RegexOptions.IgnoreCase), @"\s+", " ").Trim()))
            .Select(m => new Modelo(m.Id, Regex.Replace(m.Nombre, @"\s*\(free\)", "", RegexOptions.IgnoreCase), true));
        var pago = FAMILIAS.SelectMany(f => valen.Where(m => m.Id.StartsWith(f + "/", StringComparison.Ordinal) && !m.Id.EndsWith(":free", StringComparison.Ordinal) && m.Precio > 0 && m.Precio <= 3e-5)
            .OrderByDescending(m => m.Creado).Take(2)).Select(m => new Modelo(m.Id, m.Nombre, false));
        return [.. gratis, .. pago];
    }

    // ── Continue with ChatGPT ─────────────────────────────────────────────

    private sealed record DatosChatGpt(string HostId, string? ClientId);

    private static DatosChatGpt LeerChatGpt()
    {
        try { if (JsonSerializer.Deserialize<DatosChatGpt>(File.ReadAllText(FicheroChatGpt), Json) is { HostId.Length: > 0 } d) return d; } catch { }
        var nuevo = new DatosChatGpt("urn:uuid:" + Guid.NewGuid().ToString("D"), null);
        GuardarChatGpt(nuevo);
        return nuevo;
    }

    private static void GuardarChatGpt(DatosChatGpt d)
    {
        try { Directory.CreateDirectory(Carpeta); File.WriteAllText(FicheroChatGpt, JsonSerializer.Serialize(d, Json)); } catch { }
    }

    /// <summary>
    /// Entra con ChatGPT y devuelve la conexión, todavía sin modelo. Los pasos son
    /// los de la guía de OpenAI para programas de código abierto: registro la
    /// primera vez (client_id «dynamic_agent_client», luego el que nos dan),
    /// vuelta a 127.0.0.1, canje sin secreto y comprobación del id_token.
    /// </summary>
    internal static async Task<Conexion> EntrarConChatGpt(Action<string> alAbrir, CancellationToken ct)
    {
        var datos = LeerChatGpt();
        var verificador = Aleatorio();
        var estado = Aleatorio(16);
        var nonce = Aleatorio(16);
        var primera = datos.ClientId is null;
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        try
        {
            var vuelta = $"http://127.0.0.1:{((IPEndPoint)escucha.LocalEndpoint).Port}/auth/callback";
            var q = new Dictionary<string, string>
            {
                ["client_id"] = datos.ClientId ?? "dynamic_agent_client",
                ["ext_agent_host_id"] = datos.HostId,
                ["response_type"] = "code",
                ["redirect_uri"] = vuelta,
                ["scope"] = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct",
                ["resource"] = OPENAI,
                ["state"] = estado,
                ["nonce"] = nonce,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = Reto(verificador),
            };
            if (primera) q["agent_name_hint"] = NOMBRE_PROGRAMA;
            var url = $"{OPENAI_AUTH}/api/accounts/authorize?" + string.Join("&", q.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
            alAbrir(url);
            AbrirNavegador(url);
            var p = await EsperarVuelta(escucha, "/auth/callback", ct);
            if (p.GetValueOrDefault("state") != estado) throw new ErrorIa("otro", "state mismatch");
            if (p.TryGetValue("error", out var error)) throw new ErrorIa(error == "access_denied" ? "denegado" : "otro", p.GetValueOrDefault("error_description") ?? error);
            if (p.GetValueOrDefault("code") is not { Length: > 0 } codigo) throw new ErrorIa("otro", "no code");
            // La primera vez la vuelta trae el identificador de verdad (oaiapp_…): ése se guarda, nunca el de registro.
            var clientId = datos.ClientId;
            if (p.TryGetValue("client_id", out var dado) && dado.Length > 0)
            {
                if (clientId is not null && dado != clientId) throw new ErrorIa("otro", "client id mismatch");
                clientId = dado;
            }
            if (clientId is null || clientId == "dynamic_agent_client") throw new ErrorIa("otro", "registration incomplete");
            if (primera) GuardarChatGpt(datos with { ClientId = clientId });

            var c = await Canjear(new()
            {
                ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = codigo,
                ["code_verifier"] = verificador, ["redirect_uri"] = vuelta, ["resource"] = OPENAI,
            }, clientId, null, ct);
            await ComprobarIdToken(c.IdToken!, clientId, nonce, ct);
            return c;
        }
        finally { escucha.Stop(); }
    }

    /// <summary>Canjea un código o un refresh_token. Sin el permiso de usar el plan, no vale.</summary>
    private static async Task<Conexion> Canjear(Dictionary<string, string> formulario, string clientId, Conexion? anterior, CancellationToken ct)
    {
        using var r = await http.PostAsync($"{OPENAI_AUTH}/api/accounts/oauth/token", new FormUrlEncodedContent(formulario), ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode)
        {
            var codigo = "";
            try { codigo = JsonNode.Parse(cuerpo)?["error"] is JsonValue v ? v.ToString() : JsonNode.Parse(cuerpo)?["error"]?["code"]?.ToString() ?? ""; } catch { }
            throw new ErrorIa(Regex.IsMatch(codigo, "invalid_grant|refresh_token|token_expired") ? "caducada" : "otro", $"token {(int)r.StatusCode} {codigo}");
        }
        var j = JsonNode.Parse(cuerpo)!;
        var permisos = j["scope"]?.GetValue<string>() ?? "";
        if (anterior is null && !permisos.Split(' ').Contains("chatgpt.tokens.use.direct")) throw new ErrorIa("denegado", "the ChatGPT plan permission was not granted");
        var segundos = j["expires_in"]?.GetValue<double>() ?? 3600;
        return new Conexion("chatgpt", anterior?.Modelo ?? "", j["access_token"]!.GetValue<string>(), OPENAI, clientId,
            j["id_token"]?.GetValue<string>() ?? anterior?.IdToken, j["refresh_token"]?.GetValue<string>() ?? anterior?.Refresh,
            DateTime.UtcNow.AddSeconds(segundos), null);
    }

    /// <summary>La firma (RS256, con las claves públicas de OpenAI), el emisor, para quién es, la caducidad y el nonce.</summary>
    private static async Task ComprobarIdToken(string idToken, string clientId, string nonce, CancellationToken ct)
    {
        var partes = idToken.Split('.');
        if (partes.Length != 3) throw new ErrorIa("otro", "bad id_token");
        var cabecera = JsonNode.Parse(DeBase64Url(partes[0]))!;
        var datos = JsonNode.Parse(DeBase64Url(partes[1]))!;
        if (cabecera["alg"]?.GetValue<string>() != "RS256" || cabecera["kid"]?.GetValue<string>() is not { Length: > 0 } kid) throw new ErrorIa("otro", "bad id_token header");
        var claves = JsonNode.Parse(await http.GetStringAsync($"{OPENAI_AUTH}/.well-known/jwks.json", ct))?["keys"]?.AsArray() ?? [];
        var clave = claves.FirstOrDefault(k => k?["kid"]?.GetValue<string>() == kid && k?["kty"]?.GetValue<string>() == "RSA") ?? throw new ErrorIa("otro", "unknown signing key");
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = DeBase64Url(clave["n"]!.GetValue<string>()), Exponent = DeBase64Url(clave["e"]!.GetValue<string>()) });
        if (!rsa.VerifyData(Encoding.ASCII.GetBytes(partes[0] + "." + partes[1]), DeBase64Url(partes[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new ErrorIa("otro", "bad id_token signature");
        var aud = datos["aud"] is JsonArray lista ? lista.Select(x => x?.GetValue<string>()).ToArray() : [datos["aud"]?.GetValue<string>()];
        if (datos["iss"]?.GetValue<string>() != OPENAI_AUTH || !aud.Contains(clientId) || datos["nonce"]?.GetValue<string>() != nonce
            || DateTimeOffset.FromUnixTimeSeconds((long)(datos["exp"]?.GetValue<double>() ?? 0)) < DateTimeOffset.UtcNow.AddSeconds(-5))
            throw new ErrorIa("otro", "id_token not valid for this program");
    }

    /// <summary>La conexión de ChatGPT con el permiso al día: se renueva poco antes de caducar (el refresh_token cambia cada vez).</summary>
    private static async Task<Conexion> AlDia(Conexion c, CancellationToken ct)
    {
        if (c.Tipo != "chatgpt" || c.Caduca is not { } caduca || caduca > DateTime.UtcNow.AddMinutes(3)) return c;
        await renovando.WaitAsync(ct);
        try
        {
            // Otro hilo pudo renovarla mientras se esperaba.
            if (Actual is { Tipo: "chatgpt", Caduca: { } ya } nueva && ya > DateTime.UtcNow.AddMinutes(3)) return nueva;
            if (c.Refresh is null || c.ClientId is null) throw new ErrorIa("caducada");
            var renovada = await Canjear(new() { ["grant_type"] = "refresh_token", ["client_id"] = c.ClientId, ["refresh_token"] = c.Refresh, ["resource"] = OPENAI }, c.ClientId, c, ct);
            Guardar(renovada);
            return renovada;
        }
        finally { renovando.Release(); }
    }

    /// <summary>Los modelos que el plan de ChatGPT de la persona deja usar aquí.</summary>
    internal static async Task<List<Modelo>> ModelosDeChatGpt(Conexion c, CancellationToken ct)
    {
        using var pide = new HttpRequestMessage(HttpMethod.Get, $"{OPENAI}/models");
        pide.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Clave);
        using var r = await http.SendAsync(pide, ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw DeEstado((int)r.StatusCode, cuerpo);
        var j = JsonNode.Parse(cuerpo);
        var lista = (j?["models"] ?? j?["data"])?.AsArray() ?? [];
        return lista.Where(m => m is not null && (m["visibility"]?.GetValue<string>() ?? "list") == "list")
            .Select(m => (Id: (m!["slug"] ?? m["id"])?.GetValue<string>(), Nombre: m["display_name"]?.GetValue<string>()))
            .Where(m => m.Id is { Length: > 0 }).Select(m => new Modelo(m.Id!, m.Nombre ?? m.Id!, false)).ToList();
    }

    // ── su propia clave ───────────────────────────────────────────────────

    /// <summary>La dirección del servicio según cómo empieza la clave, si se reconoce; si no, la de OpenAI.</summary>
    internal static string UrlPorClave(string clave) =>
        clave.StartsWith("sk-or-", StringComparison.Ordinal) ? OPENROUTER
        : clave.StartsWith("gsk_", StringComparison.Ordinal) ? "https://api.groq.com/openai/v1"
        : clave.StartsWith("hf_", StringComparison.Ordinal) ? "https://router.huggingface.co/v1"
        : OPENAI;

    /// <summary>Los modelos que ofrece un servicio con el formato de OpenAI (GET /models).</summary>
    internal static async Task<List<Modelo>> ModelosDeClave(string url, string clave, CancellationToken ct)
    {
        using var pide = new HttpRequestMessage(HttpMethod.Get, url.TrimEnd('/') + "/models");
        pide.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clave);
        using var r = await http.SendAsync(pide, ct);
        var cuerpo = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw DeEstado((int)r.StatusCode, cuerpo);
        return (JsonNode.Parse(cuerpo)?["data"]?.AsArray() ?? []).Select(m => m?["id"]?.GetValue<string>()).Where(id => id is { Length: > 0 } && !NO_VALEN.IsMatch(id!))
            .Select(id => new Modelo(id!, id!, id!.EndsWith(":free", StringComparison.Ordinal))).ToList();
    }

    // ── preguntar ─────────────────────────────────────────────────────────

    private static ErrorIa DeEstado(int estado, string cuerpo)
    {
        var codigo = "";
        try { var e = JsonNode.Parse(cuerpo)?["error"]; codigo = (e is JsonObject ? e["code"]?.ToString() : e?.ToString()) ?? ""; } catch { }
        var detalle = $"{estado} {codigo}".Trim();
        if (codigo.Contains("usage_limit_exceeded")) return new ErrorIa("cupo_chatgpt", detalle);
        if (codigo.Contains("user_not_eligible")) return new ErrorIa("no_elegible", detalle);
        return new ErrorIa(estado switch { 401 => "caducada", 402 => "saldo", 403 => "region", 429 => "cupo", _ => "otro" }, detalle);
    }

    /// <summary>
    /// Una pregunta a la IA conectada y su respuesta entera. Se lee según llega
    /// (los servicios lo piden o va mejor así) y <paramref name="alPensar"/>
    /// avisa de que el modelo está trabajando, para no parecer colgado. Si la
    /// respuesta sale cortada por el tope, se repite una vez con el doble.
    /// </summary>
    /// <param name="alRazonar">
    /// Recibe, trozo a trozo, LO QUE EL MODELO VA PENSANDO (2.1.0: el creador de
    /// mazos lo enseña mientras espera, como el de la web). Con el plan de
    /// ChatGPT hay que pedírselo (el resumen de su razonamiento); los demás
    /// servicios lo mandan solos si el modelo piensa. Un modelo que no lo admite
    /// contesta 400: se repite la pregunta sin pedirlo.
    /// </param>
    internal static async Task<string> Preguntar(string mensaje, int tope, CancellationToken ct, Action? alPensar = null, Action<string>? alRazonar = null)
    {
        var c = Actual ?? throw new ErrorIa("sin_conexion");
        try
        {
            c = await AlDia(c, ct);
            try { return await Una(c, mensaje, tope, ct, alPensar, alRazonar); }
            catch (ErrorIa e) when (e.Codigo == "cortada") { return await Una(c, mensaje, tope * 2, ct, alPensar, alRazonar); }
            catch (ErrorIa e) when (alRazonar is not null && c.Tipo == "chatgpt" && e.Codigo == "otro" && e.Detalle.StartsWith("400", StringComparison.Ordinal)) { return await Una(c, mensaje, tope, ct, alPensar, null); }
        }
        catch (HttpRequestException e) { throw new ErrorIa("red", e.Message); }
        catch (IOException e) { throw new ErrorIa("red", e.Message); }
    }

    /// <summary>Lo que el modelo va pensando, en las formas en que lo mandan los servicios (las mismas que lee la web, lib/iaVisitante.ts).</summary>
    private static string Razonado(JsonNode? delta)
    {
        static string Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        if (delta is null) return "";
        if (Texto(delta["reasoning"]) is { Length: > 0 } uno) return uno;
        if (Texto(delta["reasoning_content"]) is { Length: > 0 } otro) return otro;
        return delta["reasoning_details"] is JsonArray partes
            ? string.Concat(partes.Select(p => Texto(p?["text"]) is { Length: > 0 } t ? t : Texto(p?["summary"])))
            : "";
    }

    private static async Task<string> Una(Conexion c, string mensaje, int tope, CancellationToken ct, Action? alPensar, Action<string>? alRazonar)
    {
        var chatgpt = c.Tipo == "chatgpt";
        var openrouter = c.Tipo == "openrouter" || (c.Url ?? "").Contains("openrouter.ai");
        object cuerpo;
        if (chatgpt)
        {
            // Su plan: siempre sin guardar y según llega; no admite temperatura ni tope de salida.
            // Si alguien quiere ver lo que piensa, se le pide el resumen de su razonamiento.
            var pedido = new Dictionary<string, object>
            {
                ["model"] = c.Modelo,
                ["input"] = new[] { new { role = "user", content = mensaje } },
                ["store"] = false,
                ["stream"] = true,
            };
            if (alRazonar is not null) pedido["reasoning"] = new { summary = "auto" };
            cuerpo = pedido;
        }
        else
        {
            var d = new Dictionary<string, object>
            {
                ["model"] = c.Modelo,
                ["messages"] = new[] { new { role = "user", content = mensaje } },
                ["stream"] = true,
                ["temperature"] = 0.3,
                // Con holgura: lo que el modelo piensa gasta del mismo tope que la respuesta.
                ["max_tokens"] = tope,
            };
            // Con un modelo gratis saturado, OpenRouter prueba con los siguientes.
            if (openrouter && c.Reserva is { Length: > 0 }) d["models"] = new[] { c.Modelo }.Concat(c.Reserva).Take(3).ToArray();
            cuerpo = d;
        }
        using var pide = new HttpRequestMessage(HttpMethod.Post, chatgpt ? $"{OPENAI}/responses" : (c.Url ?? OPENAI).TrimEnd('/') + "/chat/completions");
        pide.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c.Clave);
        if (openrouter) { pide.Headers.TryAddWithoutValidation("HTTP-Referer", "https://mtgcorner.com"); pide.Headers.TryAddWithoutValidation("X-Title", "MTG Corner"); }
        pide.Content = new StringContent(JsonSerializer.Serialize(cuerpo), Encoding.UTF8, "application/json");
        using var r = await http.SendAsync(pide, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!r.IsSuccessStatusCode) throw DeEstado((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct));

        var texto = new StringBuilder();
        var cortada = false;
        var completa = !chatgpt;
        using var lector = new StreamReader(await r.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        while (await lector.ReadLineAsync(ct) is { } linea)
        {
            if (!linea.StartsWith("data:", StringComparison.Ordinal)) continue;
            var dato = linea[5..].Trim();
            if (dato is "" or "[DONE]") continue;
            JsonNode? j;
            try { j = JsonNode.Parse(dato); } catch { continue; }
            if (j is null) continue;
            if (chatgpt)
            {
                switch (j["type"]?.GetValue<string>())
                {
                    case "response.output_text.delta": texto.Append(j["delta"]?.GetValue<string>()); break;
                    // Lo que va pensando, resumido (sólo si se pidió): cada parte, un párrafo.
                    case "response.reasoning_summary_text.delta":
                    case "response.reasoning_text.delta":
                        if (j["delta"] is JsonValue pensado && pensado.TryGetValue<string>(out var trozoPensado) && trozoPensado.Length > 0) alRazonar?.Invoke(trozoPensado);
                        alPensar?.Invoke();
                        break;
                    case "response.reasoning_summary_part.added": alRazonar?.Invoke("\n\n"); alPensar?.Invoke(); break;
                    case "response.completed": completa = true; break;
                    case "response.incomplete": cortada = true; break;
                    case "response.failed": throw DeEstado(0, new JsonObject { ["error"] = j["response"]?["error"]?.DeepClone() }.ToJsonString());
                    case "error": throw DeEstado(0, new JsonObject { ["error"] = (j["error"] ?? j)?.DeepClone() }.ToJsonString());
                    default: alPensar?.Invoke(); break;
                }
                continue;
            }
            if (j["error"] is { } fallo) throw DeEstado(fallo["code"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0, new JsonObject { ["error"] = fallo.DeepClone() }.ToJsonString());
            var eleccion = j["choices"]?[0];
            if (eleccion?["delta"]?["content"] is JsonValue trozo && trozo.TryGetValue<string>(out var t) && t.Length > 0) texto.Append(t);
            else
            {
                alPensar?.Invoke();
                if (alRazonar is not null && Razonado(eleccion?["delta"]) is { Length: > 0 } razonado) alRazonar(razonado);
            }
            if (eleccion?["finish_reason"] is JsonValue fin && fin.TryGetValue<string>(out var motivo) && motivo == "length") cortada = true;
        }
        if (cortada) throw new ErrorIa("cortada");
        if (!completa && texto.Length == 0) throw new ErrorIa("red", "the stream ended early");
        if (texto.Length == 0) throw new ErrorIa("vacia");
        return texto.ToString();
    }

    /// <summary>
    /// El objeto JSON de una respuesta, leído con manga ancha: los modelos
    /// pequeños lo envuelven en ```json, le ponen texto delante o detrás, o dejan
    /// una coma de más. null si no hay manera.
    /// </summary>
    internal static JsonObject? LeerJson(string crudo)
    {
        var s = Regex.Replace(crudo, @"<think>[\s\S]*?</think>", "").Trim();
        var i = s.IndexOf('{');
        var f = s.LastIndexOf('}');
        if (i < 0 || f <= i) return null;
        s = s[i..(f + 1)];
        foreach (var intento in new[] { s, Regex.Replace(s, @",\s*([}\]])", "$1") })
        {
            try { if (JsonNode.Parse(intento, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is JsonObject o) return o; }
            catch { /* el siguiente intento */ }
        }
        return null;
    }

    /// <summary>La clave del texto (Textos.cs) que explica un fallo a la persona.</summary>
    internal static string TextoDeError(ErrorIa e) => e.Codigo switch
    {
        "caducada" => "ia_error_caducada",
        "saldo" => "ia_error_saldo",
        "cupo" => "ia_error_cupo",
        "cupo_chatgpt" => "ia_error_cupo_chatgpt",
        "no_elegible" => "ia_error_no_elegible",
        "region" => "ia_error_region",
        "denegado" => "ia_error_denegado",
        "red" => "ia_error_red",
        "sin_conexion" => "ia_error_sin_conexion",
        _ => "ia_error_otro",
    };
}
