# El companion autónomo: encargo para terminarlo

Escrito el 2026-12-31 en un ordenador que no puede compilar ni probar en partida.
Lo termina quien trabaje en el que tiene el SDK de .NET y Arena.

Este fichero está sólo en la rama `autonomo`. **En `master` no se sube nada de esto hasta que esté probado:**
cada subida a `master` republica el `.exe` que descarga la gente.

## 1. Qué se quiere

Hasta el 2026-12-24 el programa era un cliente fino: mandaba la mesa a nuestra web y la web preguntaba a una IA
que pagábamos nosotros. Esa puerta está cerrada (contesta 410) y el programa publicado ya no aconseja a nadie.

La versión autónoma hace lo mismo sin nuestra web:

- El programa monta él mismo la pregunta y se la hace **a la IA de la persona**.
- Sin cuenta nuestra, sin vinculación, sin servidor nuestro. Los datos se quedan en su ordenador.
- **Versión 1: sólo el consejo de turno y el mulligan.** Lo demás (draft, resumen de partida, comandante rival,
  combos, sinergias, estadísticas, importación) se queda fuera o apagado.

El mismo planteamiento ya funciona en la web con el constructor de mazos (mtgcorner.com/deck-builder),
probado por el dueño con su cuenta de OpenRouter el 2026-12-31.

## 2. Cómo pone la persona su IA

Tres maneras, en este orden en la pantalla. Las tres acaban en lo mismo: una función que recibe unas
instrucciones y un mensaje, y devuelve el texto según llega. Conviene una sola interfaz con tres clases.

### 2.1 Continuar con ChatGPT

Para quien paga ChatGPT Plus o Pro. Usa su plan, sin claves. OpenAI lo permite sin pedir permiso a los programas
de código abierto que corren en el ordenador de la persona, y éste lo es (GPLv3).
Documentación: developers.openai.com/siwc/token-sharing-open-source (leída el 2026-12-31).

1. **Identificador del ordenador.** Antes de la primera entrada, crear una vez y guardar `ext_agent_host_id`:
   `urn:uuid:` seguido de un UUIDv4. No es un secreto, pero tiene que ser siempre el mismo en ese ordenador.
2. **Escuchar en local.** Abrir un servidor en `http://127.0.0.1:<puerto>/auth/callback`. Tiene que ser
   `127.0.0.1`, no `localhost`. El puerto puede cambiar de una vez a otra. La ruta no.
3. **Abrir el navegador** en `https://auth.openai.com/api/accounts/authorize` con:
   - `client_id=dynamic_agent_client` la primera vez. Las siguientes, el identificador que nos dieron.
   - `agent_name_hint=MTG Corner Arena Companion` sólo la primera vez.
   - `ext_agent_host_id`, `response_type=code`, `redirect_uri` (la de arriba, exacta).
   - `scope=openid profile email offline_access resource.invoke chatgpt.tokens.use.direct`
   - `resource=https://api.openai.com/v1`
   - `state` y `nonce` nuevos cada vez, `code_challenge_method=S256` y `code_challenge` (PKCE).
4. **Al volver:** comprobar `state`. La primera vez la vuelta trae `client_id` (empieza por `oaiapp_`): ése es el
   que se guarda, no `dynamic_agent_client`. Si trae `error=access_denied`, parar.
5. **Canjear el código:** POST con formulario a `https://auth.openai.com/api/accounts/oauth/token` con
   `grant_type=authorization_code`, el `client_id` que nos dieron, `code`, `code_verifier`, el mismo
   `redirect_uri` y el mismo `resource`. Sin secreto.
6. **Comprobar** la firma del `id_token` con las claves públicas de OpenAI, el emisor, la audiencia (nuestro
   `client_id`), la caducidad y el `nonce`. Y que entre los permisos concedidos esté `chatgpt.tokens.use.direct`:
   sin él no se puede usar el plan.
7. **Guardar** en `%AppData%\MtgCornerArenaBridge`, protegido con DPAPI (`ProtectedData`): `client_id`,
   `ext_agent_host_id`, `id_token`, `access_token`, `refresh_token`, permisos y cuándo caduca.
8. **Renovar** poco antes de caducar: mismo sitio, `grant_type=refresh_token`, el `client_id` que nos dieron, el
   `refresh_token` y `resource`. El `refresh_token` cambia cada vez: guardar el nuevo.
9. **Modelos:** `GET https://api.openai.com/v1/models` con `Authorization: Bearer <access_token>`. Enseñar los de
   `visibility: "list"`, con `display_name`, y usar su `slug`.
10. **Preguntar:** `POST https://api.openai.com/v1/responses` con `model`, `input` (lista de mensajes),
    `instructions` para las instrucciones, y **siempre `store: false` y `stream: true`**. No mandar
    `temperature` ni `max_output_tokens`. El texto llega en los eventos `response.output_text.delta` y acaba con
    `response.completed`. Un `response.failed` es un fallo.
11. **Errores que hay que decir claro, sin reintentar a ciegas:**
    - 403 con `subscription_sharing_user_not_eligible`: su cuenta no puede usar el plan aquí.
    - 403 por región: **sin comprobar si funciona desde España.** Es lo primero que hay que probar.
    - 429 con `subscription_sharing_usage_limit_exceeded`: ha gastado su cupo. Enlazar a chatgpt.com/settings/usage.
12. El botón se llama **Continue with ChatGPT**, con el logotipo de ChatGPT, según sus normas de marca.

### 2.2 OpenRouter

Para quien no paga ChatGPT. Tiene modelos gratis. Es lo que mejor ha ido en la web.
Documentación: openrouter.ai/docs (OAuth PKCE).

