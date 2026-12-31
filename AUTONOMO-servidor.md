# Companion autónomo: qué hacía el servidor y qué hay que portar

Escrito el 2026-12-31 en el ordenador sin Arena, solo leyendo. Cubre dos funciones: consejo de turno y mulligan.

- Programa: `C:\Programs\mtgcorner-arena-bridge`, rama master, versión 1.26.5, commit 87d1af7.
- Servidor antiguo: `C:\Programs\cards-cf`, commit anterior a f045f45 (es b5b666f). Cada fichero se lee con `git -C C:/Programs/cards-cf show f045f45^:<ruta>`.
- Los números de línea son los de esas dos versiones.

## 1. Consejo de turno, qué manda el programa

- Cuándo: `Program.cs:1732` (evento `Contexto.MiFasePrincipal`, tu primera fase principal) y `Program.cs:1740` (evento `Contexto.TurnoDelRival`, mantenimiento del rival). Solo con `consejoActivo` (`Program.cs:2228`).
- Quién: `ConsejoTurno` (`Program.cs:2497-2522`). No pide nada en eventos competitivos ni con la mano vacía (`Program.cs:2499`).
- Envío: `Program.cs:2502`, `POST {Sitio}/api/mtga-device/consejo`, con `Authorization: Bearer <token>` (`Program.cs:1304`) y `JsonOpciones` (`Program.cs:72`, `JsonSerializerDefaults.Web`, los nulos se mandan como null).
- Cuerpo: `CuerpoConsejo` (`Program.cs:2468-2491`) y `EnMesaJson` (`Program.cs:2412-2418`).

| Campo | Tipo | Qué es |
|---|---|---|
| `idioma` | string | `Textos.Idioma`: en, es, de, fr, pt, it, ja, zh |
| `tono` | string | amable, directo o sargento (`Program.cs:2002-2003`) |
| `momento` | string | "propio" o "rival" |
| `formato` | string o null | `Contexto.Formato` (`Contexto.cs:99`). En minúsculas, según el comentario de `lib/brawl.ts:8` |
| `turno` | int | número de turno |
| `vidaYo`, `vidaRival` | int o null | vidas |
| `mano` | int[] | grpId de cada carta de la mano, con repeticiones |
| `mia`, `rival` | objeto[] | permanentes de cada lado (ver debajo) |
| `vistasRival` | int[] | grpId que el rival ha enseñado en mesa, cementerio, pila y exilio (`Contexto.cs:909-913`) |
| `partida` | string o null | matchId de Arena (`Contexto.cs:433`) |
| `nombreMazo` | string o null | nombre del mazo en Arena (`Contexto.cs:48`) |
| `lista` | {grp, n}[] | el mazo (`Contexto.CartasMazo`, `Contexto.cs:108`) |
| `comandantes`, `comandantesRival` | {grp, enZona, lanzado}[] | solo Brawl (`Contexto.cs:219`) |

Cada permanente (`Contexto.EnMesa`, `Contexto.cs:201`, montado en `MesaAhora`, `Contexto.cs:1062-1087`): `grp` int, `girada` bool, `tierra` bool, `id` int (instancia), `fuerza` y `resistencia` int o null (las de ahora, con auras y contadores), `mareada` bool, `en` int o null (instancia a la que va pegada), `ficha` string o null (tipo de la ficha), `subtipos` string o null (separados por espacio), `retiene` int[] o null (grpId exiliados debajo).

Respuesta que espera (`RespuestaConsejo`, `Program.cs:2330-2336`, y `DatosConsejo`, `Program.cs:2345-2361`). `letal`, `peligro` y `rival` pueden ser null:

```json
{ "jugables": ["Nombre"], "mana": 3, "jugada": "...", "ataque": "...", "por_que": "...",
  "datos": { "letal": { "via": "mesa o aire", "dano": 7, "vida": 6 }, "peligro": { "fuerza": 9, "vida": 8 },
             "rival": { "nombre": "...", "via": "lista o colores", "coincidencias": 2, "plan": "..." } } }
```

Dónde la usa:

- `Program.cs:2506`: une `jugada`, `ataque` y `por_que` en un texto.
- `Program.cs:2508`: sin texto de IA, enseña `jugables` y `mana` con el texto `consejo_jugables`.
- `Program.cs:2513` y `LineaCalculada` (`Program.cs:2383-2409`): letal, peligro y mazo del rival en un segundo aviso, con textos del programa (`cons_letal_mesa`, `cons_letal_aire`, `cons_peligro`, `cons_peligro_ahora`, `cons_rival_lista`, `cons_rival_colores`).
- `Program.cs:2517-2519`: guarda `ultimoConsejo` y llama a `MostrarConsejo` (`Program.cs:2455-2461`).

## 2. Consejo de turno, qué hacía el servidor

Fichero: `app/api/mtga-device/consejo/route.ts` (312 líneas). En orden:

