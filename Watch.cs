using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace BangHe
{
    internal sealed class ChannelGate
    {
        private IntPtr suppressedWindow;
        private double awaySince = -1;
        private double lastSample = -1;
        private double discoverySince = -1;
        private double lastDiscovery = -1;
        private IntPtr sharedBrowser;

        public void ClearDiscovery()
        {
            discoverySince = lastDiscovery = -1;
        }

        public int Remaining(double now, int graceSeconds)
        {
            return Math.Max(0, (int)Math.Ceiling(graceSeconds - (now - discoverySince)));
        }

        public bool Ready(IntPtr window, IntPtr browser, bool shared, double now, int graceSeconds)
        {
            if (shared)
            {
                ClearDiscovery();
                if (sharedBrowser == browser) return false;
                sharedBrowser = browser;
                return true;
            }
            sharedBrowser = IntPtr.Zero;
            if (IsSuppressed(window)) return false;
            if (discoverySince < 0 || now - lastDiscovery > 2) discoverySince = now;
            lastDiscovery = now;
            if (now - discoverySince < graceSeconds) return false;
            Suppress(window);
            return true;
        }

        public void LeftSharedPanel()
        {
            sharedBrowser = IntPtr.Zero;
        }

        public void Suppress(IntPtr window)
        {
            suppressedWindow = window;
            Interrupt();
        }

        public void Interrupt()
        {
            awaySince = lastSample = -1;
            ClearDiscovery();
        }

        public bool IsSuppressed(IntPtr window)
        {
            return window != IntPtr.Zero && window == suppressedWindow;
        }

        public bool ObserveExit(IntPtr window, bool confirmedAway, double now)
        {
            if (!IsSuppressed(window) || !confirmedAway)
            {
                awaySince = lastSample = -1;
                return false;
            }
            if (awaySince < 0 || now - lastSample > 0.8) awaySince = now;
            lastSample = now;
            if (now - awaySince < 2) return false;
            suppressedWindow = IntPtr.Zero;
            Interrupt();
            return true;
        }
    }

    internal sealed class Budget
    {
        public double Used;
        private double last = -10000;
        private double next;
        private bool continuous;

        public void Reset() { last = -10000; Used = next = 0; continuous = false; }

        public bool Step(double now, bool active, int seconds)
        {
            double elapsed = now - last;
            if (elapsed >= 300) Reset();
            if (!active || seconds <= 0) { continuous = false; return false; }
            if (continuous && elapsed > 0 && elapsed <= 2) Used += elapsed;
            continuous = true;
            last = now;
            if (next == 0) next = seconds;
            if (Used < next) return false;
            next += seconds;
            return true;
        }

    }

    internal static class Watch
    {
        internal delegate void WindowEvent(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WindowEvent handler, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        public const uint Foreground = 3, Show = 0x8002;

        public static IntPtr Listen(uint type, WindowEvent handler)
        {
            const uint skipOwnProcess = 2;
            return SetWinEventHook(type, type, IntPtr.Zero, handler, 0, 0, skipOwnProcess);
        }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr handle, out int process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr handle, StringBuilder text, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr handle, StringBuilder text, int length);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle, int command);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr handle, uint message, IntPtr param, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr handle, uint flag);
        internal delegate bool EnumCallback(IntPtr handle, IntPtr data);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumCallback callback, IntPtr data);

        public static string AppName(IntPtr handle)
        {
            int pid;
            if (handle == IntPtr.Zero || GetWindowThreadProcessId(handle, out pid) == 0) return "";
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return process.ProcessName.ToLowerInvariant();
            }
            catch (Exception) { return ""; }
        }

        public static bool IsWechat(string name)
        {
            return name == "weixin" || name == "wechat" || name == "wechatappex";
        }

        public static bool IsVideoApp(string app, IntPtr handle)
        {
            if (app == "douyin" || app == "抖音") return true;
            if (app != "chrome" && app != "msedge") return false;
            var text = new StringBuilder(1024);
            GetWindowText(handle, text, text.Capacity);
            return IsVideoTitle(text.ToString());
        }

        public static bool IsVideoTitle(string title)
        {
            return Regex.IsMatch(title, @"(?:^(?:\(\d+\)\s*)?|[|｜—–·-]\s*)(?:YouTube(?: Shorts)?|TikTok|抖音(?:网页版|精选(?:电脑版|网页版)?|直播)?|Douyin)(?=\s*(?:$|[|｜—–·-]))", RegexOptions.IgnoreCase);
        }

        public static string VideoHost(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return null;
            if (!address.Contains("://")) address = "https://" + address;
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri)) return null;
            if ((uri.Scheme != "https" && uri.Scheme != "http") || uri.UserInfo.Length != 0) return "";
            var host = uri.Host.TrimEnd('.');
            foreach (var domain in new [] { "douyin.com", "youtube.com", "tiktok.com", "youtu.be" })
            {
                if (host == domain || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                    return domain == "douyin.com" ? "抖音网页版" : domain == "tiktok.com" ? "TikTok" : "YouTube";
            }
            return "";
        }

        static IntPtr addressWindow;
        static AutomationElement addressBar;

        static AutomationElement FindAddressBar(AutomationElement root)
        {
            return root.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ClassNameProperty, "OmniboxViewViews")));
        }

        static string ReadAddress(AutomationElement bar)
        {
            object pattern;
            if (bar == null || bar.Current.IsOffscreen || bar.Current.HasKeyboardFocus
                || !bar.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)) return null;
            return ((ValuePattern)pattern).Current.Value;
        }

        public static string ActiveVideoSite(IntPtr handle)
        {
            try
            {
                if (GetForegroundWindow() != handle) return null;
                if (addressWindow != handle || addressBar == null)
                {
                    addressWindow = handle;
                    addressBar = FindAddressBar(AutomationElement.FromHandle(handle));
                }
                return VideoHost(ReadAddress(addressBar));
            }
            catch (Exception)
            {
                addressBar = null;
                return null;
            }
        }

        public static bool CloseAllowed(string video, bool douyin, bool youtube)
        {
            return (douyin && (video == "抖音网页版" || video == "抖音客户端"))
                || (youtube && video == "YouTube");
        }

        public static bool CanCloseAddress(string address, string video)
        {
            if (string.IsNullOrWhiteSpace(address) || VideoHost(address) != video) return false;
            if (!address.Contains("://")) address = "https://" + address;
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || !uri.IsDefaultPort) return false;
            string host = uri.Host.TrimEnd('.');
            if (video == "抖音网页版") return host == "douyin.com" || host == "www.douyin.com" || host == "live.douyin.com";
            return video == "YouTube" && (host == "youtube.com" || host == "www.youtube.com" ||
                host == "m.youtube.com" || host == "youtu.be");
        }

        static AutomationElement SelectedTab(AutomationElement root)
        {
            return root.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                new PropertyCondition(AutomationElement.ClassNameProperty, "Tab"),
                new PropertyCondition(SelectionItemPattern.IsSelectedProperty, true)));
        }

        public static bool RequestVideoClose(IntPtr handle, string app, string video, Func<bool> enabled)
        {
            try
            {
                if (!enabled() || handle != GetForegroundWindow() || !Restored(handle) || app != AppName(handle)) return false;
                if (video == "抖音客户端" && (app == "douyin" || app == "抖音"))
                {
                    int pid;
                    GetWindowThreadProcessId(handle, out pid);
                    using (var process = Process.GetProcessById(pid))
                    {
                        const uint closeWindow = 0x0010;
                        return process.MainWindowHandle == handle && enabled() && GetForegroundWindow() == handle
                            && PostMessage(handle, closeWindow, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                if (app != "chrome" && app != "msedge") return false;
                var root = AutomationElement.FromHandle(handle);
                var bar = FindAddressBar(root);
                string address = ReadAddress(bar);
                if (!CanCloseAddress(address, video)) return false;
                var tab = SelectedTab(root);
                if (tab == null || tab.Current.IsOffscreen || tab.Current.ProcessId != root.Current.ProcessId) return false;
                var button = Child(tab, "TabCloseButton");
                object pattern;
                if (button == null || button.Current.ControlType != ControlType.Button || !button.Current.IsEnabled
                    || button.Current.IsOffscreen || !button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return false;
                if (!Automation.Compare(tab, SelectedTab(root)) || ReadAddress(bar) != address
                    || !enabled() || GetForegroundWindow() != handle) return false;
                ((InvokePattern)pattern).Invoke();
                return true;
            }
            catch (Exception) { return false; }
        }

        public static bool ValidUrl(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == "https"
                && uri.IsDefaultPort && uri.UserInfo == "" && uri.Host == "channels.weixin.qq.com";
        }

        static AutomationElement Child(AutomationElement parent, string cls)
        {
            if (parent == null) return null;
            return parent.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, cls));
        }

        static bool Visible(AutomationElement element, int pid, ControlType type, string name)
        {
            if (element == null) return false;
            var info = element.Current;
            return info.ProcessId == pid && info.ControlType == type && info.Name == name && !info.IsOffscreen && info.IsEnabled;
        }

        internal sealed class Match
        {
            public IntPtr Handle, BrowserHandle;
            public AutomationElement Document, Button, Label, BrowserView;
            public int Pid;
            public bool Shared, IconOnly;

            public bool Valid()
            {
                if (!Attached(Handle, BrowserHandle)) return false;
                if (IconOnly) return ChatTab.DiscoverySelected(Handle);
                if (Shared && (!Visible(Label, Pid, ControlType.Text, "视频号")
                    || !BrowserView.Current.BoundingRectangle.Contains(Label.Current.BoundingRectangle))) return false;
                if (!Visible(Document, Pid, ControlType.Document, "视频号") || Document.Current.AutomationId != "RootWebArea") return false;
                object pattern;
                return Document.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)
                    && ValidUrl(((ValuePattern)pattern).Current.Value);
            }

            public bool HasCloseButton()
            {
                if (!Visible(Label, Pid, ControlType.Text, "视频号")
                    || !Visible(Button, Pid, ControlType.Button, "关闭")
                    || Button.Current.ClassName != "ImageButton") return false;
                var button = Button.Current.BoundingRectangle;
                return !button.IsEmpty && button.Width > 0 && button.Height > 0
                    && BrowserView.Current.BoundingRectangle.Contains(button)
                    && BrowserView.Current.BoundingRectangle.Contains(Label.Current.BoundingRectangle);
            }

            public bool ClosePage(Func<bool> enabled)
            {
                object pattern;
                if (!HasCloseButton() || !Button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern) || !Valid()
                    || Handle != GetForegroundWindow() || !enabled()) return false;
                ((InvokePattern)pattern).Invoke();
                return true;
            }

            public bool Minimize(Func<bool> enabled)
            {
                const int minimize = 6;
                return !IconOnly && Valid() && enabled() && GetForegroundWindow() == Handle && ShowWindowAsync(Handle, minimize);
            }
        }

        public static bool Restored(IntPtr handle)
        {
            return IsWindowVisible(handle) && !IsIconic(handle);
        }

        public static IntPtr MinimizedWechat()
        {
            IntPtr result = IntPtr.Zero;
            EnumWindows(delegate(IntPtr window, IntPtr unused)
            {
                if (IsIconic(window) && IsWechat(AppName(window))
                    && FindWindowEx(window, IntPtr.Zero, "Chrome_WidgetWin_0", null) != IntPtr.Zero)
                    result = window;
                return result == IntPtr.Zero;
            }, IntPtr.Zero);
            return result;
        }

        public static IntPtr Browser(IntPtr handle)
        {
            if (!Restored(handle)) return IntPtr.Zero;
            IntPtr browser = IntPtr.Zero;
            while ((browser = FindWindowEx(handle, browser, "Chrome_WidgetWin_0", null)) != IntPtr.Zero)
            {
                if (IsWindowVisible(browser)) return browser;
            }
            return IntPtr.Zero;
        }

        public static bool Attached(IntPtr handle, IntPtr browser)
        {
            return browser != IntPtr.Zero && Restored(handle) && IsWindowVisible(browser) && GetAncestor(browser, 2) == handle;
        }

        public static Match Channels(IntPtr handle)
        {
            bool otherPage;
            return Channels(handle, out otherPage);
        }

        public static Match Channels(IntPtr handle, out bool otherPage, bool allowIcons = false)
        {
            otherPage = false;
            if (!Restored(handle) || !IsWechat(AppName(handle))) return null;
            var cls = new StringBuilder(128);
            GetClassName(handle, cls, cls.Capacity);
            if (!Regex.IsMatch(cls.ToString(), @"^Qt\d+QWindowIcon$")) return null;
            var browser = IntPtr.Zero;
            var candidate = IntPtr.Zero;
            while ((browser = FindWindowEx(handle, browser, "Chrome_WidgetWin_0", null)) != IntPtr.Zero)
            {
                if (!Attached(handle, browser) || AppName(browser) != "wechatappex") continue;
                if (candidate == IntPtr.Zero) candidate = browser;
                try
                {
                    bool other;
                    var match = InspectBrowser(handle, browser, out other);
                    if (match != null) { otherPage = false; return match; }
                    otherPage |= other;
                }
                catch (ElementNotAvailableException) { }
            }
            if (allowIcons && candidate != IntPtr.Zero && ChatTab.DiscoverySelected(handle))
            {
                otherPage = false;
                return new Match { Handle = handle, BrowserHandle = candidate, IconOnly = true };
            }
            return null;
        }

        static Match InspectBrowser(IntPtr handle, IntPtr browser, out bool otherPage)
        {
            otherPage = false;
            int pid;
            GetWindowThreadProcessId(browser, out pid);
            var browserView = AutomationElement.FromHandle(browser);
            var view = browserView;
            foreach (string part in new [] { "RootView", "NonClientView", "GlassBrowserFrameView", "BrowserView", "BoxLayoutView" })
            {
                view = Child(view, part);
                if (view == null) return null;
            }
            var header = Child(view, "TopContainerView");
            var row = Child(Child(header, "TabStripRegionView"), "DropDownTabRowView");
            if (header != null && row == null) return null;
            var label = Child(row ?? view, "Label");
            if (row != null && !Visible(label, pid, ControlType.Text, "视频号"))
            {
                otherPage = label != null && !label.Current.IsOffscreen && label.Current.Name.Length > 0;
                return null;
            }
            var content = Child(Child(view, "BoxLayoutView"), "BrowserContentsContainerView");
            if (content == null || GetAncestor(browser, 2) != handle) return null;
            var document = content.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "RootWebArea"));
            var result = new Match { Handle = handle, BrowserHandle = browser, Document = document, BrowserView = browserView, Pid = pid,
                Shared = row != null, Label = label };
            if (label != null) result.Button = TreeWalker.ControlViewWalker.GetNextSibling(label);
            if (!result.Valid())
            {
                object pattern;
                Uri uri;
                if (document != null && document.Current.ControlType == ControlType.Document
                    && !document.Current.IsOffscreen && document.Current.Name != "视频号"
                    && document.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)
                    && Uri.TryCreate(((ValuePattern)pattern).Current.Value, UriKind.Absolute, out uri))
                    otherPage = uri.Scheme == "https" && uri.Host != "channels.weixin.qq.com";
                return null;
            }
            return result;
        }
    }
}
