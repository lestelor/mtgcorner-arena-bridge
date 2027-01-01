using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MtgCornerArenaBridge;

/// <summary>
/// LA CONEXIÓN CON LA PÁGINA (2.2.0, 2027-01-01). El usuario, tras probar lo de
/// copiar y pegar: «¿se te ocurre algo más fácil, como sincronizar con la web?
/// ¿y que el usuario desde la web pueda seleccionar el mazo?... lo veo un poco
/// complicado».
///
/// El constructor de mazos de mtgcorner.com, abierto en ESTE ordenador, le
/// pregunta al programa qué mazos tiene y se trae el elegido, con la colección
/// y los comodines si la persona deja marcadas sus casillas. Va del programa al
/// navegador sin salir del ordenador: ni cuenta, ni servidor nuestro en medio.
///
/// QUIÉN PUEDE PREGUNTAR. Cualquier página abierta en el navegador puede
/// intentar hablar con 127.0.0.1, así que aquí sólo se contesta si:
///   · la petición entra por 127.0.0.1 (no se escucha en la red);
///   · el navegador dice que la hace mtgcorner.com (Origin, que una página no
///     puede falsear);
///   · y va dirigida a 127.0.0.1 o localhost (Host): un dominio ajeno que
///     apuntara a 127.0.0.1 se queda fuera.
/// Lo demás recibe un 403 vacío, que no dice ni qué programa es. Sólo se lee:
/// desde la página no se puede cambiar, borrar ni ejecutar nada. Y se apaga en
/// Opciones (<see cref="Ajustes.WebLee"/>).
///
/// DOS PROCESOS, UN SOLO ESCUCHADOR. El de fondo y la ventana lo intentan los
/// dos y se turnan con un mutex: si el que escucha se cierra, entra el otro.
/// </summary>
internal static partial class Program
{
    /// <summary>
    /// Las puertas donde la página busca el programa (lib/companion.ts de la
    /// web: si cambian aquí, cambian allí). Separadas entre sí porque Windows
    /// reserva bloques enteros de cien.
    /// </summary>
    private static readonly int[] PUERTAS_WEB = [47615, 38472, 29351];

    private static int conexionEncendida;
    /// <summary>De quién es el turno de escuchar. En un campo, para que no se suelte solo.</summary>
    private static Mutex? turnoDeEscuchar;
    /// <summary>La colección sale de la memoria de Arena: de una en una.</summary>
    private static readonly SemaphoreSlim turnoDeColeccion = new(1, 1);
    /// <summary>Lo puesto en Opciones en este proceso; null, lo que diga ajustes.json.</summary>
    private static bool? webLee;

