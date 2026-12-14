using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Automation;

namespace SoundFinder
{
    /// <summary>一個正在發出聲音的來源：瀏覽器分頁，或一個程式。</summary>
    class Source
    {
        public string Key;
        public string Title;       // 分頁標題或程式名稱
        public string Sub;         // 第二行說明
        public string ExePath;
        public float Peak;
        public bool IsTab;
        public bool Selected;      // 這個分頁目前就是顯示中的分頁
        public IntPtr Hwnd;        // 要叫到前面的視窗
        public AutomationElement Tab;
    }

    class Finder
    {
        const float Threshold = 0.0001f;                              // 峰值超過這個才算有聲音
        static readonly TimeSpan Hold = TimeSpan.FromSeconds(2.5);    // 聲音停了之後再留幾秒，避免句子間的停頓讓項目閃爍

        static readonly string[] Browsers = {
            "chrome", "msedge", "firefox", "brave", "vivaldi", "opera", "opera_gx", "chromium",
            "zen", "librewolf", "waterfox", "floorp", "thorium", "whale", "arc", "iexplore" };

        readonly Dictionary<string, DateTime> lastLoud = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly int self = Process.GetCurrentProcess().Id;
        public long LastScanMs;

        class App
        {
            public string Key, Exe;
            public float Peak;
            public bool System;
            public List<int> Pids = new List<int>();
        }

        public static bool IsBrowser(string exe)
        {
            if (exe == null) return false;
            string n = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            return Array.IndexOf(Browsers, n) >= 0;
        }

        public List<Source> Scan()
        {
            var sw = Stopwatch.StartNew();
            var result = new List<Source>();
            var apps = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
            var exeOf = new Dictionary<int, string>();

            foreach (AudioSession s in Audio.Read())
            {
                if (s.Pid == self) continue;
                string exe = null, key;
                if (s.SystemSounds || s.Pid == 0) key = "#system";
                else
                {
                    exe = PidExe(s.Pid, exeOf);
                    key = exe ?? ("#pid" + s.Pid);
                }
                App a;
                if (!apps.TryGetValue(key, out a))
                {
                    a = new App(); a.Key = key; a.Exe = exe; a.System = key == "#system";
                    apps[key] = a;
                }
                a.Pids.Add(s.Pid);
                if (s.Peak > a.Peak) a.Peak = s.Peak;
            }

            DateTime now = DateTime.UtcNow;
            List<WinInfo> wins = null;
            Dictionary<int, int> parents = null;

            foreach (App a in apps.Values)
            {
                if (a.Peak > Threshold) lastLoud[a.Key] = now;
                DateTime t;
                if (!lastLoud.TryGetValue(a.Key, out t) || now - t > Hold) continue;

                if (a.System)
                {
                    var s = new Source();
                    s.Key = a.Key; s.Title = "Windows 系統音效"; s.Sub = "系統提示音"; s.Peak = a.Peak;
                    result.Add(s);
                    continue;
                }
                if (wins == null) wins = Win.TopWindows();
                string name = a.Exe != null ? Name(a.Exe) : ("程序 " + a.Pids[0]);

                if (IsBrowser(a.Exe))
                {
                    var bw = new List<WinInfo>();
                    foreach (WinInfo w in wins)
                    {
                        if (w.Class != "Chrome_WidgetWin_1" && w.Class != "MozillaWindowClass") continue;
                        if (string.Equals(PidExe(w.Pid, exeOf), a.Exe, StringComparison.OrdinalIgnoreCase)) bw.Add(w);
                    }
                    int found = 0;
                    foreach (WinInfo w in bw)
                    {
                        foreach (Source tab in Tabs.Find(w, name))
                        {
                            tab.ExePath = a.Exe; tab.Peak = a.Peak;
                            result.Add(tab);
                            found++;
                        }
                    }
                    if (found > 0) continue;
                    var b = new Source();
                    b.Key = a.Key; b.Title = name; b.ExePath = a.Exe; b.Peak = a.Peak;
                    b.Sub = bw.Count > 0 ? "正在出聲，但認不出是哪個分頁" : "正在出聲（找不到視窗）";
                    if (bw.Count > 0) b.Hwnd = bw[0].Hwnd;
                    result.Add(b);
                    continue;
                }

                // 一般程式：找它的視窗（自己的 → 同一個 exe 的 → 上層程序的）
                WinInfo win = null;
                foreach (WinInfo w in wins) if (a.Pids.Contains(w.Pid)) { win = w; break; }
                if (win == null && a.Exe != null)
                    foreach (WinInfo w in wins)
                        if (string.Equals(PidExe(w.Pid, exeOf), a.Exe, StringComparison.OrdinalIgnoreCase)) { win = w; break; }
                if (win == null)
                {
                    if (parents == null) parents = Win.ParentMap();
                    int p = a.Pids[0];
                    for (int i = 0; i < 5 && win == null; i++)
                    {
                        if (!parents.TryGetValue(p, out p) || p <= 4) break;
                        foreach (WinInfo w in wins) if (w.Pid == p) { win = w; break; }
                    }
                }
                var src = new Source();
                src.Key = a.Key; src.Title = name; src.ExePath = a.Exe; src.Peak = a.Peak;
                if (win != null) { src.Hwnd = win.Hwnd; src.Sub = "程式 · " + win.Title; }
                else src.Sub = "程式 · 在背景執行，沒有視窗";
                result.Add(src);
            }
            LastScanMs = sw.ElapsedMilliseconds;
            return result;
        }