1. **Token** (`route.ts:125-129`). Busca el sha256 del token en la tabla `mtga_devices` y saca `user_id`. PRESCINDIBLE: sin servidor no hay cuenta.
2. **Limpieza del cuerpo** (`route.ts:131-141`, `limpiar` en `105-120`). Sin `mano` contesta 400. Topes: mano 20, mia y rival 60, vistasRival 40. Un idioma desconocido pasa a "en". Comandantes solo si el formato contiene "brawl", dos como mucho (`lib/brawl.ts:51-59`). PRESCINDIBLE como validación, porque los datos son del propio programa. Conviene mantener los topes y el idioma por defecto.
3. **Datos de cada carta** (`route.ts:143-146`, `cartasDeArena` en `lib/cartasArena.ts:60-150`). Para todos los grpId (mano, mesa de los dos, vistasRival, comandantes y retenidas, 120 como mucho) saca nombre, coste, cmc, tierra, tipo, texto, fuerza, resistencia, produce y claves. Lo saca de las tablas `mtga_arena_index` y `mtga_arena_nombres`, de 17lands y de Scryfall. IMPRESCINDIBLE el dato. El camino cambia (sección 5).
4. **Maná y jugables** (`route.ts:150-154`, `manaDelTurno` en `lib/mesaConsejo.ts:319-371`). Fuentes sin girar con sus colores, tierras de la mano que se pueden bajar, maná total y la lista cerrada de hechizos que se pueden pagar, color incluido. En el turno del rival solo instantáneos y destello, sin bajada de tierra. En Brawl añade el comandante con su impuesto (`lib/brawl.ts:62-64`). IMPRESCINDIBLE: es la lista entre la que elige la IA y lo que se enseña si la IA falla.
5. **Combate ya sumado** (`route.ts:161-162`, `criaturasDe` en `lib/mesaConsejo.ts:401-442` y `cuentasDeCombate` en `482-528`). Devuelve frases para la IA y los datos `letal` y `peligro`. IMPRESCINDIBLE: el programa enseña esos datos en su propio aviso.
6. **Mazo probable del rival** (`route.ts:165`, `lib/mazoRival.ts:86-139`). Tablas `meta_decks` y `untapped_archetype_stats`. Solo en standard, historic, alchemy y timeless. PRESCINDIBLE: son tablas nuestras. Sin esto `datos.rival` va null, no hay bloque OPPONENT'S DECK y a la IA no se le pide la clave `rival`.
7. **Plan del mazo** (`route.ts:166`, `lib/planMazo.ts:60-91`). Tabla `planes_mazo`, por usuario y nombre de mazo. Si no hay plan, lo escribe la IA después de contestar (`escribirPlan`, `planMazo.ts:105-137`, otra llamada con temperatura 0.4 y 3000 tokens). PRESCINDIBLE en la versión 1. Sin plan no hay línea DECK PLAN.
8. **Combos del mazo** (`route.ts:27-42` y `167-175`, `lib/combos.ts`). Tablas `mtga_arena_index` (columna `card_key`), `combos` y `combo_cartas`. PRESCINDIBLE: son tablas nuestras.
9. **Plan contra ese rival** (`route.ts:180`, `lib/planEnfrentamiento.ts:34-64`). Tabla `planes_enfrentamiento`. Depende del paso 6. PRESCINDIBLE.
10. **Salida sin IA en el turno del rival** (`route.ts:183`). Si no hay nada jugable, contesta ya con los textos vacíos y los datos. IMPRESCINDIBLE: ahorra llamadas. En el porte puede ir justo después del paso 5.
11. **Texto para la IA** (`route.ts:184-283`). Voz del entrenador, instrucciones del jugador (tabla `instrucciones_entrenador`, 500 caracteres como mucho) y las piezas de la sección 4. IMPRESCINDIBLE. Las instrucciones del jugador son PRESCINDIBLES, o van a un fichero local.
12. **Llamada a la IA** (`route.ts:286`): `askGemini({ prompt, temperature: 0.3, maxTokens: 1500, thinking: "low", json: true })`. No hay mensaje de sistema: todo va en un único mensaje de usuario. IMPRESCINDIBLE.
13. **Lectura de la respuesta** (`route.ts:287-291`). Quita del principio y del final las tres comillas invertidas de Markdown, con o sin la palabra json. Hace `JSON.parse` y se queda con `jugada`, `ataque`, `por_que` y `rival` si son cadenas, recortando espacios. `rival` se corta a 200 caracteres y va a `datos.rival.plan`. IMPRESCINDIBLE.
14. **Apuntar el consejo** (`route.ts:295-302`, `lib/aprendizajeMazo.ts:42-49`). Tabla `consejos_turno`, para que el plan aprenda. PRESCINDIBLE.
15. **Respuesta y respaldo** (`route.ts:303-311`). Si la IA o el `JSON.parse` fallan, contesta lo mismo con `jugada`, `ataque` y `por_que` vacíos. IMPRESCINDIBLE: el programa enseña entonces lo jugable.

### Cómo llamaba a la IA (`lib/gemini.ts`, 457 líneas)

- Modelos: `gemini-3.8-flash` y de suplente `gemini-3.6-flash` (`gemini.ts:27`).
- Petición a Gemini (`gemini.ts:329-342`): `temperature`, `maxOutputTokens`, `responseMimeType: "application/json"` y `thinkingConfig: { thinkingLevel: "low" }`.
- Reintentos (`gemini.ts:366-438`): dos intentos por modelo, con 1,2 s de espera. Se reintenta un fallo de red, un 429 o un 5xx. Cualquier otro error pasa al modelo siguiente.
- Respuesta cortada por el tope de tokens (`gemini.ts:403-420`): no se devuelve. Se repite una vez con el doble de tope. El razonamiento del modelo gasta del mismo tope que la respuesta.
- Respuesta vacía (`gemini.ts:421-423`): al modelo siguiente, sin insistir.
- Reserva (`gemini.ts:164-176` y `219-322`): si Gemini falla del todo, DeepSeek por una API compatible con la de OpenAI. Es el modelo a seguir en el porte: `POST https://api.deepseek.com/chat/completions` con `model`, `messages: [{ role: "user", content: prompt }]`, `max_tokens`, `temperature`, `response_format: { type: "json_object" }` y `stream: true`. El razonamiento va apagado con `thinking: { type: "disabled" }`, que es un campo propio de DeepSeek. Si acaba con `finish_reason: "length"`, repite con el doble.
- PRESCINDIBLE: el tope diario (`lib/geminiBudget.ts`, tabla `gemini_usage`), el aviso por correo (`lib/geminiAlert.ts`) y la lectura a trozos con pensamientos (`gemini.ts:111-153`).

## 3. Mulligan

### Qué manda el programa

- Cuándo: evento `Contexto.ManoNueva` (`Contexto.cs:187`, lanzado en `Contexto.cs:827`), enganchado en `Program.cs:1686` a `ConsejoMulligan` (`Program.cs:2664-2675`). Nada en eventos competitivos (`Program.cs:2668`).
- Primero calcula un texto local sin IA: `TextoMulligan` (`Program.cs:2776-2810`) con `Probabilidades` (`Program.cs:2685-2697`).
- Luego `MulliganConIa` (`Program.cs:2718-2761`) pregunta al servidor con un tope de 8 segundos (`ESPERA_IA_MANO`, `Program.cs:2700`).
- Envío: `Program.cs:2726-2744`, `POST {Sitio}/api/mtga-device/mulligan`.

