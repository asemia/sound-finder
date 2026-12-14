using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WF = System.Windows.Forms;

namespace SoundFinder
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            MainWindow.StartForeground = Win.GetForegroundWindow(); // 啟動前使用者正在用的視窗（之後要能跳回去）
            bool noJump = false;
            string dump = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--nojump") noJump = true;
                else if (args[i] == "--dump" && i + 1 < args.Length) dump = args[++i];
                else if (args[i] == "--capture") MainWindow.TestCapture = true;
                else if (args[i] == "--back" && i + 1 < args.Length) MainWindow.TestBack = double.Parse(args[++i]);
                else if (args[i] == "--sethotkey" && i + 1 < args.Length) MainWindow.TestHotkey = args[++i];
                else if ((args[i] == "--close" || args[i] == "--forceclose") && i + 1 < args.Length) { MainWindow.TestForce = args[i] == "--forceclose"; MainWindow.TestClose = args[++i]; }
            }

            // 測試時加 --testinstance，才不會跟使用者正在用的那一個互相干擾
            string suffix = Array.IndexOf(args, "--testinstance") >= 0 ? "_Test" : "";
            bool first;
            MainWindow.TestMode = suffix.Length > 0;
            var mutex = new Mutex(true, "SoundFinder_SingleInstance" + suffix, out first);
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "SoundFinder_Jump" + suffix);
            if (!first)
            {
                signal.Set(); // 已經在執行：請它再找一次並跳過去
                return 0;
            }
            try
            {
                var app = new Application();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var win = new MainWindow(!noJump, dump, signal);
                win.Show();
                app.Run();
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SoundFinder_error.log"), ex.ToString()); } catch { }
                MessageBox.Show("Sound Finder 發生錯誤：\n" + ex.Message, "Sound Finder");
                return 1;
            }
            GC.KeepAlive(mutex);
            return 0;
        }
    }

    class Row : INotifyPropertyChanged
    {
        public Source Src;
        string title, sub; double level; ImageSource icon; bool jumped;
        public string Title { get { return title; } set { if (title != value) { title = value; Changed("Title"); } } }
        public string Sub { get { return sub; } set { if (sub != value) { sub = value; Changed("Sub"); } } }
        public double Level { get { return level; } set { level = value; Changed("Level"); } }
        public ImageSource Icon { get { return icon; } set { icon = value; Changed("Icon"); } }
        public bool Jumped { get { return jumped; } set { if (jumped != value) { jumped = value; Changed("Edge"); } } }
        public Brush Edge { get { return jumped ? MainWindow.Accent : MainWindow.Line; } }
        public DateTime CloseAsked;
        public Visibility CloseVis { get { return Src != null && Src.CanClose ? Visibility.Visible : Visibility.Hidden; } }
        public Visibility JumpVis { get { return Src != null && Src.Hwnd != IntPtr.Zero ? Visibility.Visible : Visibility.Hidden; } }
        public void Refresh() { Changed("JumpVis"); Changed("CloseVis"); }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string n) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(n)); }
    }

    class MainWindow : Window
    {
        public static readonly Brush Accent = Frozen("#FFC44D");
        public static readonly Brush Line = Frozen("#2E2A44");
        static Brush Frozen(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

        const string Xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Margin='14,12,14,12'>
  <Grid.Resources>
    <Style TargetType='Button'>
      <Setter Property='Foreground' Value='#15131F'/>
      <Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='b' Background='#FFC44D' CornerRadius='6' Padding='12,6'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#FFD67E'/></Trigger>
              <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#E0A93A'/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key='CloseBtn' TargetType='Button'>
      <Setter Property='Foreground' Value='#FF9A9A'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='b' Background='#2A2233' BorderBrush='#6B3A48' BorderThickness='1' CornerRadius='6' Padding='10,5'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#5A2632'/></Trigger>
              <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#7A2E3E'/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType='CheckBox'>
      <Setter Property='Foreground' Value='#C9C5DD'/>
      <Setter Property='Margin' Value='0,4,0,0'/>
      <Setter Property='VerticalContentAlignment' Value='Center'/>
    </Style>
  </Grid.Resources>
  <Grid.RowDefinitions>
    <RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/>
  </Grid.RowDefinitions>
  <DockPanel>
    <Button x:Name='JumpBtn' DockPanel.Dock='Right' Content='再找一次並跳過去' Tag='jump'/>
    <TextBlock x:Name='Head' Text='正在找…' FontSize='17' FontWeight='SemiBold' VerticalAlignment='Center'/>
  </DockPanel>
  <ScrollViewer Grid.Row='1' MaxHeight='420' VerticalScrollBarVisibility='Auto' Margin='0,12,0,0'>
    <ItemsControl x:Name='List'>
      <ItemsControl.ItemTemplate>
        <DataTemplate>
          <Border Background='#211E30' CornerRadius='8' Padding='10,8' Margin='0,0,0,6' BorderThickness='1.5' BorderBrush='{Binding Edge}'>
            <Grid>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width='30'/><ColumnDefinition Width='*'/><ColumnDefinition Width='44'/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='Auto'/>
              </Grid.ColumnDefinitions>
              <Image Source='{Binding Icon}' Width='24' Height='24' VerticalAlignment='Center' HorizontalAlignment='Left'/>
              <StackPanel Grid.Column='1' Margin='6,0,8,0' VerticalAlignment='Center'>
                <TextBlock Text='{Binding Title}' FontWeight='SemiBold' TextTrimming='CharacterEllipsis' ToolTip='{Binding Title}'/>
                <TextBlock Text='{Binding Sub}' Foreground='#9B97B5' FontSize='11.5' TextTrimming='CharacterEllipsis' Margin='0,2,0,0' ToolTip='{Binding Sub}'/>
              </StackPanel>
              <Border Grid.Column='2' Height='6' CornerRadius='3' Background='#2E2A44' VerticalAlignment='Center' ToolTip='目前音量'>
                <ProgressBar Value='{Binding Level, Mode=OneWay}' Maximum='1' Background='Transparent' Foreground='#5EE0A0' BorderThickness='0'/>
              </Border>
              <Button Grid.Column='3' Content='跳過去' Margin='10,0,0,0' Visibility='{Binding JumpVis}'/>
              <Button Grid.Column='4' Content='關閉' Tag='close' Style='{StaticResource CloseBtn}' Margin='6,0,0,0' Visibility='{Binding CloseVis}' ToolTip='關掉這個分頁或程式'/>
            </Grid>
          </Border>
        </DataTemplate>
      </ItemsControl.ItemTemplate>
    </ItemsControl>
  </ScrollViewer>
  <TextBlock x:Name='Empty' Grid.Row='2' Text='目前沒有分頁或程式在發出聲音。' Foreground='#9B97B5' Margin='2,6,0,10' Visibility='Collapsed' TextWrapping='Wrap'/>
  <DockPanel Grid.Row='3' Margin='2,4,0,6'>
    <Button x:Name='BackBtn' DockPanel.Dock='Right' Content='↩ 跳回原來的畫面' Tag='back' Style='{StaticResource CloseBtn}' Foreground='#9BD8FF' Margin='10,0,0,0' VerticalAlignment='Center' Visibility='Collapsed' ToolTip='切回原本的分頁和原本在用的視窗'/>
    <TextBlock x:Name='Status' Foreground='#5EE0A0' TextWrapping='Wrap' VerticalAlignment='Center'/>
  </DockPanel>
  <StackPanel Grid.Row='4'>
    <Border Height='1' Background='#2E2A44' Margin='0,2,0,6'/>
    <CheckBox x:Name='Follow' Content='有新的聲音出現時，自動跳過去'/>
    <CheckBox x:Name='Top' Content='這個視窗保持在最上層'/>
    <DockPanel Margin='0,10,0,0'>
      <Button x:Name='HotBtn' DockPanel.Dock='Right' Content='更改快速鍵' Tag='hotkey' Style='{StaticResource CloseBtn}' Foreground='#C9C5DD' Margin='10,0,0,0' VerticalAlignment='Top'/>
      <TextBlock x:Name='Hint' Foreground='#7F7B99' FontSize='11.5' TextWrapping='Wrap' VerticalAlignment='Center'/>
    </DockPanel>
  </StackPanel>
</Grid>";

        public static string TestClose, TestHotkey;
        public static bool TestMode, TestCapture;
        public static double TestBack;
        public static IntPtr StartForeground;
        public static bool TestForce;
        readonly Finder finder = new Finder();
        readonly ObservableCollection<Row> rows = new ObservableCollection<Row>();
        readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        readonly TextBlock head, empty, status, hint;
        readonly CheckBox follow, top;
        readonly string dumpPath;
        readonly string settingsPath;
        WF.NotifyIcon tray;
        volatile bool pendingJump;   // 下一次掃描完要跳過去
        int pendingScans;            // 等了幾次掃描還沒聲音
        int cycle;                   // 連按快速鍵時輪流跳
        bool scannedOnce, exiting, balloonShown, hotkeyOk;
        uint hkMods = 0x0003;        // Alt=1、Ctrl=2、Shift=4、Win=8
        uint hkVk = 0x53;            // S
        bool capturing;              // 正在等使用者按新的快速鍵
        IntPtr hwndSelf;
        Button hotBtn, backBtn;
        IntPtr lastOtherFg;                                   // 最近一次在最前面、而且不是本程式的視窗
        readonly List<Back> backs = new List<Back>();         // 跳之前的樣子（連續跳了幾次就有幾筆）
        DateTime lastJumpAt;
        string lastAction = "";
        volatile bool stop;

        public MainWindow(bool jumpOnStart, string dump, EventWaitHandle signal)
        {
            dumpPath = dump;
            lastOtherFg = StartForeground;
            pendingJump = jumpOnStart;
            Title = "Sound Finder 聲音在哪裡";
            Width = 540;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            Background = Frozen("#15131F");
            Foreground = Frozen("#ECEAF5");
            FontFamily = new FontFamily("Microsoft JhengHei UI, Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.Manual;

            var root = (Grid)XamlReader.Parse(Xaml);
            Content = root;
            head = (TextBlock)root.FindName("Head");
            empty = (TextBlock)root.FindName("Empty");
            status = (TextBlock)root.FindName("Status");
            hint = (TextBlock)root.FindName("Hint");
            follow = (CheckBox)root.FindName("Follow");
            hotBtn = (Button)root.FindName("HotBtn");
            backBtn = (Button)root.FindName("BackBtn");
            PreviewKeyDown += OnPreviewKeyDown;
            Deactivated += delegate { if (capturing) EndCapture("已取消更改快速鍵。", false); };
            top = (CheckBox)root.FindName("Top");
            ((ItemsControl)root.FindName("List")).ItemsSource = rows;
            root.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));

            settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundFinder", "settings.txt");
            if (TestMode) settingsPath = Path.Combine(Path.GetTempPath(), "SoundFinder_test_settings.txt"); // 測試不動到真正的設定
            LoadSettings();
            Topmost = top.IsChecked == true;
            top.Click += delegate { Topmost = top.IsChecked == true; SaveSettings(); };
            follow.Click += delegate { SaveSettings(); };

            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                    Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            catch { }

            SizeChanged += delegate { Anchor(); };
            SourceInitialized += OnSourceInitialized;
            Closing += OnClosing;
            SetupTray();

            var t = new Thread(ScanLoop);
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();

            var st = new Thread(delegate()
            {
                while (!stop)
                {
                    if (signal.WaitOne(500)) Dispatcher.BeginInvoke(new Action(delegate { ShowWindow(); RequestJump(); }));
                }
            });
            st.IsBackground = true;
            st.Start();

            if (TestBack > 0)
            {
                var bt = new System.Windows.Threading.DispatcherTimer();
                bt.Interval = TimeSpan.FromSeconds(TestBack);
                bt.Tick += delegate { bt.Stop(); GoBack(); };
                bt.Start();
            }
            if (TestCapture)
            {
                var pt = new System.Windows.Threading.DispatcherTimer();
                pt.Interval = TimeSpan.FromSeconds(1);
                pt.Tick += delegate { pt.Stop(); BeginCapture(); };
                pt.Start();
            }
            if (TestHotkey != null)
            {
                var ht = new System.Windows.Threading.DispatcherTimer();
                ht.Interval = TimeSpan.FromSeconds(1);
                ht.Tick += delegate
                {
                    ht.Stop();
                    string[] hp = TestHotkey.Split(',');
                    TrySetHotkey(uint.Parse(hp[0]), uint.Parse(hp[1]));
                };
                ht.Start();
            }
            if (TestClose != null)
            {
                var ct = new System.Windows.Threading.DispatcherTimer();
                ct.Interval = TimeSpan.FromSeconds(2);
                ct.Tick += delegate
                {
                    ct.Stop();
                    foreach (Row r in rows)
                        if ((r.Title + " " + r.Sub).IndexOf(TestClose, StringComparison.OrdinalIgnoreCase) >= 0 && r.Src.CanClose) { DoClose(r.Src, TestForce); return; }
                    SetStatus("測試：找不到含「" + TestClose + "」的項目", false);
                };
                ct.Start();
            }
            if (dumpPath != null)
            {
                var dt = new System.Windows.Threading.DispatcherTimer();
                dt.Interval = TimeSpan.FromSeconds(4.5);
                dt.Tick += delegate { dt.Stop(); Dump(); Exit(); };
                dt.Start();
            }
        }

        // ---------- 視窗位置、快速鍵、系統匣 ----------

        void Anchor()
        {
            Rect wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 16;
            Top = wa.Bottom - ActualHeight - 16;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            int on = 1;
            try { DwmSetWindowAttribute(h, 20, ref on, 4); } catch { }
            HwndSource.FromHwnd(h).AddHook(WndProc);
            hwndSelf = h;
            RegisterHotkey();
            Anchor();
        }

        // ---------- 快速鍵（可自訂） ----------

        void RegisterHotkey()
        {
            Win.UnregisterHotKey(hwndSelf, 1);
            hotkeyOk = Win.RegisterHotKey(hwndSelf, 1, hkMods | 0x4000, hkVk);
            UpdateHint();
        }

        string HotkeyText()
        {
            string t = "";
            if ((hkMods & 2) != 0) t += "Ctrl + ";
            if ((hkMods & 1) != 0) t += "Alt + ";
            if ((hkMods & 4) != 0) t += "Shift + ";
            if ((hkMods & 8) != 0) t += "Win + ";
            string k = System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)hkVk).ToString();
            if (k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1])) k = k.Substring(1);
            return t + k;
        }

        void UpdateHint()
        {
            hint.Text = (hotkeyOk ? "隨時按 " + HotkeyText() + "：跳到正在出聲的地方（有好幾個就輪流跳）。"
                                  : "快速鍵 " + HotkeyText() + " 被別的程式占用了，請按右邊換一組。")
                + "關掉這個視窗後會留在右下角系統匣待命。";
            if (hotBtn != null) hotBtn.Content = "更改快速鍵";
        }

        void BeginCapture()
        {
            capturing = true;
            Win.UnregisterHotKey(hwndSelf, 1); // 先放掉舊的，才能重新按同一組
            hotBtn.Content = "取消";
            hint.Text = "請直接按下新的快速鍵組合，例如 Ctrl + Shift + M。按 Esc 取消。";
            Activate();
            Focus();
        }

        void EndCapture(string message, bool ok)
        {
            capturing = false;
            RegisterHotkey();
            if (message != null) SetStatus(message, ok);
        }

        void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (!capturing) return;
            e.Handled = true;
            System.Windows.Input.Key k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (k == System.Windows.Input.Key.ImeProcessed) k = e.ImeProcessedKey;
            switch (k)
            {
                case System.Windows.Input.Key.LeftCtrl: case System.Windows.Input.Key.RightCtrl:
                case System.Windows.Input.Key.LeftAlt: case System.Windows.Input.Key.RightAlt:
                case System.Windows.Input.Key.LeftShift: case System.Windows.Input.Key.RightShift:
                case System.Windows.Input.Key.LWin: case System.Windows.Input.Key.RWin:
                    return; // 只按了輔助鍵，繼續等
            }
            if (k == System.Windows.Input.Key.Escape) { EndCapture("已取消更改快速鍵。", false); return; }
            uint mods = 0;
            System.Windows.Input.ModifierKeys mk = System.Windows.Input.Keyboard.Modifiers;
            if ((mk & System.Windows.Input.ModifierKeys.Alt) != 0) mods |= 1;
            if ((mk & System.Windows.Input.ModifierKeys.Control) != 0) mods |= 2;
            if ((mk & System.Windows.Input.ModifierKeys.Shift) != 0) mods |= 4;
            if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.LWin) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.RWin)) mods |= 8;
            bool fkey = k >= System.Windows.Input.Key.F1 && k <= System.Windows.Input.Key.F24;
            if ((mods & ~4u) == 0 && !fkey)
            {
                SetStatus("快速鍵要搭配 Ctrl、Alt 或 Win（或單獨用 F1～F12），請再按一次。", false);
                return;
            }
            TrySetHotkey(mods, (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(k));
        }

        /// <summary>換成新的快速鍵；被占用就換回原本的。</summary>
        bool TrySetHotkey(uint mods, uint vk)
        {
            uint oldMods = hkMods, oldVk = hkVk;
            hkMods = mods; hkVk = vk;
            capturing = false;
            RegisterHotkey();
            if (hotkeyOk)
            {
                SaveSettings();
                SetStatus("快速鍵已改成 " + HotkeyText() + "。", true);
                return true;
            }
            string tried = HotkeyText();
            hkMods = oldMods; hkVk = oldVk;
            RegisterHotkey();
            SetStatus(tried + " 已經被別的程式占用，維持原本的 " + HotkeyText() + "。", false);
            return false;
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312 && w.ToInt32() == 1) { RequestJump(); handled = true; }
            return IntPtr.Zero;
        }

        void SetupTray()
        {
            tray = new WF.NotifyIcon();
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                    tray.Icon = new System.Drawing.Icon(s, 16, 16);
            }
            catch { tray.Icon = System.Drawing.SystemIcons.Application; }
            tray.Text = "Sound Finder 聲音在哪裡";
            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("跳到正在出聲的地方", null, delegate { RequestJump(); });
            menu.Items.Add("跳回原來的畫面", null, delegate { GoBack(); });
            menu.Items.Add("顯示視窗", null, delegate { ShowWindow(); });
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("結束", null, delegate { Exit(); });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) ShowWindow(); };
            tray.Visible = true;
        }

        void ShowWindow()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Anchor();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            if (exiting) return;
            e.Cancel = true;
            Hide();
            if (!balloonShown)
            {
                balloonShown = true;
                try { tray.ShowBalloonTip(4000, "Sound Finder 還在待命", hotkeyOk ? "按 " + HotkeyText() + " 跳到正在出聲的地方。要完全關掉：在這個圖示上按右鍵 → 結束。" : "要完全關掉：在這個圖示上按右鍵 → 結束。", WF.ToolTipIcon.Info); } catch { }
            }
        }

        void Exit()
        {
            exiting = true;
            stop = true;
            try { Win.UnregisterHotKey(new WindowInteropHelper(this).Handle, 1); } catch { }
            try { tray.Visible = false; tray.Dispose(); } catch { }
            Application.Current.Shutdown();
        }

        void LoadSettings()
        {
            top.IsChecked = true;
            follow.IsChecked = false;
            try
            {
                foreach (string line in File.ReadAllLines(settingsPath))
                {
                    if (line == "top=0") top.IsChecked = false;
                    if (line == "follow=1") follow.IsChecked = true;
                    if (line.StartsWith("hotkey="))
                    {
                        string[] hp = line.Substring(7).Split(',');
                        uint m, v;
                        if (hp.Length == 2 && uint.TryParse(hp[0], out m) && uint.TryParse(hp[1], out v) && v > 0 && m < 16) { hkMods = m; hkVk = v; }
                    }
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                File.WriteAllLines(settingsPath, new string[] { "top=" + (top.IsChecked == true ? 1 : 0), "follow=" + (follow.IsChecked == true ? 1 : 0), "hotkey=" + hkMods + "," + hkVk });
            }
            catch { }
        }

        // ---------- 掃描與顯示 ----------

        void ScanLoop()
        {
            while (!stop)
            {
                List<Source> list;
                try { list = finder.Scan(); }
                catch { list = new List<Source>(); }
                try { Dispatcher.BeginInvoke(new Action<List<Source>>(Render), list); } catch { }
                Thread.Sleep(pendingJump ? 250 : 700);
            }
        }

        void RequestJump()
        {
            pendingJump = true;
            pendingScans = 0;
            if (!IsVisible) ShowWindow();
            if (rows.Count > 0) DoPendingJump(); // 清單上已經有：馬上跳
        }

        void Render(List<Source> list)
        {
            scannedOnce = true;
            TrackForeground();
            var seen = new HashSet<string>();
            Row fresh = null;
            foreach (Source s in list)
            {
                if (!seen.Add(s.Key)) continue;
                Row r = null;
                foreach (Row x in rows) if (x.Src.Key == s.Key) { r = x; break; }
                if (r == null)
                {
                    r = new Row();
                    r.Src = s;
                    rows.Add(r);
                    if (fresh == null) fresh = r;
                }
                r.Src = s;
                r.Title = s.Title;
                r.Sub = s.Sub;
                r.Level = Math.Min(1.0, Math.Sqrt(Math.Max(0, s.Peak)) * 1.15);
                if (r.Icon == null) r.Icon = IconFor(s.ExePath);
                r.Refresh();
            }
            for (int i = rows.Count - 1; i >= 0; i--) if (!seen.Contains(rows[i].Src.Key)) rows.RemoveAt(i);

            int tabs = 0;
            foreach (Row r in rows) if (r.Src.IsTab) tabs++;
            if (rows.Count == 0) head.Text = "沒有聲音";
            else if (tabs == rows.Count) head.Text = tabs + " 個分頁正在發出聲音";
            else if (tabs == 0) head.Text = rows.Count + " 個程式正在發出聲音";
            else head.Text = "正在發出聲音：" + tabs + " 個分頁、" + (rows.Count - tabs) + " 個程式";
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (pendingJump)
            {
                if (rows.Count > 0) DoPendingJump();
                else if (++pendingScans >= 5)
                {
                    pendingJump = false;
                    SetStatus("目前沒有分頁或程式在發出聲音，所以沒有跳。", false);
                }
            }
            else if (fresh != null && follow.IsChecked == true && fresh.Src.Hwnd != IntPtr.Zero)
            {
                JumpTo(fresh);
            }
        }

        void DoPendingJump()
        {
            pendingJump = false;
            // 能跳的才算；分頁優先，再來看誰最大聲。連續按快速鍵就輪流。
            var cands = new List<Row>();
            foreach (Row r in rows) if (r.Src.Hwnd != IntPtr.Zero) cands.Add(r);
            if (cands.Count == 0) { SetStatus("正在出聲的是背景程式，沒有視窗可以跳過去。", false); return; }
            cands.Sort(delegate(Row a, Row b)
            {
                if (a.Src.IsTab != b.Src.IsTab) return a.Src.IsTab ? -1 : 1;
                return b.Src.Peak.CompareTo(a.Src.Peak);
            });
            Row target = cands[0];
            Row last = null;
            foreach (Row r in rows) if (r.Jumped) last = r;
            if (last != null && cands.Count > 1)
            {
                cycle = (cands.IndexOf(last) + 1) % cands.Count;
                target = cands[cycle];
            }
            JumpTo(target);
        }

        void TrackForeground()
        {
            IntPtr fg = Win.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != hwndSelf && Win.TitleOf(fg).Length > 0) lastOtherFg = fg;
        }

        /// <summary>使用者原本在用的視窗（按本程式的按鈕時，最前面的是本程式，所以要用記下來的）。</summary>
        IntPtr PrevForeground()
        {
            TrackForeground();
            return lastOtherFg;
        }

        void JumpTo(Row row)
        {
            foreach (Row r in rows) r.Jumped = r == row;
            Source s = row.Src;
            IntPtr prev = PrevForeground();
            SetStatus("正在跳到：" + s.Title, true);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg;
                Back back = null;
                try { msg = Finder.Jump(s, prev, out back); }
                catch (Exception ex) { msg = "跳過去失敗：" + ex.Message; }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetStatus(msg, msg.StartsWith("已跳到"));
                    if (back == null) return;
                    // 連續跳（一分鐘內）算同一趟，回去時回到第一次跳之前的畫面
                    if ((DateTime.UtcNow - lastJumpAt).TotalSeconds > 60) backs.Clear();
                    lastJumpAt = DateTime.UtcNow;
                    backs.Add(back);
                    backBtn.Visibility = Visibility.Visible;
                    lastOtherFg = s.Hwnd;
                }));
            });
        }

        void GoBack()
        {
            if (backs.Count == 0) { backBtn.Visibility = Visibility.Collapsed; return; }
            var list = new List<Back>(backs);
            backs.Clear();
            backBtn.Visibility = Visibility.Collapsed;
            foreach (Row r in rows) r.Jumped = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                // 倒著還原每一次跳動過的分頁和視窗，最後回到第一次跳之前在用的視窗
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    Back b = list[i];
                    if (i > 0) b.Foreground = IntPtr.Zero;
                    try { Finder.Return(b); } catch { }
                }
                IntPtr first = list[0].Foreground;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (first != IntPtr.Zero) lastOtherFg = first;
                    SetStatus("已跳回原來的畫面。", true);
                }));
            });
        }

        void CloseRow(Row row)
        {
            Source s = row.Src;
            bool force = false;
            if (!s.IsTab)
            {
                bool again = (DateTime.UtcNow - row.CloseAsked).TotalSeconds < 30;
                bool noWindow = s.Hwnd == IntPtr.Zero;
                if (again || noWindow)
                {
                    string why = noWindow ? "這個程式沒有視窗，只能直接結束它。" : "剛才已經請它關閉，但它還在出聲。";
                    if (MessageBox.Show(this, why + "\n\n要強制結束「" + s.Title + "」嗎？還沒存檔的內容會不見。", "Sound Finder",
                            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    force = true;
                }
                row.CloseAsked = DateTime.UtcNow;
            }
            DoClose(s, force);
        }

        void DoClose(Source s, bool force)
        {
            IntPtr prev = PrevForeground();
            SetStatus("正在關閉：" + s.Title, true);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg;
                try { msg = Finder.Close(s, force, prev); }
                catch (Exception ex) { msg = "關閉失敗：" + ex.Message; }
                Dispatcher.BeginInvoke(new Action(delegate { SetStatus(msg, msg.StartsWith("已")); }));
            });
        }

        void SetStatus(string text, bool ok)
        {
            lastAction = text;
            status.Text = text;
            status.Foreground = ok ? Frozen("#5EE0A0") : Frozen("#FFB36B");
        }

        void OnClick(object sender, RoutedEventArgs e)
        {
            var b = e.OriginalSource as Button;
            if (b == null) return;
            if ((b.Tag as string) == "back") { GoBack(); return; }
            if ((b.Tag as string) == "hotkey")
            {
                if (capturing) EndCapture("已取消更改快速鍵。", false); else BeginCapture();
                return;
            }
            if ((b.Tag as string) == "jump")
            {
                foreach (Row r in rows) r.Jumped = false;
                RequestJump();
                return;
            }
            var row = b.DataContext as Row;
            if (row == null) return;
            if ((b.Tag as string) == "close") CloseRow(row);
            else JumpTo(row);
        }

        ImageSource IconFor(string exe)
        {
            if (string.IsNullOrEmpty(exe)) exe = Path.Combine(Environment.SystemDirectory, "SndVol.exe");
            ImageSource img;
            if (icons.TryGetValue(exe, out img)) return img;
            try
            {
                using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    img = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    img.Freeze();
                }
            }
            catch { img = null; }
            icons[exe] = img;
            return img;
        }

        // ---------- 測試用：--dump 檔案 ----------

        void Dump()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("HEAD " + head.Text);
                sb.AppendLine("SCAN_MS " + finder.LastScanMs + " scanned=" + scannedOnce + " hotkey=" + hotkeyOk + " (" + HotkeyText() + ")");
                sb.AppendLine("HINT " + hint.Text);
                foreach (Row r in rows)
                    sb.AppendLine("ROW tab=" + r.Src.IsTab + " jumped=" + r.Jumped + " peak=" + r.Src.Peak.ToString("0.0000") + " hwnd=" + r.Src.Hwnd.ToInt64() + " | " + r.Title + " | " + r.Sub);
                sb.AppendLine("ACTION " + lastAction);
                sb.AppendLine("FOREGROUND " + Win.TitleOf(Win.GetForegroundWindow()));
                File.WriteAllText(dumpPath, sb.ToString(), new UTF8Encoding(false));

                var fe = (FrameworkElement)Content;
                double dpi = 96 * 1.5;
                var bmp = new RenderTargetBitmap((int)(ActualWidth * 1.5), (int)(fe.ActualHeight * 1.5) + 2, dpi, dpi, PixelFormats.Pbgra32);
                var dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, fe.ActualHeight + 2));
                    dc.DrawRectangle(new VisualBrush(fe), null, new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                }
                bmp.Render(dv);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (FileStream fs = File.Create(dumpPath + ".png")) enc.Save(fs);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(dumpPath, "DUMP ERROR " + ex); } catch { }
            }
        }
    }
}