1. Crear `code_verifier` y `code_challenge` (S256).
2. Abrir `https://openrouter.ai/auth?callback_url=http://localhost:<puerto>/callback&code_challenge=<…>&code_challenge_method=S256&key_label=MTG%20Corner%20Arena`.
   Aquí sí vale `localhost`, en cualquier puerto. Añadir un `state` propio en el `callback_url` y comprobarlo.
   Si no se puede escuchar en local, se quita `callback_url`: OpenRouter enseña el código y la persona lo pega.
3. Vuelve con `?code=`. Canjear: `POST https://openrouter.ai/api/v1/auth/keys` con JSON
   `{ code, code_verifier, code_challenge_method: "S256" }`. Devuelve `{ key }`. No caduca.
4. Modelos: `GET https://openrouter.ai/api/v1/models`. Los gratis acaban en `:free`.
5. Preguntar: `POST https://openrouter.ai/api/v1/chat/completions`, formato de OpenAI, con `stream: true`.
   Cabeceras `HTTP-Referer: https://mtgcorner.com` y `X-Title: MTG Corner`.
6. Con un modelo gratis, mandar además `models: [elegido, otro, otro]`: si el primero está saturado, prueba con
   los siguientes. Pasa a menudo.
7. Cuenta gratuita: unas 50 peticiones al día a los modelos gratis, 1.000 si alguna vez compró 10 $.
   **Ojo: un consejo por turno gasta ese cupo en una o dos partidas.** Hay que decirlo en la pantalla y, mejor,
   pedir consejo sólo cuando la persona lo pulse, no en cada turno.

### 2.3 Su propia clave

Una casilla para pegar una clave y, si hace falta, la dirección del servicio. Con el formato de OpenAI
(`/chat/completions`) sirve para OpenAI, OpenRouter y cualquier servicio compatible. Guardarla con DPAPI.

No ofrecer la clave gratuita de Gemini: las condiciones de Google no dejan dársela a usuarios de Europa.

## 3. Lo aprendido con el constructor de mazos de la web

Está en el repositorio de la web (`lib/iaVisitante.ts`, `lib/mazo.ts`, `app/components/ConstructorMazos.tsx`).
Vale igual aquí:

- **Los modelos piensan un rato antes de escribir.** Ese pensamiento llega aparte (en OpenRouter,
  `delta.reasoning`, `delta.reasoning_content` o `delta.reasoning_details`). Si no se enseña algo mientras tanto,
  parece que el programa se ha colgado. En partida importa más: el consejo tiene que llegar antes de que pase el turno.
- **Los modelos pequeños no respetan el formato.** No fiarse de que devuelvan JSON limpio: leer con tolerancia y
  comprobar lo que dicen contra los datos de verdad (aquí, la mesa y la mano).
- **Los errores, traducidos:** 401 (la conexión ha caducado: volver a conectar), 402 (sin saldo), 429 (saturado
  o sin cupo: probar otro modelo).
- **La pregunta, en inglés,** pidiendo la respuesta en el idioma de la persona: los modelos pequeños la siguen mejor.

## 4. Lo que hacía nuestro servidor

El detalle, con los textos exactos que se mandaban a la IA, está en `AUTONOMO-servidor.md`, en esta misma rama.

Lo que más complica pasarlo al programa, por orden de importancia:

- **El programa sólo sabe los nombres de las cartas.** `BaseArena.cs` lee el número de carta, el nombre en inglés,
  la edición y el número. No lee coste, tipo, texto ni fuerza, y toda la lógica del consejo trabaja con esos datos
  tal como los da Scryfall. Dos caminos: pedírselos a Scryfall desde el programa (`/cards/collection` por nombre,
  sin clave, como mucho dos peticiones por segundo, guardando lo bajado en disco) o sacarlos de la base de Arena.
  Lo segundo está sin comprobar: hay que mirar en un ordenador con Arena si esa base trae esos campos.
- **El programa no arranca sin la vinculación con la web** (`Program.cs` ~1298). De ahí saca también el idioma.
  Hace falta otra entrada: sin cuenta, con el idioma del sistema o elegido en la pantalla.
- **Las cuentas del mulligan también pedían datos a la web** (`cartasDelMazoActual`, `Program.cs` ~2868). Sin
  ellos supone un 40 % de tierras. Hay que llenarlas con la misma fuente de cartas que el consejo.
- **Unas 1.100 líneas a pasar enteras** (las dos rutas, `mesaConsejo.ts`, `tonoEntrenador.ts` y `brawl.ts`) y
  trozos de otros seis ficheros. Se quedan fuera en la versión 1, porque dependían de tablas nuestras: el plan
  del mazo, el plan contra el rival, el mazo probable del rival, los combos y el aprendizaje.
- **La llamada era un solo mensaje**, pidiendo JSON, con un tope de 1.500 palabras de respuesta (1.200 en el
  mulligan) que incluye lo que el modelo piensa. Si salía cortada, el servidor repetía con el doble.
- **El mulligan espera a la IA sólo 8 segundos** (`Program.cs` ~2700). La IA de la persona puede tardar más.
- **Al guardar los ajustes se reescribe el fichero entero** desde variables fijas (`Program.cs` ~2314): un campo
  nuevo para la conexión de la IA hay que añadirlo ahí o se pierde.
- **En C#, las expresiones regulares van en cadenas `@"..."`.** En una cadena normal `\b` es un carácter de
  retroceso, y compila igual.

El código original ya no está en la web, pero sí en su historial. Desde el repositorio de la web:

```
git show f045f45^:app/api/mtga-device/consejo/route.ts
git show f045f45^:app/api/mtga-device/mulligan/route.ts
git show f045f45^:lib/mesaConsejo.ts
git show f045f45^:lib/gemini.ts
git show f045f45^:lib/instruccionesEntrenador.ts
git show f045f45^:lib/tonoEntrenador.ts
```

## 5. Orden de trabajo