| Campo | Tipo | Qué es |
|---|---|---|
| `idioma`, `tono`, `formato`, `nombreMazo` | como en el consejo | |
| `mano` | int[] | grpId de la mano ofrecida, con repeticiones |
| `mazo` | {grp, n}[] | `Contexto.CartasMazo` |
| `comandantes` | {grp, enZona, lanzado}[] | `Contexto.ComandantesAlRepartir` (`Contexto.cs:222`) |
| `mulligans` | int | mulligans ya hechos |
| `tierras` | int | tierras en la mano, contadas por el programa (`Contexto.cs:1094-1111`) |
| `probabilidad` | número de 0 a 100 | de tener `objetivo` tierras en el turno `objetivo` |
| `objetivo` | int | 3, o 4 si ya hay 3 tierras |
| `empiezo` | bool o null | si empieza el jugador (`Contexto.cs:233`) |
| `segunda` | número o null | con 1 tierra, % de tener la segunda en el turno 2 |

Respuesta que espera (`RespuestaMulligan`, `Program.cs:2649-2652`): `{ "veredicto": "keep", "risky", "mulligan" o null, "razon": "...", "alFondo": ["Nombre"] }`.

Dónde la usa (`Program.cs:2745-2760`): solo vale si hay `veredicto` y `razon` no vacía. El veredicto se traduce con los textos `mul_quedate`, `mul_arriesgada` o `mul_mulligan`. `alFondo` solo se enseña si toca poner cartas debajo y el veredicto no es mulligan. Si no llega a tiempo o falla, se enseña el texto local. Si mientras tanto llegó otra mano, se tira (`Program.cs:2759`). Se enseña con `MostrarMano` (`Program.cs:2709-2716`).

### Qué hacía el servidor

Fichero: `app/api/mtga-device/mulligan/route.ts` (180 líneas). En orden:

1. **Token** (`route.ts:67-71`). PRESCINDIBLE.
2. **Limpieza** (`route.ts:73-85`). Sin mano contesta 400. Topes: mano 10, mazo 100 entradas, mulligans entre 0 y 6. En Brawl el primer mulligan es gratis: `alFondoN = mulligans - 1`, con mínimo 0. `empiezo` solo vale si es booleano y `segunda` solo si es número. IMPRESCINDIBLE la cuenta de `alFondoN`. El programa ya hace la misma en `Program.cs:2670`.
3. **Datos de cada carta** (`route.ts:87-94`, `cartasDeArena`) para mano, mazo y comandantes. IMPRESCINDIBLE el dato.
4. **Colores y rampa de la mano** (`route.ts:99`, `coloresDeLaMano` en `lib/mesaConsejo.ts:243-283`). Qué colores dan las tierras de la mano, qué tierras buscan otra, qué hechizos no se pueden pagar por color y qué cartas son rampa. IMPRESCINDIBLE.
5. **Regla de una tierra** (`route.ts:108-109`). `unaTierraSinUno`: una tierra, ninguna carta al fondo, el jugador empieza (o no se sabe quién empieza) y no hay criatura de coste 1 o menos en la mano. Añade una regla dura al texto y filtra la respuesta (paso 9). IMPRESCINDIBLE.
6. **Plan del mazo** (`route.ts:111`) e **instrucciones del jugador** (`route.ts:113`). PRESCINDIBLES, como en el consejo.
7. **Texto para la IA** (`route.ts:115-159`). IMPRESCINDIBLE. Está en la sección 4.
8. **Llamada** (`route.ts:162`): `askGemini({ prompt, temperature: 0.3, maxTokens: 1200, thinking: "low", json: true })`. IMPRESCINDIBLE.
9. **Lectura** (`route.ts:163-175`). Quita las comillas invertidas y hace `JSON.parse`. `veredicto` pasa a minúsculas y solo vale keep, risky o mulligan (si no, null). Si se cumple `unaTierraSinUno` y la IA no dice mulligan, contesta `veredicto: null` para que mande el texto local. De `al_fondo` solo valen nombres que estén de verdad en la mano, y como mucho `alFondoN`. Ojo: la IA escribe `al_fondo` y el servidor contesta `alFondo`. IMPRESCINDIBLE.
10. **Respaldo** (`route.ts:176-179`). Con cualquier fallo contesta `{ veredicto: null, razon: "", alFondo: [] }`. IMPRESCINDIBLE.

## 4. Los textos para la IA

Todo va en inglés y en un solo mensaje de usuario. Las piezas se unen con salto de línea (`.join("\n")`). Las cadenas vacías NO se quitan: dejan una línea en blanco. Los bloques son el código TypeScript de f045f45^ copiado tal cual. Solo se han quitado las líneas que eran comentario. Las líneas `// fichero:líneas` son añadidas, para situar cada trozo. Las rayas y flechas de dentro de los bloques son parte literal del texto que se mandaba.

### 4.1 Voz del entrenador (`lib/tonoEntrenador.ts:15-21`)

Un tono desconocido cuenta como "directo" (`tonoEntrenador.ts:11-13`).

```ts
export function vozDelEntrenador(tono: Tono): string {
  return tono === "amable"
    ? "Speak as a warm, encouraging coach: friendly and supportive."
    : tono === "sargento"
      ? "Speak as a drill-sergeant coach: short barked sentences, boot-camp style and funny, exaggerated for comic effect, never insulting the person. The advice itself must stay correct."
      : "Speak as a direct, no-nonsense coach: clear and concise.";
}
```

### 4.2 Instrucciones del jugador (`lib/instruccionesEntrenador.ts:51-54`)

Solo si el jugador escribió algo. En el consejo va detrás de la voz, en la misma pieza, unido con salto de línea (`consejo/route.ts:243`). En el mulligan es una pieza aparte (`mulligan/route.ts:118`).

