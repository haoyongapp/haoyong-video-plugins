namespace WebVideo;

/// <summary>The messages the player shows, in its language: it passes HAOYONG_LANGUAGE (en, de, es,
/// fr, ja, ko, pt, ru, zh-Hans, zh-Hant; windows/docs/plugins.md). English when it's missing or
/// another one.</summary>
internal static class Text
{
    private static readonly string Language = Environment.GetEnvironmentVariable("HAOYONG_LANGUAGE") ?? "en";

    public static string T(string english) =>
        Table.TryGetValue(english, out var byLanguage) && byLanguage.TryGetValue(Language, out var text) ? text : english;

    private static readonly Dictionary<string, Dictionary<string, string>> Table = new()
    {
        ["This page's video is protected (DRM), so it can't be played outside the site."] = new()
        {
            ["de"] = "Das Video dieser Seite ist geschützt (DRM) und kann außerhalb der Website nicht abgespielt werden.",
            ["es"] = "El vídeo de esta página está protegido (DRM), así que no se puede reproducir fuera del sitio.",
            ["fr"] = "La vidéo de cette page est protégée (DRM) : elle ne peut pas être lue en dehors du site.",
            ["ja"] = "このページの動画は保護されている（DRM）ため、サイトの外では再生できません。",
            ["ko"] = "이 페이지의 동영상은 보호되어 있어(DRM) 사이트 밖에서는 재생할 수 없습니다.",
            ["pt"] = "O vídeo desta página é protegido (DRM), por isso não pode ser reproduzido fora do site.",
            ["ru"] = "Видео на этой странице защищено (DRM), поэтому его нельзя воспроизвести вне сайта.",
            ["zh-Hans"] = "此网页的视频受保护（DRM），无法在网站之外播放。",
            ["zh-Hant"] = "此網頁的影片受保護（DRM），無法在網站以外播放。",
        },
        ["No video was found on this page. It may need signing in, or start only after something on the page is clicked."] = new()
        {
            ["de"] = "Auf dieser Seite wurde kein Video gefunden. Vielleicht ist eine Anmeldung nötig, oder es startet erst nach einem Klick auf der Seite.",
            ["es"] = "No se encontró ningún vídeo en esta página. Puede que haga falta iniciar sesión o que solo empiece después de hacer clic en algo de la página.",
            ["fr"] = "Aucune vidéo trouvée sur cette page. Il faut peut-être se connecter, ou elle ne démarre qu'après un clic sur la page.",
            ["ja"] = "このページに動画が見つかりませんでした。サインインが必要か、ページ上で何かをクリックしないと始まらない可能性があります。",
            ["ko"] = "이 페이지에서 동영상을 찾지 못했습니다. 로그인이 필요하거나, 페이지에서 무언가를 클릭해야 시작될 수 있습니다.",
            ["pt"] = "Nenhum vídeo foi encontrado nesta página. Talvez seja preciso iniciar sessão, ou ele só comece depois de clicar em algo na página.",
            ["ru"] = "На этой странице не найдено видео. Возможно, нужно войти в аккаунт или видео запускается только после щелчка на странице.",
            ["zh-Hans"] = "此网页上没有找到视频。可能需要登录，或者要先在网页上点击某处才会开始播放。",
            ["zh-Hant"] = "此網頁上找不到影片。可能需要登入，或要先在網頁上點選某處才會開始播放。",
        },
        ["Microsoft Edge wasn't found. It is needed to look into web pages (it comes with Windows)."] = new()
        {
            ["de"] = "Microsoft Edge wurde nicht gefunden. Es wird gebraucht, um Webseiten zu untersuchen (es ist Teil von Windows).",
            ["es"] = "No se encontró Microsoft Edge. Hace falta para examinar páginas web (viene con Windows).",
            ["fr"] = "Microsoft Edge est introuvable. Il est nécessaire pour examiner les pages web (il est fourni avec Windows).",
            ["ja"] = "Microsoft Edge が見つかりません。Web ページを調べるのに必要です（Windows に付属しています）。",
            ["ko"] = "Microsoft Edge를 찾을 수 없습니다. 웹 페이지를 살펴보는 데 필요합니다(Windows에 포함되어 있습니다).",
            ["pt"] = "O Microsoft Edge não foi encontrado. Ele é necessário para examinar páginas web (vem com o Windows).",
            ["ru"] = "Microsoft Edge не найден. Он нужен, чтобы просматривать веб-страницы (входит в состав Windows).",
            ["zh-Hans"] = "找不到 Microsoft Edge。查看网页需要它（Windows 自带）。",
            ["zh-Hant"] = "找不到 Microsoft Edge。檢視網頁需要它（Windows 內建）。",
        },
        ["Microsoft Edge didn't start."] = new()
        {
            ["de"] = "Microsoft Edge ist nicht gestartet.",
            ["es"] = "Microsoft Edge no se inició.",
            ["fr"] = "Microsoft Edge n'a pas démarré.",
            ["ja"] = "Microsoft Edge が起動しませんでした。",
            ["ko"] = "Microsoft Edge가 시작되지 않았습니다.",
            ["pt"] = "O Microsoft Edge não foi iniciado.",
            ["ru"] = "Microsoft Edge не запустился.",
            ["zh-Hans"] = "Microsoft Edge 没有启动。",
            ["zh-Hant"] = "Microsoft Edge 沒有啟動。",
        },
        ["Microsoft Edge didn't open its DevTools connection."] = new()
        {
            ["de"] = "Microsoft Edge hat keine DevTools-Verbindung geöffnet.",
            ["es"] = "Microsoft Edge no abrió su conexión de DevTools.",
            ["fr"] = "Microsoft Edge n'a pas ouvert sa connexion DevTools.",
            ["ja"] = "Microsoft Edge が DevTools の接続を開きませんでした。",
            ["ko"] = "Microsoft Edge가 DevTools 연결을 열지 않았습니다.",
            ["pt"] = "O Microsoft Edge não abriu a conexão do DevTools.",
            ["ru"] = "Microsoft Edge не открыл подключение DevTools.",
            ["zh-Hans"] = "Microsoft Edge 没有打开 DevTools 连接。",
            ["zh-Hant"] = "Microsoft Edge 沒有開啟 DevTools 連線。",
        },
        ["The sign-in window was closed before signing in."] = new()
        {
            ["de"] = "Das Anmeldefenster wurde geschlossen, bevor die Anmeldung abgeschlossen war.",
            ["es"] = "La ventana de inicio de sesión se cerró antes de iniciar sesión.",
            ["fr"] = "La fenêtre de connexion a été fermée avant la connexion.",
            ["ja"] = "サインインする前にサインイン ウィンドウが閉じられました。",
            ["ko"] = "로그인하기 전에 로그인 창이 닫혔습니다.",
            ["pt"] = "A janela de entrada foi fechada antes de entrar.",
            ["ru"] = "Окно входа закрыто до завершения входа.",
            ["zh-Hans"] = "登录窗口在登录完成前被关闭了。",
            ["zh-Hant"] = "登入視窗在登入完成前被關閉了。",
        },
        ["This live room isn't broadcasting now."] = new()
        {
            ["de"] = "Dieser Livestream-Raum sendet gerade nicht.",
            ["es"] = "Esta sala no está emitiendo en directo ahora.",
            ["fr"] = "Ce salon ne diffuse pas en direct en ce moment.",
            ["ja"] = "このライブルームは今は配信していません。",
            ["ko"] = "이 라이브 방은 지금 방송 중이 아닙니다.",
            ["pt"] = "Esta sala não está transmitindo ao vivo agora.",
            ["ru"] = "Эта комната сейчас не ведёт трансляцию.",
            ["zh-Hans"] = "这个直播间现在没有在直播。",
            ["zh-Hant"] = "這個直播間現在沒有在直播。",
        },
        ["The browser stopped answering while looking into the page: "] = new()
        {
            ["de"] = "Der Browser hat beim Untersuchen der Seite nicht mehr geantwortet: ",
            ["es"] = "El navegador dejó de responder mientras examinaba la página: ",
            ["fr"] = "Le navigateur a cessé de répondre pendant l'examen de la page : ",
            ["ja"] = "ページを調べている間にブラウザーが応答しなくなりました: ",
            ["ko"] = "페이지를 살펴보는 동안 브라우저가 응답하지 않았습니다: ",
            ["pt"] = "O navegador parou de responder enquanto examinava a página: ",
            ["ru"] = "Браузер перестал отвечать во время просмотра страницы: ",
            ["zh-Hans"] = "查看网页时浏览器停止了响应：",
            ["zh-Hant"] = "檢視網頁時瀏覽器停止回應：",
        },
    };
}
