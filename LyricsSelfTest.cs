using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LyricBridge
{
    internal static class LyricsSelfTest
    {
        public static void Run()
        {
            int checks = 0;
            void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL: " + name); checks++; }
            using (var busy = Program.Bind(new[] { 0 }))
            {
                int port = ((System.Net.IPEndPoint)busy.LocalEndpoint).Port;
                using var alternate = Program.Bind(new[] { port, 0 });
                Check(alternate != null && ((System.Net.IPEndPoint)alternate.LocalEndpoint).Port != port,
                    "a busy port must not be mistaken for another LyricBridge");
            }
            Check(LyricLoader.Score("Hello", "Adele", "Hello（你好）", "Adele", 295, 296) >= .84
                && LyricLoader.Score("Hello", "Adele", "Hello（你好）", "Adele", 295, 0) == 0
                && LyricLoader.Score("Hello", "Adele", "Hello（现场版）", "Adele", 295, 295) == 0, "translated title needs corroboration");
            string localDir = Path.Combine(Path.GetTempPath(), "lb-local-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(localDir);
                string vocal = Path.Combine(localDir, "02. Test Song.flac");
                string offVocal = Path.Combine(localDir, "02. Test Song (Off Vocal).flac");
                File.WriteAllText(vocal, "");
                File.WriteAllText(offVocal, "");
                Check(LocalLyrics.PickBest(new[] { vocal, offVocal }, "Test Song", "Artist", "Album") == vocal
                    && LocalLyrics.PickBest(new[] { vocal, offVocal }, "Test Song (Off Vocal)", "Artist", "Album") == offVocal
                    && LocalLyrics.PickBest(new[] { vocal, Path.Combine(localDir, "03. Other.flac") }, "Test Song", "Artist", "Album") == vocal,
                    "local audio handle matches playing title including version markers");
                File.WriteAllText(Path.Combine(localDir, "02. Test Song.lrc"), "[00:01.00]Local line\n[00:05.00]Second line");
                var adjacent = LocalLyrics.AdjacentLrc(vocal);
                Check(adjacent != null && adjacent.Ok && adjacent.Source == "local" && adjacent.Lines.Count == 2
                    && adjacent.Note.StartsWith("本地 LRC · ") && adjacent.Score == 1, "same-folder LRC is read without online search");
            }
            finally { try { Directory.Delete(localDir, true); } catch { } }
            Check(LyricLoader.Score("起风了", "冯沁苑(买辣椒也用券)", "起风了", "买辣椒也用券", 325, 325) >= .84
                && LyricLoader.CreditScore("Adele", "Adele Tribute") == 0, "artist alias and unrelated substring");
            using (var search = JsonDocument.Parse("""{"status_code":0,"result_groups":[{"data":[{"entity":{"track":{"id":7312345678901234567,"name":"Song","artists":[{"name":"Singer"}],"duration":180000}}}]}]}"""))
            using (var detail = JsonDocument.Parse("""{"status_code":0,"track":{"id":7312345678901234567},"lyric":{"content":"[00:01]line"}}"""))
            {
                var candidate = LyricLoader.ParseSodaSearch(search.RootElement).Single();
                Check(candidate.RemoteId == "7312345678901234567" && candidate.Duration == 180 &&
                    LyricLoader.ParseSodaLyrics(detail.RootElement, candidate.RemoteId).Synced, "Soda track IDs keep full precision");
            }
            Check(Watcher.MatchesPlayer("Tencent.QQMusic", "QQMusic.exe")
                && Watcher.MatchesPlayer("AppleInc.AppleMusicWin_test!App", "AppleMusic.exe")
                && !Watcher.MatchesPlayer("cloudmusic.exe", "QQMusic.exe"), "static player choices match Windows session identities");
            Check(WsServer.TryResolveStaticPath("/index.html", out _) && WsServer.TryResolveStaticPath("/nested/app.css", out _)
                && !WsServer.TryResolveStaticPath("/%2e%2e/data/lyrics-settings.json", out _)
                && !WsServer.TryResolveStaticPath("/%2e%2e%5cdata%5clyrics-settings.json", out _)
                && !WsServer.TryResolveStaticPath("/C:%5cWindows%5cwin.ini", out _), "embedded-page asset paths cannot escape their root");
            Check(new[] { "kugou", "com.imsyy.splayer", "HyPlayer.HyPlayer!App", "com.cerumusic.app", "foobar2000.exe", "PotPlayerMini64.exe" }
                .All(id => !Watcher.CanSelectPlayer(id)) && Watcher.CanSelectPlayer("Tencent.QQMusic"), "excluded applications never reappear as manual player options");
            string policyTitle = "source-policy-" + Guid.NewGuid().ToString("N");
            bool wasOnline = LyricLoader.OnlineEnabled;
            try
            {
                LyricLoader.OnlineEnabled = false;
                var wrongCache = LyricLoader.FromText("[00:01]wrong platform", "netease"); wrongCache.Manual = true;
                LyricLoader.Save(policyTitle, "test", "", wrongCache);
                var rejected = LyricLoader.ResolveAsync(policyTitle, "test", "", 0, CancellationToken.None, "qq").GetAwaiter().GetResult();
                Check(!rejected.Ok, "manual QQ rejects even manually selected NetEase cache");
                var rightCache = LyricLoader.FromText("[00:01]QQ cache", "qq");
                LyricLoader.Save(policyTitle, "test", "", rightCache);
                var accepted = LyricLoader.ResolveAsync(policyTitle, "test", "", 0, CancellationToken.None, "qq").GetAwaiter().GetResult();
                Check(accepted.Ok && accepted.Source == "qq", "manual QQ accepts QQ cache offline");
                Check(accepted.Trace.Count == 1 && accepted.Trace[0].Contains("未请求其他平台"), "fixed cache shows current cache evidence, not historical cross-platform searches");
                foreach (var source in new[] { "spotify", "apple" })
                {
                    var pending = LyricLoader.ResolveAsync(policyTitle, "test", "", 0, CancellationToken.None, source).GetAwaiter().GetResult();
                    Check(!pending.Ok && pending.Note.Contains("尚未接入") && pending.Note.Contains("不会改用其他平台"), source + " unsupported lyrics never use another provider cache");
                    bool refused = false;
                    try { LyricLoader.SearchAsync("test", "test", 0, CancellationToken.None, fixedSource: source).GetAwaiter().GetResult(); }
                    catch (InvalidOperationException ex) { refused = ex.Message.Contains("尚未接入"); }
                    Check(refused, source + " native lyric searches fail explicitly without provider fallback");
                }
                var unsupported = LyricLoader.ResolveAsync(policyTitle, "test", "", 0, CancellationToken.None, "unsupported").GetAwaiter().GetResult();
                Check(!unsupported.Ok && unsupported.Note.Contains("不会搜索其他平台"), "unsupported fixed player does not use another provider cache");
                Check(!LyricLoader.AllowsSource("lrclib", "qq") && LyricLoader.AllowsSource("qq", "qq")
                    && LyricLoader.AllowsSource("lrclib", ""), "fixed search provider filter");
            }
            finally { LyricLoader.OnlineEnabled = wasOnline; LyricLoader.ClearCache(policyTitle, "test", ""); }
            Check(Watcher.PlayerName("com.cerumusic.app") == "澜音（Ceru Music）"
                && Watcher.PlayerName("ceru-music.exe") == "澜音（Ceru Music）", "Ceru Music native and browser session names");
            foreach (var sample in new[] {
                ("cloudmusic.exe", "网易云音乐"), ("Tencent.QQMusic", "QQ 音乐"),
                ("SpotifyAB.SpotifyMusic_test!Spotify", "Spotify（音乐播放器）"),
                ("foobar2000.exe", "foobar2000（音乐播放器）"), ("PotPlayerMini64.exe", "PotPlayer（影音播放器）"),
                ("AppleInc.AppleMusicWin_test!App", "苹果音乐（Apple Music）"),
                ("HyPlayer.HyPlayer_test!App", "HyPlayer（第三方音乐播放器）"), ("splayer.exe", "SPlayer（第三方音乐播放器）") })
                Check(Watcher.PlayerName(sample.Item1) == sample.Item2, "player display name: " + sample.Item1);
            string mediaTitle = "Mehr", mediaArtist = "Kira — Mehr", mediaAlbum = "";
            Watcher.NormalizeMetadata("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", ref mediaTitle, ref mediaArtist, ref mediaAlbum);
            Check(mediaTitle == "Mehr" && mediaArtist == "Kira" && mediaAlbum == "Mehr", "Apple Music combined artist and album from real local playback");
            mediaArtist = "Singer — Band"; mediaAlbum = "Release";
            Watcher.NormalizeMetadata("AppleMusic.exe", ref mediaTitle, ref mediaArtist, ref mediaAlbum);
            Check(mediaArtist == "Singer — Band" && mediaAlbum == "Release", "explicit Apple album metadata is preserved");
            mediaAlbum = "";
            Watcher.NormalizeMetadata("Spotify.exe", ref mediaTitle, ref mediaArtist, ref mediaAlbum);
            Check(mediaArtist == "Singer — Band" && mediaAlbum == "", "Apple-specific format never splits other players' artists");
            mediaArtist = "A — B — C";
            Watcher.NormalizeMetadata("AppleMusic.exe", ref mediaTitle, ref mediaArtist, ref mediaAlbum);
            Check(mediaArtist == "A — B — C" && mediaAlbum == "", "ambiguous Apple metadata remains intact");
            var foobarTitle = FoobarBridge.CleanTitle("大欢 - [化风行万里] 化风行万里  [foobar2000] [paused]");
            FoobarBridge.SplitTitle(foobarTitle, out var foobarSong, out var foobarArtist);
            Check(foobarSong == "化风行万里" && foobarArtist == "大欢", "foobar fallback parses observed title without album or pause marker");
            Check(FoobarBridge.CleanTitle("foobar2000 v2.1") == null, "empty foobar title never becomes a song");
            var album = new AlbumInfo("Release", "Singer", "fixture", new[] { new AlbumTrack(1, "Song", "Singer", 180) });
            Check(Albums.Matches(album,"Song","Singer","Release"), "album matches current song, artist and release");
            Check(!Albums.Matches(album,"Different song","Singer","Release") && !Albums.Matches(album,"Song","Other","Release") && !Albums.Matches(album,"Song","Singer","Live"), "unrelated album catalog rejected");
            Check(Artists.SameArtist("陈 粒", "陈粒") && !Artists.SameArtist("陈粒", "陈粒翻唱") && !Artists.SameArtist("", ""), "artist identity rejects partial-name matches");
            var catalogue = Artists.Unique(new[] { new AlbumTrack(8, "Song", "Singer", 180), new AlbumTrack(9, " song ", "Singer", 181), new AlbumTrack(1, "Song (Live)", "Singer", 190), new AlbumTrack(2, "", "Singer", 0) });
            Check(catalogue.Length == 2 && catalogue[1].number == 2 && catalogue[1].title == "Song (Live)", "artist catalogue deduplicates recordings while retaining named live editions");
            var lines = Lrc.Parse("[offset: 500]\n[00:01.000]Original\n[00:01.000]译文\n[00:05.50]\n[00:60.01]invalid\n[00:10.20][00:20:200]<00:10.20>Repeat", out var offset);
            Check(offset == .5 && lines.Count == 4, "LRC offset, repeat, invalid seconds and empty gaps");
            Check(lines[0].T == .5 && lines[0].Text == "Original\n译文", "merge bilingual timestamps");
            Check(lines[1].Text == "" && lines[2].Text == "Repeat", "empty instrumental gap and enhanced LRC tags");
            Check(LyricLoader.Score("Wrong", "Artist", "Song", "Artist", 200, 200) == 0, "duration cannot match a different title");
            Check(LyricLoader.Score("Song", "Wrong artist", "Song", "Singer", 200, 200) == 0, "wrong artist rejected");
            Check(LyricLoader.Score("Song (Live)", "Artist", "Song", "Artist", 200, 200) == 0, "live version rejected");
            Check(LyricLoader.LiveAlbum("超时代演唱会") && !LyricLoader.LiveAlbum("Studio album"), "album identifies live versions");
            Check(LyricLoader.Score("Song", "Artist", "Song", "Artist", 204, 200) > .84, "small duration discrepancy accepted");
            Check(LyricLoader.Score("Song", "Artist", "Song", "Artist", 230, 200) == 0, "large duration discrepancy rejected");
            var identity = new LyricCandidate { Title = "Song", Artist = "Singer", Album = "Album", Duration = 180 };
            Check(LyricLoader.Score(identity, "Song", "Singer", "Other", 180) == 0, "different studio albums rejected");
            Check(LyricLoader.Score(identity, "Song", "", "Album", 180) >= .84, "album and duration can corroborate missing singer");
            Check(LyricLoader.Score(identity, "Song", "", "", 180) == 0
                && LyricLoader.Score(identity, "Song", "", "Album", 0) == 0
                && LyricLoader.Score(identity, "Song", "", "Album", 240) == 0, "missing singer never bypasses album and timing evidence");
            string localHead = "GET / HTTP/1.1\r\nHost: 127.0.0.1:8765\r\n\r\n";
            Check(BridgeRequests.AllowsRequest(localHead, 8765)
                && BridgeRequests.AllowsRequest(localHead.Replace("\r\nHost:", "\r\nOrigin: null\r\nHost:"), 8765), "native and wallpaper clients connect directly");
            Check(!BridgeRequests.AllowsRequest(localHead.Replace("127.0.0.1:8765", "attacker.example:8765"), 8765)
                && !BridgeRequests.AllowsRequest(localHead.Replace("\r\nHost:", "\r\nOrigin: https://attacker.example\r\nHost:"), 8765), "host rebinding and remote origins rejected");
            var splayer = new LyricCandidate { Title = "春风醉", Artist = "七朵家族 / 曲酷", Album = "春风醉", Duration = 219.73 };
            Check(LyricLoader.AllowsShortPlayback("com.imsyy.splayer") && !LyricLoader.AllowsShortPlayback("cloudmusic.exe"), "short playback compatibility is scoped to SPlayer");
            Check(LyricLoader.Score(splayer, "春风醉", "七朵家族/曲酷", "春风醉", 73.096) == 0, "observed SPlayer duration reproduces strict rejection");
            Check(LyricLoader.Score(splayer, "春风醉", "七朵家族/曲酷", "春风醉", 73.096, true) >= .84, "SPlayer excerpt matches exact title, full artist credit and album");
            Check(LyricLoader.Score(splayer, "春风醉", "七朵家族/曲酷", "", 73.096, true) == 0
                && LyricLoader.Score(splayer, "春风醉", "七朵家族/曲酷", "Other album", 73.096, true) == 0, "missing or different albums cannot bypass duration");
            Check(LyricLoader.Score(splayer, "春风醉", "七朵家族", "春风醉", 73.096, true) == 0
                && LyricLoader.Score(splayer, "春风醉", "", "春风醉", 73.096, true) == 0, "partial or missing artists cannot bypass duration");
            Check(LyricLoader.Score(splayer, "春风醉 (Live)", "七朵家族/曲酷", "春风醉", 73.096, true) == 0
                && LyricLoader.Score(splayer, "春风醉", "七朵家族/曲酷", "春风醉", 300, true) == 0, "version mismatch and longer playback remain rejected");
            string excerptTitle = "excerpt-cache-" + Guid.NewGuid().ToString("N");
            bool excerptOnline = LyricLoader.OnlineEnabled;
            string excerptSource = LyricLoader.PreferredSource;
            try
            {
                var excerpt = LyricLoader.FromText("[00:01]Excerpt", "netease"); excerpt.Duration = 219.73;
                LyricLoader.Save(excerptTitle, "七朵家族/曲酷", "春风醉", excerpt);
                LyricLoader.OnlineEnabled = false;
                var cachedExcerpt = LyricLoader.ResolveAsync(excerptTitle, "七朵家族/曲酷", "春风醉", 73.096, CancellationToken.None, "netease", true).GetAwaiter().GetResult();
                Check(cachedExcerpt.Ok && cachedExcerpt.Lines[0].T == 1 && cachedExcerpt.Trace.Any(x => x.Contains("73.1 秒")), "SPlayer reuses exact full-length cache with original timestamps and diagnostic");
                Check(!LyricLoader.ResolveAsync(excerptTitle, "七朵家族/曲酷", "春风醉", 73.096, CancellationToken.None, "netease").GetAwaiter().GetResult().Ok, "other players still reject full-length cache for a short recording");
                Check(!LyricLoader.ResolveAsync(excerptTitle, "七朵家族/曲酷", "春风醉", 73.096, CancellationToken.None, "qq", true).GetAwaiter().GetResult().Ok, "SPlayer short playback never bypasses fixed lyric source");
                foreach (var source in new[] { "", "netease" })
                {
                    LyricLoader.PreferredSource = source;
                    var excerptState = new PlayState();
                    excerptState.Reset("excerpt", "com.imsyy.splayer", excerptTitle, "七朵家族/曲酷", "春风醉");
                    excerptState.SetDuration(73.096);
                    LyricLoader.LoadAsync(excerptState, excerptState.Key, excerptState.Title, excerptState.Artist, excerptState.Album, excerptState.Dur).GetAwaiter().GetResult();
                    Check(excerptState.Lyr.Ok && excerptState.Lyr.Source == "netease" && excerptState.Dur == 73.096 && !excerptState.LyricBusy,
                        "SPlayer load path preserves playback duration for " + (source.Length == 0 ? "automatic" : source) + " source");
                }
            }
            finally { LyricLoader.OnlineEnabled = excerptOnline; LyricLoader.PreferredSource = excerptSource; LyricLoader.ClearCache(excerptTitle, "七朵家族/曲酷", "春风醉"); }
            const string reportedTitle = "Gimme More (Album Version) (PO Clean Edit)";
            const string providerTitle = "Gimme More (PO Clean Edit|Album Version)";
            Check(LyricLoader.Score(providerTitle, "Britney Spears", reportedTitle, "Britney Spears", 248, 248) >= .99,
                "same edition with reordered/merged labels must auto-match");
            Check(LyricLoader.Score(reportedTitle, "Britney Spears", providerTitle, "Britney Spears", 248, 248) >= .99,
                "edition comparison is symmetric");
            Check(LyricLoader.Score("Gimme More（PO Clean Edit｜Album Version）", "Britney Spears", reportedTitle, "Britney Spears", 248, 248) >= .99,
                "fullwidth label punctuation is equivalent");
            Check(LyricLoader.Score("Gimme More [Album Version] [PO Clean Edit]", "Britney Spears", providerTitle, "Britney Spears", 248, 248) >= .99,
                "square and round edition brackets are equivalent");
            Check(LyricLoader.Score(providerTitle, "Other singer", reportedTitle, "Britney Spears", 248, 248) == 0,
                "edition normalization never bypasses artist identity");
            Check(LyricLoader.Score(providerTitle, "Britney Spears", reportedTitle, "Britney Spears", 290, 248) == 0,
                "edition normalization never bypasses duration");
            Check(LyricLoader.Score("Gimme More", "Britney Spears", reportedTitle, "Britney Spears", 248, 248) == 0,
                "clean edit must not silently use the unlabelled recording");
            const string longTitle = "This is a very long song title with many words";
            Check(LyricLoader.Score(longTitle + " (Clean)", "Singer", longTitle, "Singer", 200, 200) == 0,
                "small clean suffix remains a distinct version even for long titles");
            Check(LyricLoader.Score(longTitle + " (Remix)", "Singer", longTitle + " (Live)", "Singer", 200, 200) == 0,
                "live and remix labels remain distinct");
            Check(LyricLoader.Score("Song (Part 1)", "Singer", "Song (Part 2)", "Singer", 200, 200) == 0,
                "meaningful parenthetical title text is preserved");
            var soundtrack = new LyricCandidate { Title = "Theme of the Game", Artist = "Composer", Album = "GAME Selected Tracks", Duration = 326 };
            Check(LyricLoader.Score(soundtrack, "Theme of the Game", "Vocalist", "GAME Original Soundtrack", 325.9) >= .84,
                "soundtrack release family matches a vocalist tag against a composer credit");
            Check(LyricLoader.Score(soundtrack, "Theme of the Game", "Vocalist", "GAME Original Soundtrack", 340) == 0
                && LyricLoader.Score(soundtrack, "Theme of the Game", "Vocalist", "Unrelated Album", 325.9) == 0
                && LyricLoader.Score(soundtrack, "Theme of the Game (Off Vocal)", "Vocalist", "GAME Original Soundtrack", 325.9) == 0,
                "release-family match still requires timing, album family and exact version");
            var plain = LyricLoader.FromText("first line\nsecond line", "local");
            Check(plain.Ok && !plain.Synced && plain.Lines.Count == 0, "plain lyrics never get fabricated timestamps");
            var translated = LyricLoader.FromText("[00:01]Hello", "local", "[00:01]你好");
            Check(translated.Lines[0].Text == "Hello\n你好", "provider translation merged");
            string Encoded(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            LyricDoc QqFixture(long id, int crypt, string trans)
            {
                using var response = JsonDocument.Parse(JsonSerializer.Serialize(new {
                    code = 0, req_0 = new { code = 0, data = new {
                        songID = id, crypt, lyric = Encoded("[00:01]Hello"), trans
                    } }
                }));
                return LyricLoader.ParseQqLyrics(response.RootElement, 123);
            }
            var bilingual = QqFixture(123, 0, Encoded("[00:01]你好"));
            Check(bilingual.Source == "qq" && bilingual.Synced && bilingual.Lines.Single().Text == "Hello\n你好", "QQ UTF-8 bilingual lyrics");
            Check(QqFixture(123, 0, "").Lines.Single().Text == "Hello" && QqFixture(123, 0, "???").Lines.Single().Text == "Hello",
                "QQ keeps original if translation is missing or invalid");
            foreach (var pair in new[] { (id: 124, crypt: 0), (id: 123, crypt: 1) })
            {
                bool refused = false;
                try { QqFixture(pair.id, pair.crypt, ""); }
                catch (InvalidDataException) { refused = true; }
                Check(refused, "QQ rejects mismatched or encrypted lyrics");
            }
            var state = new PlayState(); state.Reset("A", "test", "A", "test", "album");
            long old = state.LyricRevision;
            var cancel = state.LyricCancel = new CancellationTokenSource();
            state.Reset("B", "test", "B", "test", "album");
            state.Reset("A", "test", "A", "test", "album");
            Check(cancel.IsCancellationRequested && state.LyricRevision > old, "A-B-A invalidates old request even when track key repeats");
            cancel.Dispose(); state.Reset("C", "test", "C", "test", "album");
            Check(state.LyricCancel == null, "finished old cancellation source cannot break the next track");
            state.SetPlaying(false); state.OnSample(10, 0, 10, 0); var frozen = state.Position(); Thread.Sleep(30);
            Check(Math.Abs(state.Position() - frozen) < .001, "pause freezes timeline");
            state.OnSample(50, 0, 50, 0); Check(state.Position() == 50, "seek while paused");
            string title = "self-test-" + Guid.NewGuid().ToString("N");
            try
            {
                plain.Manual = true; LyricLoader.Save(title, "test", "", plain);
                var cached = LyricLoader.ResolveForTest(title, "test", 0).GetAwaiter().GetResult();
                Check(cached.Plain == plain.Plain && cached.Manual, "persistent cache round trip");
            }
            finally { LyricLoader.ClearCache(title, "test", ""); }

            // 界面语言：36 种语言都能加载，托盘与页面文案不缺键，占位符能替换
            Check(I18n.Codes.Length == 36, "36 interface languages declared");
            Check(I18n.NativeName("zh-chs") == "简体中文" && I18n.NativeName("en-us") == "English", "interface catalogs load from resources");
            if (!File.Exists(Path.Combine(Program.DataDir, "ui-settings.json")))
                Check(I18n.Current == "zh-chs" && I18n.T("tray_quit") == "退出", "first run defaults to Chinese");
            foreach (var code in I18n.Codes)
            {
                I18n.SetPreference(code);
                Check(I18n.Current == code, "language resolves to " + code);
                Check(!string.IsNullOrWhiteSpace(I18n.NativeName(code)) && I18n.NativeName(code) != code, "native name for " + code);
                foreach (var key in new[] { "tray_quit", "tray_open", "tray_language", "about_title", "err_online_off" })
                    Check(I18n.T(key) != key, "tray string " + key + " in " + code);
                foreach (var key in new[] { "app_name", "act_play", "act_pause", "aside_title", "act_search_all", "lyric_instrumental" })
                    Check(I18n.T(key) != key, "page string " + key + " in " + code);
            }
            I18n.SetPreference("ar-sa");
            Check(I18n.IsRtl, "Arabic switches the interface to right-to-left");
            I18n.SetPreference("zh-chs");
            Check(!I18n.IsRtl && I18n.T("tray_tooltip", ("port", 8765)).Contains("8765"), "language fallback and placeholder interpolation");
            Check(I18n.T("act_play", ("unused", 0)) == I18n.T("act_play"), "missing placeholder values are left untouched");
            Check(I18n.Normalize("zh-TW") == "zh-cht" && I18n.Normalize("pt-BR") == "pt-br" && I18n.Normalize("xx") == "en-us", "language tags normalise like the wallpaper");

            var report = JsonSerializer.Serialize(new { passed = checks });
            Console.WriteLine(report);
            if (Program.Argument("--report").Length > 0) File.WriteAllText(Program.Argument("--report"), report);
        }

        public static async Task Probe(string title, string artist, double duration)
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(50));
            string album = Program.Argument("--album"), sourceFilter = Program.Argument("--source"), player = Program.Argument("--player");
            var (candidates, trace) = await LyricLoader.SearchAsync(title, artist, duration, cancel.Token, album, sourceFilter, LyricLoader.AllowsShortPlayback(player));
            var results = await Task.WhenAll(LyricLoader.Sources.Select(async source =>
            {
                var c = candidates.FirstOrDefault(x => x.Source == source);
                try
                {
                    var doc = c == null ? null : await LyricLoader.FetchAsync(c, cancel.Token);
                    return new { source, candidates = candidates.Count(x => x.Source == source), title = c?.Title, artist = c?.Artist, duration = c?.Duration,
                        score = c?.Score, synced = doc?.Synced, lines = doc?.Lines.Count, plain = doc?.Plain.Length, error = "" };
                }
                catch (Exception ex) { return new { source, candidates = 0, title = (string)null, artist = (string)null, duration = (double?)null, score = (double?)null, synced = (bool?)null, lines = (int?)null, plain = (int?)null, error = ex.Message }; }
            }));
            var report = JsonSerializer.Serialize(new { title, artist, album, duration, player, sourceFilter, trace, results }, new JsonSerializerOptions { WriteIndented = true });
            Console.WriteLine(report);
            if (Program.Argument("--report").Length > 0) File.WriteAllText(Program.Argument("--report"), report);
        }
    }
}
