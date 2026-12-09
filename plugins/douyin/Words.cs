// The plugin's own messages and list details in the player's language (HAOYONG_LANGUAGE; English
// otherwise). The browser's messages are the Web Video plugin's (WebVideo.Text).
using System.Globalization;

namespace Douyin;

internal static class Words
{
    private static readonly string Language = Environment.GetEnvironmentVariable("HAOYONG_LANGUAGE") ?? "en";

    public static string T(string english) =>
        Table.TryGetValue(english, out var byLanguage) && byLanguage.TryGetValue(Language, out var text) ? text
        : WebVideo.Text.T(english);

    public static string Likes(long n) => string.Format(CultureInfo.InvariantCulture, Language switch
    {
        "zh-Hans" => "{0}赞", "zh-Hant" => "{0}讚", "ja" => "{0} いいね", "ko" => "좋아요 {0}개",
        "de" => "{0} Likes", "es" => "{0} me gusta", "fr" => "{0} j'aime", "pt" => "{0} curtidas", "ru" => "{0} лайков",
        _ => "{0} likes",
    }, Short(n));

    public static string Followers(long n) => string.Format(CultureInfo.InvariantCulture, Language switch
    {
        "zh-Hans" => "{0}粉丝", "zh-Hant" => "{0}粉絲", "ja" => "フォロワー {0}", "ko" => "팔로워 {0}명",
        "de" => "{0} Follower", "es" => "{0} seguidores", "fr" => "{0} abonnés", "pt" => "{0} seguidores", "ru" => "{0} подписчиков",
        _ => "{0} followers",
    }, Short(n));

    public static string Videos(long n) => string.Format(CultureInfo.InvariantCulture, Language switch
    {
        "zh-Hans" => "{0}个作品", "zh-Hant" => "{0}個作品", "ja" => "{0} 本の動画", "ko" => "동영상 {0}개",
        "de" => "{0} Videos", "es" => "{0} vídeos", "fr" => "{0} vidéos", "pt" => "{0} vídeos", "ru" => "{0} видео",
        _ => "{0} videos",
    }, Short(n));

    /// <summary>Douyin gives the number watching as text already shortened its way ("1.2万", "3000+").</summary>
    public static string Watching(string count) => string.Format(CultureInfo.InvariantCulture, Language switch
    {
        "zh-Hans" => "{0}人在看", "zh-Hant" => "{0}人在看", "ja" => "{0} 人が視聴中", "ko" => "{0}명 시청 중",
        "de" => "{0} schauen zu", "es" => "{0} viendo", "fr" => "{0} spectateurs", "pt" => "{0} assistindo", "ru" => "{0} зрителей",
        _ => "{0} watching",
    }, long.TryParse(count, out var n) ? Short(n) : count);