    /// <summary>¿Se deja a la página leer los mazos? Se mira en cada petición. De salida, sí; si el fichero no se entiende, no.</summary>
    internal static bool CasaWebLee()
    {
        try
        {
            return !File.Exists(FicheroAjustes) || (JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(FicheroAjustes), JsonOpciones)?.WebLee ?? true);
        }
        catch { return false; }
    }

    internal static void CasaPonerWebLee(bool deja) => CambiarAjuste(() => webLee = deja);

    /// <summary>Empieza a escuchar, o se queda esperando su turno. Una vez por proceso.</summary>
    internal static void EncenderConexionWeb()
    {
        if (Interlocked.Exchange(ref conexionEncendida, 1) == 1) return;
        new Thread(EscucharALaWeb) { IsBackground = true, Name = "conexion-web" }.Start();
    }

    private static void EscucharALaWeb()
    {
        try
        {
            turnoDeEscuchar = new Mutex(false, @"Local\MtgCornerArenaConexionWeb");
            // El otro proceso se cerró sin soltarlo: el turno pasa igual.
            try { turnoDeEscuchar.WaitOne(); } catch (AbandonedMutexException) { }
        }
        catch { return; }
        while (true)
        {
            TcpListener? escucha = null;
            foreach (var puerta in PUERTAS_WEB)
            {
                try
                {
                    var esta = new TcpListener(IPAddress.Loopback, puerta);
                    esta.Start();
                    escucha = esta;
                    break;
                }
                catch (SocketException) { /* ocupada: la siguiente */ }
            }
            if (escucha is null) { Thread.Sleep(20_000); continue; }
            try
            {
                while (true)
                {
                    var cliente = escucha.AcceptTcpClient();
                    _ = Task.Run(() => ContestarALaWeb(cliente));
                }
            }
            catch { /* el sistema cerró la escucha (al suspender, por ejemplo): se abre otra */ }
            try { escucha.Stop(); } catch { }
            Thread.Sleep(2_000);
        }
    }

    private static async Task ContestarALaWeb(TcpClient cliente)
    {
        using (cliente)
        {
            try
            {
                var flujo = cliente.GetStream();
                using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                if (await LeerPeticion(flujo, plazo.Token) is not { } p) return;
                var puerta = ((IPEndPoint)cliente.Client.LocalEndPoint!).Port;
                var origen = p.Cabeceras.GetValueOrDefault("Origin") ?? "";
                var destino = p.Cabeceras.GetValueOrDefault("Host") ?? "";
                if (!EsNuestraPagina(origen) || (destino != $"127.0.0.1:{puerta}" && destino != $"localhost:{puerta}"))
                {
                    await Responder(flujo, "403 Forbidden", null, null);
                    return;
                }
                if (p.Metodo == "OPTIONS") { await Responder(flujo, "204 No Content", origen, null); return; }
                if (p.Metodo != "GET") { await Responder(flujo, "405 Method Not Allowed", origen, null); return; }

                var corte = p.Destino.IndexOf('?');
                var ruta = corte < 0 ? p.Destino : p.Destino[..corte];
                if (ruta is not ("/hola" or "/mazo")) { await Responder(flujo, "404 Not Found", origen, new JsonObject { ["error"] = "ruta" }); return; }
                // Apagada en Opciones: se dice eso y nada más, para que la página pueda explicarlo.
                if (!CasaWebLee())
                {
                    await Responder(flujo, "200 OK", origen, new JsonObject { ["mtgcorner_arena"] = 1, ["programa"] = VersionPublica, ["permitido"] = false });
                    return;
                }
                var cuerpo = ruta == "/hola" ? ParaElegir() : await LoElegido(ParametrosDe(corte < 0 ? "" : p.Destino[(corte + 1)..]));
                await Responder(flujo, cuerpo is null ? "404 Not Found" : "200 OK", origen, cuerpo ?? new JsonObject { ["error"] = "mazo" });
            }
            catch { /* el navegador se fue a medias */ }
        }
    }

    private static bool EsNuestraPagina(string origen) =>
        origen is "https://mtgcorner.com" or "https://www.mtgcorner.com" || origen == Sitio;

    private sealed record PeticionWeb(string Metodo, string Destino, Dictionary<string, string> Cabeceras);

    /// <summary>La petición hasta la línea en blanco. Más de 16 KB, o algo que no es HTTP, no es nuestra página: null.</summary>
    private static async Task<PeticionWeb?> LeerPeticion(NetworkStream flujo, CancellationToken ct)
    {
        var buffer = new byte[16_384];
        var leido = 0;
        while (leido < buffer.Length)
        {
            var n = await flujo.ReadAsync(buffer.AsMemory(leido), ct);
            if (n == 0) return null;
            leido += n;
            var texto = Encoding.ASCII.GetString(buffer, 0, leido);
            var fin = texto.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (fin < 0) continue;
            var lineas = texto[..fin].Split("\r\n");
            var primera = Regex.Match(lineas[0], @"^([A-Z]+) (/\S*) HTTP/1\.[01]$");
            if (!primera.Success) return null;
            var cabeceras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var linea in lineas.Skip(1))
            {
                var dos = linea.IndexOf(':');
                if (dos > 0) cabeceras[linea[..dos].Trim()] = linea[(dos + 1)..].Trim();
            }
            return new PeticionWeb(primera.Groups[1].Value, primera.Groups[2].Value, cabeceras);
        }
        return null;
    }

    private static Dictionary<string, string> ParametrosDe(string consulta)
    {
        var parametros = new Dictionary<string, string>();
        foreach (var par in consulta.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = par.Split('=', 2);
            parametros[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
        }
        return parametros;
    }

    /// <summary>Contesta y cierra. Sin <paramref name="origen"/> no van los permisos del navegador: la página que preguntó no puede leer nada.</summary>
    private static async Task Responder(NetworkStream flujo, string estado, string? origen, JsonObject? cuerpo)
    {
        var datos = cuerpo is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(cuerpo.ToJsonString(
            new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        var cabecera = new StringBuilder($"HTTP/1.1 {estado}\r\n");
        if (origen is not null)
            cabecera.Append($"Access-Control-Allow-Origin: {origen}\r\nAccess-Control-Allow-Methods: GET\r\nAccess-Control-Allow-Headers: content-type\r\nAccess-Control-Allow-Private-Network: true\r\nVary: Origin\r\n");
        if (datos.Length > 0) cabecera.Append("Content-Type: application/json; charset=utf-8\r\n");
        cabecera.Append($"X-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nContent-Length: {datos.Length}\r\nConnection: close\r\n\r\n");
        using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await flujo.WriteAsync(Encoding.ASCII.GetBytes(cabecera.ToString()), plazo.Token);
        if (datos.Length > 0) await flujo.WriteAsync(datos, plazo.Token);
        await flujo.FlushAsync(plazo.Token);
    }

    /// <summary>
    /// «/hola»: los mazos que hay para elegir, sin sus cartas. <c>arena</c> dice
    /// si el juego está en este ordenador: sin él no hay colección ni comodines
    /// que ofrecer.
    /// </summary>
    private static JsonObject ParaElegir()
    {
        var mazos = MazosJuntos(MazosVistosDelDisco());
        var extra = Extra(mazos.SelectMany(m => m.Cartas).Select(c => c.Grp));
        return new JsonObject
        {
            ["mtgcorner_arena"] = 1,
            ["programa"] = VersionPublica,
            ["permitido"] = true,
            ["arena"] = HayBaseDeCartas,
            ["mazos"] = new JsonArray(mazos.Select(m => (JsonNode)new JsonObject
            {
                ["nombre"] = m.Nombre,
                ["cartas"] = m.Cartas.Sum(c => c.N),
                ["formato"] = FormatoDe(m, extra) is { Length: > 0 } f ? f : null,
                ["propio"] = m.Propio,
            }).ToArray()),
        };
    }

    /// <summary>
    /// «/mazo?nombre=…&amp;propio=1&amp;coleccion=1&amp;comodines=1»: el paquete de
    /// siempre (<see cref="PaqueteParaElConstructor"/>) con sólo lo pedido. Sin
    /// nombre, la colección y los comodines para un mazo nuevo. Los combos no
    /// van: la web los busca ella. La colección, como en el creador: la de Arena
    /// si está abierto o la última guardada, sin el aviso de administrador de
    /// Windows, que saldría por sorpresa encima del navegador. Null: no hay un
    /// mazo que se llame así.
    /// </summary>
    private static async Task<JsonObject?> LoElegido(Dictionary<string, string> pedido)
    {
        MazoUnido? mazo = null;
        if (pedido.GetValueOrDefault("nombre") is { Length: > 0 } nombre)
        {
            var mazos = MazosJuntos(MazosVistosDelDisco()).Where(m => m.Nombre == nombre).ToList();
            var propio = pedido.GetValueOrDefault("propio") != "0";
            mazo = mazos.Find(m => m.Propio == propio) ?? mazos.FirstOrDefault();
            if (mazo is null) return null;
        }
        var extra = Extra((mazo?.Cartas ?? []).Select(c => c.Grp));

        JsonArray? coleccion = null;
        if (pedido.GetValueOrDefault("coleccion") == "1")
        {
            await turnoDeColeccion.WaitAsync();
            try
            {
                if (await ColeccionDeCasa() is { Count: > 0 } tengo)
                    coleccion = new JsonArray(tengo.OrderBy(c => c.Key, StringComparer.OrdinalIgnoreCase).Select(c => (JsonNode)new JsonArray(c.Value, c.Key)).ToArray());
            }
            finally { turnoDeColeccion.Release(); }
        }
        return new JsonObject
        {
            ["mtgcorner_arena"] = 1,
            ["programa"] = VersionPublica,
            ["permitido"] = true,
            ["creado"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["idioma"] = Textos.Idioma,
            ["formato"] = mazo is not null && FormatoDe(mazo, extra) is { Length: > 0 } f ? f : null,
            ["mazo"] = new JsonObject
            {
                ["nombre"] = mazo?.Nombre ?? "",
                ["comandante"] = mazo is null ? null : ComandanteDe(mazo, extra),
                ["cartas"] = new JsonArray((mazo?.Cartas ?? []).Select(c => (JsonNode)new JsonObject { ["n"] = c.N, ["nombre"] = c.Nombre }).ToArray()),
            },
            ["comodines"] = pedido.GetValueOrDefault("comodines") == "1" ? ComodinesDelRegistro() : null,
            ["coleccion"] = coleccion,
        };
    }

    /// <summary>Taller: escucha <paramref name="segundos"/> segundos y acaba. Lo usa la compilación de GitHub para preguntarle de verdad.</summary>
    private static int ProbarConexion(int segundos)
    {
        EncenderConexionWeb();
        Console.WriteLine($"listening on 127.0.0.1 ({string.Join(", ", PUERTAS_WEB)}) for {segundos} s");
        Thread.Sleep(TimeSpan.FromSeconds(segundos));
        return 0;
    }
}
