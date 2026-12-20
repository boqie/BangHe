using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BangHe
{
    internal sealed class Program
    {
        const string Settings = @"HKEY_CURRENT_USER\Software\BangHe";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string StartupArgument = "--startup";
        const int DiscoveryGrace = 10;
        readonly int[] limits = { 0, 15, 30, 60, 300, 600, 900, 1200, 1500, 1800, 2700, 3600 };
        readonly Budget chat = new Budget(), videos = new Budget();
        readonly Stopwatch clock = Stopwatch.StartNew();
        Window panel, popup;
        ObjectAnimationUsingKeyFrames gif;
        AnimationLibrary animations;
        string animationName = AnimationLibrary.DefaultName;
        bool changingAnimation;
        double popupSide;
        Forms.NotifyIcon tray;
        MediaPlayer soundPlayer;
        string soundPath, embeddedWave;
        double volume;
        readonly DispatcherTimer soundLimit = new DispatcherTimer();
        volatile bool enabled, block, locked, closeDouyin, closeYouTube;
        volatile int generation;
        bool pending, wakeQueued;
        bool readingAddress;
        IntPtr webWindow;
        string webSite;
        double lastWebRead;
        Watch.WindowEvent windowEvent;
        IntPtr foregroundHook, showHook, activeWindow, activeBrowser;
        double fastUntil, nextProbe, nextChatCheck;
        double channelSeenUntil;
        DispatcherTimer scan;
        bool quitting;
        int total, chatLimit, videosLimit;
        string date;
        readonly ChannelGate channels = new ChannelGate();
        DispatcherTimer timer;
        Forms.ToolStripMenuItem pause;

        static object Resource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".xaml"))
                return XamlReader.Load(stream);
        }

        T Find<T>(string name) where T : class { return (T)panel.FindName(name); }
        static int Read(string name, int fallback)
        {
            object stored = Registry.GetValue(Settings, name, fallback);
            return stored is int ? (int)stored : fallback;
        }
        static void Save(string key, int value) { Registry.SetValue(Settings, key, value); }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("--check")) return Detect() != null ? 0 : 1;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            bool smoke = args.Contains("--smoke");
            bool startInTray = args.Contains(StartupArgument);
            bool first;
            using (var mutex = new Mutex(true, smoke ? @"Local\BangHeCheck" : @"Local\BangHeDesktop", out first))
            {
                if (!first)
                {
                    if (!smoke && !startInTray) MessageBox.Show("棒喝已在运行。请双击任务栏托盘中的猫猫。", "棒喝");
                    return 0;
                }
                var program = new Program();
                program.Start(smoke, startInTray);
                return app.Run();
            }
        }

        void Start(bool smoke, bool startInTray)
        {
            panel = (Window)Resource("Main");
            panel.MaxHeight = SystemParameters.WorkArea.Height - 8;
            Find<Grid>("TitleBar").MouseLeftButtonDown += delegate(object sender, System.Windows.Input.MouseButtonEventArgs args)
            {
                if (args.LeftButton == System.Windows.Input.MouseButtonState.Pressed) panel.DragMove();
            };
            Find<Button>("Minimize").Click += delegate { panel.WindowState = WindowState.Minimized; };
            Find<Button>("HidePanel").Click += delegate { panel.Hide(); };
            SetupAnimations(smoke);
            SetupSlider("SizePercent", 80);
            SetupSlider("Transparency", 10);
            UpdateAppearance();
            Find<Viewbox>("Brand").Child = (Canvas)Resource("Mark");
            var mascot = (Canvas)Resource("Mascot");
            var face = (Canvas)Resource("Mark");
            ((UIElement)face.FindName("Tile")).Visibility = Visibility.Collapsed;
            ((Viewbox)mascot.FindName("Face")).Child = face;
            Find<Viewbox>("Mascot").Child = mascot;
            var nativeIcon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            panel.Icon = Imaging.CreateBitmapSourceFromHIcon(nativeIcon.Handle, Int32Rect.Empty, null);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开棒喝", null, delegate { Open(); });
            pause = new Forms.ToolStripMenuItem();
            pause.Click += delegate { Find<CheckBox>("Enabled").IsChecked = !enabled; };
            menu.Items.Add(pause);
            menu.Items.Add("退出", null, delegate { Quit(); });
            tray = new Forms.NotifyIcon { Icon = nativeIcon, ContextMenuStrip = menu, Visible = !smoke };
            tray.DoubleClick += delegate { Open(); };
            date = DateTime.Today.ToString("yyyyMMdd");
            total = Read("Date", 0) == int.Parse(date) ? Read("Total", 0) : 0;
            SetupSound();
            SetupStartup(RunKey);
            Find<Button>("ManageClose").Click += delegate { Find<RadioButton>("More").IsChecked = true; };
            var main = Find<CheckBox>("Enabled");
            var blockToggle = Find<CheckBox>("Block");
            var douyinToggle = Find<CheckBox>("CloseDouyin");
            var youtubeToggle = Find<CheckBox>("CloseYouTube");
            var startupToggle = Find<CheckBox>("AutoStart");
            AutomationProperties.SetHelpText(startupToggle, (string)((ToolTip)((DockPanel)startupToggle.Parent).ToolTip).Content);
            foreach (var setting in new [] { blockToggle, douyinToggle, youtubeToggle })
                SetupHelp(setting);
            var audio = Find<CheckBox>("Audio");
            main.IsChecked = Read("Enabled", 1) == 1;
            blockToggle.IsChecked = Read("Block", 0) == 1;
            douyinToggle.IsChecked = Read("CloseDouyin", 0) == 1;
            youtubeToggle.IsChecked = Read("CloseYouTube", 0) == 1;
            audio.IsChecked = Read("Audio", 1) == 1;
            foreach (var toggle in new [] { main, blockToggle, douyinToggle, youtubeToggle, audio })
            {
                toggle.Checked += Changed;
                toggle.Unchecked += Changed;
            }
            SetupLimit("Chat", 15);
            SetupLimit("Videos", 30);
            Update();
            Find<Button>("Test").Click += delegate { Play("试打一下，准备好了吗？", new WindowInteropHelper(panel).Handle, false); };
            Find<Button>("Quit").Click += delegate { Quit(); };
            panel.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args)
            {
                if (!quitting) { args.Cancel = true; panel.Hide(); }
            };
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            windowEvent = OnWindowEvent;
            scan = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
            scan.Tick += delegate { ScanChannels(); };
            foregroundHook = Watch.Listen(Watch.Foreground, windowEvent);
            showHook = Watch.Listen(Watch.Show, windowEvent);
            if (smoke)
            {
                enabled = block = false;
                panel.ShowInTaskbar = false;
                panel.ShowActivated = false;
                panel.Opacity = 0;
                panel.Show();
                Play("测试", new WindowInteropHelper(panel).Handle, true);
                timer.Interval = gif.Duration.TimeSpan + TimeSpan.FromSeconds(1);
                timer.Tick += delegate
                {
                    if (foregroundHook == IntPtr.Zero || showHook == IntPtr.Zero || popup != null) Environment.ExitCode = 2;
                    Quit();
                };
            }
            else
            {
                SystemEvents.SessionSwitch += Session;
                channels.Suppress(Watch.MinimizedWechat());
                timer.Tick += Tick;
                if (!startInTray) Open();
            }
            timer.Start();
        }

        void Open() { panel.Show(); panel.WindowState = WindowState.Normal; panel.Activate(); }

        void SetupHelp(CheckBox setting)
        {
            var button = Find<Button>(setting.Name + "Help");
            var tip = (ToolTip)button.ToolTip;
            AutomationProperties.SetHelpText(setting, (string)tip.Content);
            AutomationProperties.SetHelpText(button, (string)tip.Content);
            tip.PlacementTarget = button;
            tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.Click += delegate { tip.IsOpen = true; };
            button.MouseLeave += delegate { tip.IsOpen = false; };
            button.LostKeyboardFocus += delegate { tip.IsOpen = false; };
            button.IsVisibleChanged += delegate { if (!button.IsVisible) tip.IsOpen = false; };
            button.KeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs args)
            {
                if (args.Key == System.Windows.Input.Key.Escape) tip.IsOpen = false;
            };
            panel.Deactivated += delegate { tip.IsOpen = false; };
        }

        static string StartupCommand()
        {
            return "\"" + Assembly.GetExecutingAssembly().Location + "\" " + StartupArgument;
        }

        static string StartupEntry(string key, bool? enable)
        {
            using (var run = enable.HasValue ? Registry.CurrentUser.CreateSubKey(key) : Registry.CurrentUser.OpenSubKey(key))
            {
                if (run == null) return null;
                object existing = run.GetValue("BangHe", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                string command = existing == null ? null : existing.ToString();
                if (command != null && !command.EndsWith("\" " + StartupArgument, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("系统中已有同名启动项，请先检查 Windows 启动设置。");
                if (!enable.HasValue) return command;
                if (enable.Value)
                {
                    if (StartupCommand().Length > 260) throw new InvalidOperationException("程序路径过长，请将棒喝移到较短的路径后重试。");
                    run.SetValue("BangHe", StartupCommand(), RegistryValueKind.String);
                }
                else run.DeleteValue("BangHe", false);
                return run.GetValue("BangHe") as string;
            }
        }

        void SetupStartup(string key)
        {
            var toggle = Find<CheckBox>("AutoStart");
            var hint = Find<TextBlock>("StartupHint");
            string defaultHint = hint.Text;
            try
            {
                string entry = StartupEntry(key, null);
                toggle.IsChecked = entry != null;
                if (entry != null && !string.Equals(entry, StartupCommand(), StringComparison.OrdinalIgnoreCase))
                    hint.Text = "启动项指向其他路径，关闭再开启可改为当前版本";
            }
            catch (Exception error)
            {
                toggle.IsEnabled = false;
                hint.Text = error is InvalidOperationException ? error.Message : "无法读取启动设置，请检查系统权限";
                return;
            }
            toggle.Click += delegate
            {
                bool requested = toggle.IsChecked == true;
                try
                {
                    string entry = StartupEntry(key, requested);
                    if (entry != (requested ? StartupCommand() : null)) throw new IOException("启动设置未生效。");
                    hint.Text = defaultHint;
                }
                catch (Exception error)
                {
                    toggle.IsChecked = !requested;
                    MessageBox.Show(panel, error.Message, "无法更改开机自动启动", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
        }
        void Quit()
        {
            quitting = true;
            enabled = false;
            timer.Stop();
            if (scan != null) scan.Stop();
            if (foregroundHook != IntPtr.Zero) Watch.UnhookWinEvent(foregroundHook);
            if (showHook != IntPtr.Zero) Watch.UnhookWinEvent(showHook);
            SystemEvents.SessionSwitch -= Session;
            tray.Dispose();
            StopSound();
            if (embeddedWave != null)
            {
                try { File.Delete(embeddedWave); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            Application.Current.Shutdown(Environment.ExitCode);
        }

        void Session(object sender, SessionSwitchEventArgs args)
        {
            if (args.Reason == SessionSwitchReason.SessionLock) locked = true;
            if (args.Reason == SessionSwitchReason.SessionUnlock) locked = false;
            generation++;
        }

        static string IntervalLabel(int seconds)
        {
            if (seconds == 0) return "关闭";
            return seconds < 60 ? seconds + " 秒" : seconds / 60 + " 分钟";
        }

        static string UsedLabel(Budget budget)
        {
            int seconds = (int)budget.Used;
            if (seconds < 60) return seconds + " 秒";
            return seconds / 60 + " 分钟" + (seconds % 60 == 0 ? "" : " " + seconds % 60 + " 秒");
        }

        void SetupLimit(string name, int fallbackMinutes)
        {
            var combo = Find<ComboBox>(name);
            combo.ItemsSource = limits.Select(IntervalLabel).ToArray();
            int seconds = Read(name + "Seconds", Read(name, fallbackMinutes) * 60);
            int valueIndex = Array.IndexOf(limits, seconds);
            combo.SelectedIndex = valueIndex < 0 ? Array.IndexOf(limits, fallbackMinutes * 60) : valueIndex;
            combo.SelectionChanged += Changed;
        }

        void Changed(object sender, RoutedEventArgs args)
        {
            var box = sender as CheckBox;
            if (box != null)
            {
                if ((box.Name == "CloseDouyin" || box.Name == "CloseYouTube") && box.IsChecked == true)
                {
                    string target = box.Name == "CloseDouyin" ? "抖音网页标签或抖音客户端主窗口" : "YouTube 网页标签";
                    if (MessageBox.Show(panel, "视频使用时间达到设定间隔时，若当前使用的是" + target +
                        "，将尝试关闭它。未保存的内容可能丢失。若为最后一个标签，浏览器窗口也可能关闭。继续吗？",
                        "开启自动关闭", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                    {
                        box.IsChecked = false;
                        return;
                    }
                }
                if (box.Name == "Block" && box.IsChecked == true &&
                    MessageBox.Show(panel, "好友分享的视频号立即提醒并尝试关闭右侧标签。发现页视频号连续停留 10 秒后，才在本机比对聊天图标并切回聊天，失败则最小化一次。不保存或上传图片。继续吗？",
                    "启用即时关闭", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                {
                    box.IsChecked = false;
                    return;
                }
                Save(box.Name, box.IsChecked == true ? 1 : 0);
                if (box.Name == "Audio")
                {
                    if (box.IsChecked != true) StopSound();
                    return;
                }
            }
            else
            {
                var combo = (ComboBox)sender;
                Save(combo.Name + "Seconds", limits[combo.SelectedIndex]);
            }
            Update();
        }

        void Update()
        {
            bool wasEnabled = enabled;
            bool wasBlocking = block;
            int previousChat = chatLimit, previousVideos = videosLimit;
            enabled = Find<CheckBox>("Enabled").IsChecked == true;
            block = Find<CheckBox>("Block").IsChecked == true;
            closeDouyin = Find<CheckBox>("CloseDouyin").IsChecked == true;
            closeYouTube = Find<CheckBox>("CloseYouTube").IsChecked == true;
            generation++;
            chatLimit = limits[Find<ComboBox>("Chat").SelectedIndex];
            videosLimit = limits[Find<ComboBox>("Videos").SelectedIndex];
            Find<TextBlock>("CloseStatus").Text = videosLimit == 0 ? "视频计时已关闭，不会自动关闭窗口" :
                closeDouyin || closeYouTube ? "到时间自动关闭 " + (closeDouyin && closeYouTube ? "抖音、YouTube" : closeDouyin ? "抖音" : "YouTube") : "到时间只提醒，不关闭视频页面";
            Find<TextBlock>("CloseHint").Text = videosLimit == 0 ? "视频计时已关闭，抖音和 YouTube 的设置暂不生效" :
                "关闭开关后只提醒。TikTok 始终只提醒。";
            if (previousChat != chatLimit) chat.Reset();
            if (previousVideos != videosLimit) videos.Reset();
            if (enabled != wasEnabled)
            {
                chat.Step(clock.Elapsed.TotalSeconds, false, chatLimit);
                videos.Step(clock.Elapsed.TotalSeconds, false, videosLimit);
            }
            if (wasBlocking != block || enabled != wasEnabled)
            {
                channels.Interrupt();
                activeBrowser = IntPtr.Zero;
                nextProbe = 0;
                if (!enabled && scan != null) scan.Stop();
            }
            pause.Text = enabled ? "暂停监督" : "恢复监督";
            tray.Text = enabled ? "棒喝 · 监督中" : "棒喝 · 已暂停";
            Find<TextBlock>("Mood").Text = enabled ? "监督中" : "已暂停";
            Find<TextBlock>("Policy").Text = "发现页视频号 " + DiscoveryGrace + " 秒 · 好友分享立即" + (block ? "拦截" : "提醒");
            ShowChannelStatus(false, "");
            Display(enabled ? "等待目标窗口" : "已暂停所有检测");
        }

        static string Elapsed(Budget budget)
        {
            return string.Format("{0:00}:{1:00}", (int)budget.Used / 60, (int)budget.Used % 60);
        }
        void Display(string activity)
        {
            Find<TextBlock>("Today").Text = total.ToString("D2");
            Find<TextBlock>("Activity").Text = activity;
            Find<TextBlock>("ChatTime").Text = chatLimit == 0 ? "—" : Elapsed(chat);
            Find<TextBlock>("SiteTime").Text = videosLimit == 0 ? "—" : Elapsed(videos);
        }
        void ShowChannelStatus(bool detected, string detail = null)
        {
            channelSeenUntil = detected ? clock.Elapsed.TotalSeconds + 1 : 0;
            var status = Find<TextBlock>("ChannelStatus");
            string text = !enabled || locked ? "已暂停检测" : detected ? "已检测到正在使用视频号" : "未检测到视频号";
            if (status.Text != text)
            {
                status.Text = text;
                Find<System.Windows.Shapes.Ellipse>("ChannelDot").Fill = detected ? Brushes.SeaGreen : Brushes.DarkGray;
                detail = detail ?? "";
            }
            if (detail != null) Find<TextBlock>("Result").Text = detail;
        }

        static string Detect()
        {
            string result = null;
            Watch.EnumWindows(delegate(IntPtr handle, IntPtr unused)
            {
                try
                {
                    var match = Watch.Channels(handle);
                    if (match != null)
                        result = match.Shared ? "已识别分享的视频号 · 未操作" : "已识别发现页视频号 · 未操作";
                }
                catch (Exception) { return true; }
                return result == null;
            }, IntPtr.Zero);
            return result;
        }

        void OnWindowEvent(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (wakeQueued || !enabled || locked || window == IntPtr.Zero || objectId != 0 || childId != 0) return;
            if (type == Watch.Show && (activeWindow == IntPtr.Zero || !Watch.Attached(activeWindow, window))) return;
            wakeQueued = true;
            panel.Dispatcher.BeginInvoke(new Action(delegate
            {
                wakeQueued = false;
                if (!enabled || locked) return;
                var handle = Watch.GetForegroundWindow();
                Observe(handle, Watch.IsWechat(Watch.AppName(handle)));
            }));
        }

        string VideoActivity(string app, IntPtr handle, double now)
        {
            bool web = app == "chrome" || app == "msedge";
            if (!web || webWindow != handle || videosLimit <= 0)
            {
                webSite = null;
                webWindow = web ? handle : IntPtr.Zero;
            }
            if (videosLimit <= 0) return "";
            if (!web) return Watch.IsVideoApp(app, handle) ? "抖音客户端" : "";
            if (!readingAddress)
            {
                int request = generation;
                readingAddress = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string site = Watch.ActiveVideoSite(handle);
                    panel.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        readingAddress = false;
                        if (generation != request || handle != webWindow || handle != Watch.GetForegroundWindow()) return;
                        webSite = site;
                        lastWebRead = clock.Elapsed.TotalSeconds;
                    }));
                });
            }
            if (webSite != null && now - lastWebRead < 1.2) return webSite;
            return Watch.IsVideoApp(app, handle) ? "视频网页" : "";
        }

        void Tick(object sender, EventArgs args)
        {
            if (!enabled || locked)
            {
                ShowChannelStatus(false);
                return;
            }
            if (channelSeenUntil > 0 && clock.Elapsed.TotalSeconds >= channelSeenUntil)
                ShowChannelStatus(false);
            if (date != DateTime.Today.ToString("yyyyMMdd")) { date = DateTime.Today.ToString("yyyyMMdd"); total = 0; }
            var handle = Watch.GetForegroundWindow();
            var app = Watch.AppName(handle);
            bool wechat = Watch.IsWechat(app);
            double now = clock.Elapsed.TotalSeconds;
            string video = VideoActivity(app, handle, now);
            if (chat.Step(now, wechat, chatLimit))
                Hit("微信已用 " + UsedLabel(chat), handle);
            if (videos.Step(now, video != "", videosLimit))
            {
                Hit("已经刷了 " + UsedLabel(videos) + " 啦！", handle);
                CloseVideo(handle, app, video);
            }
            Observe(handle, wechat);
            Display(wechat ? (channelSeenUntil > 0 ? "当前 · 微信视频号" : "当前 · 微信") : video != "" ? "当前 · " + video : "等待目标窗口");
        }

        void CloseVideo(IntPtr handle, string app, string video)
        {
            if (!Watch.CloseAllowed(video, closeDouyin, closeYouTube)) return;
            int request = generation;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool sent = Watch.RequestVideoClose(handle, app, video, () =>
                    enabled && !locked && generation == request && Watch.CloseAllowed(video, closeDouyin, closeYouTube));
                panel.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (generation == request && enabled && !locked)
                        Find<TextBlock>("CloseStatus").Text = sent ? "已请求关闭 · " + video : "未确认当前目标 · 本次只提醒";
                }));
            });
        }

        void Observe(IntPtr handle, bool wechat)
        {
            if (activeWindow != handle || !wechat) ShowChannelStatus(false);
            if (!wechat)
            {
                scan.Stop();
                channels.Interrupt();
                activeWindow = IntPtr.Zero;
                return;
            }
            if (activeWindow != handle)
            {
                channels.Interrupt();
                activeWindow = handle;
                nextProbe = 0;
                fastUntil = clock.Elapsed.TotalSeconds + 4;
            }
            scan.Start();
            ScanChannels();
        }

        void ScanChannels()
        {
            if (!enabled || locked || activeWindow == IntPtr.Zero || activeWindow != Watch.GetForegroundWindow()) return;
            IntPtr handle = activeWindow;
            IntPtr browser = Watch.Browser(handle);
            double now = clock.Elapsed.TotalSeconds;
            if (browser != activeBrowser)
            {
                if (browser == IntPtr.Zero || activeBrowser == IntPtr.Zero) channels.Interrupt();
                activeBrowser = browser;
                nextProbe = 0;
                fastUntil = now + 4;
            }
            if (browser == IntPtr.Zero)
            {
                ShowChannelStatus(false);
                if (Watch.Restored(handle)) channels.LeftSharedPanel();
                if (!channels.IsSuppressed(handle) || !Watch.Restored(handle)) return;
                if (block && now >= nextChatCheck)
                {
                    nextChatCheck = now + 0.25;
                    if (ChatTab.Selected(handle))
                    {
                        channels.Suppress(IntPtr.Zero);
                        ShowChannelStatus(false, "已回到聊天");
                        return;
                    }
                }
                channels.ObserveExit(handle, true, now);
                return;
            }
            if (pending || now < nextProbe) return;
            nextProbe = now < fastUntil ? now + 0.07 : now + 0.25;
            int request = generation;
            pending = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool found = false, otherPage = false, announced = false, returnedToChat = false, sharedClosed = false;
                string result = null;
                IntPtr matchedBrowser = IntPtr.Zero;
                Func<bool> current = () => request == generation && enabled && block && !locked
                    && handle == Watch.GetForegroundWindow() && Watch.Attached(handle, matchedBrowser);
                try
                {
                    var target = Watch.Channels(handle, out otherPage, block);
                    found = target != null;
                    if (found)
                    {
                        matchedBrowser = target.BrowserHandle;
                        panel.Dispatcher.Invoke(new Action(delegate
                        {
                            if (generation != request || !enabled || locked || handle != Watch.GetForegroundWindow()
                                || !Watch.Attached(handle, matchedBrowser)) return;
                            if (!channels.Ready(handle, matchedBrowser, target.Shared, clock.Elapsed.TotalSeconds, DiscoveryGrace))
                            {
                                ShowChannelStatus(true, !target.Shared && !channels.IsSuppressed(handle)
                                    ? channels.Remaining(clock.Elapsed.TotalSeconds, DiscoveryGrace) + " 秒后棒喝" : null);
                                return;
                            }
                            announced = true;
                            ShowChannelStatus(true, block ? "正在拦截…" : "已提醒");
                            Hit(target.Shared ? "朋友只发了一条！" : "视频号，打住！", handle);
                        }));
                        if (announced && target.Shared && current())
                        {
                            if (target.ClosePage(current))
                            {
                                Thread.Sleep(250);
                                bool changed;
                                var remaining = Watch.Channels(handle, out changed);
                                sharedClosed = !Watch.Attached(handle, matchedBrowser) || changed || (remaining != null && !remaining.Shared);
                                result = sharedClosed ? "已关闭分享的视频号" : "已请求关闭";
                            }
                        }
                        else if (announced && current())
                        {
                            bool invoked = false, switched = false;
                            try
                            {
                                invoked = target.ClosePage(current);
                                if (!invoked) switched = ChatTab.Select(target, current);
                            }
                            catch (Exception) { }
                            if (switched)
                            {
                                for (int step = 0; step < 12 && handle == Watch.GetForegroundWindow(); step++)
                                {
                                    Thread.Sleep(70);
                                    if (!ChatTab.Selected(handle)) continue;
                                    returnedToChat = true;
                                    break;
                                }
                            }
                            else if (invoked) Thread.Sleep(450);
                            if (returnedToChat)
                                result = "已切回聊天";
                            else if (!Watch.Attached(handle, matchedBrowser))
                                result = "已离开视频号";
                            else if (current())
                            {
                                var confirmed = Watch.Channels(handle);
                                if (!target.IconOnly && confirmed != null && !confirmed.Shared && confirmed.BrowserHandle == matchedBrowser
                                    && Automation.Compare(target.Document, confirmed.Document)
                                    && confirmed.Minimize(current))
                                    result = "已请求最小化微信";
                                else if (confirmed == null)
                                    result = "已提醒";
                            }
                        }
                    }
                }
                catch (Exception) { otherPage = false; }
                panel.Dispatcher.BeginInvoke(new Action(delegate
                {
                    pending = false;
                    if (generation != request || !enabled || locked) return;
                    if (returnedToChat) channels.Suppress(IntPtr.Zero);
                    if (sharedClosed || (otherPage && activeBrowser == browser)) channels.LeftSharedPanel();
                    if (!found && otherPage && activeBrowser == browser) channels.ClearDiscovery();
                    if (handle != Watch.GetForegroundWindow() || activeWindow != handle) return;
                    if (activeBrowser == browser && Watch.Browser(handle) == browser)
                    {
                        channels.ObserveExit(handle, otherPage, clock.Elapsed.TotalSeconds);
                        if (!found && otherPage) ShowChannelStatus(false);
                    }
                    if (announced && block)
                    {
                        bool stillVisible = !returnedToChat && !sharedClosed && Watch.Restored(handle) && Watch.Attached(handle, matchedBrowser);
                        ShowChannelStatus(stillVisible, result ?? "本次仅提醒");
                    }
                }));
            });
        }

        void Hit(string message, IntPtr handle)
        {
            total++;
            Save("Date", int.Parse(date)); Save("Total", total);
            Play(message, handle, false);
        }


        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr handle, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr handle, int index, int style);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle, IntPtr after, int left, int top, int width, int height, uint flags);

        void SetupSound()
        {
            var slider = Find<Slider>("Volume");
            slider.Value = Read("Volume", 100);
            SetVolume(slider.Value);
            slider.ValueChanged += delegate
            {
                SetVolume(slider.Value);
                Save("Volume", (int)slider.Value);
            };
            soundPath = Registry.GetValue(Settings, "SoundPath", "") as string ?? "";
            ShowSoundName();
            soundLimit.Tick += delegate { StopSound(); };
            Find<Button>("ChooseSound").Click += delegate
            {
                var picker = new OpenFileDialog { Title = "选择本地棒喝音效", Filter = "音效 (*.mp3;*.wav)|*.mp3;*.wav" };
                if (picker.ShowDialog(panel) != true) return;
                if (!Available(picker.FileName))
                {
                    MessageBox.Show(panel, "请选择本机上的 MP3 或 WAV 文件。", "棒喝");
                    return;
                }
                SetSound(picker.FileName);
            };
            Find<Button>("DefaultSound").Click += delegate { SetSound(""); };
            Find<Button>("PreviewSound").Click += delegate
            {
                if (soundLimit.IsEnabled) StopSound();
                else PlaySound(true);
            };
        }

        void SetVolume(double percent)
        {
            volume = percent / 100;
            Find<TextBlock>("VolumeValue").Text = percent + "%";
            if (soundPlayer != null) soundPlayer.Volume = volume;
        }

        static bool Available(string path)
        {
            Uri uri;
            return Uri.TryCreate(path, UriKind.Absolute, out uri) && uri.IsFile && !uri.IsUnc
                && (path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                && File.Exists(path);
        }

        void SetSound(string path)
        {
            StopSound();
            soundPath = path;
            Registry.SetValue(Settings, "SoundPath", path);
            ShowSoundName();
        }

        void ShowSoundName()
        {
            var label = Find<TextBlock>("SoundName");
            label.Text = soundPath == "" ? "默认 · 12月20日" : Available(soundPath) ? Path.GetFileName(soundPath) : "文件不可用 · 使用默认";
            label.ToolTip = soundPath == "" ? "内置音效" : soundPath;
        }

        void StopSound()
        {
            soundLimit.Stop();
            Find<Button>("PreviewSound").Content = "试听";
            var player = soundPlayer;
            soundPlayer = null;
            if (player != null) player.Close();
        }

        void PlaySound(bool preview)
        {
            StopSound();
            ShowSoundName();
            if (preview) Find<Button>("PreviewSound").Content = "停止";
            soundLimit.Interval = preview ? TimeSpan.FromSeconds(30) : gif.Duration.TimeSpan;
            soundLimit.Start();
            OpenSound(Available(soundPath) ? soundPath : null);
        }

        string EmbeddedWave()
        {
            if (embeddedWave == null)
                embeddedWave = Path.Combine(Path.GetTempPath(), "BangHe-" + Guid.NewGuid().ToString("N") + ".wav");
            if (!File.Exists(embeddedWave))
            {
                using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("Bonk.wav"))
                using (var output = new FileStream(embeddedWave, FileMode.CreateNew, FileAccess.Write))
                    input.CopyTo(output);
            }
            return embeddedWave;
        }

        void OpenSound(string path)
        {
            var player = new MediaPlayer { Volume = volume };
            soundPlayer = player;
            player.MediaEnded += delegate { if (soundPlayer == player) StopSound(); };
            player.MediaFailed += delegate { if (soundPlayer == player) SoundFailed(path); };
            try
            {
                player.Open(new Uri(path ?? EmbeddedWave()));
                player.Play();
            }
            catch (Exception) { SoundFailed(path); }
        }

        void SoundFailed(string path)
        {
            if (path == null)
            {
                StopSound();
                Find<TextBlock>("SoundName").Text = "音效播放失败";
                return;
            }
            var failed = soundPlayer;
            soundPlayer = null;
            failed.Close();
            Find<TextBlock>("SoundName").Text = "解码失败 · 使用默认";
            OpenSound(null);
        }

        void SetupAnimations(bool smoke)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BangHe", "Animations");
            animations = new AnimationLibrary(folder);
            gif = animations.Load(AnimationLibrary.DefaultName);
            var portrait = Find<Image>("Portrait");
            portrait.IsVisibleChanged += delegate { PreviewAnimation(); };
            PreviewAnimation();
            var list = Find<ComboBox>("AnimationList");
            try { list.ItemsSource = animations.Names(); }
            catch (Exception) { list.ItemsSource = new[] { AnimationLibrary.DefaultName }; }
            list.SelectedIndex = 0;
            list.SelectionChanged += async delegate
            {
                string selected = list.SelectedItem as string;
                if (!changingAnimation && selected != null && selected != animationName)
                    await ChangeAnimation(selected, false);
            };
            Find<Button>("ImportGif").Click += async delegate
            {
                var picker = new OpenFileDialog { Title = "导入本地 GIF 动画", Filter = "GIF 动画 (*.gif)|*.gif" };
                if (picker.ShowDialog(panel) == true) await ChangeAnimation(picker.FileName, true);
            };
            Find<Button>("RemoveGif").Click += delegate
            {
                if (animationName == AnimationLibrary.DefaultName || changingAnimation) return;
                if (MessageBox.Show(panel, "从本机动画库移除「" + animationName + "」并切回默认动画？",
                    "移除动画", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
                try
                {
                    animations.Remove(animationName);
                    ActivateAnimation(AnimationLibrary.DefaultName, animations.Load(AnimationLibrary.DefaultName));
                    list.ItemsSource = animations.Names();
                    list.SelectedIndex = 0;
                }
                catch (Exception error) { MessageBox.Show(panel, error.Message, "无法移除动画"); }
            };
            if (!smoke)
            {
                string saved = Registry.GetValue(Settings, "Animation", "") as string;
                if (saved != null && list.Items.Contains(saved))
                    panel.Dispatcher.BeginInvoke(new Action(delegate { list.SelectedItem = saved; }));
            }
        }

        void PreviewAnimation()
        {
            var portrait = Find<Image>("Portrait");
            portrait.BeginAnimation(Image.SourceProperty, null);
            portrait.Source = (ImageSource)gif.KeyFrames[0].Value;
            if (!portrait.IsVisible) return;
            var preview = gif.Clone();
            preview.RepeatBehavior = RepeatBehavior.Forever;
            portrait.BeginAnimation(Image.SourceProperty, preview);
        }

        void ActivateAnimation(string name, ObjectAnimationUsingKeyFrames next)
        {
            Registry.SetValue(Settings, "Animation", name);
            animationName = name;
            gif = next;
            PreviewAnimation();
            Find<Button>("RemoveGif").IsEnabled = name != AnimationLibrary.DefaultName;
        }

        async Task ChangeAnimation(string selected, bool import)
        {
            var list = Find<ComboBox>("AnimationList");
            var button = Find<Button>("ImportGif");
            changingAnimation = true;
            list.IsEnabled = button.IsEnabled = Find<Button>("RemoveGif").IsEnabled = false;
            button.Content = "加载中…";
            try
            {
                string name = selected;
                var next = await Task.Run(delegate
                {
                    if (!import) return animations.Load(selected);
                    ObjectAnimationUsingKeyFrames loaded;
                    name = animations.Import(selected, out loaded);
                    return loaded;
                });
                if (quitting) return;
                if (import) list.ItemsSource = animations.Names();
                ActivateAnimation(name, next);
            }
            catch (Exception error)
            {
                string message = error is InvalidDataException ? error.Message : "无法加载 GIF，请确认文件完整且可读取。";
                if (panel.IsVisible) MessageBox.Show(panel, message, "未切换动画");
            }
            finally
            {
                list.SelectedItem = animationName;
                list.ToolTip = animationName;
                button.Content = "导入 GIF";
                list.IsEnabled = button.IsEnabled = true;
                Find<Button>("RemoveGif").IsEnabled = animationName != AnimationLibrary.DefaultName;
                changingAnimation = false;
            }
        }

        void SetupSlider(string name, int fallback)
        {
            var slider = Find<Slider>(name);
            slider.Value = Read(name, fallback);
            slider.ValueChanged += delegate
            {
                Save(name, (int)slider.Value);
                UpdateAppearance();
            };
        }

        void UpdateAppearance()
        {
            double size = Find<Slider>("SizePercent").Value;
            double transparency = Find<Slider>("Transparency").Value;
            Find<TextBlock>("SizeValue").Text = size + "%";
            Find<TextBlock>("TransparencyValue").Text = transparency + "%";
            var portrait = Find<Image>("Portrait");
            portrait.Height = portrait.Width = 108 * size / 100;
            portrait.Opacity = 1 - transparency / 100;
            if (popup == null) return;
            popup.Opacity = portrait.Opacity;
            var scene = (Grid)popup.Content;
            var image = (Image)scene.Children[0];
            image.Height = image.Width = popupSide * size / 100;
            ((Border)scene.Children[1]).Margin = new Thickness(0, 0, 0, (popupSide - image.Height) / 2 + 8);
        }

        void Play(string message, IntPtr handle, bool silent)
        {
            if (popup != null) popup.Close();
            var area = Forms.Screen.FromHandle(handle).WorkingArea;
            var source = HwndSource.FromHwnd(new WindowInteropHelper(panel).EnsureHandle());
            double dpi = source.CompositionTarget.TransformToDevice.M11;
            int side = Math.Min(area.Width, area.Height);
            popupSide = side / dpi;
            var image = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var title = new Border { CornerRadius = new CornerRadius(22), Background = new SolidColorBrush(Color.FromRgb(42,35,30)),
                Padding = new Thickness(20,9,20,9), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock { Text = message, Foreground = Brushes.White, FontSize = 21, FontWeight = FontWeights.Bold } };
            var scene = new Grid();
            scene.Children.Add(image);
            scene.Children.Add(title);
            var window = new Window { Width = popupSide, Height = popupSide, WindowStyle = WindowStyle.None, ShowActivated = false,
                AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true,
                IsHitTestVisible = false, Content = scene, ResizeMode = ResizeMode.NoResize, Opacity = 0 };
            popup = window;
            window.SourceInitialized += delegate
            {
                var hwnd = new WindowInteropHelper(window).Handle;
                SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x08000000 | 0x20 | 0x80);
            };
            window.Show();
            SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, area.Left + (area.Width - side) / 2,
                area.Top + (area.Height - side) / 2, 0, 0, 0x15);
            UpdateAppearance();
            var playback = gif.Clone();
            playback.Completed += delegate { if (popup == window) { popup = null; window.Close(); } };
            image.BeginAnimation(Image.SourceProperty, playback);
            if (!silent && Find<CheckBox>("Audio").IsChecked == true) PlaySound(false);
        }
    }
}