1. La pantalla de conectar la IA y las tres clases, con una prueba que pregunte "di hola".
2. Probar **Continuar con ChatGPT desde España** con una cuenta Plus. Si da 403 por región, se quita de la
   pantalla y quedan las otras dos.
3. El consejo de turno preguntando a la IA de la persona en vez de a `/api/mtga-device/consejo`.
4. El mulligan. El programa ya calcula uno en local (`TextoMulligan`): la IA sólo lo mejora.
5. Apagar lo que dependía de la web: vinculación (`Vinculo.cs`), importación, estadísticas, paneles de combos.
6. Probar en una partida de verdad. Antes de abrir ventanas de prueba, mirar en el `Player.log` que no hay
   una partida en curso.
7. Publicar por un **canal de prueba**: otra rama y un paso del flujo de GitHub que deje el fichero en un
   release aparte, con otro nombre, sin tocar `latest`. No ejecutar el `.exe` descargado para comprobarlo:
   leer su versión y su huella.

## 6. La página de la web

Ya está hecha y oculta: `mtgcorner.com/arena-companion` (en español, `/es/companion-de-arena`).
Cuenta qué hace el programa, las tres maneras de poner la IA y tiene el sitio de la descarga.

Para anunciarla cuando haya programa, en el repositorio de la web, fichero `lib/featureFlags.ts`:

- `DESCARGA_COMPANION`: la dirección del `.exe`.
- `COMPANION_ANUNCIADO = true`: la mete en el menú de Herramientas y en el mapa del sitio.

Si la versión final hace algo distinto de lo que dice la página, cambiar sus textos
(`_local/scripts/textos-companion-2026-12-31.mjs`, en los ocho idiomas).

## 7. Estado (2026-12-31, en el ordenador con el SDK de .NET y Arena)

Hecho en la rama `autonomo`, compila y probado sin partida:

- **Los datos de carta salen de la base de Arena, sin red** (`CartasLocales.cs`). Comprobado: la base trae coste
  (`OldSchoolManaText`), tipos, fuerza y cada habilidad en inglés con la redacción de Scryfall. No hace falta Scryfall.
- **Las cuentas** (`MesaConsejo.cs`): `lib/mesaConsejo.ts` pasado entero.
- **La IA de la persona** (`Ia.cs`): las tres maneras, guardado con DPAPI en `ia.dat`, lectura según llega,
  repetición con el doble si sale cortada y JSON leído con tolerancia.
- **Consejo de turno y mulligan** (`ConsejoLocal.cs`), con los textos del servidor.
- **Entradas** (`Autonomo.cs`): sin argumentos, la ventana de configuración; `--residente`, el modo de fondo.
  El programa de antes queda detrás de `--clasico`. Tres modos de consejo: cada turno, al pedirlo, apagado.
- **Talleres:** `--probar-cartas <grp…>`, `--probar-ia`, `--probar-turno mano=… mia=… rival=… [preguntar]`.
- **Canal de prueba:** `.github/workflows/companion.yml` publica `MtgCornerArenaCompanion.exe` en el release
  `companion` (pre-release) al subir esta rama. No toca `latest`.

Falta: probar las tres conexiones con cuentas de verdad (sobre todo ChatGPT desde España), una partida entera,
y poner la descarga en la web (`DESCARGA_COMPANION` y `COMPANION_ANUNCIADO`).

Probado por el dueño el 2026-12-31 en partida: **Continue with ChatGPT funciona desde España** (plan de pago,
respuesta en unos 2 s). Tras su prueba: el consejo anterior se queda a la vista junto al nuevo, una respuesta
sólo se descarta si hay otra pregunta más nueva, y dos filas nuevas en la columna copian la colección y los
mazos vistos como texto (portapapeles y Documentos\MTG Corner). Taller: `--probar-exportar`.

## 8. Versión 2.1 (2026-12-31): combos, sinergias y sus avisos, sin nuestra web

`AmenazasLocales.cs`. Las sinergias del rival se deducen del texto de las cartas (reglas de `lib/sinergias.ts`,
sin las que daban falsos avisos) y llevan una explicación fija en los ocho idiomas. Los combos del rival y los
propios se preguntan a Commander Spellbook (`find-my-combos`, público y sin clave): se mandan sólo nombres de
cartas, con caché por conjunto de cartas y seis segundos entre preguntas, y cada panel enlaza a su página. La
frase de qué hace un combo la escribe la IA de la persona, sólo con el consejo en «cada turno». Los avisos y los
paneles son los de siempre (`VigilarAmenazas`, `VigilarMisCombos`). Taller: `--probar-amenazas mesa=… [mio]`.

## 9. Versión 2.1, segunda tanda (2027-01-01): parece un programa

Todo pedido por el dueño mientras lo probaba en partida.

- **La configuración es una ventana con los personajes** (`Asistente.cs`), no la ventana negra: bienvenida,
  conectar la IA, elegir modelo, probarla, elegir entrenador, dónde instalar y final. El programa pasa a
  `WinExe`; la consola de antes queda en `--consola`. Ver un paso sin cambiar nada: `--probar-asistente [Paso]`.
- **Se instala.** El paso "Instalar" propone la carpeta de programas del usuario (LocalAppData/Programs/MTG
  Corner Arena Companion), que se puede sobrescribir. Al terminar se copia ahí el ejecutable, se deja un acceso
  en el menú Inicio y el arranque con Windows apunta a esa copia (`Instalar`, en `Autonomo.cs`). La carpeta
  queda en los ajustes (`carpetaInstalacion`). Taller: `--probar-instalar <carpeta>`.
- **Las listas, dentro**: "Copiar mi colección" y "Copiar mis mazos" guardan en la subcarpeta `Lists` de la
  instalación (sin instalar, en Descargas).
