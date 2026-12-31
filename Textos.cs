namespace MtgCornerArenaBridge;

/// <summary>
/// LO QUE ESTE PROGRAMA ESCRIBE, EN LOS OCHO IDIOMAS DEL SITIO.
///
/// EL IDIOMA LO MANDA LA WEB, NO WINDOWS. Al principio no hay más remedio que
/// adivinarlo —se mira el idioma del sistema, que es lo único que se sabe antes
/// de hablar con nadie—, pero en cuanto confirmas en el navegador, la web dice
/// en qué idioma lo has hecho (/api/mtga-device/estado) y el resto del proceso
/// —esta consola y la página de revisión— va en ése. Antes había dos reglas
/// distintas en el mismo proceso: la página de vincular salía en inglés y la de
/// revisión en el idioma de Windows, y se notaba.
///
/// SIN RECURSOS .resx NI CULTURAS DE .NET, a propósito: el ejecutable se publica
/// con InvariantGlobalization (un solo fichero, sin datos de ICU) y los satélites
/// de traducción habrían traído justo lo que se quiso quitar. Ocho columnas en
/// una tabla son más fáciles de leer y de mantener alineadas que ocho ficheros.
///
/// LOS MODOS DE PRUEBA (--probar-log, --probar-coleccion, --licencia) y el
/// diagnóstico siguen SÓLO EN INGLÉS: no son para quien importa su colección,
/// son para quien arregla esto, y sus líneas acaban pegadas en un informe.
/// </summary>
internal static class Textos
{
    /// <summary>El orden de las columnas de <see cref="Frases"/>.</summary>
    private static readonly string[] Idiomas = ["en", "es", "de", "fr", "pt", "it", "ja", "zh"];

    private static int columna;

    /// <summary>El idioma elegido, en el código corto del sitio ("es", "ja"…).</summary>
    public static string Idioma => Idiomas[columna];

    /// <summary>
    /// Fija el idioma por su código. Lo que no se reconoce no cambia nada: así
    /// una respuesta rara del servidor deja la conversación como estaba en vez
    /// de saltar al inglés a mitad.
    /// </summary>
    public static void Escoger(string? codigo)
    {
        if (string.IsNullOrWhiteSpace(codigo)) return;
        var i = Array.IndexOf(Idiomas, codigo.Trim().ToLowerInvariant());
        if (i >= 0) columna = i;
    }

    /// <summary>
    /// El idioma de Windows, como PRIMERA suposición mientras no se sabe el del
    /// sitio. Con InvariantGlobalization la cultura de .NET no dice nada, así
    /// que se pregunta a Windows por su identificador de idioma primario.
    /// </summary>
    public static void EscogerElDeWindows(int idiomaPrimario)
    {
        Escoger(idiomaPrimario switch
        {
            0x0A => "es",
            0x07 => "de",
            0x0C => "fr",
            0x16 => "pt",
            0x10 => "it",
            0x11 => "ja",
            0x04 => "zh",
            _ => "en",
        });
    }

    /// <summary>La frase en el idioma de ahora, con sus huecos rellenos.</summary>
    public static string T(string clave, params object?[] args)
    {
        if (!Frases.TryGetValue(clave, out var fila)) return clave;
        var texto = fila[columna];
        // Un hueco sin su dato imprime la frase cruda antes que reventar: un
        // fallo de traducción no puede tumbar una importación.
        try { return args.Length == 0 ? texto : string.Format(texto, args); }
        catch { return texto; }
    }

    /// <summary>Lo mismo, pero directo a la consola.</summary>
    public static void Linea(string clave, params object?[] args) => Console.WriteLine(T(clave, args));