        string PidExe(int pid, Dictionary<int, string> cache)
        {
            string e;
            if (cache.TryGetValue(pid, out e)) return e;
            e = Win.ExePath(pid);
            cache[pid] = e;
            return e;
        }

        string Name(string exe)
        {
            string n;
            if (names.TryGetValue(exe, out n)) return n;
            n = Win.FriendlyName(exe);
            names[exe] = n;
            return n;
        }

        /// <summary>跳到這個來源：切到那個分頁，再把視窗叫到最前面。回傳給使用者看的結果。</summary>
        public static string Jump(Source s)
        {
            string tabNote = "";
            if (s.Tab != null)
            {
                try
                {
                    object p;
                    if (s.Tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) ((SelectionItemPattern)p).Select();
                    else if (s.Tab.TryGetCurrentPattern(InvokePattern.Pattern, out p)) ((InvokePattern)p).Invoke();
                    else tabNote = "（分頁切不過去，只把視窗叫出來）";
                }
                catch (Exception ex)
                {
                    tabNote = "（切換分頁失敗：" + ex.Message + "）";
                }
            }
            if (s.Hwnd == IntPtr.Zero) return "「" + s.Title + "」沒有視窗可以跳過去";
            bool ok = Win.Activate(s.Hwnd);
            return (ok ? "已跳到：" : "已切換，但 Windows 沒讓視窗到最前面：") + s.Title + tabNote;
        }
    }

    /// <summary>用 Windows 的無障礙介面（UI Automation）讀瀏覽器的分頁列，找出標示為正在播放聲音的分頁。</summary>
    static class Tabs
    {
        static readonly string[] AudioWords = {
            "音訊播放中", "音訊播放", "正在播放音訊", "播放音訊", "Audio playing", "Playing audio",
            "正在播放音频", "音频播放", "播放音频", "音声を再生中", "音声再生中", "오디오 재생" };
        static readonly string[] MutedWords = {
            "已設為靜音", "已靜音", "靜音中", "已关闭声音", "已静音", "Muted", "muted", "ミュート", "음소거" };
        static readonly string[] OtherAlertWords = {
            "攝影機", "麥克風", "錄製", "錄影", "投放", "分享", "Camera", "Microphone", "Recording", "Casting", "Sharing",
            "摄像头", "麦克风", "录制", "共享" };
        static readonly string[] TrailingWords = { "記憶體用量", "記憶體使用量", "Memory usage", "内存用量", "内存使用量", "メモリ使用量" };

        static CacheRequest MakeCache()
        {
            var cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.ClassNameProperty);
            cr.Add(AutomationElement.ControlTypeProperty);
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(SelectionItemPattern.IsSelectedProperty);
            return cr;
        }

        public static List<Source> Find(WinInfo w, string browserName)
        {
            var list = new List<Source>();
            try
            {
                using (MakeCache().Activate())
                {
                    AutomationElement root = AutomationElement.FromHandle(w.Hwnd);
                    int budget = 900;
                    Walk(root, 0, w, browserName, w.Class == "MozillaWindowClass", list, ref budget);
                }
            }
            catch { }
            return list;
        }