- **El mazo, carta a carta, fuera de partida** (`MazoLocal.cs`): vuelve la fila "Mejorar «mazo»", que se
  despliega con las cartas (con su ilustración) y cada una abre la ventana de siempre con dos pestañas: los
  combos en los que entra (Commander Spellbook) y sus sinergias (las mismas reglas de los avisos, como búsquedas
  de Scryfall). Sobre cada carta, cuántas llevas en el mazo. Taller: `--probar-mazo <grp> [formato]`,
  `--probar-mazo reglas`, `--probar-mazo fotos`.
- **Las fotos de los avisos**: Scryfall contesta 400 a lo que llega sin cabecera `Accept`, y por eso el aviso de
  una sinergia salía sin cartas. Arreglado en `BajarImagen`, y todo lo de su API pasa por un turno de dos por
  segundo (`MazoLocal.TurnoScryfall`). Una búsqueda que Scryfall ignora ("warnings") cuenta como fallo.
- **El consejo dice qué elegir**: el color o el tipo de una tierra que lo pide, qué criatura sacrificar, qué
  descartar (`CHOICES RULE`, en `ConsejoLocal.cs`).
- **Registro**: cada consejo se apunta en AppData/MtgCornerArenaBridge/consejos.log.
- **El constructor de la web**: la fila "Abrir en el creador de mazos inteligente" prepara un paquete (mazo,
  comodines, colección y combos a una carta), lo copia y abre el constructor con `#arena`. ESCONDIDA hasta que
  la web sepa recibirlo (`CONSTRUCTOR_LISTO`, en `Autonomo.cs`; para probar, `MTGCORNER_CONSTRUCTOR=1`). El
  formato y lo que falta en la web, en `CONSTRUCTOR-ARENA.md` del repositorio `cards`. Taller:
  `--probar-constructor <fichero>`.

## 10. Versión 2.1, tercera tanda (2027-01-01, tarde): la ventana del programa y los consejos en filas

Pedido por el dueño tras instalarlo y jugar con él.

- **Abrir el programa ya no repite el asistente** (`Casa.cs`, `AbrirPrograma`). La primera vez se configura;
  después, desde el menú Inicio, el escritorio o la fila de la IA de la columna sale SU VENTANA, con el
  entrenador elegido de anfitrión: mis mazos, guardar y copiar de Arena, entrenador, IA y opciones. Sólo hay
  una ventana (`Asistente.AlFrente`). Si lo que se abre es una copia más nueva que la instalada (una descarga),
  antes sustituye a la instalada y relanza el de fondo. La copia de desarrollo (con su .dll al lado) nunca se
  instala (`SeBastaSolo`).
- **Dos procesos, un fichero de ajustes.** La ventana escribe en `ajustes.json` releyéndolo antes
  (`CambiarAjuste`) y el de fondo lo recoge cada dos segundos y medio (`VigilarAjustesDeFuera`): cambiar de
  entrenador o de modo de consejo en la ventana se nota en la partida sin reiniciar nada.
- **Mis mazos**: los que el programa ha visto (`mazos-arena.json`). En la ficha de cada uno: copiarlo para
  importarlo en Arena, ver sus combos (enteros y a una carta, Commander Spellbook, una pregunta por mazo y
  citado), **comprarlo en papel** en TCGplayer, Card Kingdom y Mana Pool (los enlaces de lista entera de la web,
  con su afiliado; sin tierras básicas ni cartas que sólo existen en Arena; las direcciones largas se abren con
  una página puente en la carpeta temporal) y, con `CONSTRUCTOR_LISTO`, mejorarlo en la web.
- **Guardar y copiar de Arena**: la colección, los mazos y AHORA LOS COMODINES (`GuardarListas`), a la carpeta
  `Lists` y al portapapeles. En la columna son UNA fila, "Copiar de Arena", con tres botones (pulsar la fila lo
  copia todo), y el aviso dice que está guardado en el programa y que hay copia como texto en el portapapeles.
- **Opciones**: arranque con Windows, acceso directo en el escritorio (también casilla en el último paso de la
  primera vez), cuándo hay consejo, carpeta y versión.
- **Consejos y avisos en filas** (`Superposicion.CuerpoEnFilas`: una línea "ETIQUETA, tabulador, valor" se
  pinta en dos columnas): TIERRA, JUEGA, ATACA, POR QUÉ; en la mano, DECISIÓN, AL FONDO, MANO, POR QUÉ, CUENTAS;
  en los combos, CARTAS, FALTA, HACE, CÓMO. Siempre lo mismo en el mismo sitio.
- **El número del turno es el tuyo**, no el de Arena, que cuenta los de los dos: `(mesa.Turno + 1) / 2`.
- **Las fotos de los combos**: Commander Spellbook las da en WebP y GDI+ no lo lee. Ahora salen de Scryfall por
  nombre (`MazoLocal.ConFotosDeScryfall`, `FotosDeLosCombos`).
- **Arena te pide elegir** (descartar, sacrificar): `Contexto.TeTocaElegir` lee el `SelectNReq` del registro y
  el entrenador propone cuál y por qué (`EleccionAutonoma`, `ConsejoLocal.Eleccion`). Taller: `--probar-eleccion [ia]`.

Talleres nuevos: `--probar-casa [índice] [combos]` (lo que vería la ventana, por la consola) y, para ver una
pantalla SIN mostrar ninguna ventana, `MTGCORNER_CAPTURA=fichero.png` con `--probar-asistente Paso` (`Inicio`,
`Mazos`, `Mazo:7`, `Combos:7`, `Guardar`, `Opciones`, y `Entrenador:casa` o `Bienvenida:casa`).

Sin probar en una partida ni con el ratón (el dueño estaba jugando): la ventana del programa de punta a punta,
la fila única de copiar en la columna, los avisos en filas y la propuesta de descarte. Comprobado por la
consola y con capturas sin ventana. Pendiente de decidir con el dueño: un mejorador de mazos DENTRO del
programa, con su IA, su colección y sus comodines.