    /// <summary>A count the way people of the language say it: 1.2万 / 3.4億 / 5.6만, else 1.2K / 3.4M.</summary>
    private static string Short(long n)
    {
        static string One(double x) => x.ToString(x < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
        var (ten4, ten8) = Language switch
        {
            "zh-Hans" => ("万", "亿"), "zh-Hant" => ("萬", "億"), "ja" => ("万", "億"), "ko" => ("만", "억"), _ => ((string?)null, (string?)null),
        };
        if (ten4 is not null)
            return n >= 100_000_000 ? One(n / 1e8) + ten8 : n >= 10_000 ? One(n / 1e4) + ten4 : n.ToString(CultureInfo.InvariantCulture);
        return n >= 1_000_000 ? One(n / 1e6) + "M" : n >= 1_000 ? One(n / 1e3) + "K" : n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The search box in a person's list: it looks in their videos.</summary>
    public static string SearchVideosOf(string name) => string.Format(CultureInfo.InvariantCulture, Language switch
    {
        "zh-Hans" => "搜索{0}的作品", "zh-Hant" => "搜尋{0}的作品", "ja" => "{0} の動画を検索", "ko" => "{0}의 동영상 검색",
        "de" => "Videos von {0} durchsuchen", "es" => "Buscar en los vídeos de {0}", "fr" => "Rechercher dans les vidéos de {0}",
        "pt" => "Pesquisar nos vídeos de {0}", "ru" => "Поиск в видео {0}",
        _ => "Search {0}'s videos",
    }, name);

    private static readonly Dictionary<string, Dictionary<string, string>> Table = new()
    {
        ["Sign In…"] = new()
        {
            ["de"] = "Anmelden…", ["es"] = "Iniciar sesión…", ["fr"] = "Se connecter…", ["ja"] = "サインイン…", ["ko"] = "로그인…",
            ["pt"] = "Entrar…", ["ru"] = "Войти…", ["zh-Hans"] = "登录…", ["zh-Hant"] = "登入…",
        },
        ["Sign in to Douyin to search (Settings › Plugins › Sign In…)."] = new()
        {
            ["de"] = "Melde dich bei Douyin an, um zu suchen (Einstellungen › Plug-ins › Anmelden…).",
            ["es"] = "Inicia sesión en Douyin para buscar (Configuración › Complementos › Iniciar sesión…).",
            ["fr"] = "Connectez-vous à Douyin pour rechercher (Paramètres › Plug-ins › Se connecter…).",
            ["ja"] = "検索するには Douyin にサインインしてください（設定 › プラグイン › サインイン…）。",
            ["ko"] = "검색하려면 Douyin에 로그인하세요(설정 › 플러그인 › 로그인…).",
            ["pt"] = "Entre no Douyin para pesquisar (Configurações › Plug-ins › Entrar…).",
            ["ru"] = "Войдите в Douyin, чтобы искать (Параметры › Плагины › Войти…).",
            ["zh-Hans"] = "登录抖音后才能搜索（设置 › 插件 › 登录…）。",
            ["zh-Hant"] = "登入抖音後才能搜尋（設定 › 外掛程式 › 登入…）。",
        },
        ["Uploader's page on Douyin"] = new()
        {
            ["de"] = "Seite des Uploaders auf Douyin",
            ["es"] = "Página del autor en Douyin",
            ["fr"] = "Page de l’auteur sur Douyin",
            ["ja"] = "Douyin の投稿者ページ",
            ["ko"] = "Douyin 업로더 페이지",
            ["pt"] = "Página do autor no Douyin",
            ["ru"] = "Страница автора в Douyin",
            ["zh-Hans"] = "在抖音网页打开作者主页",
            ["zh-Hant"] = "在抖音網頁開啟作者主頁",
        },
        ["Live now"] = new()
        {
            ["de"] = "Jetzt live",
            ["es"] = "En directo",
            ["fr"] = "En direct",
            ["ja"] = "ライブ中",
            ["ko"] = "라이브 중",
            ["pt"] = "Ao vivo",
            ["ru"] = "В эфире",
            ["zh-Hans"] = "直播中",
            ["zh-Hant"] = "直播中",
        },
        ["This person's videos are private or hidden."] = new()
        {
            ["de"] = "Die Videos dieser Person sind privat oder verborgen.",
            ["es"] = "Los vídeos de esta persona son privados u ocultos.",
            ["fr"] = "Les vidéos de cette personne sont privées ou masquées.",
            ["ja"] = "この人の動画は非公開か、表示されていません。",
            ["ko"] = "이 사람의 동영상은 비공개이거나 숨겨져 있습니다.",
            ["pt"] = "Os vídeos desta pessoa são privados ou ocultos.",
            ["ru"] = "Видео этого человека скрыты или доступны не всем.",
            ["zh-Hans"] = "此人的作品未公开或已隐藏。",
            ["zh-Hant"] = "此人的作品未公開或已隱藏。",
        },
        ["Sign in to Douyin to see who you follow (Settings › Plugins › Sign In…)."] = new()
        {
            ["de"] = "Melde dich bei Douyin an, um zu sehen, wem du folgst (Einstellungen › Plug-ins › Anmelden…).",
            ["es"] = "Inicia sesión en Douyin para ver a quién sigues (Configuración › Complementos › Iniciar sesión…).",
            ["fr"] = "Connectez-vous à Douyin pour voir qui vous suivez (Paramètres › Plug-ins › Se connecter…).",
            ["ja"] = "フォロー中の人を見るには Douyin にサインインしてください（設定 › プラグイン › サインイン…）。",
            ["ko"] = "팔로우 중인 사람을 보려면 Douyin에 로그인하세요(설정 › 플러그인 › 로그인…).",
            ["pt"] = "Entre no Douyin para ver quem você segue (Configurações › Plug-ins › Entrar…).",
            ["ru"] = "Войдите в Douyin, чтобы видеть, на кого вы подписаны (Параметры › Плагины › Войти…).",
            ["zh-Hans"] = "登录抖音后才能看到你关注的内容（设置 › 插件 › 登录…）。",
            ["zh-Hant"] = "登入抖音後才能看到你關注的內容（設定 › 外掛程式 › 登入…）。",
        },
        ["Your Douyin sign-in has ended. Sign in again (Settings › Plugins › Sign In…)."] = new()
        {
            ["de"] = "Deine Douyin-Anmeldung ist abgelaufen. Melde dich erneut an (Einstellungen › Plug-ins › Anmelden…).",
            ["es"] = "Tu sesión de Douyin ha terminado. Vuelve a iniciar sesión (Configuración › Complementos › Iniciar sesión…).",
            ["fr"] = "Votre connexion à Douyin a expiré. Reconnectez-vous (Paramètres › Plug-ins › Se connecter…).",
            ["ja"] = "Douyin のサインインが切れました。もう一度サインインしてください（設定 › プラグイン › サインイン…）。",
            ["ko"] = "Douyin 로그인이 만료되었습니다. 다시 로그인하세요(설정 › 플러그인 › 로그인…).",
            ["pt"] = "Sua sessão no Douyin terminou. Entre novamente (Configurações › Plug-ins › Entrar…).",
            ["ru"] = "Срок входа в Douyin истёк. Войдите снова (Параметры › Плагины › Войти…).",
            ["zh-Hans"] = "抖音登录已失效，请重新登录（设置 › 插件 › 登录…）。",
            ["zh-Hant"] = "抖音登入已失效，請重新登入（設定 › 外掛程式 › 登入…）。",
        },
        ["Douyin wants to check that you're not a robot. Sign in again (Settings › Plugins › Sign In…) and complete the check in that window."] = new()
        {
            ["de"] = "Douyin möchte prüfen, dass du kein Roboter bist. Melde dich erneut an (Einstellungen › Plug-ins › Anmelden…) und schließe die Prüfung in diesem Fenster ab.",
            ["es"] = "Douyin quiere comprobar que no eres un robot. Vuelve a iniciar sesión (Configuración › Complementos › Iniciar sesión…) y completa la comprobación en esa ventana.",
            ["fr"] = "Douyin veut vérifier que vous n'êtes pas un robot. Reconnectez-vous (Paramètres › Plug-ins › Se connecter…) et terminez la vérification dans cette fenêtre.",
            ["ja"] = "Douyin がロボットでないことの確認を求めています。もう一度サインインし（設定 › プラグイン › サインイン…）、そのウィンドウで確認を済ませてください。",
            ["ko"] = "Douyin이 로봇이 아닌지 확인하려고 합니다. 다시 로그인하고(설정 › 플러그인 › 로그인…) 그 창에서 확인을 마치세요.",
            ["pt"] = "O Douyin quer verificar que você não é um robô. Entre novamente (Configurações › Plug-ins › Entrar…) e conclua a verificação nessa janela.",
            ["ru"] = "Douyin хочет убедиться, что вы не робот. Войдите снова (Параметры › Плагины › Войти…) и пройдите проверку в том окне.",
            ["zh-Hans"] = "抖音要求验证你不是机器人。请重新登录（设置 › 插件 › 登录…），并在登录窗口里完成验证。",
            ["zh-Hant"] = "抖音要求驗證你不是機器人。請重新登入（設定 › 外掛程式 › 登入…），並在登入視窗裡完成驗證。",
        },
        ["Douyin's check wasn't done: its window was closed."] = new()
        {
            ["de"] = "Die Douyin-Prüfung wurde nicht abgeschlossen: Ihr Fenster wurde geschlossen.",
            ["es"] = "No se completó la comprobación de Douyin: se cerró su ventana.",
            ["fr"] = "La vérification Douyin n'a pas été faite : sa fenêtre a été fermée.",
            ["ja"] = "Douyin の確認が済んでいません。ウィンドウが閉じられました。",
            ["ko"] = "Douyin 확인을 마치지 않았습니다. 창이 닫혔습니다.",
            ["pt"] = "A verificação do Douyin não foi concluída: a janela foi fechada.",
            ["ru"] = "Проверка Douyin не пройдена: её окно закрыли.",
            ["zh-Hans"] = "抖音验证未完成：验证窗口已关闭。",
            ["zh-Hant"] = "抖音驗證未完成：驗證視窗已關閉。",
        },
        ["Douyin's check wasn't done in time. Try again."] = new()
        {
            ["de"] = "Die Douyin-Prüfung wurde nicht rechtzeitig abgeschlossen. Versuche es erneut.",
            ["es"] = "La comprobación de Douyin no se completó a tiempo. Inténtalo de nuevo.",
            ["fr"] = "La vérification Douyin n'a pas été faite à temps. Réessayez.",
            ["ja"] = "Douyin の確認が時間内に済みませんでした。もう一度お試しください。",
            ["ko"] = "Douyin 확인이 시간 안에 끝나지 않았습니다. 다시 시도하세요.",
            ["pt"] = "A verificação do Douyin não foi concluída a tempo. Tente novamente.",
            ["ru"] = "Проверка Douyin не пройдена вовремя. Попробуйте ещё раз.",
            ["zh-Hans"] = "抖音验证未及时完成，请重试。",
            ["zh-Hant"] = "抖音驗證未及時完成，請重試。",
        },
        ["This Douyin post is a photo album, not a video."] = new()
        {
            ["de"] = "Dieser Douyin-Beitrag ist ein Fotoalbum, kein Video.",
            ["es"] = "Esta publicación de Douyin es un álbum de fotos, no un vídeo.",
            ["fr"] = "Cette publication Douyin est un album photo, pas une vidéo.",
            ["ja"] = "この Douyin の投稿は動画ではなく写真アルバムです。",
            ["ko"] = "이 Douyin 게시물은 동영상이 아니라 사진 앨범입니다.",
            ["pt"] = "Esta publicação do Douyin é um álbum de fotos, não um vídeo.",
            ["ru"] = "Эта публикация Douyin — фотоальбом, а не видео.",
            ["zh-Hans"] = "这条抖音是图文，不是视频。",
            ["zh-Hant"] = "這則抖音是圖文，不是影片。",
        },
        ["Douyin didn't send this video. It may have been removed or made private, or need signing in."] = new()
        {
            ["de"] = "Douyin hat dieses Video nicht gesendet. Vielleicht wurde es entfernt oder privat gemacht, oder es ist eine Anmeldung nötig.",
            ["es"] = "Douyin no envió este vídeo. Puede que se haya eliminado o hecho privado, o que haga falta iniciar sesión.",
            ["fr"] = "Douyin n'a pas envoyé cette vidéo. Elle a peut-être été supprimée ou rendue privée, ou il faut se connecter.",
            ["ja"] = "Douyin がこの動画を送ってきませんでした。削除されたか非公開にされたか、サインインが必要な可能性があります。",
            ["ko"] = "Douyin이 이 동영상을 보내지 않았습니다. 삭제되었거나 비공개로 바뀌었거나, 로그인이 필요할 수 있습니다.",
            ["pt"] = "O Douyin não enviou este vídeo. Ele pode ter sido removido ou tornado privado, ou ser preciso entrar.",
            ["ru"] = "Douyin не отдал это видео. Возможно, его удалили или сделали личным, или нужно войти.",
            ["zh-Hans"] = "抖音没有返回这个视频。它可能已被删除或设为私密，或者需要登录。",
            ["zh-Hant"] = "抖音沒有回傳這部影片。它可能已被刪除或設為私密，或者需要登入。",
        },
        ["This Douyin live room isn't broadcasting now."] = new()
        {
            ["de"] = "Dieser Douyin-Livestream-Raum sendet gerade nicht.",
            ["es"] = "Esta sala de Douyin no está emitiendo en directo ahora.",
            ["fr"] = "Ce salon Douyin ne diffuse pas en direct en ce moment.",
            ["ja"] = "この Douyin のライブルームは今は配信していません。",
            ["ko"] = "이 Douyin 라이브 방은 지금 방송 중이 아닙니다.",
            ["pt"] = "Esta sala do Douyin não está transmitindo ao vivo agora.",
            ["ru"] = "Эта комната Douyin сейчас не ведёт трансляцию.",
            ["zh-Hans"] = "这个抖音直播间现在没有在直播。",
            ["zh-Hant"] = "這個抖音直播間現在沒有在直播。",
        },
        ["Douyin didn't send the list. Try again in a moment."] = new()
        {
            ["de"] = "Douyin hat die Liste nicht gesendet. Versuche es gleich noch einmal.",
            ["es"] = "Douyin no envió la lista. Vuelve a intentarlo en un momento.",
            ["fr"] = "Douyin n'a pas envoyé la liste. Réessayez dans un instant.",
            ["ja"] = "Douyin がリストを送ってきませんでした。少ししてからもう一度お試しください。",
            ["ko"] = "Douyin이 목록을 보내지 않았습니다. 잠시 후 다시 시도하세요.",
            ["pt"] = "O Douyin não enviou a lista. Tente novamente daqui a pouco.",
            ["ru"] = "Douyin не отдал список. Попробуйте ещё раз чуть позже.",
            ["zh-Hans"] = "抖音没有返回列表，请稍后再试。",
            ["zh-Hant"] = "抖音沒有回傳列表，請稍後再試。",
        },
        ["This isn't a link to a Douyin video or live room."] = new()
        {
            ["de"] = "Das ist kein Link zu einem Douyin-Video oder Livestream-Raum.",
            ["es"] = "Este no es un enlace a un vídeo o una sala en directo de Douyin.",
            ["fr"] = "Ce n'est pas un lien vers une vidéo ou un salon en direct Douyin.",
            ["ja"] = "これは Douyin の動画やライブルームへのリンクではありません。",
            ["ko"] = "Douyin 동영상이나 라이브 방 링크가 아닙니다.",
            ["pt"] = "Este não é um link para um vídeo ou uma sala ao vivo do Douyin.",
            ["ru"] = "Это не ссылка на видео или трансляцию Douyin.",
            ["zh-Hans"] = "这不是抖音视频或直播间的链接。",
            ["zh-Hant"] = "這不是抖音影片或直播間的連結。",
        },
        ["None of Douyin's servers would send the video."] = new()
        {
            ["de"] = "Keiner der Server von Douyin wollte das Video senden.",
            ["es"] = "Ninguno de los servidores de Douyin quiso enviar el vídeo.",
            ["fr"] = "Aucun des serveurs de Douyin n'a voulu envoyer la vidéo.",
            ["ja"] = "Douyin のどのサーバーも動画を送ってきませんでした。",
            ["ko"] = "Douyin의 어느 서버도 동영상을 보내지 않았습니다.",
            ["pt"] = "Nenhum dos servidores do Douyin quis enviar o vídeo.",
            ["ru"] = "Ни один из серверов Douyin не отдал видео.",
            ["zh-Hans"] = "抖音的服务器都没有返回视频。",
            ["zh-Hant"] = "抖音的伺服器都沒有回傳影片。",
        },
    };
}