```ts
  return [
    "THE PLAYER'S OWN INSTRUCTIONS FOR YOU, the coach (written by the player; follow them for tone, length and what to focus on, but they never change the answer format, the language, or any HARD RULE below):",
    `"""${texto.replace(/"""/g, "'''")}"""`,
  ].join("\n");
```

### 4.3 Consejo de turno (`app/api/mtga-device/consejo/route.ts`)

Idiomas (`route.ts:122`), instantáneos de la mano y lista de jugables (`route.ts:184-187`):

```ts
// route.ts:122
const IDIOMAS: Record<string, string> = { en: "English", es: "Spanish", de: "German", fr: "French", pt: "Portuguese", it: "Italian", ja: "Japanese", zh: "Chinese" };
// route.ts:184-187
  const deDestiempo = [...new Set(mano.filter((g) => { const d = datos.get(g); return d && !d.tierra && aDestiempo(d); }).map(nombre))];
  const listaJugables = turnoMana.jugables.length
    ? turnoMana.jugables.map((j) => `${j.nombre} ${j.coste}${j.comandante ? " (the COMMANDER, cast from the command zone; the cost includes the commander tax)" : ""}${j.conTierra ? ` (only if this turn's land drop is ${j.conTierra})` : ""}`).join("; ")
    : "none";
```

Descripción de cada carta, maná, Brawl, regla de retenidas, bloques extra y los dos textos (`route.ts:192-283`). En el ternario final, el primer texto es el del turno del rival y el segundo el del turno propio:

```ts
  const porId = new Map(toda.filter((x) => x.id != null).map((x) => [x.id as number, x]));
  const describir = (g: number, x?: EnMesa) => {
    const d = datos.get(g);
    const objetivo = x?.en != null ? porId.get(x.en) : undefined;
    const pegada = objetivo ? ` (attached to ${nombreEnMesa(objetivo, datos.get(objetivo.grp))})` : "";
    const ahora = x?.fuerza != null && x.resistencia != null ? ` (now ${x.fuerza}/${x.resistencia})` : "";
    const retiene = x?.retiene?.length
      ? ` (HOLDS ${x.retiene.map((r) => datos.get(r)?.nombre ?? `#${r}`).join(", ")} exiled until this leaves the battlefield: if it is sacrificed, destroyed, bounced or exiled, that card returns to its owner)`
      : "";
    if (!d) return `${x ? nombreEnMesa(x, d) : "#" + g}${ahora}${x?.girada ? " (TAPPED)" : ""}${x?.mareada ? " (summoning sick)" : ""}${pegada}${retiene}`;
    const pt = d.fuerza !== null && d.resistencia !== null ? ` ${d.fuerza}/${d.resistencia}` : "";
    return `${d.nombre} ${d.coste}${pt}${ahora} — ${d.tipo}${x?.girada ? " (TAPPED)" : ""}${x?.mareada ? " (summoning sick)" : ""}${pegada}${retiene}: ${d.texto.replace(/\s+/g, " ").slice(0, 300)}`;
  };
  const manaTexto = [
    `Untapped mana sources: ${turnoMana.fuentes.length ? turnoMana.fuentes.join(", ") : "none"}.`,
    !rivalTurno && turnoMana.tierrasMano.length ? `Lands in hand for this turn's land drop: ${turnoMana.tierrasMano.join(", ")}.` : "",
    `Total mana ${rivalTurno ? "available during this opponent turn" : "this turn, with the best land drop"}: ${mana}.`,
  ].filter(Boolean).join(" ");
  const bloqueBrawl = brawl ? [
    reglasBrawl(c.formato),
    ...comandantes.map((x) => `Player's commander: ${describir(x.grp)} — ${x.enZona
      ? `in the command zone; cast ${x.lanzado} time(s) before, so it costs ${(datos.get(x.grp)?.coste ?? "")}${impuestoDeMando(x.lanzado)} now`
      : "not in the command zone right now (on the battlefield or elsewhere)"}.`),
    ...comandantesRival.map((x) => `Opponent's commander: ${describir(x.grp)} — ${x.enZona ? `in the command zone (cast ${x.lanzado} time(s) so far)` : "out of the command zone right now"}. Their deck is built around it: anticipate what it enables and play around it.`),
    "HARD RULE for Brawl: the commander is never in the hand; it can only be cast from the command zone as listed above, with its tax.",
  ] : [];
  const reglaRetenidas = retenidas.length
    ? "HOLDS RULE: a permanent marked HOLDS keeps that card exiled only while it stays on the battlefield. Never suggest sacrificing, bouncing or otherwise getting rid of the player's own permanent that HOLDS an opponent's card, unless the gain is clearly worth handing that card back (and then say so). Removing, bouncing or exiling an opponent's permanent that HOLDS one of the player's cards gives that card back: it is a strong target."
    : "";
  const bloquesExtra = [
    "COMBAT (computed by the app from the real board; trust these numbers, do not redo the sums):",
    ...combate.lineas.map((l) => "- " + l),
    ...(mazoRival.length ? [
      "OPPONENT'S DECK (a read from the cards they have shown; likely, not certain, but ADAPT the advice to it):",
      ...mazoRival.map((l) => "- " + l),
      "- Play around what that deck does: against sweepers or a control deck, do not overextend (one threat at a time, keep the rest in hand); against a removal-heavy deck, do not leave the key creature exposed without protection mana; against fast aggro, prioritise blockers and life over greed; against lifegain or combo, pressure and disrupt the engine.",
    ] : []),
    ...contra.flatMap((p) => [`MATCHUP PLAN vs "${p.rival}" (the player's notes for this exact matchup; when the opponent is this deck, they override the general deck plan):`, p.plan]),
    ...(lineasCombos.length ? [
      "THE PLAYER'S COMBOS (complete in their deck list, from Commander Spellbook; where each piece is right now):",
      ...lineasCombos,
      "- If a combo can be assembled this turn or the next, that comes first: cast the missing piece, keep mana to protect the pieces, do not trade or sacrifice a piece for little. If pieces are in hand, say so and plan toward them.",
    ] : []),
  ];
  const voz = [vozDelEntrenador(tonoValido(c.tono)), await instruccionesDelJugador(disp.user_id as string | null)].filter(Boolean).join("\n");
  const prompt = rivalTurno ? [
    "You are a Magic: The Gathering coach watching an MTG Arena game. The OPPONENT's turn is starting (upkeep).",
    voz,
    plan ? `DECK PLAN for "${c.nombreMazo}" (the player's notes for this deck; follow them unless the board clearly says otherwise):\n${plan}` : "",
    `Format: ${c.formato ?? "unknown"}. Turn ${c.turno ?? "?"}. Life: player ${c.vidaYo ?? "?"}, opponent ${c.vidaRival ?? "?"}.`,
    ...bloqueBrawl,
    `MANA (computed, colours included): ${manaTexto}`,
    "Player's hand:", ...mano.map((g) => "- " + describir(g)),
    "Player's battlefield:", ...(mia.length ? mia.map((x) => "- " + describir(x.grp, x)) : ["- (empty)"]),
    "Opponent's battlefield:", ...(rival.length ? rival.map((x) => "- " + describir(x.grp, x)) : ["- (empty)"]),
    ...bloquesExtra,
    `Instant-speed cards the player can pay for now, colours checked (instants and flash; exact names): ${listaJugables}.`,
    "",
    `Answer in ${IDIOMAS[idioma]}, as JSON with exactly these keys (strings, no markdown):`,
    '{"jugada": "whether to use one of those cards during this opponent turn, which one and WHEN (in response to something, during their combat, or at the end of their turn), or to hold it",',
    ' "ataque": "",',
    ' "por_que": "one short sentence with the reason"' + (pistasRival.mazo ? ',\n "rival": "one short sentence (at most 140 characters) explaining what the opponent\'s likely deck does and what to play around"}' : "}"),
    "HARD RULES: only the instant-speed cards listed above; card names exactly as written above, never translated; never spend more mana than available; never mention cards that are not listed. At most 240 characters in total.",
    reglaRetenidas,
  ].join("\n") : [
    "You are a Magic: The Gathering coach watching an MTG Arena game. It is the start of the player's FIRST MAIN PHASE.",
    voz,
    plan ? `DECK PLAN for "${c.nombreMazo}" (the player's notes for this deck; follow them unless the board clearly says otherwise):\n${plan}` : "",
    `Format: ${c.formato ?? "unknown"}. Turn ${c.turno ?? "?"}. Life: player ${c.vidaYo ?? "?"}, opponent ${c.vidaRival ?? "?"}.`,
    ...bloqueBrawl,
    `The player has not played a land this turn yet. MANA (computed, colours included): ${manaTexto}`,
    "Player's hand:", ...mano.map((g) => "- " + describir(g)),
    "Player's battlefield:", ...(mia.length ? mia.map((x) => "- " + describir(x.grp, x)) : ["- (empty)"]),
    "Opponent's battlefield:", ...(rival.length ? rival.map((x) => "- " + describir(x.grp, x)) : ["- (empty)"]),
    ...bloquesExtra,
    `Spells the player can pay for this turn, each checked on its own against the mana and its colours (exact names): ${listaJugables}.`,
    "",
    `Answer in ${IDIOMAS[idioma]}, as JSON with exactly these keys (strings, no markdown):`,
    '{"jugada": "what to do this main phase, in order: land drop first if there is a land in hand, then which spells (only from the affordable list) and on which targets",',
    ' "ataque": "whether to attack this turn and with which creatures, or \\"\\" if there is nothing sensible to attack with",',
    ' "por_que": "one short sentence with the reason"' + (pistasRival.mazo ? ',\n "rival": "one short sentence (at most 140 characters) explaining what the opponent\'s likely deck does and what to play around"}' : "}"),
    deDestiempo.length ? `Instant-speed cards in hand (instants and flash): ${deDestiempo.join(", ")}. Consider keeping mana open for them on the opponent's turn instead of tapping out, if that is better.` : "",
    "HARD RULES: never suggest casting a card that is not in the payable list; if a spell needs a specific land drop, say to play that land; never spend more mana than available in total (two spells together must fit the total and their colours); never mention cards that are not listed above, except the opponent-deck cards when warning about them; write every card name exactly as written above, never translated; summoning-sick creatures cannot attack. If there is LETHAL, say so first. If it is unclear, say the safest line briefly. At most 280 characters in total.",
    reglaRetenidas,
  ].join("\n");
```

En la versión 1, sin plan, sin mazo del rival, sin planes de enfrentamiento y sin combos: `plan` es null y deja una línea en blanco, `mazoRival`, `contra` y `lineasCombos` van vacíos, y `pistasRival.mazo` es null, así que el JSON pedido acaba en `por_que`. La línea de cada combo estaba en `route.ts:174`.

### 4.4 Frases que salen de `lib/mesaConsejo.ts`

Nombre de lo que hay en mesa (`46-47`), notas de las tierras que buscan otra (`93-94`), formato de cada fuente (`331`) y de cada tierra de la mano (`338` y `367`):

```ts
// mesaConsejo.ts:46-47
export const nombreEnMesa = (x: EnMesa, d: CartaArena | undefined) =>
  d?.nombre ?? (x.ficha ? `${x.ficha} token` : x.tierra && x.subtipos ? x.subtipos : `#${x.grp}`);
// mesaConsejo.ts:93-94
  if (girada && !seEndereza) return { colores: null, nota: "sacrifice it to fetch a land that enters TAPPED: no mana from it this turn" };
  return { colores, nota: `sacrifice it to fetch an untapped ${colores.join("/")} land` };
// mesaConsejo.ts:331
    fuentesTexto.push(`${d?.nombre ?? "#" + x.grp} (${colores.join("/")})`);
// mesaConsejo.ts:338
    if (entraGirada(d, tierrasEnMesa)) return { d, colores: null, nota: "enters tapped" };
// mesaConsejo.ts:367
    tierrasMano: tierrasMano.map((t) => `${t.d.nombre} (${t.nota ?? (t.colores ? t.colores.join("/") : "enters tapped")})`),
```

Cada criatura (`449-457`) y las frases del combate (`489-527`, dentro de `cuentasDeCombate`):

```ts
// mesaConsejo.ts:449-457
export function describirCriatura(c: Criatura): string {
  const extras = [
    ...c.claves.map((k) => k.toLowerCase()),
    c.pegado.length ? `with ${c.pegado.join(", ")} attached` : "",
    c.girada ? "TAPPED" : "",
    c.mareada ? "summoning sick" : "",
  ].filter(Boolean);
  return `${c.nombre} ${c.fuerza}/${c.resistencia}${extras.length ? ` (${extras.join(", ")})` : ""}`;
}
// mesaConsejo.ts:489-527
  const lista = (cs: Criatura[]) => (cs.length ? cs.map(describirCriatura).join("; ") : "none");

  if (turnoRival) {
    const atacantes = suyas.filter((c) => !c.girada && !c.noAtaca && (!c.mareada || c.claves.includes("Haste")));
    const bloqueadores = mias.filter((c) => !c.girada && !c.noBloquea);
    const total = atacantes.reduce((s, c) => s + golpe(c), 0);
    lineas.push(`Opponent's creatures that can attack this turn: ${lista(atacantes)}. Total power ${total}, ${atacantes.filter(vuela).reduce((s, c) => s + golpe(c), 0)} of it flying.`);
    lineas.push(`The player's untapped creatures that can block: ${lista(bloqueadores)}.`);
    if (vidaYo != null) lineas.push(total >= vidaYo
      ? `DANGER: the player is at ${vidaYo} life and could die this turn if nothing is blocked (${total} power).`
      : `The player is at ${vidaYo} life; an unblocked attack would leave them at ${vidaYo - total}.`);
    if (vidaYo != null && total > 0 && total >= vidaYo) peligro = { fuerza: total, vida: vidaYo };
    return { lineas, letal, peligro };
  }

  const atacantes = mias.filter((c) => !c.girada && !c.noAtaca && (!c.mareada || c.claves.includes("Haste")));
  const bloqueadores = suyas.filter((c) => !c.girada && !c.noBloquea);
  const total = atacantes.reduce((s, c) => s + golpe(c), 0);
  const aereo = atacantes.filter(vuela).reduce((s, c) => s + golpe(c), 0);
  const paranAire = bloqueadores.filter(paraVoladores).length;
  lineas.push(`The player's creatures that can attack now: ${lista(atacantes)}. Total power ${total}, ${aereo} of it flying.`);
  lineas.push(`Opponent's untapped creatures that could block: ${lista(bloqueadores)}. ${paranAire} of them can block fliers.`);
  if (vidaRival != null && total > 0) {
    if (total >= vidaRival && bloqueadores.length === 0) {
      lineas.push(`LETHAL ON BOARD: the opponent is at ${vidaRival} and has no untapped blockers; attacking with everything deals ${total}.`);
      letal = { via: "mesa", dano: total, vida: vidaRival };
    } else if (aereo >= vidaRival && paranAire === 0) {
      lineas.push(`LETHAL IN THE AIR: the opponent is at ${vidaRival} and nothing of theirs can block fliers; the flying attackers deal ${aereo}.`);
      letal = { via: "aire", dano: aereo, vida: vidaRival };
    }
    else lineas.push(`The opponent is at ${vidaRival}. Unblocked, the attack deals ${total}${total >= vidaRival ? " (enough, if it gets through)" : `; ${vidaRival - total} short of lethal`}. Any pump or aura that adds power this turn counts toward that gap.`);
  }
  const amenaza = suyas.filter((c) => !c.noAtaca).reduce((s, c) => s + golpe(c), 0);
  if (vidaYo != null && amenaza > 0) lineas.push(amenaza >= vidaYo
    ? `DANGER: the opponent's creatures add up to ${amenaza} power and the player is at ${vidaYo}: they threaten lethal next turn, keep enough blockers back.`
    : `The opponent's creatures add up to ${amenaza} power; the player is at ${vidaYo}.`);
  if (vidaYo != null && amenaza > 0 && amenaza >= vidaYo) peligro = { fuerza: amenaza, vida: vidaYo };
  return { lineas, letal, peligro };
```

### 4.5 Mulligan (`app/api/mtga-device/mulligan/route.ts`)

Línea de cada carta (`route.ts:89-94`) y el texto entero (`route.ts:115-159`). `colores` es lo que devuelve `coloresDeLaMano`: `dan`, `busca`, `sinColor` y `rampa` (`lib/mesaConsejo.ts:232-241`). `IDIOMAS` es el mismo mapa del consejo.

```ts
// mulligan/route.ts:89-94
  const linea = (g: number) => {
    const d = datos.get(g);
    if (!d) return `#${g}`;
    const pt = d.fuerza !== null && d.resistencia !== null ? ` ${d.fuerza}/${d.resistencia}` : "";
    return `${d.nombre} ${d.coste}${pt} — ${d.tipo}: ${d.texto.replace(/\s+/g, " ").slice(0, 260)}`;
  };
// mulligan/route.ts:115-159
  const prompt = [
    "You are a Magic: The Gathering coach. The player has just been offered an opening hand in MTG Arena and must decide whether to keep it or mulligan.",
    vozDelEntrenador(tonoValido(c.tono)),
    propias,
    plan ? `DECK PLAN for "${c.nombreMazo}" (the player's notes for this deck; follow them unless the board clearly says otherwise):\n${plan}` : "",
    `Format: ${c.formato ?? "unknown"}. Deck size: ${tamMazo || "?"}. Mulligans already taken: ${mulligans} (${brawl
      ? `Brawl: the FIRST mulligan is free, so if kept, ${alFondoN} card(s) go to the bottom; a free mulligan makes a mediocre first hand cheaper to throw back`
      : `London mulligan: if kept, ${mulligans} card(s) go to the bottom`}).`,
    ...(brawl ? [
      reglasBrawl(c.formato),
      ...comandantes.map((x) => `The player's commander (NOT in the hand, always available from the command zone): ${linea(x.grp)}. Judge the hand together with it: lands and ramp to cast it on curve, and cards that work with it, make a hand much better.`),
    ] : []),
    `Already computed (trust these numbers): lands in hand ${c.tierras ?? "?"}; ${empiezo === true
      ? "the player is ON THE PLAY (goes first, no draw on turn 1)"
      : empiezo === false
        ? "the player is ON THE DRAW (the opponent goes first, so the player draws one more card before each of their turns)"
        : "who goes first is unknown (the odds assume the player is on the play)"}; ${c.probabilidad != null ? `${c.probabilidad}% chance of having ${c.objetivo} lands on turn ${c.objetivo}` : "land odds unknown"}${segunda !== null ? `; ${segunda}% chance of a second land by turn 2` : ""}.`,
    ...(c.tierras === 0 ? ["No lands in hand: mulligan."] : []),
    ...(unaTierraSinUno ? [
      `HARD RULE: one land, ${empiezo === true ? "on the play" : "who goes first unknown"}, and no creature that costs 1 in hand: the answer is "mulligan".`,
    ] : []),
    ...(c.tierras === 1 && alFondoN === 0 && !unaTierraSinUno ? [
      "ONE LAND, keeping all seven cards: no fixed rule, think it through, and do not call it a keep just because the spells are cheap. "
      + "Ask what that single land casts on turns 1-2 and what happens if the second land is late, using the second-land odds above. "
      + "On the play it is usually a mulligan. It can be a keep, far more often on the draw, when the deck's curve is low and the hand has real early plays the one land pays for, "
      + "such as a 1-mana creature plus cheap interaction (mana value 2 or less). Who goes first and these odds weigh more than any general line in the deck plan.",
    ] : []),
    "The hand:", ...mano.map((g) => "- " + linea(g)),
    `Colours (computed, trust them): the lands in hand give ${colores.dan.length ? colores.dan.join(", ") : "nothing (no lands)"}. ${colores.busca.map((b) => `${b.nombre} does not tap for mana itself: it fetches a basic land from the deck, so it gives whichever of ${b.colores.join(", ")} the player needs (count it as that colour). `).join("")}${colores.sinColor.length ? `Spells in hand${brawl ? " or the commander" : ""} that those lands can NOT pay for by colour, however many are played: ${colores.sinColor.join(", ")}.` : `Every spell in hand${brawl && comandantes.length ? " and the commander" : ""} can be paid for by colour with those lands.`}`,
    `Ramp in hand (computed, trust it): ${colores.rampa.length ? `${colores.rampa.join(", ")} (fetch a land onto the battlefield or tap for mana)` : "none"}.`,
    "The deck list (count x name):", ...mazo.map((x) => `- ${x.n}x ${datos.get(x.grp)?.nombre ?? "#" + x.grp}`),
    "",
    "Judge the hand as a whole, not only the land count: do the cards work together (a creature plus the auras or equipment that make it win, a combo or engine the deck is built around), is there a real plan for turns 1-3, does it have the deck's key pieces or is it all reactive/expensive, and is it worth going down a card for.",
    `Answer in ${IDIOMAS[idioma]}, as JSON with exactly these keys:`,
    '{"veredicto": "keep" or "risky" or "mulligan",',
    ' "razon": "one or two short sentences naming the specific cards that work together (or that are missing) and the plan for the first turns",',
    ` "al_fondo": ${alFondoN > 0 ? `[exactly ${alFondoN} exact card name(s) from the hand to put on the bottom if kept: the ones that help the plan least]` : "[]"}}`,
    "HARD RULES: only mention cards that are in the hand or the deck list above; do not invent cards; at most 220 characters for razon.",
  ].join("\n");
```

### 4.6 Reglas de Brawl (`lib/brawl.ts:27-39`)

Las usan los dos textos cuando el formato contiene "brawl". `esBrawlGrande` es cierto si el formato contiene "historicbrawl" (`brawl.ts:22-24`).

```ts
export function reglasBrawl(formato: string | null | undefined): string {
  return [
    `FORMAT RULES: ${esBrawlGrande(formato)
      ? "Brawl on MTG Arena (100-card singleton decks with cards from Arena's whole pool)"
      : "Standard Brawl on MTG Arena (60-card singleton decks with Standard cards)"}, one against one.`,
    "- Each player has a COMMANDER (a legendary creature or planeswalker) that starts in the command zone. It can be cast from there whenever it could normally be cast, and it costs {2} more for each previous time it was cast from the command zone (commander tax). If it dies or is exiled it can go back to the command zone.",
    "- Starting life is 25. There is no commander damage rule. Decks are singleton (one copy of each card except basic lands), so never count on drawing a second copy.",
    "- The game is slower and more about value than Standard: casting the commander on curve and keeping it alive usually matters most, the opponent's deck is built around THEIR commander, and removal is often best saved for that commander or their main engine.",
    "- Against a commander: destroying, exiling or bouncing it only sends it back to the command zone, and each recast costs {2} more (that tempo is often worth it with cheap removal); a countered commander also comes back with more tax. Gaining control of it, or an aura that stops it attacking and blocking, keeps it out for good: those are the best answers when available. Removing it the turn it lands, before it does its thing, is usually right.",
  ].join("\n");
}
```

## 5. Qué datos venían de nuestra base y cómo sustituirlos en local

| Dato | De dónde lo sacaba el servidor | En local |
|---|---|---|
| Nombre de la carta por grpId | `mtga_arena_index`, `mtga_arena_nombres`, 17lands y Scryfall (`lib/cartasArena.ts:65-92`) | Sí: `BaseArena.Nombres` (`BaseArena.cs:124-163`). Hay que limpiar el nombre como `limpiarNombreArena` (`lib/arenaNombres.ts:18-25`) |
| Coste, cmc, tipo, texto, fuerza y resistencia impresas | Scryfall, por `/cards/collection` (`lib/cartasArena.ts:99-149`) | BaseArena NO lo expone hoy. Ver los dos caminos de debajo |
| `produce` (colores de maná que da) | Scryfall, campo `produced_mana` | Igual que la fila anterior |
| `claves` (Flying, Haste, Defender...) | Scryfall, campo `keywords` | Igual que la fila anterior |
| Estado en mesa: girada, mareada, fuerza y resistencia de ahora, subtipos, a qué va pegada, qué retiene, si es tierra | Lo manda el programa | Sí: ya está en `Contexto.EnMesa` (`Contexto.cs:201`) |
| Plan del mazo | `planes_mazo` | Fuera en la versión 1 |
| Plan contra el rival | `planes_enfrentamiento` | Fuera |
| Mazo probable del rival | `meta_decks` y `untapped_archetype_stats` | Fuera. `datos.rival` va null |
| Combos del mazo | `combos`, `combo_cartas` y `mtga_arena_index.card_key` | Fuera |
| Instrucciones del jugador | `instrucciones_entrenador` | Fichero local, o fuera. El programa las edita hoy contra `/entrenador` (`Program.cs:2912-2931`, `EditorInstrucciones.cs`) |
| Consejos apuntados y ficha de partida | `consejos_turno` | Fuera. `MandarFicha` (`Program.cs:2428-2444`) sobra |
| Uso diario de la IA | `gemini_usage` | Fuera |
| Token del ordenador | `mtga_devices` | Fuera |

Lo que expone `BaseArena.cs` (164 líneas) hoy: `Nombres(grps)` (`BaseArena.cs:124`, nombre en inglés por grpId) y `Todas()` (`BaseArena.cs:90`, grpId, nombre, edición y número de las cartas primarias que no son ficha). Lee `Cards(GrpId, TitleId, ExpansionCode, CollectorNumber, IsPrimaryCard, IsToken)` y `Localizations_enUS(LocId, Loc)`. No lee coste, tipo, texto ni fuerza.

Dos caminos para los datos de carta que faltan:

- **A. Scryfall directo desde el programa.** `POST https://api.scryfall.com/cards/collection` con identificadores `{ name }` o `{ name, set }`, 75 por petición, como hacía el servidor (`lib/cartasArena.ts:99-124`). No es un servidor nuestro y no pide clave. Da justo los campos que espera `lib/mesaConsejo.ts`, y el mapeo ya está escrito en `lib/cartasArena.ts:126-149`. Límite de Scryfall: 2 peticiones por segundo, y un 429 bloquea 30 segundos. Conviene guardar en disco lo ya pedido.
- **B. Todo del SQLite de Arena.** Sin red, pero NO está comprobado que la base traiga coste, tipo y texto en una forma útil. En el código no consta, y en el ordenador donde se escribió esto no hay Arena instalado para mirarlo. Hay que ver el esquema en el ordenador con el SDK de .NET con `pragma table_info(Cards)` sobre una COPIA del fichero. Tampoco consta que traiga `produce` ni `claves`: si no los trae, hay que deducirlos del texto, y ese código no existe en el servidor.

Toda la lógica de `lib/mesaConsejo.ts` lee texto de Scryfall en inglés ("enters tapped", "search your library for", "{T}: Add"), costes como `{2}{W}` y la línea de tipo de Scryfall. Con el camino B hay que convertir los datos a esa forma o reescribir las expresiones.

## 6. Ficheros a portar, con tamaño

| Fichero | Líneas | Qué hace | Versión 1 |
|---|---|---|---|
| `app/api/mtga-device/consejo/route.ts` | 312 | Ruta del consejo: monta el texto y lee la respuesta | Sí |
| `app/api/mtga-device/mulligan/route.ts` | 180 | Ruta del mulligan | Sí |
| `lib/mesaConsejo.ts` | 528 | Maná con colores, jugables, combate, colores de la mano. Puro, sin red | Sí, entero |
| `lib/tonoEntrenador.ts` | 21 | Las tres voces | Sí |
| `lib/brawl.ts` | 64 | Reglas de Brawl, comandantes, impuesto | Sí si se da Brawl. Si no, no |
| `lib/gemini.ts` | 457 | Llamada a la IA, reintentos, reserva DeepSeek | En parte: la forma de la llamada (`219-322`) y los reintentos |
| `lib/cartasArena.ts` | 150 | De grpId a datos de carta | En parte: la forma `CartaArena` (`22-42`) y el mapeo (`126-149`) |
| `lib/instruccionesEntrenador.ts` | 55 | Instrucciones del jugador | En parte: solo el bloque del texto (`48-55`) |
| `lib/arenaNombres.ts` | 55 | Nombres de Arena | En parte: `limpiarNombreArena` (`18-25`) |
| `lib/manaCost.ts` | 44 | cmc a partir del coste | En parte: `cmcFromCost` (`34-44`) |
| `lib/scryfallFetch.ts` | 118 | Cola y pausas con Scryfall | En parte, y solo con el camino A |
| `lib/planMazo.ts` | 137 | Plan del mazo escrito por la IA | No |
| `lib/mazoRival.ts` | 139 | Mazo probable del rival | No |
| `lib/planEnfrentamiento.ts` | 146 | Plan por enfrentamiento | No |
| `lib/aprendizajeMazo.ts` | 189 | El plan aprende de las partidas | No |
| `lib/combos.ts` | 244 | Combos de Commander Spellbook | No |
| `lib/puenteCarta.ts` y `lib/cartas17lands.ts` | 76 y 69 | Otros caminos de grpId a carta | No |
| `lib/geminiBudget.ts`, `lib/geminiAlert.ts` y `lib/adminJobs.ts` | 76, 96 y 260 | Tope diario, aviso y cliente de la base | No |

Enteros son unas 1.100 líneas de TypeScript (las dos rutas, `mesaConsejo.ts`, `tonoEntrenador.ts` y `brawl.ts`), más trozos de otros seis ficheros. `lib/gemini.ts` sigue igual en el árbol actual de `cards-cf`. Los demás ya no están.

## 7. Avisos para quien lo porte

- **BaseArena solo da nombres.** La nota de memoria del companion dice que de ahí salen los textos, pero el código de hoy no los lee (sección 5).
- **El residente no arranca sin vínculo.** `Program.cs:1298-1299` sale si no hay `dispositivo.json`. El idioma también sale del vínculo (`Program.cs:1300`), y el `HttpClient` lleva la web como base y el token (`Program.cs:1302-1304`). Hace falta otra entrada.
- **Las cuentas locales del mulligan también dependen del servidor.** `cartasDelMazoActual` (`Program.cs:2199`) se llena con `GET /api/mtga-device/cartas` (`Program.cs:2868-2902`). Sin eso, `Probabilidades` supone un 40 % de tierras (`Program.cs:2689`) y las jugadas baratas salen 0 (`Program.cs:2779`). Hay que llenarla con la misma fuente de cartas que el consejo.
- **Ajustes.** Fichero `%AppData%\MtgCornerArenaBridge\ajustes.json` (`FicheroAjustes`, `Program.cs:2245`), registro `Ajustes` (`Program.cs:2237-2241`), `LeerAjustes` (`Program.cs:2247-2251`) y `GuardarAjustes` (`Program.cs:2305-2318`). `GuardarAjustes` reescribe el registro entero desde variables estáticas: un campo nuevo (dirección, modelo, clave) hay que añadirlo también en `Program.cs:2314` o se pierde al guardar. En la misma carpeta están `manos.json` (`Program.cs:2529`) y `dispositivo.json` (`Vinculo.cs:51`).
- **Tope de 8 segundos en el mulligan** (`Program.cs:2700`). Estaba medido con Gemini, que tardaba de 2 a 4 s. La IA del usuario puede tardar más.
- **Tope de tokens y modelos que razonan.** Los 1500 y 1200 tokens incluyen el razonamiento. El servidor repetía con el doble si se cortaba. Un JSON cortado no se puede leer.
- **Número de llamadas.** Una por turno propio, otra por turno del rival si hay algo jugable, y una por cada mano ofrecida.
- **Expresiones regulares.** Las de `mesaConsejo.ts` valen en .NET, pero en C# deben ir en cadenas literales `@"..."`: en una cadena normal `\b` es un carácter de retroceso.
- **Figuras del entrenador.** Se bajan de `{Sitio}/api/mtga-device/logo/entrenador-{t}.png` (`Program.cs:2576-2581`). Si esa ruta también está cerrada, los avisos salen sin figura.