## 11. Versión 2.1, cuarta tanda (2027-01-01, noche): mazos por tipos, creador dentro y avisos que se mueven

Todo en local y SIN SUBIR (rama `autonomo`). Copia de prueba de un solo fichero en `bin/prueba7` (no está en git).
Lo pidió el dueño tras probar la tercera tanda.

**La ventana del programa** (`Asistente.cs`, ahora `partial`, y el fichero nuevo `AsistenteMazos.cs`; los datos
en `Mazos.cs`):

- Se puede **maximizar, minimizar y cambiar de tamaño** (1200 x 760 de salida, mínimo 900 x 580).
- **Inicio con fotos**: seis fichas con un recorte de arte de Scryfall (Mis mazos con la cara del último mazo,
  Mazo nuevo, Guardar y copiar, Entrenador, Mi IA, Opciones) y el crédito del arte al pie.
- **Un mazo, por tipos**: comandante, criaturas, instantáneos, conjuros, artefactos, encantamientos,
  planeswalkers y tierras, en columnas que se reparten solas, con el coste de maná de cada carta. Al pulsar una
  carta sale su foto, su precio y el enlace a su ficha, y se MARCAN las que combinan con ella: punto verde
  (combo completo), ámbar (a una carta) y azul (sinergia, de `AmenazasLocales.DelMazo`). Las que faltan para un
  combo van en un grupo propio al final ("Te falta para un combo"). **La pantalla aparte de combos ya no
  existe**: el dueño vio que con las marcas sobraba.
- **Elegir varias** con su casilla: copiar sólo ésas o comprar sólo ésas. Los botones de compra llevan el
  **logotipo de la tienda** (van dentro del programa, carpeta `tiendas/` y `EmbeddedResource` en el `.csproj`).
- **Mazo nuevo**: pegar una lista (la de Arena, o una carta por línea) o escribir una idea. Los mazos propios se
  guardan en `%AppData%\MtgCornerArenaBridge\mazos-propios.json` y conviven con los de Arena.
- **El creador de mazos, dentro** (`CasaProponer`): con la IA de la persona, su colección y sus comodines.
  Con un mazo hecho propone cambios (cada uno con su porqué, su rareza y si ya tiene la carta; se aceptan de uno
  en uno y se guarda como mazo NUEVO); con menos del 60 % de las cartas o una idea, monta el mazo entero.
  Nunca usa una IA nuestra. Taller: `--probar-creador índice [formato] [idea]`.
- **Guardar y copiar** dice de cada lista cuándo se guardó o que aún no. La carpeta `Lists` sólo tiene ficheros
  después de usar esa pantalla: los mazos del programa no viven ahí.
- Los nombres de Arena con marcas (`<nobr>Spider-Man</nobr>`) se limpian en `BaseArena.Nombres`: rompían las
  fotos y los enlaces de compra.

**Durante la partida**:

- **"Mejorar" y las cartas de la biblioteca abren el programa** en ese mazo (y con esa carta a la vista), en vez
  de una ventanita sobre el juego: `AbrirProgramaEnMazo` deja el recado en `abrir-mazo.txt` y lanza el `.exe`
  con `--abrir-mazo`.
- **El consejo más reciente, arriba**; el anterior baja y queda **apagado pero legible** (`Opciones.Tenue`,
  orden en `Superposicion.Recolocar`).
- **"Pensando" se ve**: puntos que van y vienen, la figura que se mece y una barrita que corre
  (`Opciones.Pensando`), en el consejo del turno, en las elecciones y AHORA TAMBIÉN en la mano inicial desde el
  primer momento.
- **El cementerio cuenta** (el dueño juega con Muldrotha): `Contexto.Mesa.Cementerio`. La pregunta del turno
  lleva el cementerio y una GRAVEYARD RULE cuando un permanente suyo habla de él (o hay cartas que se lanzan
  solas desde ahí), y la de "descarta una carta" lleva el comandante con su texto y el cementerio. Probado con
  la IA: propone "Mulldrifter from the graveyard" y descarta Mindslaver "porque Muldrotha deja volver a lanzarlo".
  Taller: `--probar-turno ... comandante=96286 cementerio=... [preguntar|elegir]`.
- **Un combo deshecho se despide**: si muere una pieza que estaba a la vista, su aviso cambia a "Combo
  deshecho", se apaga y sale deslizándose (`Superposicion.Despedir`, `combosAvisados` en `Program.cs`), y puede
  volver a avisarse si se rehace. Un combo del rival que pasa de "a una carta" a completo ahora vuelve a avisar.
  Los avisos de tus combos también se cierran al acabar la partida. Lo tuyo que está en la pila sigue contando.
