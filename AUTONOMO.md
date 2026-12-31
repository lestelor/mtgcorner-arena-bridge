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