        static void Walk(AutomationElement e, int depth, WinInfo w, string browser, bool firefox, List<Source> list, ref int budget)
        {
            if (depth > 12 || budget <= 0) return;
            AutomationElementCollection kids;
            try { kids = e.FindAll(TreeScope.Children, Condition.TrueCondition); }
            catch { return; }
            foreach (AutomationElement c in kids)
            {
                if (--budget <= 0) return;
                ControlType ct;
                try { ct = c.Cached.ControlType; } catch { continue; }
                if (ct == ControlType.TabItem)
                {
                    Source s = firefox ? CheckFirefox(c) : CheckChromium(c);
                    if (s != null)
                    {
                        s.IsTab = true;
                        s.Tab = c;
                        s.Hwnd = w.Hwnd;
                        s.Key = "tab|" + w.Hwnd.ToInt64() + "|" + s.Title;
                        s.Selected = IsSelected(c);
                        s.Sub = browser + " 分頁" + (s.Selected ? " · 目前顯示中" : "") + (Win.IsIconic(w.Hwnd) ? " · 視窗已最小化" : "");
                        list.Add(s);
                    }
                    continue;
                }
                // 網頁內容和選單不用看，分頁列不在裡面
                if (ct == ControlType.Document || ct == ControlType.Menu || ct == ControlType.MenuItem || ct == ControlType.MenuBar ||
                    ct == ControlType.Button || ct == ControlType.Edit || ct == ControlType.Text || ct == ControlType.Image ||
                    ct == ControlType.Hyperlink || ct == ControlType.ComboBox) continue;
                Walk(c, depth + 1, w, browser, firefox, list, ref budget);
            }
        }

        static bool IsSelected(AutomationElement c)
        {
            try
            {
                object v = c.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true);
                return v is bool && (bool)v;
            }
            catch { return false; }
        }

        static bool Has(string text, string[] words)
        {
            foreach (string w in words) if (text.IndexOf(w, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>Chrome、Edge、Brave 等：分頁名稱後面會加上「音訊播放中」，分頁上也會出現喇叭按鈕。</summary>
        static Source CheckChromium(AutomationElement tab)
        {
            string name = tab.Cached.Name ?? "";
            string state = StateText(name);
            bool audible = Has(state, AudioWords);
            if (!audible)
            {
                if (Has(state, MutedWords) || Has(state, OtherAlertWords)) return null;
                // 其他語言的瀏覽器：看分頁上的喇叭按鈕有沒有顯示
                bool icon = false;
                try
                {
                    foreach (AutomationElement k in tab.FindAll(TreeScope.Children, Condition.TrueCondition))
                    {
                        if (k.Cached.ClassName == "AlertIndicatorButton" && !k.Cached.BoundingRectangle.IsEmpty) { icon = true; break; }
                    }
                }
                catch { }
                if (!icon) return null;
            }
            var s = new Source();
            s.Title = CleanTitle(name);
            return s;
        }

        /// <summary>分頁名稱裡，標題後面的狀態文字（" - 音訊播放中 - 記憶體用量 - 18 MB" 這一段）。</summary>
        static string StateText(string name)
        {
            int cut = StateStart(name);
            return cut < 0 ? "" : name.Substring(cut);
        }

        static int StateStart(string name)
        {
            int best = -1;
            foreach (string[] set in new string[][] { AudioWords, MutedWords, OtherAlertWords, TrailingWords })
            {
                foreach (string w in set)
                {
                    int i = name.LastIndexOf(" - " + w, StringComparison.Ordinal);
                    if (i >= 0 && (best < 0 || i < best)) best = i;
                }
            }
            return best;
        }

        static string CleanTitle(string name)
        {
            int cut = StateStart(name);
            string t = cut > 0 ? name.Substring(0, cut) : name;
            t = t.Trim();
            return t.Length == 0 ? "（沒有標題的分頁）" : t;
        }

        /// <summary>Firefox：正在出聲的分頁會多一顆「分頁靜音」按鈕（已靜音的是「取消分頁靜音」）。</summary>
        static Source CheckFirefox(AutomationElement tab)
        {
            string cls = tab.Cached.ClassName ?? "";
            if (cls.IndexOf("tabbrowser-tab", StringComparison.Ordinal) < 0) return null;
            bool audible = false;
            try
            {
                foreach (AutomationElement k in tab.FindAll(TreeScope.Children, Condition.TrueCondition))
                {
                    if (k.Cached.ControlType != ControlType.Button) continue;
                    string kc = k.Cached.ClassName ?? "";
                    if (kc.IndexOf("close", StringComparison.Ordinal) >= 0) continue;
                    string kn = k.Cached.Name ?? "";
                    if (kn.Length == 0) continue;
                    if (kn.IndexOf("取消", StringComparison.Ordinal) >= 0 || kn.IndexOf("解除", StringComparison.Ordinal) >= 0 ||
                        kn.IndexOf("Unmute", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    audible = true;
                    break;
                }
            }
            catch { }
            if (!audible) return null;
            var s = new Source();
            string name = (tab.Cached.Name ?? "").Trim();
            s.Title = name.Length == 0 ? "（沒有標題的分頁）" : name;
            return s;
        }
    }
}