- **El mazo del rival, al acabar** (`OfrecerMazoDelRival`): si enseñó ocho cartas o más, un aviso ofrece
  guardarlas como mazo propio y abrirlo en el programa. El mazo se guarda con una idea ("complétalo como el mazo
  conocido al que más se parece") que el creador trae ya escrita. Sólo lo visto en la mesa: no se pregunta a
  ninguna web por su lista. Taller: `--probar-rival` (repasa el registro y dice qué habría ofrecido).

Talleres nuevos: `--probar-avisos` (ENSEÑA los avisos diez segundos: no usarlo con una partida en marcha),
`--probar-rival`, `--probar-abrir`, `--probar-creador`, y los pasos `Nuevo`, `Creador:0`, `Pensando`,
`Propuesta:0` y `Mazo:0:Nombre de carta` de `--probar-asistente`. `MTGCORNER_TAMANO=1536x864` prueba otro tamaño.

Comprobado: compila; capturas sin ventana de todas las pantallas; los avisos, fotografiados en pantalla; el
cementerio y el descarte con la IA; el creador con la IA sobre un mazo de verdad; el mazo del rival con el
registro real. SIN PROBAR por el dueño: nada de esta tanda en una partida, ni la ventana con el ratón (cambiar
de tamaño, pegar un mazo, aceptar cambios y guardar), ni el aviso del mazo del rival al acabar.

Pendiente de hablar: llevar el programa a la tienda de Microsoft (empaquetado MSIX, firmado por la tienda,
arranque con `StartupTask` y sin nuestra instalación ni nuestra actualización; mejor cuando las funciones se
asienten y con la respuesta de SignPath).

## 12. Versión 2.1, quinta tanda (2027-01-01): el maná con condiciones, la ventana por dentro y lo que piensa la IA

Pedido por el dueño tras probar la copia `prueba7`. Todo en local, sin commit.

**Un consejo imposible, arreglado.** El programa aconsejó lanzar un Vampiro con el negro de una Cavern of Souls
que tenía elegido "Elemental". Contaba esa tierra como de cualquier color para cualquier hechizo. Ahora:

- `MesaConsejo.Fuente` separa lo que una tierra da sin condiciones de lo que da "only to cast…", y `Para(carta)`
  dice qué colores le da a ESE hechizo (tipo elegido, legendario, multicolor, criatura o no, subtipo escrito).
- El tipo elegido se lee del registro: anotación `AnnotationType_LinkInfo` con `ChooseLinkType` (`Contexto.EnMesa.Elegido`,
  nombre por `BaseArena.Subtipo`). Sin tipo conocido, ese color NO se cuenta. Una tierra aún en la mano sí vale
  para cualquier criatura (el tipo se elige al entrar).
- A la IA se le escribe tal cual: "Cavern of Souls (C; W/U/B/R/G ONLY to cast a creature spell of the chosen type,
  chosen type: Elemental)".

**La ventana.** El entrenador va siempre arriba (el bocadillo le sale de la cabeza). Con un mazo abierto es un busto
y debajo va la carta que se mira, grande, con "Comprar esta carta" (TCGplayer con nuestra campaña al pulsar la
carta, y los logotipos de Card Kingdom y Mana Pool al lado: dentro del programa no se sabe cuál es más barata).
"Comprarlo en papel" es un enlace. Con cartas marcadas salen "Copiar las N elegidas" y "Copiar para Arena".
"Mazo nuevo" ofrece tres maneras: desde cero con tu IA, a partir de un mazo tuyo, o pegar una lista. Mientras la
IA prepara una propuesta se ve lo que va pensando (`Ia.Preguntar(..., alRazonar)`: en el plan de ChatGPT se pide
`reasoning: { summary: "auto" }` y, si contesta 400, se repite sin él. En los demás servicios se leen
`delta.reasoning`, `reasoning_content` y `reasoning_details`).

**Talleres.** `--probar-mana` (repasa el registro y dice qué era lanzable con cada tipo elegido), `--probar-ia razonar`
(una pregunta corta pidiendo también el razonamiento) y, sobre todo, una guarda: un `--probar-…` que esta versión
no conoce contesta "unknown workshop mode" y sale. Antes caía en "abrir el programa" y traía su ventana al frente
(le pasó al dueño en mitad de una partida).

Comprobado: compila, el turno de su partida ya no da por lanzable el Vampiro, ChatGPT acepta el pedido con
razonamiento y devuelve su resumen, y hay capturas sin ventana de todas las pantallas. Sin probar: los enlaces de compra
en un navegador de verdad.

## 13. Versión 2.1, sexta tanda (2027-01-01, noche): historial, mazos recomendados, la IA en Opciones y el entrenador se cambia pulsándolo

Pedido por el dueño como "los últimos cambios antes de pasarlo al otro ordenador". En local, sin commit.
Copia de prueba: `bin/prueba8`.

**El inicio** tiene seis casillas: Mis mazos, Mazo nuevo, Mazos recomendados, Historial, Guardar y copiar de Arena
y Opciones. "Mi IA" pasa a ser la primera fila de Opciones. El entrenador se cambia con un botón redondo en el
propio personaje (o pulsándolo), en todas las pantallas de la ventana. Al pie de su columna hay un enlace a
mtgcorner.com (la barra de arriba es de Windows y no admite enlaces).

**Historial** (`Historial.cs`, `Contexto.LectorDePartidas`, pantalla en `AsistenteHistorial.cs`). Las partidas se
leen del registro de Arena: la línea de "partida terminada" trae identificador, cola, hora, jugadores y ganador, y
la cabecera "Match to ID" dice quién eres. Se guardan en `%APPDATA%\MtgCornerArenaBridge\partidas.json` (tope 5.000),
sin repetir, con un turno entre procesos. Las apunta el residente al arrancar y cinco segundos después de cada
partida, y la ventana al abrir el historial. Arena sólo conserva dos sesiones, así que lo anterior a instalar esta
versión no se recupera. La pantalla: total con anillo, hoy, racha, rango con seis insignias (se encienden hasta la
clase más alta vista), mazos con su barra y últimas partidas. Pulsar un mazo filtra. Desde un mazo abierto hay una
ficha "Historial 3 - 6" que lleva a sus partidas.

**Mazos recomendados** (`Program.CasaRecomendados`, pantalla en `AsistenteHistorial.cs`). Se elige el tipo de juego
y salen, si los hay: los que más ganan (de la web, con lista: se guardan en el programa y se abren), los tuyos que
mejor te van (del historial: tres partidas o más y ganando la mitad), los populares de Moxfield (sólo enlaces) y,
siempre, seis estilos (agresivo, medio juego, control, combo, rampa, tempo) que monta la IA de la persona con el
creador. ES LO ÚNICO QUE EL PROGRAMA PIDE A NUESTRA WEB, y sólo manda el nombre del formato. Por eso el pie ya no
dice "no se envía nada a MTG Corner" sino "nada tuyo".