    private static readonly Dictionary<string, string[]> Frases = new()
    {
        ["titulo"] =
        [
            "MTG Corner — bridge to MTG Arena",
            "MTG Corner — puente con MTG Arena",
            "MTG Corner — Brücke zu MTG Arena",
            "MTG Corner — passerelle avec MTG Arena",
            "MTG Corner — ponte com o MTG Arena",
            "MTG Corner — ponte con MTG Arena",
            "MTG Corner — MTG Arena 連携ツール",
            "MTG Corner — MTG Arena 连接程序",
        ],
        // Al arrancar, SÓLO si en GitHub hay una versión más nueva que ésta. Si
        // es la misma no se dice nada: quien ya está al día no necesita una
        // línea recordándoselo cada vez que abre el programa.
        ["version_nueva"] =
        [
            "There's a newer version: v{0} (you have v{1}). Download it here: {2}",
            "Hay una versión más nueva: v{0} (tienes la v{1}). Descárgala aquí: {2}",
            "Es gibt eine neuere Version: v{0} (du hast v{1}). Hier herunterladen: {2}",
            "Une version plus récente existe : v{0} (tu as la v{1}). À télécharger ici : {2}",
            "Há uma versão mais recente: v{0} (tens a v{1}). Descarrega aqui: {2}",
            "C'è una versione più recente: v{0} (hai la v{1}). Scaricala qui: {2}",
            "新しいバージョンがあります: v{0}（お使いのバージョンは v{1}）。こちらからダウンロード: {2}",
            "有更新的版本：v{0}（你当前是 v{1}）。在此下载：{2}",
        ],
        // La pregunta de la actualización. {0} es la versión nueva y {1} la de
        // ahora. Por consola se lee en la ventana; en el modo de fondo es el
        // texto del cuadro de Windows, y por eso se aguanta solo, sin la línea
        // de teclas de debajo.
        ["actualizar_pregunta"] =
        [
            "Version {0} is out (you have {1}). Install it now? The program will restart on its own.",
            "Está la versión {0} (tienes la {1}). ¿La instalo ahora? El programa se reinicia solo.",
            "Version {0} ist da (du hast {1}). Jetzt installieren? Das Programm startet von selbst neu.",
            "La version {0} est disponible (tu as la {1}). L'installer maintenant ? Le programme redémarre tout seul.",
            "Saiu a versão {0} (tens a {1}). Instalo agora? O programa reinicia sozinho.",
            "È uscita la versione {0} (hai la {1}). La installo adesso? Il programma si riavvia da solo.",
            "バージョン {0} が公開されました（お使いのバージョンは {1}）。今すぐ入れますか？ プログラムは自動で再起動します。",
            "已发布版本 {0}（你当前是 {1}）。现在安装吗？程序会自动重启。",
        ],
        ["actualizar_teclas"] =
        [
            "Press Enter to install, N to skip (it carries on by itself in 30 seconds).",
            "Pulsa Intro para instalarla o N para dejarlo (en 30 segundos sigue sin instalar).",
            "Enter zum Installieren, N zum Überspringen (nach 30 Sekunden geht es ohne weiter).",
            "Entrée pour installer, N pour passer (au bout de 30 secondes, ça continue sans).",
            "Carrega em Enter para instalar ou N para deixar (ao fim de 30 segundos segue sem instalar).",
            "Premi Invio per installarla o N per lasciar perdere (dopo 30 secondi prosegue senza).",
            "インストールするには Enter、やめるには N を押してください（30秒で先に進みます）。",
            "按 Enter 安装，按 N 跳过（30 秒后自动继续）。",
        ],
        ["actualizando"] =
        [
            "Downloading the new version…",
            "Descargando la versión nueva…",
            "Die neue Version wird heruntergeladen…",
            "Téléchargement de la nouvelle version…",
            "A descarregar a versão nova…",
            "Sto scaricando la nuova versione…",
            "新しいバージョンをダウンロードしています…",
            "正在下载新版本…",
        ],
        // Lo descargado no coincide con lo que el release dice que es. No se
        // instala: se dice y se sigue con la de ahora, que funciona.
        ["actualizar_huella"] =
        [
            "The download doesn't match what GitHub published, so it wasn't installed.",
            "Lo descargado no coincide con lo que GitHub publicó, así que no se ha instalado.",
            "Der Download stimmt nicht mit dem überein, was GitHub veröffentlicht hat, also wurde er nicht installiert.",
            "Le fichier téléchargé ne correspond pas à ce que GitHub a publié : il n'a pas été installé.",
            "O ficheiro descarregado não corresponde ao que o GitHub publicou, por isso não foi instalado.",
            "Il file scaricato non corrisponde a quello pubblicato su GitHub, quindi non è stato installato.",
            "ダウンロードしたファイルが GitHub の公開内容と一致しないため、インストールしませんでした。",
            "下载的文件与 GitHub 发布的内容不一致，因此没有安装。",
        ],
        ["actualizar_fallo"] =
        [
            "Couldn't install it ({0}). Carrying on with this version.",
            "No se ha podido instalar ({0}). Se sigue con esta versión.",
            "Installation nicht möglich ({0}). Es geht mit dieser Version weiter.",
            "Installation impossible ({0}). On continue avec cette version.",
            "Não foi possível instalar ({0}). Continua-se com esta versão.",
            "Non è stato possibile installarla ({0}). Si prosegue con questa versione.",
            "インストールできませんでした（{0}）。このバージョンのまま続けます。",
            "无法安装（{0}）。继续使用当前版本。",
        ],
        // EL AVISO QUE SE PINTA ENCIMA DE ARENA (ver Superposicion.cs). Frases
        // cortas a propósito: se leen de reojo, en mitad de una partida y sin
        // poder pulsarlas.
        ["sup_titulo"] =
        [
            "Read from your Arena",
            "Leído de tu Arena",
            "Aus deinem Arena gelesen",
            "Lu depuis votre Arena",
            "Lido do teu Arena",
            "Letto dal tuo Arena",
            "Arena から読み取りました",
            "已从你的 Arena 读取",
        ],
        ["sup_pendiente"] =
        [
            "{0} decks are waiting for your OK in the browser.",
            "{0} mazos esperan tu visto bueno en el navegador.",
            "{0} Decks warten im Browser auf dein OK.",
            "{0} decks attendent votre feu vert dans le navigateur.",
            "{0} baralhos esperam o teu OK no navegador.",
            "{0} mazzi aspettano il tuo via libera nel browser.",
            "{0} 個のデッキがブラウザーで確認を待っています。",
            "{0} 个套牌正在浏览器中等待你确认。",
        ],
        ["sup_guardado"] =
        [
            "{0} cards saved to your account.",
            "{0} cartas guardadas en tu cuenta.",
            "{0} Karten in deinem Konto gespeichert.",
            "{0} cartes enregistrées dans votre compte.",
            "{0} cartas guardadas na tua conta.",
            "{0} carte salvate nel tuo account.",
            "{0} 枚のカードをアカウントに保存しました。",
            "已将 {0} 张牌保存到你的账号。",
        ],
        // EL MODO DE FONDO. Se ofrece al terminar una importación, cuando ya se
        // ha visto para qué sirve el programa.
        ["residente_ofrecer"] =
        [
            "Want it to run by itself whenever you open Arena? It syncs in the background and the site tells you when there's something new.",
            "¿Quieres que se ejecute solo cada vez que abras Arena? Sincroniza de fondo y la web te avisa cuando haya algo nuevo.",
            "Soll es künftig von selbst starten, wenn du Arena öffnest? Es synchronisiert im Hintergrund und die Website sagt dir, wenn es etwas Neues gibt.",
            "Voulez-vous qu'il se lance tout seul quand vous ouvrez Arena ? Il synchronise en arrière-plan et le site vous prévient quand il y a du nouveau.",
            "Queres que se execute sozinho sempre que abrires o Arena? Sincroniza em segundo plano e o site avisa-te quando houver novidades.",
            "Vuoi che parta da solo ogni volta che apri Arena? Sincronizza in background e il sito ti avvisa quando c'è qualcosa di nuovo.",
            "Arena を開くたびに自動で実行しますか？ バックグラウンドで同期し、新しいデータがあるとサイトが知らせます。",
            "要让它在你每次打开 Arena 时自动运行吗？它会在后台同步，有新数据时网站会提醒你。",
        ],
        ["residente_teclas"] =
        [
            "Enter for yes, N for no (it carries on by itself in 30 seconds).",
            "Intro para sí, N para no (en 30 segundos sigue sin hacer nada).",
            "Enter für ja, N für nein (nach 30 Sekunden geht es ohne weiter).",
            "Entrée pour oui, N pour non (au bout de 30 secondes, ça continue sans).",
            "Enter para sim, N para não (ao fim de 30 segundos segue sem fazer nada).",
            "Invio per sì, N per no (dopo 30 secondi prosegue senza).",
            "はいは Enter、いいえは N（30秒で先に進みます）。",
            "是按 Enter，否按 N（30 秒后自动继续）。",
        ],
        ["residente_puesto"] =
        [
            "Done. It'll start with Windows and wait for Arena, quietly. To undo it, run this program with --no-arrancar-solo.",
            "Hecho. Arrancará con Windows y esperará a Arena, sin molestar. Para deshacerlo, ejecuta este programa con --no-arrancar-solo.",
            "Erledigt. Es startet mit Windows und wartet unauffällig auf Arena. Zum Rückgängigmachen dieses Programm mit --no-arrancar-solo starten.",
            "C'est fait. Il démarrera avec Windows et attendra Arena, sans déranger. Pour annuler, lancez ce programme avec --no-arrancar-solo.",
            "Feito. Vai arrancar com o Windows e esperar pelo Arena, sem incomodar. Para desfazer, executa este programa com --no-arrancar-solo.",
            "Fatto. Partirà con Windows e aspetterà Arena, senza disturbare. Per annullare, esegui questo programma con --no-arrancar-solo.",
            "完了です。Windows の起動時に始まり、静かに Arena を待ちます。解除するには --no-arrancar-solo を付けて実行してください。",
            "完成。它会随 Windows 启动并安静地等待 Arena。要取消，请用 --no-arrancar-solo 运行本程序。",
        ],
        ["residente_quitado"] =
        [
            "It won't start with Windows any more.",
            "Ya no arrancará con Windows.",
            "Es startet nicht mehr mit Windows.",
            "Il ne démarrera plus avec Windows.",
            "Já não arranca com o Windows.",
            "Non partirà più con Windows.",
            "Windows 起動時には実行されなくなりました。",
            "已不再随 Windows 启动。",
        ],
        ["residente_fallo"] =
        [
            "Couldn't change the Windows startup setting ({0}).",
            "No se ha podido cambiar el arranque con Windows ({0}).",
            "Der Windows-Autostart konnte nicht geändert werden ({0}).",
            "Impossible de modifier le démarrage avec Windows ({0}).",
            "Não foi possível alterar o arranque com o Windows ({0}).",
            "Non è stato possibile cambiare l'avvio con Windows ({0}).",
            "Windows の自動起動設定を変更できませんでした（{0}）。",
            "无法修改随 Windows 启动的设置（{0}）。",
        ],
        ["sin_conexion"] =
        [
            "Couldn't reach MTG Corner: {0}",
            "No se pudo conectar con MTG Corner: {0}",
            "MTG Corner ist nicht erreichbar: {0}",
            "Impossible de joindre MTG Corner : {0}",
            "Não foi possível ligar ao MTG Corner: {0}",
            "Impossibile raggiungere MTG Corner: {0}",
            "MTG Corner に接続できませんでした: {0}",
            "无法连接 MTG Corner：{0}",
        ],
        ["abriendo_navegador"] =
        [
            "Opening your browser to confirm it's you…",
            "Abriendo tu navegador para confirmar que eres tú…",
            "Browser wird geöffnet, damit du bestätigst, dass du es bist…",
            "Ouverture de votre navigateur pour confirmer que c'est bien vous…",
            "A abrir o teu navegador para confirmares que és tu…",
            "Apertura del browser per confermare che sei tu…",
            "本人確認のためブラウザーを開いています…",
            "正在打开浏览器以确认是你本人…",
        ],
        ["si_no_abre"] =
        [
            "If it doesn't open on its own, go to: {0}",
            "Si no se abre solo, entra en: {0}",
            "Falls er sich nicht von selbst öffnet: {0}",
            "S'il ne s'ouvre pas tout seul, allez sur : {0}",
            "Se não abrir sozinho, vai a: {0}",
            "Se non si apre da solo, vai su: {0}",
            "自動で開かない場合はこちら: {0}",
            "如果没有自动打开，请访问：{0}",
        ],
        ["esperando_confirmacion"] =
        [
            "Waiting for confirmation (up to 3 minutes)…",
            "Esperando la confirmación (hasta 3 minutos)…",
            "Warte auf die Bestätigung (bis zu 3 Minuten)…",
            "En attente de la confirmation (jusqu'à 3 minutes)…",
            "À espera da confirmação (até 3 minutos)…",
            "In attesa della conferma (fino a 3 minuti)…",
            "確認を待っています（最大3分）…",
            "正在等待确认（最多 3 分钟）…",
        ],
        ["no_confirmado"] =
        [
            "Not confirmed in time. Nothing was read or saved.",
            "No se confirmó a tiempo. No se ha leído ni guardado nada.",
            "Nicht rechtzeitig bestätigt. Es wurde nichts gelesen und nichts gespeichert.",
            "Pas de confirmation à temps. Rien n'a été lu ni enregistré.",
            "Não foi confirmado a tempo. Nada foi lido nem guardado.",
            "Nessuna conferma in tempo. Non è stato letto né salvato nulla.",
            "時間内に確認されませんでした。何も読み取らず、何も保存していません。",
            "未在时限内确认。没有读取也没有保存任何内容。",
        ],
        ["confirmado"] =
        [
            "Confirmed.",
            "Confirmado.",
            "Bestätigt.",
            "Confirmé.",
            "Confirmado.",
            "Confermato.",
            "確認できました。",
            "已确认。",
        ],
        // Al confirmar por primera vez, cuando el código se cambia por el token
        // que se queda en este ordenador (ver Vinculo.cs).
        ["vinculo_guardado"] =
        [
            "Linked. This computer won't ask again: you can unlink it from the site whenever you want.",
            "Vinculado. Este ordenador ya no vuelve a preguntar: puedes desvincularlo desde la web cuando quieras.",
            "Verknüpft. Dieser Computer fragt nicht mehr: Du kannst die Verknüpfung jederzeit auf der Website aufheben.",
            "Lié. Cet ordinateur ne redemandera plus : vous pouvez le délier depuis le site quand vous voulez.",
            "Ligado. Este computador não volta a perguntar: podes desligá-lo no site quando quiseres.",
            "Collegato. Questo computer non chiede più: puoi scollegarlo dal sito quando vuoi.",
            "連携しました。今後このパソコンでは確認を求めません。サイトからいつでも解除できます。",
            "已绑定。这台电脑不再询问，你随时可以在网站上解除绑定。",
        ],
        // Y en las ejecuciones siguientes, en lugar de abrir el navegador.
        ["ya_vinculado"] =
        [
            "This computer is already linked to your MTG Corner account.",
            "Este ordenador ya está vinculado a tu cuenta de MTG Corner.",
            "Dieser Computer ist bereits mit deinem MTG-Corner-Konto verknüpft.",
            "Cet ordinateur est déjà lié à votre compte MTG Corner.",
            "Este computador já está ligado à tua conta do MTG Corner.",
            "Questo computer è già collegato al tuo account MTG Corner.",
            "このパソコンはすでに MTG Corner のアカウントと連携済みです。",
            "这台电脑已经和你的 MTG Corner 账号绑定。",
        ],
        // Cuando el servidor rechaza el token: revocado desde la web, o de una
        // cuenta que ya no existe. El fichero se borra, así que "vuelve a
        // ejecutar" basta de verdad.
        ["vinculo_caducado"] =
        [
            "This computer is no longer linked to your account. Run the program again to link it.",
            "Este ordenador ya no está vinculado a tu cuenta. Vuelve a ejecutar el programa para vincularlo.",
            "Dieser Computer ist nicht mehr mit deinem Konto verknüpft. Starte das Programm erneut, um ihn zu verknüpfen.",
            "Cet ordinateur n'est plus lié à votre compte. Relancez le programme pour le lier.",
            "Este computador já não está ligado à tua conta. Executa o programa outra vez para o ligar.",
            "Questo computer non è più collegato al tuo account. Esegui di nuovo il programma per collegarlo.",
            "このパソコンの連携は解除されています。もう一度プログラムを実行して連携してください。",
            "这台电脑的绑定已解除。请重新运行程序进行绑定。",
        ],
        ["leyendo_log"] =
        [
            "Reading your decks and wildcards from Arena's log…",
            "Leyendo tus mazos y comodines del registro de Arena…",
            "Lese deine Decks und Wildcards aus dem Arena-Log…",
            "Lecture de vos decks et jokers dans le journal d'Arena…",
            "A ler os teus baralhos e curingas do registo do Arena…",
            "Lettura dei tuoi mazzi e jolly dal registro di Arena…",
            "Arena のログからデッキとワイルドカードを読み取っています…",
            "正在从 Arena 日志读取你的套牌和万能牌…",
        ],
        ["sin_log"] =
        [
            "Couldn't find Arena's Player.log in {0}.",
            "No se encontró el Player.log de Arena en {0}.",
            "Arenas Player.log wurde in {0} nicht gefunden.",
            "Le Player.log d'Arena est introuvable dans {0}.",
            "Não foi encontrado o Player.log do Arena em {0}.",
            "Non si è trovato il Player.log di Arena in {0}.",
            "Arena の Player.log が {0} に見つかりませんでした。",
            "在 {0} 找不到 Arena 的 Player.log。",
        ],
        ["sin_log_2"] =
        [
            "Decks and wildcards won't be updated this time.",
            "Esta vez no se actualizarán los mazos ni los comodines.",
            "Decks und Wildcards werden diesmal nicht aktualisiert.",
            "Les decks et les jokers ne seront pas mis à jour cette fois-ci.",
            "Desta vez os baralhos e os curingas não serão atualizados.",
            "Questa volta mazzi e jolly non si aggiornano.",
            "今回はデッキとワイルドカードは更新されません。",
            "本次不会更新套牌和万能牌。",
        ],
        ["sin_detalle_1"] =
        [
            "Arena's log doesn't have the detailed data needed for your decks.",
            "El registro de Arena no trae los datos detallados que hacen falta para tus mazos.",
            "Im Arena-Log fehlen die ausführlichen Daten, die für deine Decks nötig sind.",
            "Le journal d'Arena ne contient pas les données détaillées nécessaires à vos decks.",
            "O registo do Arena não traz os dados detalhados necessários para os teus baralhos.",
            "Il registro di Arena non ha i dati dettagliati che servono per i tuoi mazzi.",
            "Arena のログに、デッキに必要な詳細データがありません。",
            "Arena 日志里没有套牌所需的详细数据。",
        ],
        ["sin_detalle_2"] =
        [
            "In Arena: gear icon → Account → check \"Detailed Logs (Plugin Support)\",",
            "En Arena: icono del engranaje → Cuenta → marca \"Detailed Logs (Plugin Support)\",",
            "In Arena: Zahnrad → Account → \"Detailed Logs (Plugin Support)\" ankreuzen,",
            "Dans Arena : icône d'engrenage → Compte → cochez \"Detailed Logs (Plugin Support)\",",
            "No Arena: ícone da engrenagem → Conta → marca \"Detailed Logs (Plugin Support)\",",
            "In Arena: icona dell'ingranaggio → Account → spunta \"Detailed Logs (Plugin Support)\",",
            "Arena で歯車アイコン → アカウント → \"Detailed Logs (Plugin Support)\" にチェックを入れ、",
            "在 Arena 中：齿轮图标 → 账户 → 勾选 \"Detailed Logs (Plugin Support)\"，",
        ],
        ["sin_detalle_3"] =
        [
            "restart Arena, and run this program again to import your decks.",
            "reinicia Arena y vuelve a ejecutar este programa para importar tus mazos.",
            "starte Arena neu und führe dieses Programm noch einmal aus, um deine Decks zu importieren.",
            "redémarrez Arena, puis relancez ce programme pour importer vos decks.",
            "reinicia o Arena e volta a executar este programa para importares os teus baralhos.",
            "riavvia Arena ed esegui di nuovo questo programma per importare i tuoi mazzi.",
            "Arena を再起動してから、このプログラムをもう一度実行してデッキを取り込んでください。",
            "重启 Arena，然后重新运行本程序来导入你的套牌。",
        ],
        ["log_encontrado"] =
        [
            "Found {0} login(s) and {1} deck change(s) in the log.",
            "En el registro hay {0} inicio(s) de sesión y {1} cambio(s) de mazo.",
            "Im Log stehen {0} Anmeldung(en) und {1} Deck-Änderung(en).",
            "Le journal contient {0} connexion(s) et {1} modification(s) de deck.",
            "No registo há {0} início(s) de sessão e {1} alteração(ões) de baralho.",
            "Nel registro ci sono {0} accesso/i e {1} modifica/che ai mazzi.",
            "ログにログイン {0} 件、デッキの変更 {1} 件が見つかりました。",
            "日志中有 {0} 次登录和 {1} 次套牌变更。",
        ],
        ["nada_que_guardar"] =
        [
            "There's nothing to save — neither the collection nor the log could be read.",
            "No hay nada que guardar: no se pudo leer ni la colección ni el registro.",
            "Es gibt nichts zu speichern — weder die Sammlung noch das Log konnten gelesen werden.",
            "Il n'y a rien à enregistrer : ni la collection ni le journal n'ont pu être lus.",
            "Não há nada para guardar: não foi possível ler nem a coleção nem o registo.",
            "Non c'è niente da salvare: non si è potuto leggere né la collezione né il registro.",
            "保存するものがありません。コレクションもログも読み取れませんでした。",
            "没有可保存的内容：收藏和日志都无法读取。",
        ],
        ["enviando"] =
        [
            "Sending your decks and wildcards to MTG Corner…",
            "Enviando tus mazos y comodines a MTG Corner…",
            "Sende deine Decks und Wildcards an MTG Corner…",
            "Envoi de vos decks et jokers à MTG Corner…",
            "A enviar os teus baralhos e curingas para o MTG Corner…",
            "Invio dei tuoi mazzi e jolly a MTG Corner…",
            "デッキとワイルドカードを MTG Corner に送信しています…",
            "正在把你的套牌和万能牌发送到 MTG Corner…",
        ],
        ["enviando_con_cartas"] =
        [
            "Sending {0} cards, your decks and wildcards to MTG Corner…",
            "Enviando {0} cartas, tus mazos y tus comodines a MTG Corner…",
            "Sende {0} Karten, deine Decks und Wildcards an MTG Corner…",
            "Envoi de {0} cartes, de vos decks et de vos jokers à MTG Corner…",
            "A enviar {0} cartas, os teus baralhos e os teus curingas para o MTG Corner…",
            "Invio di {0} carte, dei tuoi mazzi e dei tuoi jolly a MTG Corner…",
            "{0} 枚のカードとデッキ、ワイルドカードを MTG Corner に送信しています…",
            "正在把 {0} 张牌、你的套牌和万能牌发送到 MTG Corner…",
        ],
        ["sin_conexion_guardar"] =
        [
            "Couldn't reach MTG Corner to save: {0}. Nothing was saved.",
            "No se pudo conectar con MTG Corner para guardar: {0}. No se guardó nada.",
            "MTG Corner war zum Speichern nicht erreichbar: {0}. Es wurde nichts gespeichert.",
            "Impossible de joindre MTG Corner pour enregistrer : {0}. Rien n'a été enregistré.",
            "Não foi possível ligar ao MTG Corner para guardar: {0}. Nada foi guardado.",
            "Impossibile raggiungere MTG Corner per salvare: {0}. Non è stato salvato nulla.",
            "保存のために MTG Corner に接続できませんでした: {0}。何も保存していません。",
            "保存时无法连接 MTG Corner：{0}。没有保存任何内容。",
        ],
        ["rechazado"] =
        [
            "MTG Corner didn't accept the import (code {0}). Nothing was saved.",
            "MTG Corner no aceptó la importación (código {0}). No se guardó nada.",
            "MTG Corner hat den Import nicht angenommen (Code {0}). Es wurde nichts gespeichert.",
            "MTG Corner a refusé l'import (code {0}). Rien n'a été enregistré.",
            "O MTG Corner não aceitou a importação (código {0}). Nada foi guardado.",
            "MTG Corner non ha accettato l'importazione (codice {0}). Non è stato salvato nulla.",
            "MTG Corner が取り込みを受け付けませんでした（コード {0}）。何も保存していません。",
            "MTG Corner 未接受此次导入（代码 {0}）。没有保存任何内容。",
        ],
        ["leidos_mazos"] =
        [
            "Read {0} deck(s){1}.",
            "Se han leído {0} mazo(s){1}.",
            "{0} Deck(s){1} gelesen.",
            "{0} deck(s){1} lus.",
            "Foram lidos {0} baralho(s){1}.",
            "Letti {0} mazzo/i{1}.",
            "デッキ {0} 個{1}を読み取りました。",
            "已读取 {0} 个套牌{1}。",
        ],
        ["y_coleccion"] =
        [
            " and {0} distinct cards of your collection",
            " y {0} cartas distintas de tu colección",
            " und {0} verschiedene Karten deiner Sammlung",
            " et {0} cartes différentes de votre collection",
            " e {0} cartas diferentes da tua coleção",
            " e {0} carte diverse della tua collezione",
            "、コレクションの {0} 種類のカード",
            "，以及你收藏中的 {0} 张不同的牌",
        ],
        ["abriendo_revision"] =
        [
            "Opening your browser so you can choose what to save…",
            "Abriendo tu navegador para que elijas qué se guarda…",
            "Browser wird geöffnet, damit du auswählst, was gespeichert wird…",
            "Ouverture de votre navigateur pour que vous choisissiez ce qui sera enregistré…",
            "A abrir o teu navegador para escolheres o que se guarda…",
            "Apertura del browser per farti scegliere che cosa salvare…",
            "保存する内容を選べるよう、ブラウザーを開いています…",
            "正在打开浏览器，让你选择要保存的内容…",
        ],
        ["nada_hasta_confirmar"] =
        [
            "Nothing is saved until you confirm there. The link expires in an hour.",
            "No se guarda nada hasta que lo confirmes ahí. El enlace caduca en una hora.",
            "Es wird nichts gespeichert, bis du dort bestätigst. Der Link läuft in einer Stunde ab.",
            "Rien n'est enregistré tant que vous ne confirmez pas là-bas. Le lien expire dans une heure.",
            "Nada é guardado até confirmares aí. A ligação expira dentro de uma hora.",
            "Non si salva nulla finché non confermi lì. Il link scade tra un'ora.",
            "そこで確認するまで何も保存されません。リンクは1時間で切れます。",
            "在那里确认之前不会保存任何内容。该链接一小时后失效。",
        ],
        ["hecho"] =
        [
            "Done.",
            "Hecho.",
            "Fertig.",
            "Terminé.",
            "Pronto.",
            "Fatto.",
            "完了しました。",
            "完成。",
        ],
        ["hecho_coleccion"] =
        [
            "  Collection: saved as \"Arena\".",
            "  Colección: guardada como \"Arena\".",
            "  Sammlung: als \"Arena\" gespeichert.",
            "  Collection : enregistrée sous \"Arena\".",
            "  Coleção: guardada como \"Arena\".",
            "  Collezione: salvata come \"Arena\".",
            "  コレクション: \"Arena\" として保存しました。",
            "  收藏：已保存为 \"Arena\"。",
        ],
        ["hecho_mazos"] =
        [
            "  Decks: {0} saved ({1}).",
            "  Mazos: {0} guardados ({1}).",
            "  Decks: {0} gespeichert ({1}).",
            "  Decks : {0} enregistrés ({1}).",
            "  Baralhos: {0} guardados ({1}).",
            "  Mazzi: {0} salvati ({1}).",
            "  デッキ: {0} 個を保存しました（{1}）。",
            "  套牌：已保存 {0} 个（{1}）。",
        ],
        ["hecho_comodines"] =
        [
            "  Wildcards: updated.",
            "  Comodines: actualizados.",
            "  Wildcards: aktualisiert.",
            "  Jokers : mis à jour.",
            "  Curingas: atualizados.",
            "  Jolly: aggiornati.",
            "  ワイルドカード: 更新しました。",
            "  万能牌：已更新。",
        ],
        ["hecho_sin_traducir"] =
        [
            "  ({0} cards weren't recognized — they might be very new.)",
            "  ({0} cartas no se reconocieron; puede que sean muy nuevas.)",
            "  ({0} Karten wurden nicht erkannt — vielleicht sind sie ganz neu.)",
            "  ({0} cartes non reconnues — elles sont peut-être toutes récentes.)",
            "  ({0} cartas não foram reconhecidas; podem ser muito recentes.)",
            "  ({0} carte non riconosciute: forse sono molto recenti.)",
            "  （{0} 枚のカードは認識できませんでした。ごく新しいカードかもしれません。）",
            "  （有 {0} 张牌无法识别，可能是非常新的牌。）",
        ],
        ["arena_cerrado"] =
        [
            "MTG Arena isn't open. Open it now and wait until it has fully loaded…",
            "MTG Arena no está abierto. Ábrelo ahora y espera a que cargue del todo…",
            "MTG Arena ist nicht geöffnet. Öffne es jetzt und warte, bis es vollständig geladen ist…",
            "MTG Arena n'est pas ouvert. Ouvrez-le maintenant et attendez qu'il soit complètement chargé…",
            "O MTG Arena não está aberto. Abre-o agora e espera que carregue por completo…",
            "MTG Arena non è aperto. Aprilo adesso e aspetta che carichi del tutto…",
            "MTG Arena が開いていません。今すぐ起動して、完全に読み込まれるまで待ってください…",
            "MTG Arena 没有打开。现在启动它，并等待完全加载…",
        ],
        ["arena_cerrado_2"] =
        [
            "(up to 3 minutes; your decks and wildcards will be read either way)",
            "(hasta 3 minutos; tus mazos y comodines se leerán igualmente)",
            "(bis zu 3 Minuten; deine Decks und Wildcards werden so oder so gelesen)",
            "(jusqu'à 3 minutes ; vos decks et jokers seront lus dans tous les cas)",
            "(até 3 minutos; os teus baralhos e curingas serão lidos de qualquer forma)",
            "(fino a 3 minuti; i tuoi mazzi e jolly si leggono comunque)",
            "（最大3分。デッキとワイルドカードはどちらにせよ読み取ります）",
            "（最多 3 分钟；无论如何都会读取你的套牌和万能牌）",
        ],
        ["arena_no_abrio"] =
        [
            "Arena wasn't open in time, so your full collection can't be read this time.",
            "Arena no llegó a abrirse a tiempo, así que esta vez no se puede leer tu colección completa.",
            "Arena war nicht rechtzeitig offen, daher lässt sich deine ganze Sammlung diesmal nicht lesen.",
            "Arena n'était pas ouvert à temps : votre collection complète ne peut pas être lue cette fois-ci.",
            "O Arena não abriu a tempo, por isso desta vez não é possível ler a tua coleção completa.",
            "Arena non si è aperto in tempo, quindi questa volta non si può leggere la tua collezione completa.",
            "Arena が間に合わなかったため、今回はコレクション全体を読み取れません。",
            "Arena 未能及时打开，这次无法读取你的完整收藏。",
        ],
        ["arena_detectado"] =
        [
            "Arena detected. Reading your collection…",
            "Arena detectado. Leyendo tu colección…",
            "Arena erkannt. Lese deine Sammlung…",
            "Arena détecté. Lecture de votre collection…",
            "Arena detetado. A ler a tua coleção…",
            "Arena rilevato. Lettura della tua collezione…",
            "Arena を検出しました。コレクションを読み取っています…",
            "已检测到 Arena。正在读取你的收藏…",
        ],
        ["coleccion_leida"] =
        [
            "Read {0} cards from your collection.",
            "Se han leído {0} cartas de tu colección.",
            "{0} Karten aus deiner Sammlung gelesen.",
            "{0} cartes lues dans votre collection.",
            "Foram lidas {0} cartas da tua coleção.",
            "Lette {0} carte della tua collezione.",
            "コレクションから {0} 枚のカードを読み取りました。",
            "已从你的收藏中读取 {0} 张牌。",
        ],
        ["fallo_coleccion"] =
        [
            "Couldn't read the collection (attempt {0} of 3): {1}",
            "No se pudo leer la colección (intento {0} de 3): {1}",
            "Die Sammlung ließ sich nicht lesen (Versuch {0} von 3): {1}",
            "Impossible de lire la collection (tentative {0} sur 3) : {1}",
            "Não foi possível ler a coleção (tentativa {0} de 3): {1}",
            "Non si è potuta leggere la collezione (tentativo {0} di 3): {1}",
            "コレクションを読み取れませんでした（3回中 {0} 回目）: {1}",
            "无法读取收藏（第 {0} 次，共 3 次）：{1}",
        ],
        // Arena abierto como administrador (1.26.5; ver LectorArena.ArenaSinPermiso).
        ["sin_permiso"] =
        [
            "Arena is open as administrator, so Windows won't let MTG Corner read your collection.",
            "Arena está abierto como administrador y Windows no deja que MTG Corner lea tu colección.",
            "Arena läuft als Administrator, deshalb lässt Windows MTG Corner deine Sammlung nicht lesen.",
            "Arena est ouvert en tant qu'administrateur : Windows empêche MTG Corner de lire votre collection.",
            "O Arena está aberto como administrador e o Windows não deixa o MTG Corner ler a tua coleção.",
            "Arena è aperto come amministratore e Windows non lascia che MTG Corner legga la tua collezione.",
            "Arena が管理者として実行されているため、Windows が MTG Corner によるコレクションの読み取りを許可しません。",
            "Arena 正以管理员身份运行，Windows 不允许 MTG Corner 读取你的收藏。",
        ],
        ["sin_permiso_2"] =
        [
            "Close Arena and open it normally from its shortcut, or read it now with permission.",
            "Cierra Arena y ábrelo normal desde su acceso directo, o léela ahora con permiso.",
            "Schließe Arena und öffne es normal über die Verknüpfung, oder lies sie jetzt mit Berechtigung.",
            "Fermez Arena et rouvrez-le normalement depuis son raccourci, ou lisez-la maintenant avec l'autorisation.",
            "Fecha o Arena e abre-o normalmente pelo atalho, ou lê-a agora com permissão.",
            "Chiudi Arena e riaprilo normalmente dal collegamento, oppure leggila ora con il permesso.",
            "Arena を閉じてショートカットから通常どおり開くか、今すぐ許可を得て読み取ってください。",
            "请关闭 Arena 并从快捷方式正常打开，或者现在授予权限后读取。",
        ],
        ["sin_permiso_tecla"] =
        [
            "Press Enter to read it now (Windows will ask for permission), or wait to continue without it.",
            "Pulsa Intro para leerla ahora (Windows te pedirá permiso), o espera para seguir sin ella.",
            "Drücke die Eingabetaste, um sie jetzt zu lesen (Windows fragt nach der Berechtigung), oder warte, um ohne sie fortzufahren.",
            "Appuyez sur Entrée pour la lire maintenant (Windows vous demandera l'autorisation), ou patientez pour continuer sans elle.",
            "Carrega em Enter para a ler agora (o Windows vai pedir permissão), ou espera para continuar sem ela.",
            "Premi Invio per leggerla ora (Windows chiederà il permesso), oppure aspetta per continuare senza.",
            "今すぐ読み取るには Enter キーを押してください（Windows が許可を求めます）。待つとコレクションなしで続行します。",
            "按 Enter 立即读取（Windows 会请求权限），或稍候以不读取收藏继续。",
        ],
        ["leyendo_con_permiso"] =
        [
            "Reading the collection with permission…",
            "Leyendo la colección con permiso…",
            "Die Sammlung wird mit Berechtigung gelesen…",
            "Lecture de la collection avec l'autorisation…",
            "A ler a coleção com permissão…",
            "Lettura della collezione con il permesso…",
            "許可を得てコレクションを読み取っています…",
            "正在获得权限后读取收藏…",
        ],
        ["sin_permiso_fallo"] =
        [
            "The collection couldn't be read with permission either (Windows didn't grant it, or Arena closed).",
            "Tampoco se ha podido leer la colección con permiso (Windows no lo dio, o Arena se cerró).",
            "Auch mit Berechtigung ließ sich die Sammlung nicht lesen (Windows hat sie nicht erteilt, oder Arena wurde geschlossen).",
            "Impossible de lire la collection même avec l'autorisation (Windows ne l'a pas accordée, ou Arena s'est fermé).",
            "Também não foi possível ler a coleção com permissão (o Windows não a deu, ou o Arena fechou).",
            "Non è stato possibile leggere la collezione nemmeno con il permesso (Windows non l'ha concesso, o Arena si è chiuso).",
            "許可を得てもコレクションを読み取れませんでした（Windows が許可しなかったか、Arena が終了しました）。",
            "获得权限后仍无法读取收藏（Windows 未授予权限，或 Arena 已关闭）。",
        ],
        ["sup_sin_permiso"] =
        [
            "Arena is open as administrator, so Windows won't let me read your collection. Close Arena and open it normally, or read it now:",
            "Arena está abierto como administrador y Windows no me deja leer tu colección. Cierra Arena y ábrelo normal, o léela ahora:",
            "Arena läuft als Administrator, deshalb lässt Windows mich deine Sammlung nicht lesen. Schließe Arena und öffne es normal, oder lies sie jetzt:",
            "Arena est ouvert en tant qu'administrateur : Windows m'empêche de lire ta collection. Ferme Arena et rouvre-le normalement, ou lis-la maintenant :",
            "O Arena está aberto como administrador e o Windows não me deixa ler a tua coleção. Fecha o Arena e abre-o normalmente, ou lê-a agora:",
            "Arena è aperto come amministratore e Windows non mi lascia leggere la tua collezione. Chiudi Arena e riaprilo normalmente, oppure leggila ora:",
            "Arena が管理者として実行されているため、Windows がコレクションの読み取りを許可しません。Arena を閉じて通常どおり開くか、今すぐ読み取ってください：",
            "Arena 正以管理员身份运行，Windows 不允许我读取你的收藏。请关闭 Arena 后正常打开，或现在读取：",
        ],
        ["sup_leer_con_permiso"] =
        [
            "Read it now (Windows will ask for permission)",
            "Leer ahora (Windows pedirá permiso)",
            "Jetzt lesen (Windows fragt nach der Berechtigung)",
            "Lire maintenant (Windows demandera l'autorisation)",
            "Ler agora (o Windows vai pedir permissão)",
            "Leggi ora (Windows chiederà il permesso)",
            "今すぐ読み取る（Windows が許可を求めます）",
            "立即读取（Windows 会请求权限）",
        ],
        ["sup_coleccion_subida"] =
        [
            "Collection saved on MTG Corner: {0} cards.",
            "Colección guardada en MTG Corner: {0} cartas.",
            "Sammlung auf MTG Corner gespeichert: {0} Karten.",
            "Collection enregistrée sur MTG Corner : {0} cartes.",
            "Coleção guardada no MTG Corner: {0} cartas.",
            "Collezione salvata su MTG Corner: {0} carte.",
            "MTG Corner にコレクションを保存しました：{0} 枚。",
            "收藏已保存到 MTG Corner：{0} 张牌。",
        ],
        ["aviso_sin_coleccion"] =
        [
            "!! Your full collection (\"Arena\") will NOT be updated this time.",
            "!! Tu colección completa (\"Arena\") NO se actualizará esta vez.",
            "!! Deine vollständige Sammlung (\"Arena\") wird diesmal NICHT aktualisiert.",
            "!! Votre collection complète (\"Arena\") ne sera PAS mise à jour cette fois-ci.",
            "!! A tua coleção completa (\"Arena\") NÃO será atualizada desta vez.",
            "!! La tua collezione completa (\"Arena\") NON si aggiorna questa volta.",
            "!! 今回はコレクション全体（\"Arena\"）を更新しません。",
            "!! 本次不会更新你的完整收藏（\"Arena\"）。",
        ],
        ["aviso_sin_coleccion_2"] =
        [
            "   Your decks and wildcards can still be saved now.",
            "   Tus mazos y tus comodines sí se pueden guardar ahora.",
            "   Deine Decks und Wildcards lassen sich jetzt trotzdem speichern.",
            "   Vos decks et vos jokers peuvent tout de même être enregistrés maintenant.",
            "   Os teus baralhos e curingas podem na mesma ser guardados agora.",
            "   I tuoi mazzi e i tuoi jolly si possono comunque salvare adesso.",
            "   デッキとワイルドカードは今このまま保存できます。",
            "   你的套牌和万能牌现在仍然可以保存。",
        ],
        ["no_pude_leer"] =
        [
            "Couldn't read {0}: {1}",
            "No se pudo leer {0}: {1}",
            "{0} ließ sich nicht lesen: {1}",
            "Impossible de lire {0} : {1}",
            "Não foi possível ler {0}: {1}",
            "Non si è potuto leggere {0}: {1}",
            "{0} を読み取れませんでした: {1}",
            "无法读取 {0}：{1}",
        ],
        ["cerrando"] =
        [
            "Closing in {0} s… (any key closes it now)",
            "Se cierra en {0} s… (cualquier tecla lo cierra ya)",
            "Schließt in {0} s… (beliebige Taste schließt sofort)",
            "Fermeture dans {0} s… (une touche ferme tout de suite)",
            "Fecha em {0} s… (qualquer tecla fecha já)",
            "Si chiude tra {0} s… (un tasto qualsiasi chiude subito)",
            "{0} 秒後に閉じます…（キーを押すとすぐ閉じます）",
            "{0} 秒后关闭…（按任意键立即关闭）",
        ],
        // La columna de iconos sobre el juego (Columna.cs): un nombre por icono.
        ["col_importar"] =
        [
            "Import collection now", "Importar la colección ahora", "Sammlung jetzt importieren", "Importer la collection maintenant",
            "Importar a coleção agora", "Importa la collezione adesso", "今すぐコレクションを取り込む", "立即导入收藏",
        ],
        ["col_coleccion"] =
        [
            "My collection", "Mi colección", "Meine Sammlung", "Ma collection",
            "A minha coleção", "La mia collezione", "マイコレクション", "我的收藏",
        ],
        ["col_constructor"] =
        [
            "Deck builder", "Constructor de mazos", "Deckbuilder", "Constructeur de deck",
            "Construtor de baralhos", "Costruttore di mazzi", "デッキビルダー", "套牌构筑器",
        ],
        ["col_arranque_si"] =
        [
            "Starts with Windows: on", "Arranque automático: sí", "Autostart: an", "Démarrage auto : oui",
            "Arranque automático: sim", "Avvio automatico: sì", "自動起動：オン", "自动启动：开",
        ],
        ["col_arranque_no"] =
        [
            "Starts with Windows: off", "Arranque automático: no", "Autostart: aus", "Démarrage auto : non",
            "Arranque automático: não", "Avvio automatico: no", "自動起動：オフ", "自动启动：关",
        ],
        ["col_salir"] =
        [
            "Close MTG Corner", "Cerrar MTG Corner", "MTG Corner schließen", "Fermer MTG Corner",
            "Fechar o MTG Corner", "Chiudi MTG Corner", "MTG Corner を終了", "关闭 MTG Corner",
        ],
        // Tras poner el arranque automático: ya está funcionando, no hace falta reiniciar.
        ["residente_lanzado"] =
        [
            "It's already running in the background: no need to sign in again or restart.",
            "Ya está funcionando de fondo: no hace falta reiniciar ni volver a entrar.",
            "Es läuft schon im Hintergrund: kein Neustart und keine neue Anmeldung nötig.",
            "Il tourne déjà en arrière-plan : pas besoin de redémarrer ni de vous reconnecter.",
            "Já está a funcionar em segundo plano: não é preciso reiniciar nem voltar a entrar.",
            "È già in esecuzione in background: non serve riavviare né rientrare.",
            "すでにバックグラウンドで動いています。再起動や再ログインは不要です。",
            "已经在后台运行：无需重启或重新登录。",
        ],
        // Al acabar una ejecución normal: el programa se queda de fondo y la
        // columna aparece sobre Arena. Dice DÓNDE mirar, que es lo que faltaba.
        ["columna_puesta"] =
        [
            "MTG Corner stays in the background: with Arena in front you'll see its column on the right edge. To remove it, use \"Close MTG Corner\" there.",
            "MTG Corner se queda de fondo: con Arena delante verás su columna en el borde derecho. Para quitarla, pulsa «Cerrar MTG Corner» ahí mismo.",
            "MTG Corner läuft im Hintergrund weiter: Wenn Arena im Vordergrund ist, siehst du seine Leiste am rechten Rand. Zum Entfernen dort „MTG Corner schließen“ wählen.",
            "MTG Corner reste en arrière-plan : avec Arena au premier plan, sa colonne apparaît sur le bord droit. Pour l'enlever, choisissez « Fermer MTG Corner » dessus.",
            "O MTG Corner fica em segundo plano: com o Arena à frente vês a coluna na margem direita. Para a tirar, usa «Fechar o MTG Corner» aí.",
            "MTG Corner resta in background: con Arena in primo piano vedrai la sua colonna sul bordo destro. Per toglierla, usa «Chiudi MTG Corner» lì.",
            "MTG Corner はバックグラウンドに残ります。Arena を前面にすると右端に列が表示されます。消すには、そこで「MTG Corner を終了」を選んでください。",
            "MTG Corner 会留在后台：当 Arena 在前台时，右侧边缘会出现它的图标列。要移除，请在那里选择“关闭 MTG Corner”。",
        ],
        // Las filas que pone el juego en la columna (Contexto.cs). {0} = mazo o carta.
        ["col_mejorar"] =
        [
            "Improve “{0}”", "Mejorar «{0}»", "„{0}“ verbessern", "Améliorer « {0} »",
            "Melhorar «{0}»", "Migliorare «{0}»", "「{0}」を改善", "改进“{0}”",
        ],
        ["col_similares"] =
        [
            "Cards similar to {0}", "Cartas similares a {0}", "Karten ähnlich wie {0}", "Cartes similaires à {0}",
            "Cartas semelhantes a {0}", "Carte simili a {0}", "{0} に似たカード", "与 {0} 相似的牌",
        ],
        ["col_combos"] =
        [
            "Combos with {0}", "Combos con {0}", "Combos mit {0}", "Combos avec {0}",
            "Combos com {0}", "Combo con {0}", "{0} のコンボ", "{0} 的组合技",
        ],
        ["col_rival_mira"] =
        [
            "Opponent is looking at {0}", "El rival mira {0}", "Gegner schaut auf {0}", "L'adversaire regarde {0}",
            "O adversário olha para {0}", "L'avversario guarda {0}", "対戦相手が見ているカード: {0}", "对手正在查看 {0}",
        ],
        // Las amenazas del rival (Program.VigilarAmenazas). {0} = lo que produce el combo.
        ["col_amenaza"] =
        [
            "Opponent combo on board: {0}", "Combo del rival en mesa: {0}", "Gegner-Combo auf dem Feld: {0}", "Combo adverse en jeu : {0}",
            "Combo do adversário em mesa: {0}", "Combo avversario in campo: {0}", "対戦相手のコンボ成立: {0}", "对手场上的组合技：{0}",
        ],
        ["col_amenaza_casi"] =
        [
            "Opponent one card from: {0}", "Rival a una carta de: {0}", "Gegner eine Karte entfernt von: {0}", "Adversaire à une carte de : {0}",
            "Adversário a uma carta de: {0}", "Avversario a una carta da: {0}", "対戦相手はあと1枚: {0}", "对手只差一张牌：{0}",
        ],
        // El aviso encima del juego. {0} = las piezas, {1} = lo que produce.
        ["sup_amenaza"] =
        [
            "Opponent has a combo on the board: {0} → {1}", "El rival tiene un combo en mesa: {0} → {1}", "Der Gegner hat eine Combo auf dem Feld: {0} → {1}", "L'adversaire a un combo en jeu : {0} → {1}",
            "O adversário tem um combo em mesa: {0} → {1}", "L'avversario ha un combo in campo: {0} → {1}", "対戦相手のコンボが成立: {0} → {1}", "对手场上有组合技：{0} → {1}",
        ],
        ["sup_amenaza_casi"] =
        [
            "Opponent is one card from a combo: {0} → {1}", "El rival está a una carta de un combo: {0} → {1}", "Der Gegner ist eine Karte von einer Combo entfernt: {0} → {1}", "L'adversaire est à une carte d'un combo : {0} → {1}",
            "O adversário está a uma carta de um combo: {0} → {1}", "L'avversario è a una carta da un combo: {0} → {1}", "対戦相手はコンボまであと1枚: {0} → {1}", "对手只差一张牌就能组合技：{0} → {1}",
        ],
        // TUS COMBOS (1.26.4): todas las piezas en mesa, mano o zona de mando; o te falta una que está en tu mazo.
        // {0} = las piezas, {1} = qué hace, {2} = la que falta.
        ["sup_mi_combo"] =
        [
            "You have a combo ready: {0} → {1}", "Tienes un combo listo: {0} → {1}", "Du hast eine Combo bereit: {0} → {1}", "Tu as un combo prêt : {0} → {1}",
            "Tens um combo pronto: {0} → {1}", "Hai una combo pronta: {0} → {1}", "コンボの準備ができています: {0} → {1}", "你的组合技已就绪：{0} → {1}",
        ],
        ["sup_mi_combo_casi"] =
        [
            "One card from your combo, {2} is in your deck: {0} → {1}", "Te falta una carta para tu combo, {2} está en tu mazo: {0} → {1}", "Eine Karte fehlt dir zur Combo, {2} ist in deinem Deck: {0} → {1}", "Il te manque une carte pour ton combo, {2} est dans ton deck : {0} → {1}",
            "Falta-te uma carta para o teu combo, {2} está no teu baralho: {0} → {1}", "Ti manca una carta per la tua combo, {2} è nel tuo mazzo: {0} → {1}", "コンボまであと1枚、{2} はデッキにあります: {0} → {1}", "你的组合技只差一张，{2} 在你的套牌里：{0} → {1}",
        ],
        // El rótulo del panel de una amenaza. {0} = produce, {1} = en mesa, {2} = falta.
        ["panel_mesa"] =
        [
            "{0} — on the board: {1}", "{0} — en mesa: {1}", "{0} — auf dem Feld: {1}", "{0} — en jeu : {1}",
            "{0} — em mesa: {1}", "{0} — in campo: {1}", "{0} — 場: {1}", "{0} — 场上：{1}",
        ],
        ["panel_mesa_falta"] =
        [
            "{0} — on the board: {1} · missing: {2}", "{0} — en mesa: {1} · falta: {2}", "{0} — auf dem Feld: {1} · fehlt: {2}", "{0} — en jeu : {1} · manque : {2}",
            "{0} — em mesa: {1} · falta: {2}", "{0} — in campo: {1} · manca: {2}", "{0} — 場: {1} · 不足: {2}", "{0} — 场上：{1} · 缺少：{2}",
        ],
        ["col_sinergias"] =
        [
            "Synergies with {0}", "Sinergias con {0}", "Synergien mit {0}", "Synergies avec {0}",
            "Sinergias com {0}", "Sinergie con {0}", "{0} とのシナジー", "与 {0} 的协同",
        ],
        // Rótulos del panel de sinergias. {0} = la regla («vida», «auras»…).
        ["panel_sin_pagan"] =
        [
            "Cards that benefit from what it gives: {0}", "Cartas que aprovechan lo que da: {0}", "Karten, die davon profitieren: {0}", "Cartes qui profitent de ce qu'elle donne : {0}",
            "Cartas que aproveitam o que dá: {0}", "Carte che sfruttano ciò che dà: {0}", "与えるものを活かすカード: {0}", "利用其收益的牌：{0}",
        ],
        ["panel_sin_dan"] =
        [
            "Cards that give it what it wants: {0}", "Cartas que le dan lo que aprovecha: {0}", "Karten, die ihr geben, was sie braucht: {0}", "Cartes qui lui donnent ce qu'elle exploite : {0}",
            "Cartas que lhe dão o que aproveita: {0}", "Carte che le danno ciò che sfrutta: {0}", "必要なものを与えるカード: {0}", "提供其所需的牌：{0}",
        ],
        ["panel_sin_sinergias"] =
        [
            "No known synergies for this card.", "Esta carta no tiene sinergias conocidas.", "Für diese Karte sind keine Synergien bekannt.", "Aucune synergie connue pour cette carte.",
            "Esta carta não tem sinergias conhecidas.", "Nessuna sinergia conosciuta per questa carta.", "このカードの既知のシナジーはありません。", "这张牌没有已知的协同。",
        ],
        // El resumen de la partida por IA.
        ["col_resumen"] =
        [
            "Match summary (AI)", "Resumen de la partida (IA)", "Spielzusammenfassung (KI)", "Résumé de la partie (IA)",
            "Resumo da partida (IA)", "Riepilogo della partita (IA)", "対戦のまとめ（AI）", "对局总结（AI）",
        ],
        ["sup_resumen"] =
        [
            "Match over. The column now offers an AI review of it.", "Partida terminada. La columna te ofrece ahora un análisis por IA.", "Spiel vorbei. Die Leiste bietet jetzt eine KI-Auswertung an.", "Partie terminée. La colonne propose maintenant une analyse par IA.",
            "Partida terminada. A coluna oferece agora uma análise por IA.", "Partita finita. La colonna ora offre un'analisi con IA.", "対戦終了。列から AI の振り返りを見られます。", "对局结束。侧栏现在可提供 AI 复盘。",
        ],
        ["sup_resumen_fallo"] =
        [
            "The summary couldn't be made right now.", "No se ha podido hacer el resumen ahora mismo.", "Die Zusammenfassung konnte gerade nicht erstellt werden.", "Le résumé n'a pas pu être fait pour l'instant.",
            "Não foi possível fazer o resumo agora.", "Non è stato possibile fare il riepilogo adesso.", "今はまとめを作成できませんでした。", "现在无法生成总结。",
        ],
        // Las secciones del resumen de la partida y su pie.
        ["res_como_fue"] =
        [
            "How it went", "Cómo fue", "So lief es", "Comment ça s'est passé",
            "Como foi", "Com'è andata", "試合の流れ", "对局经过",
        ],
        ["res_motivo"] =
        [
            "Why", "Por qué", "Warum", "Pourquoi",
            "Porquê", "Perché", "理由", "原因",
        ],
        ["res_errores"] =
        [
            "Mistakes", "Errores", "Fehler", "Erreurs",
            "Erros", "Errori", "ミス", "失误",
        ],
        ["res_consejos"] =
        [
            "Next time", "La próxima vez", "Nächstes Mal", "La prochaine fois",
            "Da próxima vez", "La prossima volta", "次回に向けて", "下次建议",
        ],
        ["panel_copiar"] =
        [
            "Copy", "Copiar", "Kopieren", "Copier",
            "Copiar", "Copia", "コピー", "复制",
        ],
        ["panel_copiado"] =
        [
            "Copied", "Copiado", "Kopiert", "Copié",
            "Copiado", "Copiato", "コピー済み", "已复制",
        ],
        ["panel_rueda"] =
        [
            "Scroll with the mouse wheel to read the rest.", "Baja con la rueda del ratón para leer el resto.", "Mit dem Mausrad scrollen, um den Rest zu lesen.", "Faites défiler avec la molette pour lire la suite.",
            "Use a roda do rato para ler o resto.", "Scorri con la rotellina per leggere il resto.", "マウスホイールで続きを読めます。", "滚动鼠标滚轮查看其余内容。",
        ],
        ["col_version"] =
        [
            "MTG Corner v{0} · check for updates", "MTG Corner v{0} · buscar actualización", "MTG Corner v{0} · nach Updates suchen", "MTG Corner v{0} · vérifier les mises à jour",
            "MTG Corner v{0} · procurar atualização", "MTG Corner v{0} · cerca aggiornamenti", "MTG Corner v{0} · 更新を確認", "MTG Corner v{0} · 检查更新",
        ],
        ["sup_version_ultima"] =
        [
            "You have the latest version (v{0}).", "Tienes la última versión (v{0}).", "Du hast die neueste Version (v{0}).", "Vous avez la dernière version (v{0}).",
            "Tens a versão mais recente (v{0}).", "Hai l'ultima versione (v{0}).", "最新バージョン（v{0}）です。", "你已是最新版本（v{0}）。",
        ],
        ["sup_version_nueva"] =
        [
            "Version {0} is out (you have {1}). Opening the download page.", "Hay una versión {0} (tienes la {1}). Se abre la página de descarga.", "Version {0} ist da (du hast {1}). Die Downloadseite wird geöffnet.", "La version {0} est sortie (vous avez la {1}). Ouverture de la page de téléchargement.",
            "Saiu a versão {0} (tens a {1}). A abrir a página de download.", "È uscita la versione {0} (hai la {1}). Si apre la pagina di download.", "バージョン {0} が公開されています（現在 {1}）。ダウンロードページを開きます。", "已发布版本 {0}（你当前是 {1}）。正在打开下载页面。",
        ],
        ["col_sinergia_rival"] =
        [
            "Opponent synergy: {0}", "Sinergia del rival: {0}", "Synergie des Gegners: {0}", "Synergie de l'adversaire : {0}",
            "Sinergia do adversário: {0}", "Sinergia dell'avversario: {0}", "相手のシナジー: {0}", "对手协同：{0}",
        ],
        ["sup_sinergia_rival"] =
        [
            "Opponent synergy ({0}): {1}", "Sinergia del rival ({0}): {1}", "Synergie des Gegners ({0}): {1}", "Synergie de l'adversaire ({0}) : {1}",
            "Sinergia do adversário ({0}): {1}", "Sinergia dell'avversario ({0}): {1}", "相手のシナジー（{0}）: {1}", "对手协同（{0}）：{1}",
        ],
        ["panel_rival_dan"] =
        [
            "Enablers ({0}) · ▲ on the battlefield", "Las que lo dan ({0}) · ▲ en mesa", "Ermöglicher ({0}) · ▲ im Spiel", "Celles qui le donnent ({0}) · ▲ sur le champ de bataille",
            "As que o dão ({0}) · ▲ em jogo", "Quelle che lo danno ({0}) · ▲ in gioco", "供給側（{0}）· ▲ 戦場", "提供方（{0}）· ▲ 在场",
        ],
        ["panel_rival_aprovechan"] =
        [
            "Payoffs ({0}) · ▲ on the battlefield", "Las que lo aprovechan ({0}) · ▲ en mesa", "Nutznießer ({0}) · ▲ im Spiel", "Celles qui en profitent ({0}) · ▲ sur le champ de bataille",
            "As que o aproveitam ({0}) · ▲ em jogo", "Quelle che lo sfruttano ({0}) · ▲ in gioco", "活用側（{0}）· ▲ 戦場", "受益方（{0}）· ▲ 在场",
        ],
        ["regla_sacrificio"] =
        [
            "sacrifice", "sacrificio", "Opfern", "sacrifice",
            "sacrifício", "sacrificio", "生け贄", "牺牲",
        ],
        ["regla_fichas"] =
        [
            "tokens", "fichas", "Spielsteine", "jetons",
            "fichas", "pedine", "トークン", "衍生物",
        ],
        ["regla_vida"] =
        [
            "life gain", "ganar vida", "Lebensgewinn", "gain de vie",
            "ganho de vida", "guadagno di vita", "ライフ獲得", "获得生命",
        ],
        ["regla_descarte"] =
        [
            "discard", "descarte", "Abwerfen", "défausse",
            "descarte", "scarto", "ディスカード", "弃牌",
        ],
        ["regla_cementerio"] =
        [
            "graveyard", "cementerio", "Friedhof", "cimetière",
            "cemitério", "cimitero", "墓地", "坟场",
        ],
        ["regla_contadores"] =
        [
            "counters", "contadores", "Marken", "marqueurs",
            "marcadores", "segnalini", "カウンター", "指示物",
        ],
        ["regla_artefactos"] =
        [
            "artifacts", "artefactos", "Artefakte", "artefacts",
            "artefatos", "artefatti", "アーティファクト", "神器",
        ],
        ["regla_auras"] =
        [
            "auras", "auras", "Auren", "auras",
            "auras", "aure", "オーラ", "灵气",
        ],
        ["regla_encantamientos"] =
        [
            "enchantments", "encantamientos", "Verzauberungen", "enchantements",
            "encantamentos", "incantesimi", "エンチャント", "结界",
        ],
        ["regla_equipo"] =
        [
            "equipment", "equipo", "Ausrüstung", "équipements",
            "equipamentos", "equipaggiamenti", "装備品", "武具",
        ],
        ["regla_hechizos"] =
        [
            "instants and sorceries", "instantáneos y conjuros", "Spontanzauber und Hexereien", "éphémères et rituels",
            "mágicas instantâneas e feitiços", "istantanei e stregonerie", "インスタントとソーサリー", "瞬间与法术",
        ],
        ["regla_robar"] =
        [
            "card draw", "robar cartas", "Kartenziehen", "pioche",
            "comprar cartas", "pescare carte", "ドロー", "抓牌",
        ],
        ["ayuda_importar"] =
        [
            "Reads your Arena collection from the game's log and uploads it to your MTG Corner account.", "Lee tu colección de Arena del registro del juego y la sube a tu cuenta de MTG Corner.", "Liest deine Arena-Sammlung aus dem Spielprotokoll und lädt sie in dein MTG-Corner-Konto.", "Lit votre collection Arena dans le journal du jeu et l'envoie sur votre compte MTG Corner.",
            "Lê a tua coleção do Arena a partir do registo do jogo e envia-a para a tua conta MTG Corner.", "Legge la tua collezione di Arena dal registro del gioco e la carica sul tuo account MTG Corner.", "ゲームのログから Arena のコレクションを読み取り、MTG Corner のアカウントに送ります。", "从游戏日志读取你的 Arena 收藏并上传到你的 MTG Corner 账户。",
        ],
        ["ayuda_coleccion"] =
        [
            "Opens your collection on the website: your decks, what you own and what each card is worth.", "Abre tu colección en la web: tus mazos, lo que tienes y lo que vale cada carta.", "Öffnet deine Sammlung auf der Website: deine Decks, was du besitzt und was jede Karte wert ist.", "Ouvre votre collection sur le site : vos decks, ce que vous possédez et la valeur de chaque carte.",
            "Abre a tua coleção no site: os teus baralhos, o que tens e quanto vale cada carta.", "Apre la tua collezione sul sito: i tuoi mazzi, cosa possiedi e quanto vale ogni carta.", "サイトでコレクションを開きます：デッキ、所持カード、各カードの価格。", "在网站上打开你的收藏：你的套牌、拥有的牌和每张牌的价格。",
        ],
        ["ayuda_constructor"] =
        [
            "Opens the deck builder: describe what you want to play and get a full list with its curve and what you are missing.", "Abre el constructor de mazos: describe lo que quieres jugar y sale una lista completa con su curva y lo que te falta.", "Öffnet den Deckbauer: Beschreibe, was du spielen willst, und bekomme eine komplette Liste mit Kurve und dem, was dir fehlt.", "Ouvre le constructeur de decks : décrivez ce que vous voulez jouer et obtenez une liste complète avec sa courbe et ce qu'il vous manque.",
            "Abre o construtor de baralhos: descreve o que queres jogar e recebe uma lista completa com a curva e o que te falta.", "Apre il costruttore di mazzi: descrivi cosa vuoi giocare e ottieni una lista completa con la curva e cosa ti manca.", "デッキビルダーを開きます：遊びたい内容を書くと、マナカーブと不足カード付きの完全なリストが出ます。", "打开套牌构筑器：描述你想玩的内容，即可得到完整牌表、曲线和缺少的牌。",
        ],
        ["ayuda_arranque"] =
        [
            "Whether MTG Corner starts with Windows, so the column is there whenever you open Arena.", "Si MTG Corner arranca con Windows, para que la columna esté ahí cada vez que abres Arena.", "Ob MTG Corner mit Windows startet, damit die Leiste da ist, sobald du Arena öffnest.", "Si MTG Corner démarre avec Windows, pour que la colonne soit là dès que vous ouvrez Arena.",
            "Se o MTG Corner arranca com o Windows, para a coluna estar lá sempre que abres o Arena.", "Se MTG Corner si avvia con Windows, così la colonna c'è ogni volta che apri Arena.", "Windows 起動時に MTG Corner も起動するか。Arena を開くたびに列が表示されます。", "MTG Corner 是否随 Windows 启动，这样每次打开 Arena 时侧栏都在。",
        ],
        ["ayuda_salir"] =
        [
            "Closes MTG Corner. The column disappears until you run it again.", "Cierra MTG Corner. La columna desaparece hasta que lo vuelvas a ejecutar.", "Schließt MTG Corner. Die Leiste verschwindet, bis du es wieder startest.", "Ferme MTG Corner. La colonne disparaît jusqu'à ce que vous le relanciez.",
            "Fecha o MTG Corner. A coluna desaparece até o voltares a executar.", "Chiude MTG Corner. La colonna sparisce finché non lo riavvii.", "MTG Corner を終了します。再度起動するまで列は表示されません。", "关闭 MTG Corner。侧栏会消失，直到你再次运行。",
        ],
        ["ayuda_version"] =
        [
            "The version you are running. Click to check whether there is a newer one and download it.", "La versión que tienes. Pulsa para comprobar si hay una más nueva y descargarla.", "Deine aktuelle Version. Klicke, um zu prüfen, ob es eine neuere gibt, und sie herunterzuladen.", "La version que vous utilisez. Cliquez pour vérifier s'il en existe une plus récente et la télécharger.",
            "A versão que tens. Clica para verificar se há uma mais recente e descarregá-la.", "La versione che hai. Clicca per controllare se ce n'è una più recente e scaricarla.", "現在のバージョン。クリックすると新しいバージョンの有無を確認してダウンロードできます。", "你当前的版本。点击检查是否有新版本并下载。",
        ],
        ["ayuda_mejorar"] =
        [
            "Your deck's cards: the smart deck builder at the top, and below each card, to see its similar cards, combos and synergies.", "Las cartas de tu mazo: arriba, el creador de mazos inteligente; debajo, cada carta, para ver sus similares, combos y sinergias.", "Die Karten deines Decks: oben der smarte Deckbauer, darunter jede Karte mit ähnlichen Karten, Kombos und Synergien.", "Les cartes de ton deck : en haut, le créateur de decks intelligent ; en dessous, chaque carte, pour voir ses similaires, combos et synergies.",
            "As cartas do teu baralho: em cima, o criador de baralhos inteligente; em baixo, cada carta, para ver semelhantes, combos e sinergias.", "Le carte del tuo mazzo: in alto il creatore di mazzi intelligente; sotto, ogni carta, per vedere simili, combo e sinergie.", "デッキのカード一覧：上はスマートデッキビルダー、下は各カード（類似・コンボ・シナジーを表示）。", "你的套牌中的牌：上方是智能组牌器，下方是每张牌，可查看相似牌、组合技和协同。",
        ],
        ["ayuda_similares"] =
        [
            "Cards that do something similar to that card (yours or the opponent's), legal in this format and in your deck's colours.", "Cartas que hacen algo parecido a esa carta (tuya o del rival), legales en este formato y de los colores de tu mazo.", "Karten, die etwas Ähnliches tun wie diese Karte (deine oder die des Gegners), legal in diesem Format und in den Farben deines Decks.", "Des cartes qui font quelque chose de similaire à cette carte (la vôtre ou celle de l'adversaire), légales dans ce format et dans les couleurs de votre deck.",
            "Cartas que fazem algo parecido com essa carta (tua ou do adversário), legais neste formato e das cores do teu baralho.", "Carte che fanno qualcosa di simile a quella carta (tua o dell'avversario), legali in questo formato e nei colori del tuo mazzo.", "そのカード（自分または相手の）と似た働きをするカード。このフォーマットで使え、デッキの色に合うもの。", "与该牌（你的或对手的）功能相似的牌，在本赛制合法且符合你套牌的颜色。",
        ],
        ["ayuda_combos"] =
        [
            "Known combos (Commander Spellbook) that include the last card you played, in this format.", "Combos conocidos (Commander Spellbook) en los que entra la última carta que has jugado, en este formato.", "Bekannte Kombos (Commander Spellbook) mit deiner zuletzt gespielten Karte, in diesem Format.", "Les combos connus (Commander Spellbook) qui incluent la dernière carte jouée, dans ce format.",
            "Combos conhecidos (Commander Spellbook) onde entra a última carta que jogaste, neste formato.", "Combo noti (Commander Spellbook) in cui entra l'ultima carta che hai giocato, in questo formato.", "最後にプレイしたカードを含む既知のコンボ（Commander Spellbook）。このフォーマット内。", "包含你最近打出的牌的已知组合技（Commander Spellbook），限本赛制。",
        ],
        ["ayuda_sinergias"] =
        [
            "Cards that pair well with the last card you played: what it enables and what feeds it.", "Cartas que casan con la última que has jugado: lo que ella habilita y lo que la alimenta.", "Karten, die mit deiner zuletzt gespielten Karte harmonieren: was sie ermöglicht und was sie versorgt.", "Des cartes qui s'accordent avec la dernière carte jouée : ce qu'elle permet et ce qui l'alimente.",
            "Cartas que combinam com a última que jogaste: o que ela permite e o que a alimenta.", "Carte che si abbinano all'ultima che hai giocato: ciò che abilita e ciò che la alimenta.", "最後にプレイしたカードと相性のよいカード：それが可能にするものと、それを支えるもの。", "与你最近打出的牌配合良好的牌：它能带动什么，以及什么能支持它。",
        ],
        ["ayuda_amenaza"] =
        [
            "A known combo the opponent has on the battlefield, or is one card away from. Click to see the pieces.", "Un combo conocido que el rival tiene en mesa, o al que le falta una carta. Pulsa para ver las piezas.", "Eine bekannte Kombo, die der Gegner im Spiel hat oder der nur eine Karte fehlt. Klicke, um die Teile zu sehen.", "Un combo connu que l'adversaire a sur le champ de bataille, ou auquel il manque une carte. Cliquez pour voir les pièces.",
            "Um combo conhecido que o adversário tem em jogo, ou ao qual falta uma carta. Clica para ver as peças.", "Un combo noto che l'avversario ha in gioco, o a cui manca una carta. Clicca per vedere i pezzi.", "相手が戦場に揃えている、または残り1枚の既知コンボ。クリックでパーツを表示。", "对手已在场上组成、或只差一张牌的已知组合技。点击查看组件。",
        ],
        ["ayuda_sinergiarival"] =
        [
            "A synergy between cards the opponent has shown this game (battlefield, graveyard, stack). Click to see which cards.", "Una sinergia entre cartas que el rival ha enseñado en esta partida (mesa, cementerio, pila). Pulsa para ver cuáles.", "Eine Synergie zwischen Karten, die der Gegner in diesem Spiel gezeigt hat (Spielfeld, Friedhof, Stapel). Klicke, um sie zu sehen.", "Une synergie entre des cartes que l'adversaire a montrées dans cette partie (champ de bataille, cimetière, pile). Cliquez pour les voir.",
            "Uma sinergia entre cartas que o adversário mostrou nesta partida (jogo, cemitério, pilha). Clica para ver quais.", "Una sinergia tra carte che l'avversario ha mostrato in questa partita (gioco, cimitero, pila). Clicca per vederle.", "この対戦で相手が見せたカード同士のシナジー（戦場、墓地、スタック）。クリックで表示。", "对手本局已展示的牌之间的协同（战场、坟场、堆叠）。点击查看是哪些牌。",
        ],
        ["ayuda_resumen"] =
        [
            "An AI review of the match that just ended: why you won or lost, mistakes by turn and tips. Uses the cards you actually had in hand.", "Un análisis por IA de la partida que acaba de terminar: por qué ganaste o perdiste, errores por turno y consejos. Tiene en cuenta las cartas que tenías en la mano.", "Eine KI-Auswertung des gerade beendeten Spiels: warum du gewonnen oder verloren hast, Fehler pro Zug und Tipps. Berücksichtigt die Karten, die du auf der Hand hattest.", "Une analyse par IA de la partie qui vient de se terminer : pourquoi vous avez gagné ou perdu, erreurs par tour et conseils. Tient compte des cartes que vous aviez en main.",
            "Uma análise por IA da partida que acabou de terminar: porque ganhaste ou perdeste, erros por turno e conselhos. Tem em conta as cartas que tinhas na mão.", "Un'analisi con IA della partita appena finita: perché hai vinto o perso, errori per turno e consigli. Tiene conto delle carte che avevi in mano.", "終了した対戦の AI 分析：勝敗の理由、ターンごとのミス、アドバイス。実際の手札を考慮します。", "刚结束对局的 AI 复盘：胜负原因、逐回合失误和建议。会考虑你实际手中的牌。",
        ],
        ["res_mazo_rival"] =
        [
            "Decks the opponent may have played (click to see the list)", "Mazos que pudo llevar el rival (pulsa para ver la lista)", "Decks, die der Gegner gespielt haben könnte (klicken für die Liste)", "Decks que l'adversaire a pu jouer (cliquez pour voir la liste)",
            "Baralhos que o adversário pode ter jogado (clica para ver a lista)", "Mazzi che l'avversario potrebbe aver giocato (clicca per la lista)", "相手が使った可能性のあるデッキ（クリックでリスト表示）", "对手可能使用的套牌（点击查看牌表）",
        ],
        ["res_mazo_coinciden"] =
        [
            "{0} cards in common", "{0} cartas en común", "{0} gemeinsame Karten", "{0} cartes en commun",
            "{0} cartas em comum", "{0} carte in comune", "共通カード {0} 枚", "{0} 张相同的牌",
        ],
        ["res_mazo_meta"] =
        [
            "meta deck", "mazo del meta", "Meta-Deck", "deck du méta",
            "baralho do meta", "mazzo del meta", "メタデッキ", "环境套牌",
        ],
        ["res_mazo_gente"] =
        [
            "community deck", "mazo de la gente", "Community-Deck", "deck de la communauté",
            "baralho da comunidade", "mazzo della community", "コミュニティデッキ", "社区套牌",
        ],
        ["res_arranque"] =
        [
            "Opening hand", "El arranque", "Die Starthand", "La main de départ",
            "A mão inicial", "La mano iniziale", "初手", "起手"
        ],
        ["col_rival_similares"] =
        [
            "Similar to the opponent's {0}", "Parecidas a {0} del rival", "Ähnlich wie {0} des Gegners", "Similaires à {0} de l'adversaire",
            "Parecidas com {0} do adversário", "Simili a {0} dell'avversario", "相手の {0} に似たカード", "与对手的 {0} 相似的牌",
        ],
        ["col_rival_combos"] =
        [
            "Combos with the opponent's {0}", "Combos con {0} del rival", "Kombos mit {0} des Gegners", "Combos avec {0} de l'adversaire",
            "Combos com {0} do adversário", "Combo con {0} dell'avversario", "相手の {0} のコンボ", "对手的 {0} 的组合技",
        ],
        ["col_rival_sinergias"] =
        [
            "Synergies with the opponent's {0}", "Sinergias con {0} del rival", "Synergien mit {0} des Gegners", "Synergies avec {0} de l'adversaire",
            "Sinergias com {0} do adversário", "Sinergie con {0} dell'avversario", "相手の {0} とのシナジー", "与对手的 {0} 的协同",
        ],
        ["sup_pendiente_navegador"] =
        [
            "{0} decks are waiting for your OK: the review page is opening in your browser.", "{0} mazos esperan tu visto bueno: se abre la página de revisión en el navegador.", "{0} Decks warten auf dein OK: die Prüfseite öffnet sich im Browser.", "{0} decks attendent votre accord : la page de vérification s'ouvre dans le navigateur.",
            "{0} baralhos esperam a tua aprovação: a página de revisão abre-se no navegador.", "{0} mazzi aspettano il tuo OK: la pagina di revisione si apre nel browser.", "{0} 個のデッキが確認待ちです。ブラウザーで確認ページを開きます。", "{0} 副套牌等待你的确认：正在浏览器中打开审核页面。",
        ],
        ["res_compras"] =
        [
            "Where to buy (best price we know; click to compare)", "Dónde comprar (mejor precio que conocemos; pulsa para comparar)", "Wo kaufen (bester bekannter Preis; klicken zum Vergleichen)", "Où acheter (meilleur prix connu ; cliquez pour comparer)",
            "Onde comprar (melhor preço que conhecemos; clica para comparar)", "Dove comprare (miglior prezzo che conosciamo; clicca per confrontare)", "購入先（把握している最安値。クリックで比較）", "购买渠道（我们已知的最低价；点击比价）",
        ],
        ["res_compras_ver"] =
        [
            "see prices", "ver precios", "Preise ansehen", "voir les prix",
            "ver preços", "vedi prezzi", "価格を見る", "查看价格",
        ],
        ["res_mazo_moxfield"] =
        [
            "Moxfield deck", "mazo de Moxfield", "Moxfield-Deck", "deck Moxfield",
            "baralho do Moxfield", "mazzo di Moxfield", "Moxfield のデッキ", "Moxfield 套牌",
        ],
        ["sup_version_error"] =
        [
            "Couldn't check for updates right now (you have v{0}). Try again in a while.", "No se ha podido comprobar ahora si hay una versión nueva (tienes la v{0}). Prueba en un rato.", "Update-Prüfung gerade nicht möglich (du hast v{0}). Versuch es später noch einmal.", "Impossible de vérifier les mises à jour pour l'instant (vous avez la v{0}). Réessayez plus tard.",
            "Não foi possível verificar agora se há versão nova (tens a v{0}). Tenta daqui a pouco.", "Impossibile controllare adesso se c'è una versione nuova (hai la v{0}). Riprova tra un po'.", "今は更新を確認できませんでした（現在 v{0}）。しばらくしてからお試しください。", "现在无法检查更新（你当前是 v{0}）。请稍后再试。",
        ],
        ["tono_amable"] =
        [
            "Kind", "Amable", "Freundlich", "Bienveillant",
            "Amável", "Gentile", "やさしい", "温和",
        ],
        ["tono_directo"] =
        [
            // «Profesor» y no «Directo» (el usuario, 2026-10-04): la figura es un
            // profesor con birrete. La clave sigue siendo «directo»: es la que
            // guarda ajustes.json y la que entiende la web (lib/tonoEntrenador.ts).
            "Professor", "Profesor", "Professor", "Professeur",
            "Professor", "Professore", "教授", "教授",
        ],
        ["tono_sargento"] =
        [
            "Sergeant", "Sargento", "Feldwebel", "Sergent",
            "Sargento", "Sergente", "鬼軍曹", "教官",
        ],
        ["res_tono"] =
        [
            "Coach", "Entrenador", "Trainer", "Coach",
            "Treinador", "Allenatore", "コーチ", "教练",
        ],
        ["res_jugada"] =
        [
            "Play of the match", "La jugada de la partida", "Spielzug der Partie", "L'action de la partie",
            "A jogada da partida", "La giocata della partita", "この試合のプレイ", "本局关键一手",
        ],
        ["res_vidas"] =
        [
            "Life totals", "Las vidas", "Lebenspunkte", "Points de vie",
            "Pontos de vida", "Punti vita", "ライフ推移", "生命值",
        ],
        ["res_tu"] =
        [
            "You", "Tú", "Du", "Vous",
            "Tu", "Tu", "自分", "你",
        ],
        ["res_rival"] =
        [
            "Opponent", "Rival", "Gegner", "Adversaire",
            "Adversário", "Avversario", "相手", "对手",
        ],
        ["col_esta_carta"] =
        [
            "this card", "esta carta", "diese Karte", "cette carte",
            "esta carta", "questa carta", "このカード", "这张牌",
        ],
        // El panel de cartas parecidas encima del juego (PanelCartas.cs).
        ["panel_buscando"] =
        [
            "Looking for similar cards...", "Buscando cartas parecidas...", "Ähnliche Karten werden gesucht...", "Recherche de cartes similaires...",
            "À procura de cartas parecidas...", "Ricerca di carte simili...", "似たカードを探しています...", "正在查找相似的牌...",
        ],
        ["panel_nada"] =
        [
            "No similar cards found for this one.", "No he encontrado cartas parecidas a ésta.", "Zu dieser Karte wurde nichts Ähnliches gefunden.", "Aucune carte similaire trouvée pour celle-ci.",
            "Não encontrei cartas parecidas com esta.", "Nessuna carta simile a questa.", "このカードに似たカードは見つかりませんでした。", "没有找到与这张牌相似的牌。",
        ],
        ["panel_sin_combos"] =
        [
            "No known combos for this card.", "Esta carta no tiene combos conocidos.", "Für diese Karte sind keine Combos bekannt.", "Aucun combo connu pour cette carte.",
            "Esta carta não tem combos conhecidos.", "Nessun combo conosciuto per questa carta.", "このカードの既知のコンボはありません。", "这张牌没有已知的组合技。",
        ],
        // Los botones de formato del panel de similares/combos/sinergias (1.23.0),
        // con los nombres de la web (filters.format en messages/*.json).
        ["fmt_standard"] = ["Standard", "Standard", "Standard", "Standard", "Standard", "Standard", "スタンダード", "标准"],
        ["fmt_alchemy"] = ["Alchemy", "Alchemy", "Alchemy", "Alchemy", "Alchemy", "Alchemy", "アルケミー", "Alchemy"],
        ["fmt_historic"] = ["Historic", "Historic", "Historic", "Historic", "Historic", "Historic", "ヒストリック", "Historic"],
        ["fmt_timeless"] = ["Timeless", "Timeless", "Timeless", "Timeless", "Timeless", "Timeless", "タイムレス", "Timeless"],
        ["fmt_brawl"] = ["Brawl", "Brawl", "Brawl", "Brawl", "Brawl", "Brawl", "Brawl", "Brawl"],
        ["fmt_todos"] = ["All", "Todos", "Alle", "Tous", "Todos", "Tutti", "すべて", "全部"],
        // En el pie del panel, al pasar por una carta que ya tienes (1.23.0). {0} = copias.
        ["panel_en_coleccion"] =
        [
            "{0} in your collection", "{0} en tu colección", "{0} in deiner Sammlung", "{0} dans votre collection",
            "{0} na tua coleção", "{0} nella tua collezione", "コレクションに{0}枚", "收藏中有 {0} 张",
        ],
        ["panel_pie"] =
        [
            "Click a card to open it on the site", "Pulsa una carta para abrirla en la web", "Klicke eine Karte an, um sie auf der Website zu öffnen", "Cliquez sur une carte pour l'ouvrir sur le site",
            "Clica numa carta para a abrires no site", "Clicca una carta per aprirla sul sito", "カードをクリックするとサイトで開きます", "点击一张牌即可在网站上打开",
        ],
        // El pie cuando la rejilla no cabe y queda algo por debajo (PanelCartas.altoRejilla).
        ["panel_rueda"] =
        [
            "Scroll down for more", "Baja con la rueda para ver el resto", "Mit dem Mausrad nach unten für mehr", "Fais défiler pour voir la suite",
            "Desce com a roda para ver o resto", "Scorri con la rotella per vedere il resto", "ホイールで下にスクロールすると続きがあります", "向下滚动查看其余部分",
        ],
        // Lo que dice el aviso al pulsar «Importar ahora» en la columna.
        ["col_subiendo"] =
        [
            "Reading Arena and uploading…", "Leyendo Arena y subiendo…", "Arena wird gelesen und hochgeladen…", "Lecture d'Arena et envoi…",
            "A ler o Arena e a enviar…", "Lettura di Arena e invio…", "Arena を読み取ってアップロード中…", "正在读取 Arena 并上传…",
        ],
        ["col_al_dia"] =
        [
            "Everything was already up to date on the site.", "Todo estaba ya al día en la web.", "Auf der Website war schon alles aktuell.", "Tout était déjà à jour sur le site.",
            "Já estava tudo em dia no site.", "Era già tutto aggiornato sul sito.", "サイトはすでに最新でした。", "网站上的内容已是最新。",
        ],
        ["col_sin_datos"] =
        [
            "Nothing to upload: Arena's collection and log weren't readable.", "Nada que subir: no se pudo leer la colección ni el registro de Arena.", "Nichts hochzuladen: Sammlung und Protokoll von Arena waren nicht lesbar.", "Rien à envoyer : la collection et le journal d'Arena n'étaient pas lisibles.",
            "Nada para enviar: não foi possível ler a coleção nem o registo do Arena.", "Niente da inviare: collezione e registro di Arena non erano leggibili.", "アップロードするものがありません。Arena のコレクションとログを読み取れませんでした。", "没有可上传的内容：无法读取 Arena 的收藏和日志。",
        ],
        ["col_fallo"] =
        [
            "The upload failed. Try again in a moment.", "La subida falló. Prueba otra vez en un momento.", "Das Hochladen ist fehlgeschlagen. Versuch es gleich noch einmal.", "L'envoi a échoué. Réessayez dans un instant.",
            "O envio falhou. Tenta outra vez daqui a um momento.", "L'invio non è riuscito. Riprova tra un momento.", "アップロードに失敗しました。しばらくしてからもう一度お試しください。", "上传失败。请稍后再试。",
        ],
        // El arranque automático apuntaba a una descarga anterior: se corrige.
        ["arranque_actualizado"] =
        [
            "Windows was still starting an older copy: it now starts this one.",
            "Windows seguía arrancando una copia anterior: ahora arranca ésta.",
            "Windows startete noch eine ältere Kopie: Jetzt startet es diese.",
            "Windows lançait encore une copie plus ancienne : il lance désormais celle-ci.",
            "O Windows ainda arrancava uma cópia anterior: agora arranca esta.",
            "Windows avviava ancora una copia precedente: ora avvia questa.",
            "Windows は以前のコピーを起動していました。これからはこちらを起動します。",
            "Windows 之前启动的是旧副本：现在会启动这一个。",
        ],
        // El aviso que se aguantó durante la partida, al cerrar Arena.
        ["sup_actualizado"] =
        [
            "Your decks were updated while you played. Review them on the site.",
            "Tus mazos se han actualizado mientras jugabas. Revísalos en la web.",
            "Deine Decks wurden während des Spielens aktualisiert. Sieh sie dir auf der Website an.",
            "Vos decks ont été mis à jour pendant la partie. Vérifiez-les sur le site.",
            "Os teus baralhos foram atualizados enquanto jogavas. Revê-os no site.",
            "I tuoi mazzi sono stati aggiornati mentre giocavi. Controllali sul sito.",
            "プレイ中にデッキが更新されました。サイトで確認してください。",
            "你的套牌在游戏期间已更新。请到网站查看。",
        ],
        ["pulsa_tecla"] =
        [
            "Press a key to close…",
            "Pulsa una tecla para cerrar…",
            "Zum Schließen eine Taste drücken…",
            "Appuyez sur une touche pour fermer…",
            "Carrega numa tecla para fechar…",
            "Premi un tasto per chiudere…",
            "キーを押すと閉じます…",
            "按任意键关闭…",
        ],
        ["res_aciertos"] =
        [
            "What went well", "Aciertos", "Was gut lief", "Ce qui a bien marché",
            "O que correu bem", "Cosa è andato bene", "良かった点", "亮点",
        ],
        ["res_vidas_final"] =
        [
            "Life totals when the game ended", "Vidas al acabar la partida", "Lebenspunkte am Ende der Partie", "Points de vie à la fin de la partie",
            "Pontos de vida no fim da partida", "Punti vita alla fine della partita", "試合終了時のライフ", "对局结束时的生命值",
        ],
        ["res_origen_meta"] =
        [
            "Meta", "Meta", "Meta", "Méta",
            "Meta", "Meta", "メタ", "环境",
        ],
        ["res_origen_gente"] =
        [
            "Community", "Comunidad", "Community", "Communauté",
            "Comunidade", "Community", "コミュニティ", "社区",
        ],
        ["res_mazo_en_comun"] =
        [
            "{0} in common", "{0} en común", "{0} gemeinsam", "{0} en commun",
            "{0} em comum", "{0} in comune", "共通 {0} 枚", "{0} 张相同",
        ],
        ["res_mazo_cuales"] =
        [
            "Cards in common:", "Cartas en común:", "Gemeinsame Karten:", "Cartes en commun :",
            "Cartas em comum:", "Carte in comune:", "共通カード:", "相同的牌：",
        ],
        // {0} día, {1} mes en letra, {2} año, {3} mes en número.
        ["fecha_corta"] =
        [
            "{1} {0}, {2}", "{0} {1} {2}", "{0}. {1} {2}", "{0} {1} {2}",
            "{0} {1} {2}", "{0} {1} {2}", "{2}年{3}月{0}日", "{2}年{3}月{0}日",
        ],
        ["fecha_meses"] =
        [
            "Jan,Feb,Mar,Apr,May,Jun,Jul,Aug,Sep,Oct,Nov,Dec",
            "ene,feb,mar,abr,may,jun,jul,ago,sept,oct,nov,dic",
            "Jan.,Feb.,März,Apr.,Mai,Juni,Juli,Aug.,Sept.,Okt.,Nov.,Dez.",
            "janv.,févr.,mars,avr.,mai,juin,juil.,août,sept.,oct.,nov.,déc.",
            "jan,fev,mar,abr,mai,jun,jul,ago,set,out,nov,dez",
            "gen,feb,mar,apr,mag,giu,lug,ago,set,ott,nov,dic",
            "1月,2月,3月,4月,5月,6月,7月,8月,9月,10月,11月,12月",
            "1月,2月,3月,4月,5月,6月,7月,8月,9月,10月,11月,12月",
        ],
        ["col_estadisticas"] =
        [
            "Stats", "Estadísticas", "Statistiken", "Statistiques",
            "Estatísticas", "Statistiche", "統計", "统计",
        ],
        ["ayuda_estadisticas"] =
        [
            "Your Arena record on screen: wins and losses, today, your streak, the rank ladder, your decks and the mana curve of the deck you have selected.", "Tu marcador de Arena en pantalla: victorias y derrotas, lo de hoy, tu racha, la escalera de rango, tus mazos y la curva de maná del mazo que tienes elegido.", "Deine Arena-Bilanz auf dem Bildschirm: Siege und Niederlagen, heute, deine Serie, die Rangleiter, deine Decks und die Manakurve des gewählten Decks.", "Ton bilan Arena à l'écran : victoires et défaites, aujourd'hui, ta série, l'échelle de rang, tes decks et la courbe de mana du deck sélectionné.",
            "Seu histórico do Arena na tela: vitórias e derrotas, hoje, sua sequência, a escada de ranque, seus baralhos e a curva de mana do baralho escolhido.", "Il tuo record di Arena sullo schermo: vittorie e sconfitte, oggi, la tua serie, la scala di rango, i tuoi mazzi e la curva di mana del mazzo scelto.", "Arenaの戦績を画面に：勝敗、今日の成績、連勝・連敗、ランクの推移、デッキ別成績、選択中のデッキのマナカーブ。", "在屏幕上查看 Arena 战绩：胜负、今日战绩、连胜连败、段位走势、各套牌表现以及当前套牌的法术力曲线。",
        ],
        ["est_titulo"] =
        [
            "Your Arena stats", "Tus estadísticas de Arena", "Deine Arena-Statistiken", "Tes statistiques Arena",
            "Suas estatísticas do Arena", "Le tue statistiche di Arena", "Arena の統計", "你的 Arena 统计",
        ],
        ["est_total"] =
        [
            "Total", "Total", "Gesamt", "Total",
            "Total", "Totale", "通算", "总计",
        ],
        ["est_hoy"] =
        [
            "Today", "Hoy", "Heute", "Aujourd'hui",
            "Hoje", "Oggi", "今日", "今天",
        ],
        ["est_racha"] =
        [
            "Streak", "Racha", "Serie", "Série",
            "Sequência", "Serie", "連続", "连续",
        ],
        ["est_rango"] =
        [
            "Rank", "Rango", "Rang", "Rang",
            "Ranque", "Rango", "ランク", "段位",
        ],
        ["est_partidas"] =
        [
            "{0} games", "{0} partidas", "{0} Partien", "{0} parties",
            "{0} partidas", "{0} partite", "{0} 試合", "{0} 局",
        ],
        ["est_hoy_nada"] =
        [
            "No games yet today", "Hoy aún no has jugado", "Heute noch keine Partie", "Pas encore de partie aujourd'hui",
            "Nenhuma partida hoje", "Nessuna partita oggi", "今日はまだ対戦なし", "今天还没有对局",
        ],
        ["est_racha_v1"] =
        [
            "win", "victoria", "Sieg", "victoire",
            "vitória", "vittoria", "勝", "胜",
        ],
        ["est_racha_vn"] =
        [
            "wins in a row", "victorias seguidas", "Siege in Folge", "victoires d'affilée",
            "vitórias seguidas", "vittorie di fila", "連勝", "连胜",
        ],
        ["est_racha_d1"] =
        [
            "loss", "derrota", "Niederlage", "défaite",
            "derrota", "sconfitta", "敗", "负",
        ],
        ["est_racha_dn"] =
        [
            "losses in a row", "derrotas seguidas", "Niederlagen in Folge", "défaites d'affilée",
            "derrotas seguidas", "sconfitte di fila", "連敗", "连败",
        ],
        ["est_nivel"] =
        [
            "Tier {0}", "Nivel {0}", "Stufe {0}", "Palier {0}",
            "Nível {0}", "Livello {0}", "ティア {0}", "{0} 级",
        ],
        // El puesto en mítico, como lo escribe Arena, y el rótulo de cada franja de cien puestos en la escalera (1.22.3).
        ["est_puesto"] =
        [
            "#{0}", "#{0}", "#{0}", "#{0}",
            "#{0}", "#{0}", "#{0}", "#{0}",
        ],
        ["est_puesto_franja"] =
        [
            "#{0}-{1}", "#{0}-{1}", "#{0}-{1}", "#{0}-{1}",
            "#{0}-{1}", "#{0}-{1}", "#{0}-{1}", "#{0}-{1}",
        ],
        ["est_sin_rango"] =
        [
            "Unranked", "Sin rango", "Ohne Rang", "Non classé",
            "Sem ranque", "Senza rango", "ランクなし", "无段位",
        ],
        ["est_evolucion"] =
        [
            "Progress", "Evolución", "Verlauf", "Évolution",
            "Evolução", "Andamento", "推移", "走势",
        ],
        ["est_evolucion_dia"] =
        [
            "wins minus losses, by day", "victorias menos derrotas, por día", "Siege minus Niederlagen, pro Tag", "victoires moins défaites, par jour",
            "vitórias menos derrotas, por dia", "vittorie meno sconfitte, per giorno", "勝ち−負け（日別）", "胜场减负场（按天）",
        ],
        ["est_evolucion_partida"] =
        [
            "wins minus losses, game by game", "victorias menos derrotas, partida a partida", "Siege minus Niederlagen, Partie für Partie", "victoires moins défaites, partie par partie",
            "vitórias menos derrotas, partida a partida", "vittorie meno sconfitte, partita per partita", "勝ち−負け（試合ごと）", "胜场减负场（逐局）",
        ],
        ["est_punto"] =
        [
            "{0} · {1}–{2} · balance {3}", "{0} · {1}–{2} · balance {3}", "{0} · {1}–{2} · Bilanz {3}", "{0} · {1}–{2} · bilan {3}",
            "{0} · {1}–{2} · saldo {3}", "{0} · {1}–{2} · saldo {3}", "{0} · {1}勝{2}敗 · 収支 {3}", "{0} · {1}胜{2}负 · 净胜 {3}",
        ],
        ["est_escalera"] =
        [
            "Rank ladder", "Escalera de rango", "Rangleiter", "Échelle de rang",
            "Escada de ranque", "Scala di rango", "ランク推移", "段位走势",
        ],
        ["est_escalera_nota"] =
        [
            "last {0} ranked games", "últimas {0} clasificatorias", "letzte {0} Ranglisten-Partien", "{0} dernières parties classées",
            "últimas {0} ranqueadas", "ultime {0} partite classificate", "直近 {0} ランク戦", "最近 {0} 局排位",
        ],
        ["est_mazos"] =
        [
            "Your decks", "Tus mazos", "Deine Decks", "Tes decks",
            "Seus baralhos", "I tuoi mazzi", "デッキ別", "你的套牌",
        ],
        ["est_mazos_nota"] =
        [
            "W–L · win rate", "V–D · % de victorias", "S–N · Siegquote", "V–D · % de victoires",
            "V–D · % de vitórias", "V–S · % di vittorie", "勝–敗 · 勝率", "胜–负 · 胜率",
        ],
        ["est_mazos_nada"] =
        [
            "No games linked to a deck yet.", "Aún no hay partidas atadas a un mazo.", "Noch keine Partien mit einem Deck verknüpft.", "Aucune partie liée à un deck pour l'instant.",
            "Ainda não há partidas ligadas a um baralho.", "Ancora nessuna partita legata a un mazzo.", "デッキに紐づいた試合はまだありません。", "还没有与套牌关联的对局。",
        ],
        ["est_en_uso"] =
        [
            "in use", "en uso", "aktiv", "en cours",
            "em uso", "in uso", "使用中", "使用中",
        ],
        ["est_curva"] =
        [
            "Mana curve", "Curva de maná", "Manakurve", "Courbe de mana",
            "Curva de mana", "Curva di mana", "マナカーブ", "法术力曲线",
        ],
        ["est_tierras"] =
        [
            "{0} lands", "{0} tierras", "{0} Länder", "{0} terrains",
            "{0} terrenos", "{0} terre", "土地 {0} 枚", "{0} 张地",
        ],
        ["est_medio"] =
        [
            "Avg. mana value {0}", "Coste medio {0}", "Ø Manabetrag {0}", "Valeur de mana moy. {0}",
            "Valor de mana médio {0}", "Valore di mana medio {0}", "平均マナ総量 {0}", "平均法术力值 {0}",
        ],
        ["est_mano"] =
        [
            "2–4 lands in opening hand: {0}", "Mano inicial con 2–4 tierras: {0}", "2–4 Länder auf der Starthand: {0}", "2–4 terrains en main de départ : {0}",
            "Mão inicial com 2–4 terrenos: {0}", "Mano iniziale con 2–4 terre: {0}", "初手に土地2–4枚: {0}", "起手 2–4 张地：{0}",
        ],
        ["est_t3"] =
        [
            "A land every turn to T3: {0}", "Tierra cada turno hasta el T3: {0}", "Jede Runde ein Land bis Zug 3: {0}", "Un terrain par tour jusqu'au T3 : {0}",
            "Um terreno por turno até o T3: {0}", "Una terra a turno fino al T3: {0}", "3ターン目まで毎ターン土地: {0}", "前 3 回合每回合有地：{0}",
        ],
        ["est_fuentes"] =
        [
            "{0} sources", "{0} fuentes", "{0} Quellen", "{0} sources",
            "{0} fontes", "{0} fonti", "供給源 {0}", "{0} 个来源",
        ],
        ["est_sin_mazo"] =
        [
            "Choose a deck in Arena to see its curve here.", "Elige un mazo en Arena para ver aquí su curva.", "Wähle in Arena ein Deck, um hier seine Kurve zu sehen.", "Choisis un deck dans Arena pour voir sa courbe ici.",
            "Escolha um baralho no Arena para ver a curva aqui.", "Scegli un mazzo in Arena per vederne qui la curva.", "Arenaでデッキを選ぶと、ここにカーブが表示されます。", "在 Arena 中选择套牌即可在此查看其曲线。",
        ],
        ["est_mazo_no_subido"] =
        [
            "Select this deck once in Arena with the program open and its curve will show here.", "Elige este mazo una vez en Arena con el programa abierto y su curva saldrá aquí.", "Wähle dieses Deck einmal in Arena, während das Programm läuft, dann erscheint hier seine Kurve.", "Choisis ce deck une fois dans Arena avec le programme ouvert et sa courbe s'affichera ici.",
            "Escolha este baralho uma vez no Arena com o programa aberto e a curva aparecerá aqui.", "Scegli questo mazzo una volta in Arena con il programma aperto e qui comparirà la sua curva.", "プログラムを開いたまま Arena でこのデッキを一度選ぶと、ここにカーブが表示されます。", "在程序运行时于 Arena 中选择一次该套牌，这里就会显示其曲线。",
        ],
        ["est_vacio"] =
        [
            "No games yet. They are counted from what this program uploads: play a match and open Stats again.", "Aún no hay partidas. Se cuentan las que sube este programa: juega una y vuelve a abrir Estadísticas.", "Noch keine Partien. Gezählt wird, was dieses Programm hochlädt: Spiel eine Partie und öffne Statistiken erneut.", "Pas encore de parties. On compte celles que ce programme envoie : joue une partie et rouvre Statistiques.",
            "Ainda não há partidas. Contam as que este programa envia: jogue uma e abra Estatísticas de novo.", "Ancora nessuna partita. Si contano quelle che questo programma carica: giocane una e riapri Statistiche.", "まだ試合がありません。このプログラムが送信した試合が集計されます。1試合遊んでから統計を開き直してください。", "还没有对局。统计的是本程序上传的对局：打一局后再次打开统计。",
        ],
        ["est_fallo"] =
        [
            "Couldn't load your stats. Try again in a moment.", "No se han podido cargar tus estadísticas. Prueba de nuevo en un momento.", "Deine Statistiken konnten nicht geladen werden. Versuch es gleich noch einmal.", "Impossible de charger tes statistiques. Réessaie dans un instant.",
            "Não foi possível carregar suas estatísticas. Tente de novo em instantes.", "Impossibile caricare le statistiche. Riprova tra poco.", "統計を読み込めませんでした。少し待ってからもう一度お試しください。", "无法加载你的统计。请稍后再试。",
        ],
        ["clase_bronze"] =
        [
            "Bronze", "Bronce", "Bronze", "Bronze",
            "Bronze", "Bronzo", "ブロンズ", "青铜",
        ],
        ["clase_silver"] =
        [
            "Silver", "Plata", "Silber", "Argent",
            "Prata", "Argento", "シルバー", "白银",
        ],
        ["clase_gold"] =
        [
            "Gold", "Oro", "Gold", "Or",
            "Ouro", "Oro", "ゴールド", "黄金",
        ],
        ["clase_platinum"] =
        [
            "Platinum", "Platino", "Platin", "Platine",
            "Platina", "Platino", "プラチナ", "铂金",
        ],
        ["clase_diamond"] =
        [
            "Diamond", "Diamante", "Diamant", "Diamant",
            "Diamante", "Diamante", "ダイヤモンド", "钻石",
        ],
        ["clase_mythic"] =
        [
            "Mythic", "Mítico", "Mythisch", "Mythique",
            "Mítico", "Mitico", "ミシック", "秘稀",
        ],
        ["est_todos"] =
        [
            "All", "Todos", "Alle", "Tous",
            "Todos", "Tutti", "すべて", "全部",
        ],
        ["est_juegos_todos"] =
        [
            "All games", "Todos los juegos", "Alle Spiele", "Tous les jeux",
            "Todos os jogos", "Tutti i giochi", "すべてのゲーム", "全部玩法",
        ],
        ["tipo_creature"] =
        [
            "Creature", "Criatura", "Kreatur", "Créature",
            "Criatura", "Creature", "クリーチャー", "生物",
        ],
        ["tipo_planeswalker"] =
        [
            "Planeswalker", "Planeswalker", "Planeswalker", "Planeswalker",
            "Planeswalker", "Planeswalker", "プレインズウォーカー", "鹏洛客",
        ],
        ["tipo_instant"] =
        [
            "Instant", "Instantáneo", "Spontanzauber", "Éphémère",
            "Mágica instantânea", "Istantanei", "インスタント", "瞬间",
        ],
        ["tipo_sorcery"] =
        [
            "Sorcery", "Conjuro", "Hexerei", "Rituel",
            "Feitiço", "Stregonerie", "ソーサリー", "法术",
        ],
        ["tipo_artifact"] =
        [
            "Artifact", "Artefacto", "Artefakt", "Artefact",
            "Artefato", "Artefatti", "アーティファクト", "神器",
        ],
        ["tipo_enchantment"] =
        [
            "Enchantment", "Encantamiento", "Verzauberung", "Enchantement",
            "Encantamento", "Incantesimi", "エンチャント", "结界",
        ],
        ["tipo_battle"] =
        [
            "Battle", "Batalla", "Schlacht", "Bataille",
            "Batalha", "Battaglie", "バトル", "战役",
        ],
        ["tipo_land"] =
        [
            "Land", "Tierra", "Land", "Terrain",
            "Terreno", "Terre", "土地", "地",
        ],
        ["tipo_other"] =
        [
            "Other", "Otros", "Sonstige", "Autres",
            "Outros", "Altro", "その他", "其他",
        ],
        ["imp_titulo"] =
        [
            "Choose what to bring from Arena", "Elige qué traer de Arena", "Wähle, was aus Arena übernommen wird", "Choisis ce que tu importes d'Arena",
            "Escolhe o que trazer do Arena", "Scegli cosa portare da Arena", "Arena から取り込む内容を選択", "选择要从 Arena 导入的内容",
        ],
        ["imp_contador"] =
        [
            "Decks: {0} · ticked: {1}", "Mazos: {0} · marcados: {1}", "Decks: {0} · markiert: {1}", "Decks : {0} · cochés : {1}",
            "Baralhos: {0} · marcados: {1}", "Mazzi: {0} · selezionati: {1}", "デッキ：{0}・選択：{1}", "套牌：{0}・已选：{1}",
        ],
        ["imp_iguales"] =
        [
            "No changes ({0})", "Sin cambios ({0})", "Unverändert ({0})", "Sans changement ({0})",
            "Sem alterações ({0})", "Senza modifiche ({0})", "変更なし（{0}）", "无变化（{0}）",
        ],
        ["imp_guardar"] =
        [
            "Save", "Guardar", "Speichern", "Enregistrer",
            "Guardar", "Salva", "保存", "保存",
        ],
        ["imp_guardar_n"] =
        [
            "Save ticked ({0})", "Guardar marcados ({0})", "Markierte speichern ({0})", "Enregistrer la sélection ({0})",
            "Guardar marcados ({0})", "Salva selezionati ({0})", "選択した項目を保存（{0}）", "保存所选（{0}）",
        ],
        ["imp_guardar_coleccion"] =
        [
            "Save the collection", "Guardar la colección", "Sammlung speichern", "Enregistrer la collection",
            "Guardar a coleção", "Salva la collezione", "コレクションを保存", "保存收藏",
        ],
        ["imp_guardando"] =
        [
            "Saving…", "Guardando…", "Wird gespeichert…", "Enregistrement…",
            "A guardar…", "Salvataggio…", "保存中…", "正在保存…",
        ],
        ["imp_web"] =
        [
            "Review on the website", "Revisar en la web", "Auf der Website prüfen", "Vérifier sur le site",
            "Rever no site", "Rivedi sul sito", "サイトで確認", "在网站上查看",
        ],
        ["imp_fallo"] =
        [
            "Couldn't save. Try again, or review it on the website.", "No se pudo guardar. Prueba otra vez o revísalo en la web.", "Speichern fehlgeschlagen. Versuch es noch einmal oder prüfe es auf der Website.", "Échec de l'enregistrement. Réessaie ou vérifie sur le site.",
            "Não foi possível guardar. Tenta outra vez ou revê no site.", "Salvataggio non riuscito. Riprova o rivedi sul sito.", "保存できませんでした。もう一度試すか、サイトで確認してください。", "保存失败。请重试，或在网站上查看。",
        ],
        ["imp_hecho_coleccion"] =
        [
            "Your collection is saved in MTG Corner.", "Tu colección está guardada en MTG Corner.", "Deine Sammlung ist in MTG Corner gespeichert.", "Ta collection est enregistrée sur MTG Corner.",
            "A tua coleção está guardada no MTG Corner.", "La tua collezione è salvata su MTG Corner.", "コレクションを MTG Corner に保存しました。", "你的收藏已保存到 MTG Corner。",
        ],
        ["imp_hecho_mazos"] =
        [
            "Decks saved in MTG Corner: {0}.", "Mazos guardados en MTG Corner: {0}.", "In MTG Corner gespeicherte Decks: {0}.", "Decks enregistrés sur MTG Corner : {0}.",
            "Baralhos guardados no MTG Corner: {0}.", "Mazzi salvati su MTG Corner: {0}.", "MTG Corner に保存したデッキ：{0}。", "已保存到 MTG Corner 的套牌：{0}。",
        ],
        ["imp_hecho_nada"] =
        [
            "Done: no deck was saved.", "Hecho: no se ha guardado ningún mazo.", "Fertig: Es wurde kein Deck gespeichert.", "C'est fait : aucun deck n'a été enregistré.",
            "Feito: não foi guardado nenhum baralho.", "Fatto: nessun mazzo è stato salvato.", "完了：保存したデッキはありません。", "完成：没有保存任何套牌。",
        ],
        ["sup_pendiente_columna"] =
        [
            "{0} decks are waiting for your OK: open the MTG Corner menu and press «{1}» to choose them.", "{0} mazos esperan tu visto bueno: abre el menú de MTG Corner y pulsa «{1}» para elegirlos.", "{0} Decks warten auf dein OK: Öffne das MTG-Corner-Menü und klicke auf «{1}», um sie auszuwählen.", "{0} decks attendent ton accord : ouvre le menu MTG Corner et clique sur « {1} » pour les choisir.",
            "{0} baralhos esperam a tua aprovação: abre o menu do MTG Corner e carrega em «{1}» para os escolher.", "{0} mazzi aspettano il tuo OK: apri il menu di MTG Corner e premi «{1}» per sceglierli.", "{0} 個のデッキが確認待ちです。MTG Corner のメニューを開き「{1}」を押して選んでください。", "{0} 副套牌等待你确认：打开 MTG Corner 菜单并点击「{1}」进行选择。",
        ],
        ["col_creador"] =
        [
            "Open in the smart deck builder", "Abrir en el creador de mazos inteligente", "Im smarten Deckbauer öffnen", "Ouvrir dans le créateur de decks intelligent",
            "Abrir no criador de baralhos inteligente", "Apri nel creatore di mazzi intelligente", "スマートデッキビルダーで開く", "在智能组牌器中打开",
        ],
        // La fila del plan del entrenador en el desplegable del mazo (1.22.6).
        ["col_plan_mazo"] =
        [
            "See or edit the coach's plan", "Ver o editar el plan del entrenador", "Plan des Trainers ansehen oder bearbeiten", "Voir ou modifier le plan du coach",
            "Ver ou editar o plano do treinador", "Vedi o modifica il piano dell'allenatore", "コーチのプランを見る・編集する", "查看或编辑教练的计划",
        ],
        ["ayuda_planmazo"] =
        [
            "The plan the coach follows with this deck, written by the AI and revised every few games. On the website you can read it, see what the last revision changed and write your own.", "El plan que sigue el entrenador con este mazo, escrito por la IA y revisado cada pocas partidas. En la web puedes leerlo, ver qué cambió la última revisión y escribir el tuyo.", "Der Plan, dem der Trainer mit diesem Deck folgt, von der KI geschrieben und alle paar Partien überarbeitet. Auf der Website kannst du ihn lesen, sehen, was die letzte Überarbeitung geändert hat, und deinen eigenen schreiben.", "Le plan que suit le coach avec ce deck, écrit par l'IA et revu toutes les quelques parties. Sur le site, vous pouvez le lire, voir ce que la dernière révision a changé et écrire le vôtre.",
            "O plano que o treinador segue com este baralho, escrito pela IA e revisto a cada poucas partidas. No site pode lê-lo, ver o que a última revisão mudou e escrever o seu.", "Il piano che l'allenatore segue con questo mazzo, scritto dall'IA e rivisto ogni poche partite. Sul sito puoi leggerlo, vedere cosa ha cambiato l'ultima revisione e scrivere il tuo.", "このデッキでコーチが従うプラン。AIが書き、数試合ごとに見直します。サイトで読んだり、前回の見直しの変更点を見たり、自分のプランを書いたりできます。", "教练使用这副套牌时遵循的计划，由AI编写，每隔几局修订一次。你可以在网站上阅读它、查看上次修订改了什么，并写下你自己的计划。",
        ],
        // El panel del plan del entrenador (1.22.7).
        ["plan_titulo"] =
        [
            "Coach's plan: {0}", "Plan del entrenador: {0}", "Plan des Trainers: {0}", "Plan du coach : {0}",
            "Plano do treinador: {0}", "Piano dell'allenatore: {0}", "コーチのプラン：{0}", "教练计划：{0}",
        ],
        ["plan_de_ia"] =
        [
            "The plan (written by the AI, revised with your games)", "El plan (lo escribe la IA y lo revisa con tus partidas)", "Der Plan (von der KI geschrieben, mit deinen Partien überarbeitet)", "Le plan (écrit par l'IA, revu avec vos parties)",
            "O plano (escrito pela IA, revisto com as suas partidas)", "Il piano (scritto dall'IA, rivisto con le tue partite)", "プラン（AIが作成し、あなたの試合で見直し）", "计划（由AI编写，并根据你的对局修订）",
        ],
        ["plan_tuyo"] =
        [
            "The plan (written by you)", "El plan (escrito por ti)", "Der Plan (von dir geschrieben)", "Le plan (écrit par vous)",
            "O plano (escrito por si)", "Il piano (scritto da te)", "プラン（あなたが作成）", "计划（由你编写）",
        ],
        ["plan_cambios"] =
        [
            "What the last revision changed ({0})", "Qué cambió la última revisión ({0})", "Was die letzte Überarbeitung geändert hat ({0})", "Ce que la dernière révision a changé ({0})",
            "O que a última revisão mudou ({0})", "Cosa ha cambiato l'ultima revisione ({0})", "前回の見直しでの変更点（{0}）", "上次修订的改动（{0}）",
        ],
        ["plan_partidas_titulo"] =
        [
            "Games it has learned from", "Partidas de las que ha aprendido", "Partien, aus denen er gelernt hat", "Parties dont il a appris",
            "Partidas com que aprendeu", "Partite da cui ha imparato", "学習に使った試合", "已学习的对局",
        ],
        ["plan_partidas"] =
        [
            "{0} games, {1} won.", "{0} partidas, {1} ganadas.", "{0} Partien, {1} gewonnen.", "{0} parties, {1} gagnées.",
            "{0} partidas, {1} ganhas.", "{0} partite, {1} vinte.", "{0}試合、{1}勝。", "{0} 局，赢 {1} 局。",
        ],
        ["plan_contra"] =
        [
            "Against {0}", "Contra {0}", "Gegen {0}", "Contre {0}",
            "Contra {0}", "Contro {0}", "{0} 戦", "对阵 {0}",
        ],
        ["plan_editar"] =
        [
            "Edit the plan on the website", "Editar el plan en la web", "Plan auf der Website bearbeiten", "Modifier le plan sur le site",
            "Editar o plano no site", "Modifica il piano sul sito", "サイトでプランを編集", "在网站上编辑计划",
        ],
        ["plan_ninguno"] =
        [
            "This deck has no plan yet: the AI writes it the first time you play the deck with the turn advice on.", "Este mazo aún no tiene plan: la IA lo escribe la primera vez que juegas el mazo con el consejo por turno encendido.", "Dieses Deck hat noch keinen Plan: Die KI schreibt ihn, wenn du das Deck zum ersten Mal mit eingeschaltetem Zugtipp spielst.", "Ce deck n'a pas encore de plan : l'IA l'écrit la première fois que vous jouez le deck avec le conseil par tour activé.",
            "Este baralho ainda não tem plano: a IA escreve-o na primeira vez que joga o baralho com o conselho por turno ligado.", "Questo mazzo non ha ancora un piano: l'IA lo scrive la prima volta che giochi il mazzo con il consiglio per turno attivo.", "このデッキにはまだプランがありません。ターンごとの助言をオンにしてこのデッキを初めて使うと、AIが作成します。", "这副套牌还没有计划：开启每回合建议后第一次使用这副套牌时，AI会编写它。",
        ],
        ["plan_sin_red"] =
        [
            "Couldn't load the plan right now. Try again in a moment, or open it on the website.", "No se ha podido cargar el plan ahora. Vuelve a probar en un momento, o ábrelo en la web.", "Der Plan konnte gerade nicht geladen werden. Versuch es gleich noch einmal oder öffne ihn auf der Website.", "Impossible de charger le plan pour l'instant. Réessayez dans un moment ou ouvrez-le sur le site.",
            "Não foi possível carregar o plano agora. Tente de novo daqui a pouco, ou abra-o no site.", "Non è stato possibile caricare il piano ora. Riprova tra poco, o aprilo sul sito.", "今はプランを読み込めませんでした。少ししてからもう一度試すか、サイトで開いてください。", "暂时无法加载计划。请稍后再试，或在网站上打开。",
        ],
        // Al pasar por el botón de cambiar de entrenador del aviso (1.22.8).
        ["aviso_cambiar_entrenador"] =
        [
            "Switch to {0}: another figure and tone", "Cambiar a {0}: otra figura y otro tono", "Zu {0} wechseln: andere Figur, anderer Ton", "Passer à {0} : autre figure, autre ton",
            "Mudar para {0}: outra figura e outro tom", "Passa a {0}: altra figura e altro tono", "{0}に切り替え（見た目と口調）", "切换为{0}：换形象和语气",
        ],
        ["col_cartas_antes"] =
        [
            "{0} above", "{0} más arriba", "{0} weiter oben", "{0} plus haut",
            "{0} mais acima", "{0} più su", "上にあと {0} 枚", "上方还有 {0} 张",
        ],
        ["col_cartas_despues"] =
        [
            "{0} more below · mouse wheel", "{0} más abajo · rueda del ratón", "{0} weitere unten · Mausrad", "{0} de plus en dessous · molette",
            "Mais {0} abaixo · roda do rato", "Altre {0} sotto · rotella del mouse", "下にあと {0} 枚・マウスホイール", "下方还有 {0} 张・鼠标滚轮",
        ],
        ["col_boton_similares"] =
        [
            "Similar", "Similares", "Ähnliche", "Similaires",
            "Semelhantes", "Simili", "類似", "相似",
        ],
        ["col_boton_combos"] =
        [
            "Combos", "Combos", "Kombos", "Combos",
            "Combos", "Combo", "コンボ", "组合技",
        ],
        ["col_boton_sinergias"] =
        [
            "Synergies", "Sinergias", "Synergien", "Synergies",
            "Sinergias", "Sinergie", "シナジー", "协同",
        ],
        ["ayuda_creador"] =
        [
            "Opens this deck in the website's deck builder, with suggestions to improve it: cards to add or swap and what they cost.", "Abre este mazo en el creador de mazos de la web, con sugerencias para mejorarlo: cartas que añadir o cambiar y lo que cuestan.", "Öffnet dieses Deck im Deckbauer der Website mit Vorschlägen zur Verbesserung: Karten zum Hinzufügen oder Tauschen und ihre Preise.", "Ouvre ce deck dans le créateur de decks du site, avec des suggestions pour l'améliorer : cartes à ajouter ou à remplacer et leur prix.",
            "Abre este baralho no criador de baralhos do site, com sugestões para o melhorar: cartas a acrescentar ou trocar e o seu preço.", "Apre questo mazzo nel creatore di mazzi del sito, con suggerimenti per migliorarlo: carte da aggiungere o cambiare e il loro prezzo.", "サイトのデッキビルダーでこのデッキを開き、追加・入れ替え候補と価格の改善案を表示します。", "在网站的组牌器中打开这副套牌，并给出改进建议：可加入或替换的牌及其价格。",
        ],
        ["ayuda_cartamazo"] =
        [
            "Click a card to see its similar cards, combos and synergies, right here over the game.", "Pulsa una carta para ver sus similares, combos y sinergias, aquí mismo encima del juego.", "Klicke auf eine Karte, um ähnliche Karten, Kombos und Synergien direkt über dem Spiel zu sehen.", "Clique sur une carte pour voir ses cartes similaires, combos et synergies, ici même au-dessus du jeu.",
            "Clica numa carta para ver as semelhantes, combos e sinergias, aqui mesmo por cima do jogo.", "Clicca una carta per vedere simili, combo e sinergie, qui sopra il gioco.", "カードをクリックすると、類似カード・コンボ・シナジーをゲームの上に表示します。", "点击一张牌，即可在游戏上方查看相似牌、组合技和协同。",
        ],
        ["panel_cargando"] =
        [
            "Loading…", "Cargando…", "Wird geladen…", "Chargement…",
            "A carregar…", "Caricamento…", "読み込み中…", "加载中…",
        ],
        ["panel_fallo_web"] =
        [
            "Couldn't load this. Click here to see it on the website.", "No se ha podido cargar. Pulsa aquí para verlo en la web.", "Konnte nicht geladen werden. Klicke hier, um es auf der Website zu sehen.", "Impossible de charger. Clique ici pour le voir sur le site.",
            "Não foi possível carregar. Clica aqui para ver no site.", "Impossibile caricare. Clicca qui per vederlo sul sito.", "読み込めませんでした。ここをクリックしてサイトで表示します。", "无法加载。点击此处在网站上查看。",
        ],
        ["rast_biblioteca"] =
        [
            "Library · {0}", "Biblioteca · {0}", "Bibliothek · {0}", "Bibliothèque · {0}",
            "Grimório · {0}", "Grimorio · {0}", "ライブラリー・{0}", "牌库・{0}",
        ],
        ["rast_tierra"] =
        [
            "Land on the next draw: {0}", "Tierra en el próximo robo: {0}", "Land beim nächsten Ziehen: {0}", "Terrain à la prochaine pioche : {0}",
            "Terreno no próximo saque: {0}", "Terra alla prossima pescata: {0}", "次のドローで土地：{0}", "下次抓到地：{0}",
        ],
        ["mul_titulo"] =
        [
            "Your opening hand", "Tu mano inicial", "Deine Starthand", "Ta main de départ",
            "A tua mão inicial", "La tua mano iniziale", "初手", "你的起手",
        ],
        ["mul_quedate"] =
        [
            "Keep it.", "Quédatela.", "Behalten.", "Garde-la.",
            "Fica com ela.", "Tienila.", "キープ。", "留下。",
        ],
        ["mul_arriesgada"] =
        [
            "Risky.", "Arriesgada.", "Riskant.", "Risquée.",
            "Arriscada.", "Rischiosa.", "リスクあり。", "有风险。",
        ],
        ["mul_mulligan"] =
        [
            "Mulligan.", "Mulligan.", "Mulligan.", "Mulligan.",
            "Mulligan.", "Mulligan.", "マリガン。", "调度。",
        ],
        ["mul_al_fondo"] =
        [
            "(put {0} on the bottom)", "(pon {0} al fondo)", "({0} unter die Bibliothek)", "(mets-en {0} en dessous)",
            "(põe {0} no fundo)", "(mettine {0} in fondo)", "（{0} 枚をボトムに）", "（将 {0} 张置底）",
        ],
        ["mul_resumen"] =
        [
            "Lands: {0} · 1–2 mana plays: {1}.", "Tierras: {0} · jugadas de 1–2 maná: {1}.", "Länder: {0} · Karten für 1–2 Mana: {1}.", "Terrains : {0} · sorts à 1–2 mana : {1}.",
            "Terrenos: {0} · jogadas de 1–2 mana: {1}.", "Terre: {0} · giocate da 1–2 mana: {1}.", "土地：{0}・1–2マナのカード：{1}。", "地：{0}・1–2 法术力的牌：{1}。",
        ],
        ["mul_prob"] =
        [
            "{0}% chance of having {1} lands on turn {1} on the play.", "{0}% de tener {1} tierras en el turno {1} si empiezas.", "{0} % Chance auf {1} Länder in Zug {1}, wenn du beginnst.", "{0} % de chances d'avoir {1} terrains au tour {1} si tu commences.",
            "{0}% de ter {1} terrenos no turno {1} se começares.", "{0}% di avere {1} terre al turno {1} se inizi tu.", "先手なら {1} ターン目に土地 {1} 枚の確率 {0}%。", "先手时第 {1} 回合有 {1} 张地的几率为 {0}%。",
        ],
        // Empezando el rival se roba una carta más antes de cada turno tuyo (1.26.3).
        ["mul_prob_robando"] =
        [
            "{0}% chance of having {1} lands on turn {1} on the draw.", "{0}% de tener {1} tierras en el turno {1} si empieza el rival.", "{0} % Chance auf {1} Länder in Zug {1}, wenn der Gegner beginnt.", "{0} % de chances d'avoir {1} terrains au tour {1} si l'adversaire commence.",
            "{0}% de ter {1} terrenos no turno {1} se o oponente começar.", "{0}% di avere {1} terre al turno {1} se inizia l'avversario.", "後手なら {1} ターン目に土地 {1} 枚の確率 {0}%。", "后手时第 {1} 回合有 {1} 张地的几率为 {0}%。",
        ],
        // Con una sola tierra lo que decide es la segunda, no la tercera (1.26.3).
        ["mul_segunda"] =
        [
            "{0}% chance of a second land by turn 2.", "{0}% de tener la segunda tierra en el turno 2.", "{0} % Chance auf ein zweites Land bis Zug 2.", "{0} % de chances d'avoir un deuxième terrain au tour 2.",
            "{0}% de ter o segundo terreno no turno 2.", "{0}% di avere la seconda terra al turno 2.", "2 ターン目までに 2 枚目の土地を引く確率 {0}%。", "第 2 回合前摸到第二张地的几率为 {0}%。",
        ],
        ["mul_historial"] =
        [
            "Hands like this in this deck: {1}–{2} ({3}%).", "Manos así en este mazo: {1}–{2} ({3}%).", "Solche Hände mit diesem Deck: {1}–{2} ({3} %).", "Mains comme celle-ci avec ce deck : {1}–{2} ({3} %).",
            "Mãos assim neste baralho: {1}–{2} ({3}%).", "Mani così con questo mazzo: {1}–{2} ({3}%).", "このデッキでの同様の手札：{1}勝{2}敗（{3}%）。", "这副套牌的类似起手：{1}–{2}（{3}%）。",
        ],
        // ── LA VERSIÓN AUTÓNOMA (2.0.0, 2026-12-31; ver Autonomo.cs e Ia.cs) ──
        ["au_titulo"] =
        [
            "MTG Corner Arena Companion: a coach for MTG Arena that uses YOUR OWN AI.",
            "MTG Corner Arena Companion: un entrenador para MTG Arena que usa TU PROPIA IA.",
            "MTG Corner Arena Companion: ein Coach für MTG Arena, der DEINE EIGENE KI nutzt.",
            "MTG Corner Arena Companion : un coach pour MTG Arena qui utilise VOTRE PROPRE IA.",
            "MTG Corner Arena Companion: um treinador para o MTG Arena que usa a TUA PRÓPRIA IA.",
            "MTG Corner Arena Companion: un allenatore per MTG Arena che usa la TUA IA.",
            "MTG Corner Arena Companion：あなた自身のAIを使う MTG Arena のコーチです。",
            "MTG Corner Arena Companion：使用你自己的 AI 的 MTG Arena 教练。",
        ],
        ["au_intro"] =
        [
            "It reads the game on this computer and asks your AI what to play. No account, and nothing is sent to MTG Corner.",
            "Lee la partida en este ordenador y le pregunta a tu IA qué jugar. Sin cuenta, y sin enviar nada a MTG Corner.",
            "Es liest die Partie auf diesem Computer und fragt deine KI, was du spielen sollst. Ohne Konto, und nichts wird an MTG Corner gesendet.",
            "Il lit la partie sur cet ordinateur et demande à votre IA quoi jouer. Sans compte, et rien n'est envoyé à MTG Corner.",
            "Lê a partida neste computador e pergunta à tua IA o que jogar. Sem conta, e nada é enviado ao MTG Corner.",
            "Legge la partita su questo computer e chiede alla tua IA cosa giocare. Senza account, e senza inviare nulla a MTG Corner.",
            "このコンピューター上で対戦を読み取り、何をプレイすべきかをあなたのAIに尋ねます。アカウント不要で、MTG Corner には何も送信しません。",
            "它在这台电脑上读取对局，并询问你的 AI 该怎么打。无需账号，也不会向 MTG Corner 发送任何内容。",
        ],
        ["au_conectada"] =
        [
            "Your AI is connected: {0}.", "Tu IA está conectada: {0}.", "Deine KI ist verbunden: {0}.", "Votre IA est connectée : {0}.",
            "A tua IA está ligada: {0}.", "La tua IA è collegata: {0}.", "AIは接続済みです：{0}。", "你的 AI 已连接：{0}。",
        ],
        ["au_opciones_conectada"] =
        [
            "Press Enter to keep it, or type C to change it or D to disconnect, then Enter.",
            "Pulsa Intro para dejarla, o escribe C para cambiarla o D para desconectarla, y luego Intro.",
            "Drücke die Eingabetaste, um sie zu behalten, oder tippe C zum Ändern oder D zum Trennen und dann die Eingabetaste.",
            "Appuyez sur Entrée pour la garder, ou tapez C pour la changer ou D pour la déconnecter, puis Entrée.",
            "Carrega em Enter para a manter, ou escreve C para a mudar ou D para a desligar, e depois Enter.",
            "Premi Invio per tenerla, oppure scrivi C per cambiarla o D per scollegarla, poi Invio.",
            "そのまま使うには Enter キーを、変更するには C、切断するには D を入力して Enter キーを押してください。",
            "按 Enter 保留；输入 C 更换或 D 断开，然后按 Enter。",
        ],
        ["au_desconectada"] =
        [
            "Disconnected.", "Desconectada.", "Getrennt.", "Déconnectée.", "Desligada.", "Scollegata.", "切断しました。", "已断开。",
        ],
        ["au_elige"] =
        [
            "How do you want to connect your AI?", "¿Cómo quieres conectar tu IA?", "Wie möchtest du deine KI verbinden?", "Comment voulez-vous connecter votre IA ?",
            "Como queres ligar a tua IA?", "Come vuoi collegare la tua IA?", "AIをどの方法で接続しますか？", "你想如何连接你的 AI？",
        ],
        ["au_op1"] =
        [
            "  1  Continue with ChatGPT (uses your ChatGPT Plus or Pro plan, no keys)",
            "  1  Continue with ChatGPT (usa tu plan ChatGPT Plus o Pro, sin claves)",
            "  1  Continue with ChatGPT (nutzt deinen ChatGPT-Plus- oder -Pro-Tarif, ohne Schlüssel)",
            "  1  Continue with ChatGPT (utilise votre abonnement ChatGPT Plus ou Pro, sans clé)",
            "  1  Continue with ChatGPT (usa o teu plano ChatGPT Plus ou Pro, sem chaves)",
            "  1  Continue with ChatGPT (usa il tuo piano ChatGPT Plus o Pro, senza chiavi)",
            "  1  Continue with ChatGPT（ChatGPT Plus / Pro プランを使用、キー不要）",
            "  1  Continue with ChatGPT（使用你的 ChatGPT Plus 或 Pro 套餐，无需密钥）",
        ],
        ["au_op2"] =
        [
            "  2  OpenRouter (a free account works; it has free models)",
            "  2  OpenRouter (vale una cuenta gratuita; tiene modelos gratis)",
            "  2  OpenRouter (ein kostenloses Konto genügt; es gibt kostenlose Modelle)",
            "  2  OpenRouter (un compte gratuit suffit ; il propose des modèles gratuits)",
            "  2  OpenRouter (serve uma conta gratuita; tem modelos grátis)",
            "  2  OpenRouter (basta un account gratuito; ha modelli gratuiti)",
            "  2  OpenRouter（無料アカウントで利用可、無料モデルあり）",
            "  2  OpenRouter（免费账号即可，提供免费模型）",
        ],
        ["au_op3"] =
        [
            "  3  Paste your own API key (OpenAI, OpenRouter or any OpenAI-compatible service)",
            "  3  Pegar tu propia clave de API (OpenAI, OpenRouter o cualquier servicio compatible con OpenAI)",
            "  3  Eigenen API-Schlüssel einfügen (OpenAI, OpenRouter oder ein OpenAI-kompatibler Dienst)",
            "  3  Coller votre propre clé d'API (OpenAI, OpenRouter ou tout service compatible OpenAI)",
            "  3  Colar a tua própria chave de API (OpenAI, OpenRouter ou qualquer serviço compatível com OpenAI)",
            "  3  Incollare la tua chiave API (OpenAI, OpenRouter o qualsiasi servizio compatibile con OpenAI)",
            "  3  自分のAPIキーを貼り付ける（OpenAI、OpenRouter、または OpenAI 互換サービス）",
            "  3  粘贴你自己的 API 密钥（OpenAI、OpenRouter 或任何兼容 OpenAI 的服务）",
        ],
        ["au_elige_num"] =
        [
            "Type 1, 2 or 3 and press Enter:", "Escribe 1, 2 o 3 y pulsa Intro:", "Tippe 1, 2 oder 3 und drücke die Eingabetaste:", "Tapez 1, 2 ou 3 puis Entrée :",
            "Escreve 1, 2 ou 3 e carrega em Enter:", "Scrivi 1, 2 o 3 e premi Invio:", "1、2、3 のいずれかを入力して Enter キーを押してください：", "输入 1、2 或 3 并按 Enter：",
        ],
        ["au_abriendo"] =
        [
            "Opening your browser. If it doesn't open on its own, go to:", "Abriendo tu navegador. Si no se abre solo, entra en:", "Dein Browser wird geöffnet. Falls nicht, gehe zu:", "Ouverture de votre navigateur. S'il ne s'ouvre pas, allez sur :",
            "A abrir o teu navegador. Se não abrir sozinho, vai a:", "Apro il browser. Se non si apre da solo, vai su:", "ブラウザーを開いています。自動で開かない場合は次のアドレスへ：", "正在打开浏览器。如果没有自动打开，请访问：",
        ],
        ["au_esperando"] =
        [
            "Waiting for you to approve it in the browser…", "Esperando a que lo aceptes en el navegador…", "Warte auf deine Bestätigung im Browser…", "En attente de votre accord dans le navigateur…",
            "À espera que aceites no navegador…", "In attesa che tu lo approvi nel browser…", "ブラウザーでの承認を待っています…", "等待你在浏览器中确认…",
        ],
        ["au_pega_clave"] =
        [
            "Paste your API key and press Enter:", "Pega tu clave de API y pulsa Intro:", "Füge deinen API-Schlüssel ein und drücke die Eingabetaste:", "Collez votre clé d'API puis Entrée :",
            "Cola a tua chave de API e carrega em Enter:", "Incolla la tua chiave API e premi Invio:", "APIキーを貼り付けて Enter キーを押してください：", "粘贴你的 API 密钥并按 Enter：",
        ],
        ["au_pega_url"] =
        [
            "Service address (press Enter for {0}):", "Dirección del servicio (Intro para {0}):", "Adresse des Dienstes (Eingabetaste für {0}):", "Adresse du service (Entrée pour {0}) :",
            "Endereço do serviço (Enter para {0}):", "Indirizzo del servizio (Invio per {0}):", "サービスのアドレス（Enter キーで {0}）：", "服务地址（按 Enter 使用 {0}）：",
        ],
        ["au_modelos"] =
        [
            "Choose a model: type its number and press Enter (just Enter for the first one).",
            "Elige un modelo: escribe su número y pulsa Intro (sólo Intro para el primero).",
            "Wähle ein Modell: Nummer eintippen und Eingabetaste drücken (nur Eingabetaste für das erste).",
            "Choisissez un modèle : tapez son numéro puis Entrée (Entrée seule pour le premier).",
            "Escolhe um modelo: escreve o número e carrega em Enter (só Enter para o primeiro).",
            "Scegli un modello: scrivi il numero e premi Invio (solo Invio per il primo).",
            "モデルを選んでください：番号を入力して Enter キー（Enter キーのみで最初のモデル）。",
            "选择模型：输入编号并按 Enter（直接按 Enter 选择第一个）。",
        ],
        ["au_modelo_cual"] =
        [
            "Type the model name and press Enter:", "Escribe el nombre del modelo y pulsa Intro:", "Tippe den Modellnamen ein und drücke die Eingabetaste:", "Tapez le nom du modèle puis Entrée :",
            "Escreve o nome do modelo e carrega em Enter:", "Scrivi il nome del modello e premi Invio:", "モデル名を入力して Enter キーを押してください：", "输入模型名称并按 Enter：",
        ],
        ["au_gratis"] =
        [
            "free", "gratis", "kostenlos", "gratuit", "grátis", "gratis", "無料", "免费",
        ],
        ["au_probando"] =
        [
            "Testing it…", "Probándola…", "Wird getestet…", "Test en cours…", "A testar…", "La sto provando…", "テスト中…", "正在测试…",
        ],
        ["au_dice"] =
        [
            "Your AI says: {0}", "Tu IA dice: {0}", "Deine KI sagt: {0}", "Votre IA dit : {0}", "A tua IA diz: {0}", "La tua IA dice: {0}", "AIの返事：{0}", "你的 AI 说：{0}",
        ],
        ["au_fallo"] =
        [
            "It didn't work: {0}", "No ha funcionado: {0}", "Es hat nicht funktioniert: {0}", "Cela n'a pas fonctionné : {0}",
            "Não funcionou: {0}", "Non ha funzionato: {0}", "うまくいきませんでした：{0}", "没有成功：{0}",
        ],
        ["au_listo"] =
        [
            "Done. Open MTG Arena: the coach's column appears on the right edge of the game. To change the AI, run this program again or use the column.",
            "Hecho. Abre MTG Arena: la columna del entrenador sale en el borde derecho del juego. Para cambiar la IA, abre este programa otra vez o usa la columna.",
            "Fertig. Öffne MTG Arena: Die Spalte des Coachs erscheint am rechten Rand des Spiels. Um die KI zu ändern, starte dieses Programm erneut oder nutze die Spalte.",
            "Terminé. Ouvrez MTG Arena : la colonne du coach apparaît sur le bord droit du jeu. Pour changer d'IA, relancez ce programme ou utilisez la colonne.",
            "Feito. Abre o MTG Arena: a coluna do treinador aparece na margem direita do jogo. Para mudar a IA, abre este programa outra vez ou usa a coluna.",
            "Fatto. Apri MTG Arena: la colonna dell'allenatore compare sul bordo destro del gioco. Per cambiare IA, riapri questo programma o usa la colonna.",
            "完了です。MTG Arena を開くと、ゲームの右端にコーチの列が表示されます。AIを変更するには、このプログラムをもう一度実行するか、列から操作してください。",
            "完成。打开 MTG Arena：教练侧栏会出现在游戏右边缘。要更换 AI，请再次运行本程序或使用侧栏。",
        ],
        ["au_cupo_openrouter"] =
        [
            "Note: a free OpenRouter account allows about 50 requests a day, and advice on every turn would use them up in a game or two. So advice is set to \"on request\": press \"Ask for advice now\" in the column when you want it. You can change that in the column.",
            "Ojo: una cuenta gratuita de OpenRouter deja unas 50 preguntas al día, y un consejo en cada turno las gastaría en una o dos partidas. Por eso el consejo queda «al pedirlo»: pulsa «Pedir consejo ahora» en la columna cuando lo quieras. Se cambia en la columna.",
            "Hinweis: Ein kostenloses OpenRouter-Konto erlaubt etwa 50 Anfragen pro Tag, und ein Tipp in jedem Zug würde sie in ein bis zwei Partien aufbrauchen. Deshalb gibt es Tipps \"auf Anfrage\": Klicke in der Spalte auf \"Jetzt Tipp anfordern\". Das lässt sich in der Spalte ändern.",
            "Remarque : un compte OpenRouter gratuit permet environ 50 requêtes par jour, et un conseil à chaque tour les épuiserait en une ou deux parties. Le conseil est donc réglé \"à la demande\" : cliquez sur \"Demander un conseil\" dans la colonne. Cela se change dans la colonne.",
            "Atenção: uma conta gratuita do OpenRouter permite cerca de 50 pedidos por dia, e um conselho em cada turno gastava-os numa ou duas partidas. Por isso o conselho fica \"a pedido\": carrega em \"Pedir conselho agora\" na coluna quando quiseres. Muda-se na coluna.",
            "Nota: un account gratuito di OpenRouter consente circa 50 richieste al giorno, e un consiglio a ogni turno le esaurirebbe in una o due partite. Per questo il consiglio è \"su richiesta\": premi \"Chiedi un consiglio ora\" nella colonna quando lo vuoi. Si cambia nella colonna.",
            "注意：OpenRouter の無料アカウントは1日約50回までで、毎ターンのアドバイスでは1〜2ゲームで使い切ってしまいます。そのためアドバイスは「リクエスト時」に設定しました。必要なときに列の「今すぐアドバイスを求める」を押してください。列から変更できます。",
            "注意：OpenRouter 免费账号每天约可请求 50 次，每回合都给建议的话一两局就会用完。因此建议设为「按需」：需要时点击侧栏中的「立即请求建议」。可在侧栏中更改。",
        ],
        ["au_chatgpt_plan"] =
        [
            "You're using your ChatGPT plan. Manage usage at https://chatgpt.com/settings/usage",
            "Estás usando tu plan de ChatGPT. Gestiona el uso en https://chatgpt.com/settings/usage",
            "Du nutzt deinen ChatGPT-Tarif. Nutzung verwalten: https://chatgpt.com/settings/usage",
            "Vous utilisez votre abonnement ChatGPT. Gérez l'utilisation sur https://chatgpt.com/settings/usage",
            "Estás a usar o teu plano ChatGPT. Gere a utilização em https://chatgpt.com/settings/usage",
            "Stai usando il tuo piano ChatGPT. Gestisci l'utilizzo su https://chatgpt.com/settings/usage",
            "ChatGPT プランを使用しています。使用状況の管理：https://chatgpt.com/settings/usage",
            "你正在使用你的 ChatGPT 套餐。在此管理用量：https://chatgpt.com/settings/usage",
        ],
        ["au_version"] =
        [
            "MTG Corner Arena Companion v{0}.", "MTG Corner Arena Companion v{0}.", "MTG Corner Arena Companion v{0}.", "MTG Corner Arena Companion v{0}.",
            "MTG Corner Arena Companion v{0}.", "MTG Corner Arena Companion v{0}.", "MTG Corner Arena Companion v{0}。", "MTG Corner Arena Companion v{0}。",
        ],
        ["ia_error_caducada"] =
        [
            "The connection with your AI has expired or the key is not valid. Connect it again from the column.",
            "La conexión con tu IA ha caducado o la clave no vale. Vuelve a conectarla desde la columna.",
            "Die Verbindung zu deiner KI ist abgelaufen oder der Schlüssel ist ungültig. Verbinde sie in der Spalte erneut.",
            "La connexion avec ton IA a expiré ou la clé n'est pas valide. Reconnecte-la depuis la colonne.",
            "A ligação à tua IA expirou ou a chave não é válida. Volta a ligá-la na coluna.",
            "La connessione con la tua IA è scaduta o la chiave non è valida. Ricollegala dalla colonna.",
            "AIとの接続が期限切れか、キーが無効です。列からもう一度接続してください。",
            "与你的 AI 的连接已过期或密钥无效。请在侧栏中重新连接。",
        ],
        ["ia_error_saldo"] =
        [
            "Your AI account has no credit left.", "Tu cuenta de IA se ha quedado sin saldo.", "Dein KI-Konto hat kein Guthaben mehr.", "Ton compte d'IA n'a plus de crédit.",
            "A tua conta de IA ficou sem saldo.", "Il tuo account IA ha esaurito il credito.", "AIアカウントの残高がありません。", "你的 AI 账号余额不足。",
        ],
        ["ia_error_cupo"] =
        [
            "Your AI is busy or you've used up today's quota. Try again in a while or choose another model.",
            "Tu IA está saturada o has gastado el cupo de hoy. Prueba dentro de un rato o elige otro modelo.",
            "Deine KI ist ausgelastet oder das heutige Kontingent ist aufgebraucht. Versuch es später oder wähle ein anderes Modell.",
            "Ton IA est saturée ou tu as épuisé le quota du jour. Réessaie plus tard ou choisis un autre modèle.",
            "A tua IA está sobrecarregada ou gastaste a quota de hoje. Tenta daqui a pouco ou escolhe outro modelo.",
            "La tua IA è sovraccarica o hai esaurito la quota di oggi. Riprova tra un po' o scegli un altro modello.",
            "AIが混雑しているか、本日の上限に達しました。しばらくしてから試すか、別のモデルを選んでください。",
            "你的 AI 繁忙，或今日额度已用完。请稍后再试或更换模型。",
        ],
        ["ia_error_cupo_chatgpt"] =
        [
            "You've reached the usage limit of your ChatGPT plan. See https://chatgpt.com/settings/usage",
            "Has llegado al límite de uso de tu plan de ChatGPT. Míralo en https://chatgpt.com/settings/usage",
            "Du hast das Nutzungslimit deines ChatGPT-Tarifs erreicht. Siehe https://chatgpt.com/settings/usage",
            "Tu as atteint la limite d'utilisation de ton abonnement ChatGPT. Voir https://chatgpt.com/settings/usage",
            "Atingiste o limite de utilização do teu plano ChatGPT. Vê em https://chatgpt.com/settings/usage",
            "Hai raggiunto il limite di utilizzo del tuo piano ChatGPT. Vedi https://chatgpt.com/settings/usage",
            "ChatGPT プランの使用上限に達しました。https://chatgpt.com/settings/usage をご確認ください。",
            "已达到你的 ChatGPT 套餐用量上限。请查看 https://chatgpt.com/settings/usage",
        ],
        ["ia_error_no_elegible"] =
        [
            "Your ChatGPT account can't use its plan here (it needs Plus or Pro). Connect another way.",
            "Tu cuenta de ChatGPT no puede usar su plan aquí (hace falta Plus o Pro). Conecta de otra manera.",
            "Dein ChatGPT-Konto kann seinen Tarif hier nicht nutzen (Plus oder Pro nötig). Verbinde dich auf andere Weise.",
            "Ton compte ChatGPT ne peut pas utiliser son abonnement ici (Plus ou Pro requis). Connecte-toi autrement.",
            "A tua conta ChatGPT não pode usar o plano aqui (é preciso Plus ou Pro). Liga de outra maneira.",
            "Il tuo account ChatGPT non può usare il piano qui (serve Plus o Pro). Collegati in un altro modo.",
            "この ChatGPT アカウントではプランを利用できません（Plus または Pro が必要）。別の方法で接続してください。",
            "你的 ChatGPT 账号无法在此使用套餐（需要 Plus 或 Pro）。请用其他方式连接。",
        ],
        ["ia_error_region"] =
        [
            "The AI service refused the request (it may not be available for your account or country). Connect another way.",
            "El servicio de IA ha rechazado la petición (puede que no esté disponible para tu cuenta o tu país). Conecta de otra manera.",
            "Der KI-Dienst hat die Anfrage abgelehnt (evtl. für dein Konto oder Land nicht verfügbar). Verbinde dich auf andere Weise.",
            "Le service d'IA a refusé la requête (il n'est peut-être pas disponible pour ton compte ou ton pays). Connecte-toi autrement.",
            "O serviço de IA recusou o pedido (pode não estar disponível para a tua conta ou país). Liga de outra maneira.",
            "Il servizio IA ha rifiutato la richiesta (forse non è disponibile per il tuo account o paese). Collegati in un altro modo.",
            "AIサービスがリクエストを拒否しました（アカウントまたは国によっては利用できない場合があります）。別の方法で接続してください。",
            "AI 服务拒绝了请求（可能不适用于你的账号或国家/地区）。请用其他方式连接。",
        ],
        ["ia_error_denegado"] =
        [
            "Permission was not granted in the browser.", "No se dio el permiso en el navegador.", "Die Berechtigung wurde im Browser nicht erteilt.", "L'autorisation n'a pas été accordée dans le navigateur.",
            "A permissão não foi dada no navegador.", "Il permesso non è stato concesso nel browser.", "ブラウザーで許可されませんでした。", "未在浏览器中授予权限。",
        ],
        ["ia_error_red"] =
        [
            "Couldn't reach your AI (no connection, or it took too long).", "No se ha podido llegar a tu IA (sin conexión, o ha tardado demasiado).", "Deine KI war nicht erreichbar (keine Verbindung oder zu langsam).", "Impossible de joindre ton IA (pas de connexion, ou trop lente).",
            "Não foi possível chegar à tua IA (sem ligação, ou demorou demasiado).", "Impossibile raggiungere la tua IA (nessuna connessione, o troppo lenta).", "AIに接続できませんでした（接続なし、または時間がかかりすぎました）。", "无法连接到你的 AI（无网络或超时）。",
        ],
        ["ia_error_sin_conexion"] =
        [
            "No AI is connected yet.", "Todavía no hay ninguna IA conectada.", "Es ist noch keine KI verbunden.", "Aucune IA n'est encore connectée.",
            "Ainda não há nenhuma IA ligada.", "Nessuna IA è ancora collegata.", "まだAIが接続されていません。", "尚未连接任何 AI。",
        ],
        ["ia_error_otro"] =
        [
            "Your AI answered with an error.", "Tu IA ha contestado con un error.", "Deine KI hat mit einem Fehler geantwortet.", "Ton IA a répondu par une erreur.",
            "A tua IA respondeu com um erro.", "La tua IA ha risposto con un errore.", "AIがエラーを返しました。", "你的 AI 返回了错误。",
        ],
        ["ia_pensando"] =
        [
            "Thinking…", "Pensando…", "Denke nach…", "Je réfléchis…", "A pensar…", "Sto pensando…", "考え中…", "思考中…",
        ],
        ["ia_sin_consejo"] =
        [
            "Nothing to suggest this turn.", "Nada que aconsejar este turno.", "Kein Tipp für diesen Zug.", "Rien à conseiller ce tour-ci.",
            "Nada a aconselhar neste turno.", "Niente da consigliare questo turno.", "このターンは特にアドバイスはありません。", "本回合没有建议。",
        ],
        ["col_ia"] =
        [
            "AI: {0}", "IA: {0}", "KI: {0}", "IA : {0}", "IA: {0}", "IA: {0}", "AI：{0}", "AI：{0}",
        ],
        ["col_ia_no"] =
        [
            "Connect your AI", "Conectar tu IA", "Deine KI verbinden", "Connecter ton IA", "Ligar a tua IA", "Collega la tua IA", "AIを接続", "连接你的 AI",
        ],
        ["ayuda_ia"] =
        [
            "The AI that writes the advice is yours: your ChatGPT plan, your OpenRouter account or your own key. Click to connect it or change it.",
            "La IA que escribe los consejos es la tuya: tu plan de ChatGPT, tu cuenta de OpenRouter o tu propia clave. Pulsa para conectarla o cambiarla.",
            "Die KI, die die Tipps schreibt, ist deine: dein ChatGPT-Tarif, dein OpenRouter-Konto oder dein eigener Schlüssel. Klicke, um sie zu verbinden oder zu ändern.",
            "L'IA qui rédige les conseils est la tienne : ton abonnement ChatGPT, ton compte OpenRouter ou ta propre clé. Clique pour la connecter ou la changer.",
            "A IA que escreve os conselhos é a tua: o teu plano ChatGPT, a tua conta OpenRouter ou a tua própria chave. Carrega para a ligar ou mudar.",
            "L'IA che scrive i consigli è la tua: il tuo piano ChatGPT, il tuo account OpenRouter o la tua chiave. Clicca per collegarla o cambiarla.",
            "アドバイスを書くAIはあなた自身のものです：ChatGPT プラン、OpenRouter アカウント、または自分のキー。クリックして接続・変更できます。",
            "撰写建议的 AI 是你自己的：你的 ChatGPT 套餐、OpenRouter 账号或你自己的密钥。点击即可连接或更换。",
        ],
        ["col_consejo_turno"] =
        [
            "Advice: every turn", "Consejo: cada turno", "Tipp: jeden Zug", "Conseil : à chaque tour", "Conselho: todos os turnos", "Consiglio: ogni turno", "アドバイス：毎ターン", "建议：每回合",
        ],
        ["col_consejo_pulsar"] =
        [
            "Advice: on request", "Consejo: al pedirlo", "Tipp: auf Anfrage", "Conseil : à la demande", "Conselho: a pedido", "Consiglio: su richiesta", "アドバイス：リクエスト時", "建议：按需",
        ],
        ["col_consejo_apagado"] =
        [
            "Advice: off", "Consejo: apagado", "Tipp: aus", "Conseil : désactivé", "Conselho: desligado", "Consiglio: spento", "アドバイス：オフ", "建议：关",
        ],
        ["col_pedir_consejo"] =
        [
            "Ask for advice now", "Pedir consejo ahora", "Jetzt Tipp anfordern", "Demander un conseil", "Pedir conselho agora", "Chiedi un consiglio ora", "今すぐアドバイスを求める", "立即请求建议",
        ],
        ["ayuda_pedirconsejo"] =
        [
            "Asks your AI what to do with the board as it was at the start of this turn. Each press is one request to your AI.",
            "Le pregunta a tu IA qué hacer con la mesa tal como estaba al empezar este turno. Cada pulsación es una pregunta a tu IA.",
            "Fragt deine KI, was mit dem Spielfeld vom Beginn dieses Zuges zu tun ist. Jeder Klick ist eine Anfrage an deine KI.",
            "Demande à ton IA quoi faire avec le plateau tel qu'il était au début de ce tour. Chaque clic est une requête à ton IA.",
            "Pergunta à tua IA o que fazer com a mesa tal como estava no início deste turno. Cada clique é um pedido à tua IA.",
            "Chiede alla tua IA cosa fare con il tavolo com'era all'inizio di questo turno. Ogni clic è una richiesta alla tua IA.",
            "このターン開始時の盤面について、何をすべきかAIに尋ねます。1回押すごとにAIへのリクエストが1回発生します。",
            "根据本回合开始时的战场询问你的 AI 该怎么做。每点一次就是向你的 AI 发出一次请求。",
        ],
        ["consejo_modo_turno"] =
        [
            "Advice every turn: at the start of your main phase your AI suggests what to play. It never plays for you and stays off in competitive events.",
            "Consejo cada turno: al empezar tu fase principal, tu IA te sugiere qué jugar. Nunca juega por ti y no funciona en eventos competitivos.",
            "Tipp in jedem Zug: Zu Beginn deiner Hauptphase schlägt deine KI vor, was du spielen sollst. Sie spielt nie für dich und bleibt in kompetitiven Events aus.",
            "Conseil à chaque tour : au début de ta phase principale, ton IA suggère quoi jouer. Elle ne joue jamais à ta place et reste désactivée en événement compétitif.",
            "Conselho em todos os turnos: no início da tua fase principal, a tua IA sugere o que jogar. Nunca joga por ti e não funciona em eventos competitivos.",
            "Consiglio a ogni turno: all'inizio della tua fase principale la tua IA suggerisce cosa giocare. Non gioca mai al posto tuo e resta spento negli eventi competitivi.",
            "毎ターンのアドバイス：メイン・フェイズ開始時にAIが何をプレイするか提案します。代わりに操作することはなく、競技イベントでは動作しません。",
            "每回合建议：在你的主要阶段开始时，你的 AI 会建议该怎么打。它不会替你操作，在竞技赛事中不会启用。",
        ],
        ["consejo_modo_pulsar"] =
        [
            "Advice on request: press \"Ask for advice now\" in the column when you want it. Lethal and danger warnings still appear on their own.",
            "Consejo al pedirlo: pulsa «Pedir consejo ahora» en la columna cuando lo quieras. Los avisos de letal y de peligro siguen saliendo solos.",
            "Tipp auf Anfrage: Klicke in der Spalte auf \"Jetzt Tipp anfordern\". Warnungen zu tödlichem Schaden und Gefahr erscheinen weiterhin von selbst.",
            "Conseil à la demande : clique sur \"Demander un conseil\" dans la colonne quand tu le veux. Les alertes de létal et de danger s'affichent toujours seules.",
            "Conselho a pedido: carrega em \"Pedir conselho agora\" na coluna quando quiseres. Os avisos de letal e de perigo continuam a aparecer sozinhos.",
            "Consiglio su richiesta: premi \"Chiedi un consiglio ora\" nella colonna quando lo vuoi. Gli avvisi di letale e di pericolo compaiono comunque da soli.",
            "リクエスト時のアドバイス：必要なときに列の「今すぐアドバイスを求める」を押してください。リーサルと危険の警告は引き続き自動で表示されます。",
            "按需建议：需要时点击侧栏中的「立即请求建议」。致命和危险提示仍会自动出现。",
        ],
        ["consejo_modo_no"] =
        [
            "Advice is off.", "Consejo apagado.", "Tipps sind aus.", "Conseil désactivé.", "Conselho desligado.", "Consiglio spento.", "アドバイスはオフです。", "建议已关闭。",
        ],
        ["sup_conecta_ia"] =
        [
            "To get advice, connect your AI: open the MTG Corner menu on the right edge and press \"{0}\".",
            "Para tener consejos, conecta tu IA: abre el menú de MTG Corner del borde derecho y pulsa «{0}».",
            "Für Tipps verbinde deine KI: Öffne das MTG-Corner-Menü am rechten Rand und klicke auf \"{0}\".",
            "Pour avoir des conseils, connecte ton IA : ouvre le menu MTG Corner sur le bord droit et clique sur \"{0}\".",
            "Para teres conselhos, liga a tua IA: abre o menu do MTG Corner na margem direita e carrega em \"{0}\".",
            "Per avere consigli, collega la tua IA: apri il menu di MTG Corner sul bordo destro e premi \"{0}\".",
            "アドバイスを受けるにはAIを接続してください：右端の MTG Corner メニューを開き「{0}」を押します。",
            "要获得建议，请连接你的 AI：打开右边缘的 MTG Corner 菜单并点击「{0}」。",
        ],
        // ── La colección y los mazos como texto (2.0.0; ver Autonomo.CopiarColeccion) ──
        ["col_copiar_coleccion"] =
        [
            "Copy my collection as text", "Copiar mi colección como texto", "Meine Sammlung als Text kopieren", "Copier ma collection en texte",
            "Copiar a minha coleção como texto", "Copia la mia collezione come testo", "コレクションをテキストでコピー", "将我的收藏复制为文本",
        ],
        ["ayuda_copiarcoleccion"] =
        [
            "Reads your whole Arena collection (Arena must be open) and copies it as a text list, one card per line, ready to paste anywhere. It also saves it in Documents, in the \"MTG Corner\" folder. Nothing is sent anywhere.",
            "Lee toda tu colección de Arena (Arena tiene que estar abierto) y la copia como una lista de texto, una carta por línea, lista para pegar donde quieras. También la guarda en Documentos, en la carpeta «MTG Corner». No se envía a ningún sitio.",
            "Liest deine gesamte Arena-Sammlung (Arena muss geöffnet sein) und kopiert sie als Textliste, eine Karte pro Zeile, zum Einfügen an beliebiger Stelle. Sie wird auch unter Dokumente im Ordner \"MTG Corner\" gespeichert. Es wird nichts gesendet.",
            "Lit toute ta collection Arena (Arena doit être ouvert) et la copie sous forme de liste, une carte par ligne, prête à coller où tu veux. Elle est aussi enregistrée dans Documents, dossier \"MTG Corner\". Rien n'est envoyé.",
            "Lê toda a tua coleção do Arena (o Arena tem de estar aberto) e copia-a como lista de texto, uma carta por linha, pronta a colar onde quiseres. Também a guarda em Documentos, na pasta \"MTG Corner\". Nada é enviado.",
            "Legge tutta la tua collezione di Arena (Arena deve essere aperto) e la copia come elenco di testo, una carta per riga, pronta da incollare dove vuoi. La salva anche in Documenti, nella cartella \"MTG Corner\". Non viene inviato nulla.",
            "Arena のコレクション全体を読み取り（Arena を起動しておく必要があります）、1行1枚のテキストリストとしてコピーします。「ドキュメント」の「MTG Corner」フォルダーにも保存します。どこにも送信しません。",
            "读取你的全部 Arena 收藏（需要打开 Arena），并复制为文本列表，每行一张牌，可粘贴到任何地方。同时保存到「文档」中的「MTG Corner」文件夹。不会发送到任何地方。",
        ],
        ["col_copiar_mazos"] =
        [
            "Copy my decks as text", "Copiar mis mazos como texto", "Meine Decks als Text kopieren", "Copier mes decks en texte",
            "Copiar os meus baralhos como texto", "Copia i miei mazzi come testo", "デッキをテキストでコピー", "将我的套牌复制为文本",
        ],
        ["ayuda_copiarmazos"] =
        [
            "Copies the decks this program has seen (the one you are playing and the ones you opened or played while it was running) in Arena's import format. It also saves them in Documents, in the \"MTG Corner\" folder.",
            "Copia los mazos que este programa ha visto (el que llevas ahora y los que has abierto o jugado con él en marcha) en el formato de importar de Arena. También los guarda en Documentos, en la carpeta «MTG Corner».",
            "Kopiert die Decks, die dieses Programm gesehen hat (dein aktuelles und die, die du bei laufendem Programm geöffnet oder gespielt hast), im Importformat von Arena. Sie werden auch unter Dokumente im Ordner \"MTG Corner\" gespeichert.",
            "Copie les decks que ce programme a vus (celui que tu joues et ceux que tu as ouverts ou joués pendant qu'il tournait) au format d'import d'Arena. Ils sont aussi enregistrés dans Documents, dossier \"MTG Corner\".",
            "Copia os baralhos que este programa viu (o que estás a jogar e os que abriste ou jogaste com ele a correr) no formato de importação do Arena. Também os guarda em Documentos, na pasta \"MTG Corner\".",
            "Copia i mazzi che questo programma ha visto (quello che stai giocando e quelli che hai aperto o giocato mentre era attivo) nel formato di importazione di Arena. Li salva anche in Documenti, nella cartella \"MTG Corner\".",
            "このプログラムが確認したデッキ（現在使用中のものと、起動中に開いたりプレイしたりしたもの）を Arena のインポート形式でコピーします。「ドキュメント」の「MTG Corner」フォルダーにも保存します。",
            "以 Arena 导入格式复制本程序见过的套牌（你正在使用的，以及程序运行时你打开或使用过的）。同时保存到「文档」中的「MTG Corner」文件夹。",
        ],
        ["col_leyendo_coleccion"] =
        [
            "Reading your collection from Arena…", "Leyendo tu colección de Arena…", "Deine Sammlung wird aus Arena gelesen…", "Lecture de ta collection dans Arena…",
            "A ler a tua coleção do Arena…", "Sto leggendo la tua collezione da Arena…", "Arena からコレクションを読み取っています…", "正在从 Arena 读取你的收藏…",
        ],
        ["sup_coleccion_no"] =
        [
            "I couldn't read your collection. Arena has to be open and past the loading screen; try again in a moment.",
            "No he podido leer tu colección. Arena tiene que estar abierto y pasada la pantalla de carga; prueba otra vez en un momento.",
            "Ich konnte deine Sammlung nicht lesen. Arena muss geöffnet und fertig geladen sein; versuch es gleich noch einmal.",
            "Je n'ai pas pu lire ta collection. Arena doit être ouvert et avoir fini de charger ; réessaie dans un instant.",
            "Não consegui ler a tua coleção. O Arena tem de estar aberto e já carregado; tenta outra vez daqui a um momento.",
            "Non sono riuscito a leggere la tua collezione. Arena deve essere aperto e aver finito di caricare; riprova tra un momento.",
            "コレクションを読み取れませんでした。Arena を起動し、読み込みが終わってからもう一度お試しください。",
            "无法读取你的收藏。需要打开 Arena 并完成加载；请稍后再试。",
        ],
        ["sup_coleccion_copiada"] =
        [
            "Collection copied: {0} different cards, {1} copies. Paste it wherever you want (Ctrl+V). Also saved in {2}",
            "Colección copiada: {0} cartas distintas, {1} copias. Pégala donde quieras (Ctrl+V). También está guardada en {2}",
            "Sammlung kopiert: {0} verschiedene Karten, {1} Exemplare. Füge sie ein, wo du willst (Strg+V). Auch gespeichert in {2}",
            "Collection copiée : {0} cartes différentes, {1} exemplaires. Colle-la où tu veux (Ctrl+V). Aussi enregistrée dans {2}",
            "Coleção copiada: {0} cartas diferentes, {1} cópias. Cola-a onde quiseres (Ctrl+V). Também está guardada em {2}",
            "Collezione copiata: {0} carte diverse, {1} copie. Incollala dove vuoi (Ctrl+V). Salvata anche in {2}",
            "コレクションをコピーしました：{0} 種類、{1} 枚。好きな場所に貼り付けてください（Ctrl+V）。保存先：{2}",
            "收藏已复制：{0} 种牌，共 {1} 张。可粘贴到任何地方（Ctrl+V）。同时保存在 {2}",
        ],
        ["sup_coleccion_guardada"] =
        [
            "Collection saved: {0} different cards, {1} copies. It is in {2}",
            "Colección guardada: {0} cartas distintas, {1} copias. Está en {2}",
            "Sammlung gespeichert: {0} verschiedene Karten, {1} Exemplare. Sie liegt in {2}",
            "Collection enregistrée : {0} cartes différentes, {1} exemplaires. Elle est dans {2}",
            "Coleção guardada: {0} cartas diferentes, {1} cópias. Está em {2}",
            "Collezione salvata: {0} carte diverse, {1} copie. Si trova in {2}",
            "コレクションを保存しました：{0} 種類、{1} 枚。保存先：{2}",
            "收藏已保存：{0} 种牌，共 {1} 张。位置：{2}",
        ],
        ["sup_mazos_no"] =
        [
            "I haven't seen any of your decks yet. Open or play a deck in Arena with this program running and try again.",
            "Todavía no he visto ninguno de tus mazos. Abre o juega un mazo en Arena con este programa en marcha y prueba otra vez.",
            "Ich habe noch keines deiner Decks gesehen. Öffne oder spiele ein Deck in Arena, während dieses Programm läuft, und versuch es erneut.",
            "Je n'ai encore vu aucun de tes decks. Ouvre ou joue un deck dans Arena avec ce programme lancé, puis réessaie.",
            "Ainda não vi nenhum dos teus baralhos. Abre ou joga um baralho no Arena com este programa a correr e tenta outra vez.",
            "Non ho ancora visto nessuno dei tuoi mazzi. Apri o gioca un mazzo in Arena con questo programma attivo e riprova.",
            "まだデッキを確認できていません。このプログラムを起動した状態で Arena でデッキを開くかプレイしてから、もう一度お試しください。",
            "我还没有见过你的任何套牌。请在本程序运行时于 Arena 中打开或使用一副套牌，然后再试。",
        ],
        ["sup_mazos_copiados"] =
        [
            "{0} decks copied in Arena's import format. Paste them wherever you want (Ctrl+V). Also saved in {1}",
            "{0} mazos copiados en el formato de importar de Arena. Pégalos donde quieras (Ctrl+V). También están guardados en {1}",
            "{0} Decks im Importformat von Arena kopiert. Füge sie ein, wo du willst (Strg+V). Auch gespeichert in {1}",
            "{0} decks copiés au format d'import d'Arena. Colle-les où tu veux (Ctrl+V). Aussi enregistrés dans {1}",
            "{0} baralhos copiados no formato de importação do Arena. Cola-os onde quiseres (Ctrl+V). Também estão guardados em {1}",
            "{0} mazzi copiati nel formato di importazione di Arena. Incollali dove vuoi (Ctrl+V). Salvati anche in {1}",
            "{0} 個のデッキを Arena のインポート形式でコピーしました。好きな場所に貼り付けてください（Ctrl+V）。保存先：{1}",
            "已按 Arena 导入格式复制 {0} 副套牌。可粘贴到任何地方（Ctrl+V）。同时保存在 {1}",
        ],
        ["sup_mazos_guardados"] =
        [
            "{0} decks saved in {1}", "{0} mazos guardados en {1}", "{0} Decks gespeichert in {1}", "{0} decks enregistrés dans {1}",
            "{0} baralhos guardados em {1}", "{0} mazzi salvati in {1}", "{0} 個のデッキを保存しました：{1}", "已保存 {0} 副套牌：{1}",
        ],
        ["col_consejo_no"] =
        [
            "Advice each turn (experimental): off", "Consejo por turno (experimental): no", "Tipp pro Zug (experimentell): aus", "Conseil à chaque tour (expérimental) : non",
            "Conselho por turno (experimental): não", "Consiglio a ogni turno (sperimentale): no", "毎ターンのアドバイス（実験的）：オフ", "每回合建议（实验性）：关",
        ],
        ["col_consejo_si"] =
        [
            "Advice each turn (experimental): on", "Consejo por turno (experimental): sí", "Tipp pro Zug (experimentell): an", "Conseil à chaque tour (expérimental) : oui",
            "Conselho por turno (experimental): sim", "Consiglio a ogni turno (sperimentale): sì", "毎ターンのアドバイス（実験的）：オン", "每回合建议（实验性）：开",
        ],
        ["ayuda_consejo"] =
        [
            "At the start of your main phase, a suggestion of what to play and whether to attack. Experimental: the AI can get it wrong, it never clicks for you, and it is off in competitive events. The speech bubble on the right tells your coach how you want help.", "Al empezar tu fase principal, una sugerencia de qué jugar y si atacar. Experimental: la IA puede equivocarse, nunca pulsa por ti y no funciona en eventos competitivos. El bocadillo de la derecha sirve para decirle a tu entrenador cómo quieres que te ayude.", "Zu Beginn deiner Hauptphase ein Vorschlag, was du spielen und ob du angreifen solltest. Experimentell: Die KI kann sich irren, klickt nie für dich und ist in kompetitiven Events aus. Mit der Sprechblase rechts sagst du deinem Coach, wie er dir helfen soll.", "Au début de ta phase principale, une suggestion de quoi jouer et s'il faut attaquer. Expérimental : l'IA peut se tromper, ne clique jamais à ta place et est désactivée en événement compétitif. La bulle à droite sert à dire à ton coach comment t'aider.",
            "No início da tua fase principal, uma sugestão do que jogar e se deves atacar. Experimental: a IA pode enganar-se, nunca clica por ti e não funciona em eventos competitivos. O balão à direita serve para dizeres ao teu treinador como te ajudar.", "All'inizio della tua fase principale, un suggerimento su cosa giocare e se attaccare. Sperimentale: l'IA può sbagliare, non clicca mai al posto tuo ed è spenta negli eventi competitivi. Il fumetto a destra serve a dire al tuo allenatore come aiutarti.", "メインフェイズの開始時に、何をプレイし攻撃するかの提案を表示します。実験的：AIは間違えることがあり、代わりにクリックすることはなく、競技イベントでは動作しません。右の吹き出しで、コーチに手伝い方を伝えられます。", "在你的主阶段开始时，建议出什么牌以及是否攻击。实验性：AI 可能出错，绝不会替你点击，在竞技赛事中不启用。右边的对话气泡用来告诉教练你希望它怎么帮你。",
        ],
        // La fila «Instrucciones del entrenador» y su editor (1.24.0, ver EditorInstrucciones.cs).
        ["col_entrenador"] =
        [
            "Coach instructions", "Instrucciones del entrenador", "Anweisungen für den Coach", "Consignes pour le coach",
            "Instruções para o treinador", "Istruzioni per l'allenatore", "コーチへの指示", "给教练的指示",
        ],
        ["comandante_rival"] =
        [
            "Their commander", "Su comandante", "Sein Kommandeur", "Son commandant",
            "O comandante dele", "Il suo comandante", "相手の統率者", "对手的指挥官",
        ],
        // El saludo del entrenador al abrir Arena y su bocadillo para hablarle (1.24.1).
        ["saludo_titulo_amable"] =
        [
            "Hi there!", "¡Hola!", "Hallo!", "Coucou !",
            "Olá!", "Ciao!", "こんにちは！", "你好呀！",
        ],
        ["saludo_amable"] =
        [
            "So happy to see you. Whatever the cards say today, we'll enjoy every game together.", "Qué alegría verte. Digan lo que digan las cartas hoy, vamos a disfrutar cada partida juntos.", "Schön, dich zu sehen. Egal, was die Karten heute sagen: Wir genießen jede Partie zusammen.", "Quel plaisir de te voir. Quoi que disent les cartes aujourd'hui, on va profiter de chaque partie ensemble.",
            "Que alegria ver-te. Digam o que disserem as cartas hoje, vamos aproveitar cada partida juntos.", "Che bello vederti. Qualunque cosa dicano le carte oggi, ci godremo ogni partita insieme.", "会えてうれしいです。今日のカードがどうであれ、一緒に一戦一戦を楽しみましょう。", "见到你真开心。不管今天牌运如何，我们一起享受每一局吧。",
        ],
        ["saludo_titulo_directo"] =
        [
            "Hello, class", "Buenas, clase", "Guten Tag, Klasse", "Bonjour, la classe",
            "Olá, turma", "Salve, classe", "皆さん、こんにちは", "同学们好",
        ],
        ["saludo_directo"] =
        [
            "Today's lesson: draw, think, then play. In that order. There will be a test.", "La lección de hoy: robar, pensar y luego jugar. En ese orden. Habrá examen.", "Heutige Lektion: ziehen, nachdenken, dann spielen. In dieser Reihenfolge. Es gibt eine Prüfung.", "Leçon du jour : piocher, réfléchir, puis jouer. Dans cet ordre. Il y aura une interro.",
            "A lição de hoje: comprar, pensar e depois jogar. Por esta ordem. Vai haver teste.", "La lezione di oggi: pescare, pensare e poi giocare. In quest'ordine. Ci sarà un'interrogazione.", "今日の授業：引く、考える、それからプレイ。この順番で。テストに出ます。", "今天的课：抽牌、思考、再出牌。按这个顺序。要考的。",
        ],
        ["saludo_titulo_sargento"] =
        [
            "Attention, recruit!", "¡Firmes, recluta!", "Stillgestanden, Rekrut!", "Garde-à-vous, recrue !",
            "Sentido, recruta!", "Attenti, recluta!", "気をつけ、新兵！", "立正，新兵！",
        ],
        ["saludo_sargento"] =
        [
            "Those cards won't shuffle themselves! I want that mana in formation and not one complaint!", "¡Esas cartas no se van a barajar solas! ¡Quiero ese maná en formación y ni una queja!", "Die Karten mischen sich nicht von allein! Ich will das Mana in Formation sehen, und keine Klagen!", "Ces cartes ne vont pas se mélanger toutes seules ! Je veux ce mana en formation, et pas une plainte !",
            "Essas cartas não se vão baralhar sozinhas! Quero esse mana em formação e nem uma queixa!", "Queste carte non si mescolano da sole! Voglio quel mana in formazione e nessuna lamentela!", "カードは勝手に切れたりしないぞ！マナは整列、文句は一切なしだ！", "牌可不会自己洗！法术力给我列好队，不许抱怨！",
        ],
        ["saludo_pideme"] =
        [
            "Click my speech bubble and tell me how you want me to help. For example: \"keep it very short\", \"I'm new to Limited\" or \"I like aggressive decks\".", "Pulsa mi bocadillo y dime cómo quieres que te ayude. Por ejemplo: \"sé muy breve\", \"soy nuevo en Limitado\" o \"me gustan los mazos agresivos\".", "Klick auf meine Sprechblase und sag mir, wie ich dir helfen soll. Zum Beispiel: \"fass dich ganz kurz\", \"ich bin neu in Limited\" oder \"ich mag aggressive Decks\".", "Clique sur ma bulle et dis-moi comment t'aider. Par exemple : \"sois très bref\", \"je débute en Limité\" ou \"j'aime les decks agressifs\".",
            "Carrega no meu balão e diz-me como queres que te ajude. Por exemplo: \"sê muito breve\", \"sou novo em Limitado\" ou \"gosto de baralhos agressivos\".", "Clicca sul mio fumetto e dimmi come vuoi che ti aiuti. Per esempio: \"sii molto breve\", \"sono nuovo al Limited\" o \"mi piacciono i mazzi aggressivi\".", "吹き出しをクリックして、どう手伝ってほしいか教えてください。例：「とても短く」「リミテッド初心者です」「アグロデッキが好き」。", "点我的对话气泡，告诉我你希望我怎么帮你。例如：“说得非常简短”“我是限制赛新手”“我喜欢快攻套牌”。",
        ],
        ["hablar_entrenador"] =
        [
            "Tell your coach how you want help", "Dile a tu entrenador cómo quieres que te ayude", "Sag deinem Coach, wie er dir helfen soll", "Dis à ton coach comment t'aider",
            "Diz ao teu treinador como te ajudar", "Di' al tuo allenatore come aiutarti", "コーチに手伝い方を伝える", "告诉教练怎么帮你",
        ],
        // La opinión del programa: la pregunta del entrenador, las rarezas y lo de después (1.25.0).
        ["col_opinion"] =
        [
            "Tell us what you think", "Danos tu opinión", "Sag uns deine Meinung", "Donne-nous ton avis",
            "Dá-nos a tua opinião", "Dicci cosa ne pensi", "ご意見をお聞かせください", "告诉我们你的看法",
        ],
        ["opinion_titulo"] =
        [
            "Your opinion", "Tu opinión", "Deine Meinung", "Ton avis",
            "A tua opinião", "La tua opinione", "ご意見", "你的意见",
        ],
        ["opinion_pregunta_amable"] =
        [
            "If the program were a card, what rarity would you give it? Your answer helps me a lot.", "Si el programa fuera una carta, ¿qué rareza le darías? Tu respuesta me ayuda muchísimo.", "Wenn das Programm eine Karte wäre, welche Seltenheit würdest du ihm geben? Deine Antwort hilft mir sehr.", "Si le programme était une carte, quelle rareté lui donnerais-tu ? Ta réponse m'aide beaucoup.",
            "Se o programa fosse uma carta, que raridade lhe darias? A tua resposta ajuda-me imenso.", "Se il programma fosse una carta, che rarità gli daresti? La tua risposta mi aiuta tantissimo.", "このプログラムがカードだったら、レアリティはどれ？あなたの答えがとても役に立ちます。", "如果这个程序是一张牌，你会给它什么稀有度？你的回答对我帮助很大。",
        ],
        ["opinion_pregunta_directo"] =
        [
            "Exam question: what rarity would you give this program?", "Pregunta de examen: ¿qué rareza le das al programa?", "Prüfungsfrage: Welche Seltenheit gibst du diesem Programm?", "Question d'examen : quelle rareté donnes-tu à ce programme ?",
            "Pergunta de exame: que raridade dás a este programa?", "Domanda d'esame: che rarità dai a questo programma?", "試験問題：このプログラムのレアリティは？", "考试题：你给这个程序什么稀有度？",
        ],
        ["opinion_pregunta_sargento"] =
        [
            "Recruit! Report in: what rarity does this program deserve?", "¡Recluta! Informe: ¿qué rareza se merece este programa?", "Rekrut! Meldung: Welche Seltenheit verdient dieses Programm?", "Recrue ! Au rapport : quelle rareté mérite ce programme ?",
            "Recruta! Relatório: que raridade merece este programa?", "Recluta! Rapporto: che rarità merita questo programma?", "新兵！報告せよ：このプログラムにふさわしいレアリティは？", "新兵！报告：这个程序配得上什么稀有度？",
        ],
        ["opinion_correo"] =
        [
            "Or write to us at contact@mtgcorner.com", "O escríbenos a contact@mtgcorner.com", "Oder schreib uns an contact@mtgcorner.com", "Ou écris-nous à contact@mtgcorner.com",
            "Ou escreve-nos para contact@mtgcorner.com", "Oppure scrivici a contact@mtgcorner.com", "contact@mtgcorner.com へのメールも歓迎です", "也可以写信到 contact@mtgcorner.com",
        ],
        ["rareza_1"] =
        [
            "Bulk", "Bulk", "Bulk", "Bulk",
            "Bulk", "Bulk", "バルク", "散卡",
        ],
        ["rareza_2"] =
        [
            "Common", "Común", "Häufig", "Commune",
            "Comum", "Comune", "コモン", "普通",
        ],
        ["rareza_3"] =
        [
            "Uncommon", "Infrecuente", "Nicht so häufig", "Peu commune",
            "Incomum", "Non comune", "アンコモン", "非普通",
        ],
        ["rareza_4"] =
        [
            "Rare", "Rara", "Selten", "Rare",
            "Rara", "Rara", "レア", "稀有",
        ],
        ["rareza_5"] =
        [
            "Mythic", "Mítica", "Mythisch", "Mythique",
            "Mítica", "Mitica", "神話レア", "秘稀",
        ],
        ["opinion_respuesta_1"] =
        [
            "Ouch. Straight to the bulk box... Tell me what's wrong and I'll fix it.", "Auch. Directo a la caja de bulk... Cuéntame qué falla y lo arreglo.", "Autsch. Direkt in die Bulk-Kiste... Sag mir, was nicht passt, und ich repariere es.", "Aïe. Direct dans la boîte de bulk... Dis-moi ce qui ne va pas et je le corrige.",
            "Ai. Direto para a caixa de bulk... Diz-me o que falha e eu arranjo.", "Ahia. Dritto nella scatola del bulk... Dimmi cosa non va e lo sistemo.", "うっ。バルク箱行きか…。何がダメか教えてくれれば直します。", "哎呀，直接进散卡箱了……告诉我哪里不好，我来改。",
        ],
        ["opinion_respuesta_2"] =
        [
            "Common, huh? Fair enough. What would make it rarer?", "Común, ¿eh? Me vale. ¿Qué le falta para subir de rareza?", "Häufig, was? Fair. Was fehlt, damit es seltener wird?", "Commune, hein ? D'accord. Qu'est-ce qui la rendrait plus rare ?",
            "Comum, hein? Justo. O que lhe falta para subir de raridade?", "Comune, eh? Ci sta. Cosa manca per salire di rarità?", "コモンか。了解。レアリティを上げるには何が足りない？", "普通，是吧？可以。还差什么才能更稀有？",
        ],
        ["opinion_respuesta_3"] =
        [
            "Uncommon: playable, but not a first pick yet. What's missing?", "Infrecuente: jugable, pero aún no es primera elección. ¿Qué le falta?", "Nicht so häufig: spielbar, aber noch kein First Pick. Was fehlt?", "Peu commune : jouable, mais pas encore un premier choix. Qu'est-ce qui manque ?",
            "Incomum: jogável, mas ainda não é primeira escolha. O que lhe falta?", "Non comune: giocabile, ma non ancora una prima scelta. Cosa manca?", "アンコモン：使えるけど、まだ1手目では取らない。何が足りない？", "非普通：能用，但还不是首选。还缺什么？",
        ],
        ["opinion_respuesta_4"] =
        [
            "Rare! Into the binder it goes. Thanks a lot!", "¡Rara! Va a la carpeta. ¡Muchas gracias!", "Selten! Ab in den Ordner. Vielen Dank!", "Rare ! Direct dans le classeur. Merci beaucoup !",
            "Rara! Vai para o dossier. Muito obrigado!", "Rara! Finisce nel raccoglitore. Grazie mille!", "レア！バインダー入りだ。ありがとう！", "稀有！收进卡册。非常感谢！",
        ],
        ["opinion_respuesta_5"] =
        [
            "Mythic! Straight into the binder of the good ones. You made my day!", "¡Mítica! Directa a la carpeta de las buenas. ¡Me has alegrado el día!", "Mythisch! Direkt in den Ordner der Guten. Du hast meinen Tag gerettet!", "Mythique ! Direct dans le classeur des meilleures. Tu as illuminé ma journée !",
            "Mítica! Direto para o dossier das boas. Fizeste-me o dia!", "Mitica! Dritta nel raccoglitore delle migliori. Mi hai fatto la giornata!", "神話レア！最高のバインダー行きだ。最高の一日になったよ！", "秘稀！直接收进最好的卡册。你让我开心了一整天！",
        ],
        ["opinion_escribir"] =
        [
            "Write something (optional)", "Escribir algo (opcional)", "Etwas schreiben (optional)", "Écrire quelque chose (facultatif)",
            "Escrever algo (opcional)", "Scrivi qualcosa (facoltativo)", "ひとこと書く（任意）", "写点什么（可选）",
        ],
        ["opinion_editor_titulo"] =
        [
            "MTG Corner · Your opinion", "MTG Corner · Tu opinión", "MTG Corner · Deine Meinung", "MTG Corner · Ton avis",
            "MTG Corner · A tua opinião", "MTG Corner · La tua opinione", "MTG Corner・ご意見", "MTG Corner・你的意见",
        ],
        ["opinion_editor_explicacion"] =
        [
            "Tell us whatever you like: what works, what doesn't, what you'd add. We read every message. You can also write to contact@mtgcorner.com.", "Cuéntanos lo que quieras: qué funciona, qué no, qué añadirías. Leemos todos los mensajes. También puedes escribirnos a contact@mtgcorner.com.", "Erzähl uns, was du willst: was funktioniert, was nicht, was du ergänzen würdest. Wir lesen jede Nachricht. Du kannst uns auch an contact@mtgcorner.com schreiben.", "Dis-nous ce que tu veux : ce qui marche, ce qui ne marche pas, ce que tu ajouterais. Nous lisons chaque message. Tu peux aussi écrire à contact@mtgcorner.com.",
            "Conta-nos o que quiseres: o que funciona, o que não, o que acrescentarias. Lemos todas as mensagens. Também podes escrever para contact@mtgcorner.com.", "Raccontaci quello che vuoi: cosa funziona, cosa no, cosa aggiungeresti. Leggiamo ogni messaggio. Puoi anche scrivere a contact@mtgcorner.com.", "何でも教えてください：良いところ、ダメなところ、追加してほしいこと。メッセージはすべて読んでいます。contact@mtgcorner.com へのメールも歓迎です。", "想说什么都可以：哪些好用、哪些不好、你想加什么。每条消息我们都会读。也可以写信到 contact@mtgcorner.com。",
        ],
        ["opinion_enviar"] =
        [
            "Send", "Enviar", "Senden", "Envoyer",
            "Enviar", "Invia", "送信", "发送",
        ],
        ["opinion_gracias"] =
        [
            "Thank you! We read every message, and yours helps decide what comes next.", "¡Gracias! Leemos todos los mensajes, y el tuyo ayuda a decidir lo que viene.", "Danke! Wir lesen jede Nachricht, und deine hilft zu entscheiden, was als Nächstes kommt.", "Merci ! Nous lisons chaque message, et le tien aide à décider de la suite.",
            "Obrigado! Lemos todas as mensagens, e a tua ajuda a decidir o que vem a seguir.", "Grazie! Leggiamo ogni messaggio, e il tuo aiuta a decidere cosa arriverà.", "ありがとう！メッセージはすべて読んでいて、あなたの声が次の改善を決めます。", "谢谢！每条消息我们都会读，你的意见会帮我们决定接下来做什么。",
        ],
        ["opinion_fallo"] =
        [
            "Couldn't send your opinion right now. Try again in a moment, or write to contact@mtgcorner.com.", "No se pudo enviar tu opinión ahora. Prueba dentro de un momento o escríbenos a contact@mtgcorner.com.", "Deine Meinung konnte gerade nicht gesendet werden. Versuch es gleich noch einmal oder schreib an contact@mtgcorner.com.", "Impossible d'envoyer ton avis pour l'instant. Réessaie dans un moment ou écris à contact@mtgcorner.com.",
            "Não foi possível enviar a tua opinião agora. Tenta daqui a pouco ou escreve para contact@mtgcorner.com.", "Non è stato possibile inviare la tua opinione ora. Riprova tra poco o scrivi a contact@mtgcorner.com.", "今はご意見を送信できませんでした。少ししてからもう一度お試しいただくか、contact@mtgcorner.com までご連絡ください。", "现在无法发送你的意见。请稍后再试，或写信到 contact@mtgcorner.com。",
        ],
        ["instr_titulo"] =
        [
            "MTG Corner · Coach instructions", "MTG Corner · Instrucciones del entrenador", "MTG Corner · Anweisungen für den Coach", "MTG Corner · Consignes pour le coach",
            "MTG Corner · Instruções para o treinador", "MTG Corner · Istruzioni per l'allenatore", "MTG Corner・コーチへの指示", "MTG Corner・给教练的指示",
        ],
        ["instr_explicacion"] =
        [
            "Write how you want your coach to help you, up to {0} characters. For example: \"I'm new to Limited, explain the keywords\" or \"keep it very short\". It changes the tone and what it looks at, never the rules it follows.", "Escribe cómo quieres que te ayude tu entrenador, hasta {0} caracteres. Por ejemplo: \"soy nuevo en Limitado, explícame las habilidades\" o \"sé muy breve\". Cambia el tono y en qué se fija, nunca las reglas que sigue.", "Schreib, wie dein Coach dir helfen soll, bis zu {0} Zeichen. Zum Beispiel: \"Ich bin neu in Limited, erklär mir die Schlüsselwörter\" oder \"fass dich ganz kurz\". Das ändert den Ton und worauf er achtet, nie die Regeln, denen er folgt.", "Écris comment tu veux que ton coach t'aide, jusqu'à {0} caractères. Par exemple : \"je débute en Limité, explique-moi les capacités\" ou \"sois très bref\". Ça change le ton et ce qu'il regarde, jamais les règles qu'il suit.",
            "Escreve como queres que o teu treinador te ajude, até {0} caracteres. Por exemplo: \"sou novo em Limitado, explica-me as habilidades\" ou \"sê muito breve\". Muda o tom e aquilo em que se foca, nunca as regras que segue.", "Scrivi come vuoi che ti aiuti il tuo allenatore, fino a {0} caratteri. Per esempio: \"sono nuovo al Limited, spiegami le abilità\" o \"sii molto breve\". Cambia il tono e ciò su cui si concentra, mai le regole che segue.", "コーチにどう手伝ってほしいかを{0}文字まで書いてください。例：「リミテッド初心者なのでキーワード能力を説明して」「とても短く」。口調と注目点が変わりますが、従うルールは変わりません。", "写下你希望教练怎么帮你，最多 {0} 个字符。例如：“我是限制赛新手，给我解释关键字异能”或“说得非常简短”。它会改变语气和关注点，但不会改变它遵守的规则。",
        ],
        ["instr_guardar"] =
        [
            "Save", "Guardar", "Speichern", "Enregistrer",
            "Guardar", "Salva", "保存", "保存",
        ],
        ["instr_cancelar"] =
        [
            "Cancel", "Cancelar", "Abbrechen", "Annuler",
            "Cancelar", "Annulla", "キャンセル", "取消",
        ],
        ["instr_guardadas"] =
        [
            "Got it. I'll help you that way from my next piece of advice.", "Entendido. Desde el próximo consejo te ayudo así.", "Verstanden. Ab meinem nächsten Tipp helfe ich dir so.", "Compris. Dès mon prochain conseil, je t'aide comme ça.",
            "Entendido. A partir do próximo conselho ajudo-te assim.", "Capito. Dal prossimo consiglio ti aiuto così.", "了解。次のアドバイスからそのように手伝います。", "明白了。从下一条建议开始我就这样帮你。",
        ],
        ["instr_borradas"] =
        [
            "Instructions deleted. I'm back to my usual style.", "Instrucciones borradas. Vuelvo a mi estilo de siempre.", "Anweisungen gelöscht. Ich kehre zu meinem üblichen Stil zurück.", "Consignes supprimées. Je reviens à mon style habituel.",
            "Instruções apagadas. Volto ao meu estilo de sempre.", "Istruzioni cancellate. Torno al mio stile di sempre.", "指示を削除しました。いつものスタイルに戻ります。", "已删除指示。我恢复平时的风格。",
        ],
        ["instr_fallo"] =
        [
            "Couldn't reach MTG Corner to read or save your instructions. Try again in a moment.", "No se pudo hablar con MTG Corner para leer o guardar tus instrucciones. Prueba otra vez dentro de un momento.", "MTG Corner war nicht erreichbar, um deine Anweisungen zu lesen oder zu speichern. Versuch es gleich noch einmal.", "Impossible de joindre MTG Corner pour lire ou enregistrer tes consignes. Réessaie dans un moment.",
            "Não foi possível falar com o MTG Corner para ler ou guardar as tuas instruções. Tenta outra vez daqui a pouco.", "Non è stato possibile contattare MTG Corner per leggere o salvare le tue istruzioni. Riprova tra poco.", "指示の読み込みまたは保存のために MTG Corner に接続できませんでした。少ししてからもう一度お試しください。", "无法连接 MTG Corner 来读取或保存你的指示。请稍后再试。",
        ],
        ["consejo_titulo"] =
        [
            "Advice · turn {0} (experimental)", "Consejo · turno {0} (experimental)", "Tipp · Zug {0} (experimentell)", "Conseil · tour {0} (expérimental)",
            "Conselho · turno {0} (experimental)", "Consiglio · turno {0} (sperimentale)", "アドバイス・{0}ターン目（実験的）", "建议・第 {0} 回合（实验性）",
        ],
        ["consejo_jugables"] =
        [
            "You can cast: {0} (mana: {1}).", "Puedes jugar: {0} (maná: {1}).", "Du kannst spielen: {0} (Mana: {1}).", "Tu peux jouer : {0} (mana : {1}).",
            "Podes jogar: {0} (mana: {1}).", "Puoi giocare: {0} (mana: {1}).", "プレイ可能：{0}（マナ：{1}）。", "可施放：{0}（法术力：{1}）。",
        ],
        // La fila «Programa» del menú: arranque, versión y salir en botones (1.22.2).
        ["col_programa"] =
        [
            "Program", "Programa", "Programm", "Programme",
            "Programa", "Programma", "プログラム", "程序",
        ],
        ["ayuda_programa"] =
        [
            "Start with Windows, the program version, tell us what you think, and quit, in its four buttons.", "El arranque con Windows, la versión del programa, darnos tu opinión y salir, en sus cuatro botones.", "Mit Windows starten, die Programmversion, deine Meinung und Beenden, in den vier Schaltflächen.", "Démarrer avec Windows, la version du programme, donner ton avis et quitter, dans ses quatre boutons.",
            "Arrancar com o Windows, a versão do programa, dar a tua opinião e sair, nos seus quatro botões.", "Avvio con Windows, la versione del programma, la tua opinione ed esci, nei suoi quattro pulsanti.", "Windows起動時の自動開始、プログラムのバージョン、ご意見、終了。4つのボタンにあります。", "随 Windows 启动、程序版本、提意见和退出，都在这四个按钮里。",
        ],
        // La fila de la carta del rival en la columna, y lo que dice al pasar por cada botón (1.22.2).
        ["col_carta_rival"] =
        [
            "{0} (opponent)", "{0} (rival)", "{0} (Gegner)", "{0} (adversaire)",
            "{0} (adversário)", "{0} (avversario)", "{0}（相手）", "{0}（对手）",
        ],
        ["col_boton_similares"] =
        [
            "Similar cards", "Cartas parecidas", "Ähnliche Karten", "Cartes similaires",
            "Cartas semelhantes", "Carte simili", "似たカード", "相似卡牌",
        ],
        ["col_boton_combos"] =
        [
            "Combos", "Combos", "Kombos", "Combos",
            "Combos", "Combo", "コンボ", "组合技",
        ],
        ["col_boton_sinergias"] =
        [
            "Synergies", "Sinergias", "Synergien", "Synergies",
            "Sinergias", "Sinergie", "シナジー", "协同效应",
        ],
        // La fila de la columna que vuelve a sacar el último consejo (1.22.2). {0}: el turno.
        ["col_ultimo_consejo"] =
        [
            "Last advice (turn {0})", "Último consejo (turno {0})", "Letzter Tipp (Zug {0})", "Dernier conseil (tour {0})",
            "Último conselho (turno {0})", "Ultimo consiglio (turno {0})", "最後のアドバイス（ターン{0}）", "上一条建议（第{0}回合）",
        ],
        // La fila de la columna con el mazo del rival, y el título de su bocadillo (1.22.1).
        ["col_mazo_rival"] =
        [
            "Opponent: {0}", "Rival: {0}", "Gegner: {0}", "Adversaire : {0}",
            "Adversário: {0}", "Avversario: {0}", "相手：{0}", "对手：{0}",
        ],
        ["mazo_rival_titulo"] =
        [
            "The opponent's deck", "El mazo del rival", "Das Deck des Gegners", "Le deck de l'adversaire",
            "O deck do adversário", "Il mazzo dell'avversario", "相手のデッキ", "对手的套牌",
        ],
        // El título del bocadillo de las cuentas, debajo del consejo (1.22.1).
        ["consejo_cuentas"] =
        [
            "The numbers", "Las cuentas", "Die Zahlen", "Les calculs",
            "As contas", "I conti", "数字の確認", "算一算",
        ],
        // Lo calculado, debajo del consejo (1.22.0): {0} y {1} son números, o el nombre del mazo.
        ["cons_letal_mesa"] =
        [
            "Lethal: {0} damage with no blockers, the opponent is at {1}.", "Letal: {0} de daño sin bloqueadores, el rival está a {1}.", "Tödlich: {0} Schaden ohne Blocker, der Gegner hat {1} Leben.", "Létal : {0} dégâts sans bloqueurs, l'adversaire est à {1}.",
            "Letal: {0} de dano sem bloqueadores, o adversário está a {1}.", "Letale: {0} danni senza bloccanti, l'avversario è a {1}.", "リーサル：ブロッカーなしで{0}点、相手のライフは{1}。", "斩杀：无阻挡者，可造成{0}点伤害，对手剩{1}点生命。",
        ],
        ["cons_letal_aire"] =
        [
            "Lethal in the air: {0} flying damage, the opponent is at {1}.", "Letal por el aire: {0} de daño volando, el rival está a {1}.", "Tödlich in der Luft: {0} Flugschaden, der Gegner hat {1} Leben.", "Létal par les airs : {0} dégâts en vol, l'adversaire est à {1}.",
            "Letal pelo ar: {0} de dano a voar, o adversário está a {1}.", "Letale in volo: {0} danni volanti, l'avversario è a {1}.", "空からリーサル：飛行で{0}点、相手のライフは{1}。", "空中斩杀：飞行生物可造成{0}点伤害，对手剩{1}点生命。",
        ],
        ["cons_peligro"] =
        [
            "Careful: their creatures add up to {0} power and you are at {1}. Keep blockers back.", "Cuidado: sus criaturas suman {0} de fuerza y estás a {1}. Guarda bloqueadores.", "Vorsicht: Die gegnerischen Kreaturen haben zusammen {0} Stärke und du hast {1} Leben. Halte Blocker zurück.", "Attention : ses créatures totalisent {0} de force et tu es à {1}. Garde des bloqueurs.",
            "Cuidado: as criaturas dele somam {0} de força e estás a {1}. Guarda bloqueadores.", "Attenzione: le sue creature sommano {0} di forza e sei a {1}. Tieni dei bloccanti.", "注意：相手のクリーチャーのパワー合計は{0}、あなたのライフは{1}。ブロッカーを残そう。", "小心：对手生物总力量为{0}，你剩{1}点生命。留好阻挡者。",
        ],
        ["cons_peligro_ahora"] =
        [
            "Danger: they can attack for {0} and you are at {1}.", "Peligro: puede atacarte por {0} y estás a {1}.", "Gefahr: Der Gegner kann mit {0} angreifen und du hast {1} Leben.", "Danger : il peut attaquer pour {0} et tu es à {1}.",
            "Perigo: pode atacar-te com {0} e estás a {1}.", "Pericolo: può attaccarti per {0} e sei a {1}.", "危険：相手は{0}点で攻撃でき、あなたのライフは{1}。", "危险：对手可攻击{0}点，你剩{1}点生命。",
        ],
        ["cons_rival_lista"] =
        [
            "The opponent looks like {0}.", "El rival parece {0}.", "Der Gegner spielt wohl {0}.", "L'adversaire semble jouer {0}.",
            "O adversário parece {0}.", "L'avversario sembra {0}.", "相手は{0}のようです。", "对手看起来是{0}。",
        ],
        ["cons_rival_colores"] =
        [
            "By its colours, the opponent may be {0}.", "Por sus colores, el rival puede ser {0}.", "Nach den Farben könnte der Gegner {0} spielen.", "D'après ses couleurs, l'adversaire joue peut-être {0}.",
            "Pelas cores, o adversário pode ser {0}.", "Dai colori, l'avversario potrebbe essere {0}.", "色から見て、相手は{0}かもしれません。", "从颜色看，对手可能是{0}。",
        ],
        ["consejo_activado"] =
        [
            "Advice each turn is on (experimental). At the start of your main phase you'll see a suggestion; it never plays for you and stays off in competitive events.", "Consejo por turno encendido (experimental). Al empezar tu fase principal verás una sugerencia; nunca juega por ti y en eventos competitivos no sale.", "Tipp pro Zug ist an (experimentell). Zu Beginn deiner Hauptphase siehst du einen Vorschlag; er spielt nie für dich und bleibt in kompetitiven Events aus.", "Conseil à chaque tour activé (expérimental). Au début de ta phase principale tu verras une suggestion ; il ne joue jamais à ta place et reste désactivé en compétition.",
            "Conselho por turno ligado (experimental). No início da tua fase principal verás uma sugestão; nunca joga por ti e não aparece em eventos competitivos.", "Consiglio a ogni turno attivo (sperimentale). All'inizio della tua fase principale vedrai un suggerimento; non gioca mai al posto tuo e negli eventi competitivi non compare.", "毎ターンのアドバイスをオンにしました（実験的）。メインフェイズ開始時に提案が表示されます。代わりにプレイすることはなく、競技イベントでは表示されません。", "已开启每回合建议（实验性）。主阶段开始时会显示建议；它绝不会替你出牌，竞技赛事中不显示。",
        ],
        ["consejo_desactivado"] =
        [
            "Advice each turn is off.", "Consejo por turno apagado.", "Tipp pro Zug ist aus.", "Conseil à chaque tour désactivé.",
            "Conselho por turno desligado.", "Consiglio a ogni turno disattivato.", "毎ターンのアドバイスをオフにしました。", "已关闭每回合建议。",
        ],
        ["col_biblioteca"] =
        [
            "Library · {0} · land {1}", "Biblioteca · {0} · tierra {1}", "Bibliothek · {0} · Land {1}", "Bibliothèque · {0} · terrain {1}",
            "Grimório · {0} · terreno {1}", "Grimorio · {0} · terra {1}", "ライブラリー・{0}・土地 {1}", "牌库・{0}・地 {1}",
        ],
        // El draft en la columna (Draft.cs): la cabecera del sobre y una carta sin datos.
        ["col_draft"] =
        [
            "Pack {0} · pick {1}", "Sobre {0} · elección {1}", "Booster {0} · Pick {1}", "Booster {0} · choix {1}",
            "Pacote {0} · escolha {1}", "Busta {0} · scelta {1}", "パック{0}・ピック{1}", "第{0}包・第{1}抽",
        ],
        ["draft_sin_datos"] =
        [
            "No 17lands data", "Sin datos de 17lands", "Keine 17lands-Daten", "Pas de données 17lands",
            "Sem dados do 17lands", "Nessun dato 17lands", "17landsのデータなし", "无 17lands 数据",
        ],
        // El entrenador en el draft (Draft.cs): su fila en la columna y el principio del aviso.
        ["draft_entrenador"] =
        [
            "Coach: take {0}", "Entrenador: coge {0}", "Trainer: nimm {0}", "Coach : prends {0}",
            "Treinador: escolhe {0}", "Allenatore: prendi {0}", "コーチ：{0}を取ろう", "教练：拿 {0}",
        ],
        ["draft_coge"] =
        [
            "Take {0}", "Coge {0}", "Nimm {0}", "Prends {0}",
            "Escolhe {0}", "Prendi {0}", "{0}を取ろう", "拿 {0}",
        ],
        // El mazo sugerido al acabar el draft (Draft.MostrarMazo).
        // 1.26.2: dice que es el mazo de 40 con TUS cartas y qué tierras añadir (el
        // usuario, 2026-10-25: «¿qué significa? porque las cartas ya las he elegido»).
        ["draft_mazo_titulo"] =
        [
            "Your 40-card deck · {0} · add {1}", "Tu mazo de 40 · {0} · añade {1}", "Dein 40-Karten-Deck · {0} · dazu {1}", "Ton deck de 40 · {0} · ajoute {1}",
            "O teu baralho de 40 · {0} · junta {1}", "Il tuo mazzo da 40 · {0} · aggiungi {1}", "40枚のデッキ・{0}・{1}を追加", "你的40张套牌・{0}・加入{1}",
        ],
        // Lo elegido que no entra: lo primero de la ventana, que es lo que se hace en Arena.
        ["draft_mazo_fuera"] =
        [
            "To the sideboard ({0})", "Al banquillo ({0})", "Ins Sideboard ({0})", "En réserve ({0})",
            "Para o sideboard ({0})", "In sideboard ({0})", "サイドボードへ（{0}）", "放到备牌（{0}）",
        ],
        // La fila del sobre en la columna: la chincheta (Columna.DraftPlegada).
        ["draft_plegar"] =
        [
            "Click to let the column fold during the draft (it opens when you hover it)",
            "Pulsa para que la columna se pliegue durante el draft (se abre al pasar el ratón)",
            "Klicken, damit sich die Leiste im Draft einklappt (sie öffnet sich beim Darüberfahren)",
            "Clique pour que la colonne se replie pendant le draft (elle s'ouvre au survol)",
            "Clica para a coluna se recolher durante o draft (abre ao passar o rato)",
            "Clicca perché la colonna si chiuda durante il draft (si apre passandoci sopra)",
            "クリックするとドラフト中にカラムが折りたたまれます（マウスを乗せると開きます）",
            "点击后选秀时侧栏会收起（鼠标移上去时打开）",
        ],
        ["draft_fijar"] =
        [
            "Click to keep the column open during the draft", "Pulsa para dejar la columna abierta durante el draft",
            "Klicken, um die Leiste im Draft offen zu lassen", "Clique pour garder la colonne ouverte pendant le draft",
            "Clica para manter a coluna aberta durante o draft", "Clicca per tenere la colonna aperta durante il draft",
            "クリックするとドラフト中はカラムを開いたままにします", "点击后选秀时侧栏保持打开",
        ],
        ["draft_mazo_fila"] =
        [
            "Suggested deck ({0})", "Mazo sugerido ({0})", "Deckvorschlag ({0})", "Deck suggéré ({0})",
            "Baralho sugerido ({0})", "Mazzo suggerito ({0})", "おすすめデッキ（{0}）", "推荐套牌（{0}）",
        ],
        ["draft_mazo_criaturas"] =
        [
            "Creatures ({0})", "Criaturas ({0})", "Kreaturen ({0})", "Créatures ({0})",
            "Criaturas ({0})", "Creature ({0})", "クリーチャー（{0}）", "生物（{0}）",
        ],
        ["draft_mazo_hechizos"] =
        [
            "Other spells ({0})", "Otros hechizos ({0})", "Andere Zauber ({0})", "Autres sorts ({0})",
            "Outras mágicas ({0})", "Altre magie ({0})", "その他の呪文（{0}）", "其他咒语（{0}）",
        ],
        ["draft_mazo_plan"] =
        [
            "How to play this deck", "Cómo se juega este mazo", "So spielst du dieses Deck", "Comment jouer ce deck",
            "Como jogar este baralho", "Come giocare questo mazzo", "このデッキの戦い方", "这副套牌怎么打",
        ],
        ["tierra_w"] = ["Plains", "Llanura", "Ebene", "Plaine", "Planície", "Pianura", "平地", "平原"],
        ["tierra_u"] = ["Island", "Isla", "Insel", "Île", "Ilha", "Isola", "島", "海岛"],
        ["tierra_b"] = ["Swamp", "Pantano", "Sumpf", "Marais", "Pântano", "Palude", "沼", "沼泽"],
        ["tierra_r"] = ["Mountain", "Montaña", "Gebirge", "Montagne", "Montanha", "Montagna", "山", "山脉"],
        ["tierra_g"] = ["Forest", "Bosque", "Wald", "Forêt", "Floresta", "Foresta", "森", "树林"],
        // En plural, para «añade 9 Llanuras · 8 Bosques» (el título salía «9 Llanura · 8 Bosque», 2026-10-25).
        ["tierras_w"] = ["Plains", "Llanuras", "Ebenen", "Plaines", "Planícies", "Pianure", "平地", "平原"],
        ["tierras_u"] = ["Islands", "Islas", "Inseln", "Îles", "Ilhas", "Isole", "島", "海岛"],
        ["tierras_b"] = ["Swamps", "Pantanos", "Sümpfe", "Marais", "Pântanos", "Paludi", "沼", "沼泽"],
        ["tierras_r"] = ["Mountains", "Montañas", "Gebirge", "Montagnes", "Montanhas", "Montagne", "山", "山脉"],
        ["tierras_g"] = ["Forests", "Bosques", "Wälder", "Forêts", "Florestas", "Foreste", "森", "树林"],
        ["col_mano"] =
        [
            "Hand: {0}", "Mano: {0}", "Hand: {0}", "Main : {0}",
            "Mão: {0}", "Mano: {0}", "手札：{0}", "起手：{0}",
        ],
        ["consejo_titulo_rival"] =
        [
            "Advice · opponent's turn {0} (experimental)", "Consejo · turno {0} del rival (experimental)", "Tipp · Zug {0} des Gegners (experimentell)", "Conseil · tour {0} de l'adversaire (expérimental)",
            "Conselho · turno {0} do adversário (experimental)", "Consiglio · turno {0} dell'avversario (sperimentale)", "アドバイス・相手の{0}ターン目（実験的）", "建议・对手的第 {0} 回合（实验性）",
        ],
        ["aviso_dice"] =
        [
            "{0} says", "{0} dice", "{0} sagt", "{0} dit",
            "{0} diz", "{0} dice", "{0}のひとこと", "{0}说",
        ],
        ["mul_fondo_cuales"] =
        [
            "Put on the bottom: {0}.", "Pon al fondo: {0}.", "Unter die Bibliothek: {0}.", "Mets en dessous : {0}.",
            "Põe no fundo: {0}.", "Metti in fondo: {0}.", "ボトムに：{0}。", "置底：{0}。",
        ],
    };
}