El contrato, que LA WEB AÚN NO CUMPLE (esa dirección no existe: hoy contesta 404 y la pantalla se queda con los
estilos y con tus mazos):

```
GET https://mtgcorner.com/api/companion/recomendados?formato=standard|alchemy|pioneer|historic|timeless|brawl|standardbrawl
200, JSON:
{
  "formato": "brawl",
  "actualizado": "2027-01-01T06:00:00Z",
  "ganadores": [
    { "nombre": "…",            obligatorio
      "colores": "BGU",         opcional
      "victorias": 58.4,        opcional, porcentaje de victorias
      "cuota": 4.2,             opcional, porcentaje de los mazos del formato
      "cara": "Nombre de carta", opcional, para la ilustración
      "fuente": "MTGGoldfish",  opcional, se enseña tal cual
      "enlace": "https://…",    opcional (obligatorio si no hay lista)
      "lista": "Commander\n1 …\n\nDeck\n1 …" }   opcional, como la exporta Arena
  ],
  "moxfield": [
    { "nombre": "…", "autor": "…", "gustan": 412, "enlace": "https://moxfield.com/decks/…", "cara": "Nombre de carta" }
  ]
}
```

El programa usa como mucho doce de cada, ignora lo que no conoce, sólo abre enlaces `https://` y, de Moxfield, sólo
los de `moxfield.com`. Se identifica como `MtgCornerArenaCompanion/<versión> (+https://mtgcorner.com)`: no debe
caer en el 403 de robots de `cloudflare/entrada.ts`.

MOXFIELD: su permiso es para enlazar y atribuir. En el programa sólo salen nombre, autor, "me gusta" y el enlace,
con su logotipo. Sus listas ni se importan, ni se guardan, ni se le pasan al creador. Su clave de acceso es un
secreto del servidor de la web y no puede ir en este repositorio, que es público.

**Talleres.** `--probar-historial` (apunta lo del registro, como haría el programa, y lo resume),
`--probar-recomendados [formato]`, la variable `MTGCORNER_RECOMENDADOS=fichero.json` (lee de un fichero en vez de
la web) y los pasos `Historial`, `Historial:mazo`, `Recomendados` y `Recomendados:brawl` de `--probar-asistente`.

Comprobado: compila, el historial lee 15 partidas reales de las dos sesiones en 0,3 s, hay capturas sin ventana del
inicio, Opciones, el mazo abierto, el historial (entero, filtrado y a tamaño mínimo) y los recomendados (sin
datos de la web y con un fichero de prueba) y cada texto tiene sus ocho idiomas. SIN PROBAR: el apunte del residente
al acabar una partida, las pantallas con el ratón (el botón del entrenador, filtrar, guardar un mazo ganador) y la
dirección de la web, que no existe.

**Retoques tras probar `prueba8`** (copia `bin/prueba9`): con un mazo abierto el entrenador sale entero y pequeño,
con la carta debajo (de busto parecía que la carta lo tapaba), y hay un botón "Menú" fijo al pie de su columna en
todas las pantallas menos el inicio. Donde arriba se dice "busto", ya no lo es.

**La mano inicial** (2027-01-01, tras subir la 2.1.0, copia `bin/prueba10`): la fila "AL FONDO" pasa a "DEVUELVE: X (al
fondo de tu biblioteca)", porque el dueño no la reconoció, y las cartas que se pueden jugar como tierra por su otra cara
(`CartasLocales.ValenDeTierra`, LinkedFaceType 10) cuentan como tierra en el veredicto, las probabilidades y la pregunta
a la IA. Taller: `--probar-mano grp,grp,… [mulligans]`.

## 2.1.2 (2027-01-01): la web ya recibe el mazo

- `CONSTRUCTOR_LISTO = true`: el constructor de mtgcorner.com lee el paquete y la dirección de mazos recomendados
  ya contesta.
- «Los que más ganan» sólo se titula así donde la fuente da el porcentaje de victorias (Standard). En los demás
  formatos vienen ordenados por partidas jugadas y el título es «Los más jugados».
- Los combos a una carta ya no recomiendan piezas que no se pueden tener en Arena: además de la base del juego se
  mira si el combo vale en Brawl según Commander Spellbook.
- Al crear un mazo, la idea es opcional: en blanco, la IA elige colores y estrategia con lo que la persona tiene, y el
  mazo se llama como su comandante (o "Mazo nuevo"). Hay casilla para ponerle nombre, también opcional.
- El formato se elige de un toque: en el creador están los siete a la vista (`FilaDeFormatos`, la misma fila de los
  recomendados) y en la ficha de un mazo sale un desplegable. Antes se iba pasando de uno en uno.
- **El creador funciona sin MTG Arena en el ordenador.** Antes descartaba todas las cartas, porque sólo las reconocía
  por la base del juego, y decía "tu IA no me ha dado nada". Ahora las reconoce por Scryfall (está en Arena la que vale
  en Timeless). Sin la colección, que también sale del juego, avisa de que puede llevar cartas que no se tienen.
- **"Mejorarlo en la web" también sin Arena.** El paquete sólo llevaba las cartas con número de Arena, así que desde un
  ordenador sin el juego llegaba vacío. Ahora las demás van por su nombre (`set` y `numero` a null), y el mazo lleva
  además su `formato` apuntado y `mazo.comandante` cuando se sabe (campo nuevo, opcional).
- "Copiar los mazos" incluye también los hechos o pegados en el programa, no sólo los vistos en Arena.

## 2.1.3 (2027-01-01): el nombre de los mazos

- Al acabar de crear un mazo (entero o con cambios) se pregunta qué nombre se le pone y si se guarda (`Paso.Nombre`).
  Viene propuesto el del mazo de partida, el comandante o la idea; Intro lo deja así. El mazo ya está guardado cuando se
  pregunta, para no perder el trabajo de la IA si se cierra la ventana: "No guardarlo" lo borra y vuelve atrás.
- "Cambiar nombre" en la ficha de los mazos del programa (`CasaRenombrar`). Los de Arena se llaman como en el juego.
- La casilla del nombre ya no está en el creador: se preguntaría dos veces.
- "Mejorarlo en la web" está también en la ficha del mazo, no sólo dentro del creador.

## 2.2.0 (2027-01-01): la web se trae los mazos sola

El dueño: "¿se te ocurre algo más fácil, como sincronizar con la web? ¿y que el usuario desde la web pueda seleccionar el
mazo?". Con el programa abierto, el constructor de mtgcorner.com enseña los mazos y se trae el elegido, con la colección
y los comodines si se dejan marcados. Está en `ConexionWeb.cs`, y la parte de la web en `lib/companion.ts`.

- **Cómo.** El programa escucha en `127.0.0.1`, puertas 47615, 38472 y 29351 (la primera libre). Lo hacen el residente y
  la ventana, por turnos (mutex `Local\MtgCornerArenaConexionWeb`). Del programa al navegador, sin salir del ordenador.
- **`GET /hola`**: versión, `permitido`, `arena` (si el juego está en el ordenador) y los mazos (nombre, cuántas cartas,
  formato, `propio`).
- **`GET /mazo?nombre=…&propio=1&coleccion=1&comodines=1`**: el paquete `mtgcorner_arena` 1 con lo pedido. Sin
  `nombre`, sólo la colección y los comodines, para un mazo nuevo. No lleva combos: los busca la web.
- **A quién contesta.** Sólo si `Origin` es mtgcorner.com (o `MTGCORNER_SITIO`) y `Host` es 127.0.0.1 o localhost. A lo
  demás, 403 vacío. Sólo lectura. Se apaga en Opciones (`webLee` en ajustes.json, encendida de salida) y se mira en
  cada petición. Además el navegador pide permiso la primera vez.
- **La colección** es la de `ColeccionDeCasa`: la de Arena si está abierto o la última guardada, sin pedir
  administrador, porque el aviso de Windows saldría por sorpresa encima del navegador.
- **"Mejorarlo en la web"** abre la página con `#arena=<nombre>` y la página lo pide. El portapapeles sigue llevándolo
  por si no puede. OJO: la web que entiende `#arena=` tiene que estar publicada antes que esta versión.
- **Un solo "Mejorarlo"** en la ficha del mazo. Tener al lado el de la web confundía ("es un poco duplicado"). Dentro, una
  línea ofrece la web, que sirve sobre todo a quien no ha conectado una IA en el programa.
- **Cuántos comodines gastar de cada tipo** (`FilaDeTopes`): menos y más, y pulsando el número, de todos a ninguno. Es el
  tope que comprueban `CasaProponer` y `MontarMazoEntero`. Si no se sabe cuántos hay, no hay tope (antes contaba cero y
  descartaba todo lo que no se tuviera).
- **Las cartas de cada cambio propuesto**, en pequeño debajo de su fila: pulsando una se ven las dos en grande, la que sale
  y la que entra. La fila sigue aceptando o descartando el cambio. Taller: `--probar-asistente Propuesta` y, en grande,
  con `MTGCORNER_AMPLIADA=1`.
- La acción de GitHub deja como artefacto "pantallas" las fotos de las pantallas tocadas (con `MTGCORNER_CAPTURA`),
  para verlas sin tener el SDK ni ejecutar el programa.
- Taller: `--probar-conexion <segundos>`. La acción de GitHub la usa en cada compilación: pregunta como la página, como
  otra web y con la opción apagada, y si algo no cuadra no publica.

## 2.3.0 (2027-01-02): "¿Qué mejorarías?"

El dueño: "en el programa estaría bien un lugar para que puedan enviar comentarios de qué cosas añadirían o mejorarían".

- **Dónde.** Un botón al pie de la columna del entrenador en la ventana del programa (`AsistenteSugerencias.cs`, paso
  `Sugerir`), encima de "Menú" y del enlace a la web. No sale en la partida, ni con un mazo abierto (ahí va la carta), ni
  mientras la IA piensa.
- **Qué se manda.** El texto (hasta 2.000), el correo si lo ponen, la versión y el idioma. La pantalla lo dice. Es lo único
  de la persona que sale hacia nuestra web y sólo al pulsar Enviar, así que las frases de privacidad dicen "salvo si nos
  escribes" (`as_pie`, `au_intro`), y también la web (`privado_texto` y la política de privacidad).
- **Adónde.** `POST https://mtgcorner.com/api/companion/sugerencias` con `{ texto, correo?, version, idioma }` y el
  User-Agent del programa. 200 es que ha llegado. Cualquier otra cosa deja el texto en su sitio y ofrece
  contact@mtgcorner.com. Se leen en Gestión y se borran al año.
- Lo escrito sin enviar no se pierde al ir a otra pantalla (sí al cerrar la ventana).
- OJO al publicar: primero la web (con sus tablas `sugerencias_app` y `descargas_app`) y luego esta versión. Y ABRIR
  GESTIÓN justo antes de publicar el programa: apunta las descargas de la versión que se va, que GitHub pone a cero.
- Taller: `--probar-sugerencia "texto" [correo]`, que sólo manda si `MTGCORNER_SITIO` apunta a la web de prueba.

Probado: envío real a la web de prueba con acentos, japonés y etiquetas HTML (salen como texto), correo malo, texto vacío o
largo. Sin probar: escribir en las casillas con el ratón y el teclado en la ventana de verdad.
