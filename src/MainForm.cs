using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DiscordLite
{
    internal class MainForm : Form
    {
#if TEST
        private static readonly string StartUrl = Environment.GetEnvironmentVariable("DLITE_TEST_URL") ?? "https://discord.com/app";
#else
        private const string StartUrl = "https://discord.com/app";
#endif
        private const int HotkeyMute = 1, HotkeyDeafen = 2;
        private const long MB = 1024 * 1024;
        private const long RamGuardLimit = 1500 * MB;
#if TEST
        private static readonly TimeSpan SleepAfter = TimeSpan.FromSeconds(15);
#else
        private static readonly TimeSpan SleepAfter = TimeSpan.FromMinutes(10);
#endif

        private readonly Settings settings;
        private readonly TitleBar bar;
        private readonly Label status;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly Timer ramTimer = new Timer(), retryTimer = new Timer();
        private readonly int showMessage;

        private WebView2 web;
        private string scriptId, vencordId, lastMode = "server";
        private bool ready, exiting, restoring, lowMemory, hotkeysFailed, sleeping, blockedHosts;
        private string wakeUrl;
        private readonly GameDetector games;
        private readonly Timer gameTimer = new Timer();
        private Game game;
        private bool searching;
        private readonly Timer updateTimer = new Timer();
        private List<Release> updates = new List<Release>();
        private bool checkingUpdate, updateInstalled;
        private int unread = -1, crashes;
        private FormWindowState lastState = FormWindowState.Normal;
        private Size normalSize;
        private DateTime lastReload = DateTime.UtcNow, lastTrim = DateTime.UtcNow, inactiveSince = DateTime.MaxValue, trimAfterLoad = DateTime.MaxValue, hiddenSince = DateTime.MaxValue, lastCrash;

        public MainForm(int showMessage, bool startHidden)
        {
            this.showMessage = showMessage;
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            settings = new Settings(Path.Combine(dir, "settings.ini"));

            games = new GameDetector(Path.Combine(dir, "Data", "spiele.txt"));

            float scale;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;

            Text = "Discord Lite";
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bar;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f);
            MinimumSize = new Size((int)(560 * scale), (int)(400 * scale));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            string iconFile = Path.Combine(dir, "DiscordLite.ico");
            try { Icon = new Icon(iconFile); } catch { }

            RestoreBounds(scale);
            TopMost = settings.TopMost;
            if (startHidden) { WindowState = lastState = FormWindowState.Minimized; }

            bar = new TitleBar(scale, iconFile);
            bar.Mode = settings.Mode;
            bar.ItemClicked += OnBarClick;

            status = new Label();
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleCenter;
            status.ForeColor = Theme.TextDim;
            status.BackColor = Theme.Bar;
            status.Font = new Font("Segoe UI", 11f);
            status.Text = "Discord wird geladen …";

            Controls.Add(status);
            Controls.Add(bar);

            menu = BuildMenu();
            tray = new NotifyIcon();
            tray.Icon = Icon;
            tray.Text = "Discord Lite";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };

            ramTimer.Interval = 4000;
            ramTimer.Tick += delegate { OnRamTick(); };
            gameTimer.Interval = 10000;
            gameTimer.Tick += delegate { FindGame(); };
            updateTimer.Interval = 20000; // kurz nach dem Start, danach alle 6 Stunden
            updateTimer.Tick += delegate { updateTimer.Interval = 6 * 60 * 60 * 1000; CheckForUpdate(false); };
            retryTimer.Interval = 5000;
            retryTimer.Tick += delegate { retryTimer.Stop(); if (ready) web.CoreWebView2.Navigate(StartUrl); };

            Load += async delegate { ApplyHotkeys(); ramTimer.Start(); gameTimer.Start(); updateTimer.Start(); if (startHidden) BeginInvoke(new Action(HideToTray)); await StartWebAsync(); };
            Activated += delegate { inactiveSince = DateTime.MaxValue; };
            Deactivate += delegate { inactiveSince = DateTime.UtcNow; };
            FormClosing += OnClosing;
        }

        // ------------------------------------------------------------------ Fenster

        private new void RestoreBounds(float scale)
        {
            Rectangle b = settings.Bounds;
            bool visible = false;
            foreach (Screen s in Screen.AllScreens)
            {
                Rectangle v = Rectangle.Intersect(s.WorkingArea, b);
                if (v.Width > 200 && v.Height > 100) visible = true;
            }
            if (visible)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = b;
            }
            else
            {
                StartPosition = FormStartPosition.CenterScreen;
                Size = new Size((int)(1180 * scale), (int)(780 * scale));
            }
            normalSize = Size;
            if (settings.Maximized) WindowState = lastState = FormWindowState.Maximized;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1, border = ColorTranslator.ToWin32(Theme.Line);
            try
            {
                Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { }
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x37); // Rahmen neu berechnen, damit die Windows-Titelleiste verschwindet
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (bar == null) return;
            // WinForms rechnet beim Wiederherstellen die entfernte Titelleiste dazu, das Fenster würde jedes Mal wachsen
            if (WindowState == FormWindowState.Normal)
            {
                if (restoring) { }
                else if (lastState == FormWindowState.Normal) normalSize = Size;
                else if (IsHandleCreated && !normalSize.IsEmpty)
                {
                    restoring = true;
                    BeginInvoke(new Action(delegate
                    {
                        if (WindowState == FormWindowState.Normal) Size = normalSize;
                        restoring = false;
                    }));
                }
            }
            lastState = WindowState;
            bool max = WindowState == FormWindowState.Maximized;
            if (bar.Maximized != max) { bar.Maximized = max; bar.Relayout(); }
            SetLowMemory(WindowState == FormWindowState.Minimized);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == showMessage && showMessage != 0) { ShowWindow(); return; }

            switch (m.Msg)
            {
                case Native.WM_NCCALCSIZE:
                    if (m.WParam != IntPtr.Zero)
                    {
                        // Seiten und Unterkante behält Windows (Schatten, Größe ändern), nur die Titelleiste entfällt
                        Native.RECT before = (Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                        base.WndProc(ref m);
                        Native.RECT r = (Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                        r.Top = before.Top + (IsZoomed() ? Native.ResizeBorder : 0);
                        System.Runtime.InteropServices.Marshal.StructureToPtr(r, m.LParam, false);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                    break;

                case Native.WM_NCHITTEST:
                    base.WndProc(ref m);
                    if (bar == null) return;
                    int l = unchecked((int)m.LParam.ToInt64());
                    Point p = PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)));
                    if (p.Y >= 0 && p.Y < bar.Height && p.X >= 0 && p.X < ClientSize.Width)
                    {
                        int hit = Native.HTCAPTION;
                        if (WindowState != FormWindowState.Maximized && p.Y < 6)
                            hit = p.X < 8 ? Native.HTTOPLEFT : p.X >= ClientSize.Width - 8 ? Native.HTTOPRIGHT : Native.HTTOP;
                        else if (bar.HitItem(p) == "max") hit = Native.HTMAXBUTTON;
                        m.Result = new IntPtr(hit);
                    }
                    return;

                case Native.WM_NCMOUSEMOVE:
                    if (bar != null)
                    {
                        bar.SetHover(m.WParam.ToInt64() == Native.HTMAXBUTTON ? "max" : null);
                        Native.TRACKMOUSEEVENT t = new Native.TRACKMOUSEEVENT();
                        t.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(t);
                        t.dwFlags = 0x12; // TME_LEAVE | TME_NONCLIENT
                        t.hwndTrack = Handle;
                        Native.TrackMouseEvent(ref t);
                    }
                    break;

                case Native.WM_NCMOUSELEAVE:
                    if (bar != null) bar.SetHover(null);
                    break;

                case Native.WM_NCLBUTTONDOWN:
                case Native.WM_NCLBUTTONDBLCLK:
                    if (m.WParam.ToInt64() == Native.HTMAXBUTTON) { m.Result = IntPtr.Zero; return; }
                    break;

                case Native.WM_NCLBUTTONUP:
                    if (m.WParam.ToInt64() == Native.HTMAXBUTTON) { ToggleMaximize(); m.Result = IntPtr.Zero; return; }
                    break;

                case Native.WM_HOTKEY:
                    VoiceCommand(m.WParam.ToInt32() == HotkeyMute ? "mute" : "deafen");
                    return;
            }
            base.WndProc(ref m);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "IsZoomed")]
        private static extern bool IsZoomedNative(IntPtr hWnd);
        private bool IsZoomed() { return IsZoomedNative(Handle); }

        private void ToggleMaximize()
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        private void ShowWindow()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = settings.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
            Activate();
            SetLowMemory(false);
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            RememberWindow();
            settings.Save();
            if (!exiting && settings.CloseToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            exiting = true;
            ramTimer.Stop();
            gameTimer.Stop();
            updateTimer.Stop();
            retryTimer.Stop();
            tray.Visible = false;
            tray.Dispose();
        }

        private void HideToTray()
        {
            Hide();
            SetLowMemory(true);
        }

        private void RememberWindow()
        {
            if (WindowState == FormWindowState.Minimized || !Visible) return;
            settings.Maximized = WindowState == FormWindowState.Maximized;
            settings.Bounds = settings.Maximized ? base.RestoreBounds : Bounds;
        }

        private void Quit() { exiting = true; Close(); }

        // ------------------------------------------------------------------ Bedienung

        private void OnBarClick(string id)
        {
            switch (id)
            {
                case "call": case "server": case "all": SetMode(id); break;
                case "ram": FreeMemory(); break;
                case "update": ShowUpdate(); break;
                case "min": WindowState = FormWindowState.Minimized; break;
                case "close": Close(); break;
                case "menu":
                    Rectangle r = bar.BoundsOf("menu");
                    menu.Show(bar, new Point(r.Right, r.Bottom + 4), ToolStripDropDownDirection.BelowLeft);
                    break;
            }
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = new DarkMenuRenderer();
            m.ForeColor = Theme.Text;
            m.Font = new Font("Segoe UI", 9f);

            ToolStripItem open = m.Items.Add("Öffnen", null, delegate { ShowWindow(); });
            ToolStripMenuItem call = AddItem(m, "Ansicht: Call", delegate { ShowWindow(); SetMode("call"); });
            ToolStripMenuItem server = AddItem(m, "Ansicht: Server", delegate { ShowWindow(); SetMode("server"); });
            ToolStripMenuItem all = AddItem(m, "Ansicht: Alles", delegate { ShowWindow(); SetMode("all"); });
            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem top = AddItem(m, "Immer im Vordergrund", delegate { settings.TopMost = !settings.TopMost; TopMost = settings.TopMost; });
            ToolStripMenuItem keys = AddItem(m, "", delegate { settings.Hotkeys = !settings.Hotkeys; ApplyHotkeys(); });
            ToolStripMenuItem closeTray = AddItem(m, "Beim Schließen im Hintergrund weiterlaufen", delegate { settings.CloseToTray = !settings.CloseToTray; });
            ToolStripMenuItem showGame = AddItem(m, "Gespieltes Spiel anzeigen (braucht Vencord)", delegate { settings.ShowGame = !settings.ShowGame; FindGame(); });
            ToolStripMenuItem autostart = AddItem(m, "Mit Windows starten (im Hintergrund)", delegate { Native.Autostart = !Native.Autostart; });
            ToolStripMenuItem sleep = AddItem(m, "Schlafmodus: nach 10 Min. im Hintergrund entladen (keine Mitteilungen)", delegate { settings.Sleep = !settings.Sleep; });
            ToolStripMenuItem guard = AddItem(m, "RAM-Schutz: ab 1,5 GB neu laden (nie im Call)", delegate { settings.RamGuard = !settings.RamGuard; });
            ToolStripMenuItem vencord = AddItem(m, "Vencord (nach „Neu laden“)", delegate { settings.Vencord = !settings.Vencord; InstallScript(); });
            ToolStripMenuItem gpu = AddItem(m, "Hardware-Beschleunigung (nach Neustart)", delegate { settings.HardwareAcceleration = !settings.HardwareAcceleration; });
            m.Items.Add(new ToolStripSeparator());
            AddItem(m, "Nach Updates suchen (Version " + Updater.Current.ToString(2) + ")", delegate { CheckForUpdate(true); });
            AddItem(m, "Neu laden", delegate { Reload(); });
            AddItem(m, "Beenden", delegate { Quit(); });

            m.Opening += delegate
            {
                open.Visible = !Visible || WindowState == FormWindowState.Minimized;
                call.Checked = settings.Mode == "call";
                server.Checked = settings.Mode == "server";
                all.Checked = settings.Mode == "all";
                top.Checked = settings.TopMost;
                keys.Checked = settings.Hotkeys && !hotkeysFailed;
                keys.Text = hotkeysFailed
                    ? "Globale Tasten: von anderem Programm belegt"
                    : "Globale Tasten: Strg+Umschalt+M (Mikro) / D (Ton)";
                closeTray.Checked = settings.CloseToTray;
                guard.Checked = settings.RamGuard;
                showGame.Checked = settings.ShowGame;
                autostart.Checked = Native.Autostart;
                sleep.Checked = settings.Sleep;
                call.Enabled = bar.InCall;
                vencord.Checked = settings.Vencord;
                gpu.Checked = settings.HardwareAcceleration;
            };
            return m;
        }

        private ToolStripMenuItem AddItem(ContextMenuStrip m, string text, Action action)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text);
            i.ForeColor = Theme.Text;
            i.Click += delegate { action(); if (!exiting) settings.Save(); };
            m.Items.Add(i);
            return i;
        }

        private void ApplyHotkeys()
        {
            Native.UnregisterHotKey(Handle, HotkeyMute);
            Native.UnregisterHotKey(Handle, HotkeyDeafen);
            hotkeysFailed = false;
            if (!settings.Hotkeys) return;
            uint mod = Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_NOREPEAT;
            bool a = Native.RegisterHotKey(Handle, HotkeyMute, mod, (uint)Keys.M);
            bool b = Native.RegisterHotKey(Handle, HotkeyDeafen, mod, (uint)Keys.D);
            hotkeysFailed = !a || !b;
        }

        private void SetMode(string mode)
        {
            if (mode == "call")
            {
                if (!bar.InCall) return; // ohne Call gäbe es nur eine leere Ansicht ohne Kanalliste
                Run("window.__dlite && window.__dlite.showCall()");
            }
            else lastMode = mode;
            settings.Mode = mode;
            settings.Save();
            bar.Mode = mode;
            bar.Invalidate();
            Run("window.__dlite && window.__dlite.setMode('" + mode + "')");
            InstallScript();
        }

        private void VoiceCommand(string name) { Run("window.__dlite && window.__dlite.cmd('" + name + "')"); }

        private async void Run(string js)
        {
            if (!ready) return;
            try { await web.CoreWebView2.ExecuteScriptAsync(js); } catch { }
        }

        private void Reload()
        {
            if (!ready || sleeping) return;
            lastReload = DateTime.UtcNow;
            web.CoreWebView2.Reload();
        }

        // ------------------------------------------------------------------ Spiel

        private async void FindGame()
        {
            if (searching || !ready || sleeping) return;
            searching = true;
            try
            {
                Game found = settings.ShowGame && settings.Vencord ? await games.FindAsync() : null;
                if ((found == null ? null : found.Id + found.Pid) != (game == null ? null : game.Id + game.Pid)) { game = found; SendGame(); }
            }
            catch { }
            finally { searching = false; }
        }

        private void SendGame()
        {
            Run("window.__dlite && window.__dlite.game(" + (game == null ? "null" :
                "{id:" + JsString(game.Id) + ",name:" + JsString(game.Name) + ",pid:" + game.Pid + ",start:" + game.StartMs + "}") + ")");
        }

        // ------------------------------------------------------------------ Update

        private async void CheckForUpdate(bool asked)
        {
            if (updateInstalled) { if (asked) ShowUpdate(); return; }
            if (checkingUpdate) return;
            checkingUpdate = true;
            string error = null;
            try { updates = await Task.Run(new Func<List<Release>>(Updater.FindNewer)); }
            catch (Exception ex) { error = ex.Message; }
            checkingUpdate = false;
            if (exiting || IsDisposed) return;
            bar.UpdateLabel = updates.Count > 0 ? "Update " + updates[0].Version : null;
            bar.Relayout();
            if (!asked) return;
            ShowWindow();
            if (error != null) MessageBox.Show(this, "GitHub ist gerade nicht erreichbar.\n\n" + error, "Discord Lite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else if (updates.Count > 0) ShowUpdate();
            else MessageBox.Show(this, "Du hast die neueste Version (" + Updater.Current.ToString(2) + ").", "Discord Lite", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowUpdate()
        {
            if (updateInstalled)
            {
                if (bar.InCall && MessageBox.Show(this, "Der Neustart trennt deinen Call. Trotzdem neu starten?", "Discord Lite",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Restart();
                return;
            }
            if (updates.Count == 0) return;
            using (UpdateForm f = new UpdateForm(updates, bar.Height / 42f, delegate { return bar.InCall; }))
            {
                f.ShowDialog(this);
                if (!f.Installed) return;
                updateInstalled = true;
                bar.UpdateLabel = "Neu starten";
                bar.Relayout();
                if (f.RestartNow) Restart();
            }
        }

        private void Restart()
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--nach-update " + Process.GetCurrentProcess().Id) { UseShellExecute = false }); }
            catch (Exception ex) { MessageBox.Show(this, "Bitte Discord Lite von Hand neu starten.\n\n" + ex.Message, "Discord Lite"); return; }
            Quit();
        }

        // ------------------------------------------------------------------ Speicher

        private void SetLowMemory(bool low)
        {
            if (lowMemory == low) return;
            lowMemory = low;
            hiddenSince = low ? DateTime.UtcNow : DateTime.MaxValue;
            ApplyMemoryLevel();
            if (low) CleanUp(); else WakeUp();
        }

        private void ApplyMemoryLevel()
        {
            if (!ready) return;
            try
            {
                web.CoreWebView2.MemoryUsageTargetLevel = lowMemory
                    ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
            }
            catch { }
        }

        private void Trim()
        {
            lastTrim = DateTime.UtcNow;
            try { Native.TrimMemory(); } catch { }
        }

        /// <summary>Lässt Discord unbenutzte Objekte wirklich freigeben und lagert danach den Rest aus.</summary>
        private async void CleanUp()
        {
            lastTrim = DateTime.UtcNow;
            await CollectGarbageAsync();
            Trim();
        }

        private async Task CollectGarbageAsync()
        {
            if (!ready) return;
            try { await web.CoreWebView2.CallDevToolsProtocolMethodAsync("HeapProfiler.collectGarbage", "{}"); } catch { }
        }

        /// <summary>Im Call oder solange etwas zu hören ist, darf die Seite nie neu laden oder schlafen.</summary>
        private bool Busy
        {
            get
            {
                if (bar.InCall) return true;
                try { return ready && web.CoreWebView2.IsDocumentPlayingAudio; } catch { return true; }
            }
        }

        private void FallAsleep()
        {
            wakeUrl = IsDiscord(web.CoreWebView2.Source) ? web.CoreWebView2.Source : StartUrl;
            sleeping = true;
            retryTimer.Stop();
            status.Text = "Discord wird geladen …";
            status.Visible = true;
            status.BringToFront();
            web.CoreWebView2.Navigate("about:blank");
        }

        private void WakeUp()
        {
            if (!sleeping) return;
            sleeping = false;
            lastReload = DateTime.UtcNow;
            if (ready) web.CoreWebView2.Navigate(wakeUrl);
        }

        /// <summary>Gibt wirklich Speicher frei, statt ihn nur auszulagern: Neuladen, im Call stattdessen Caches leeren.</summary>
        private async void FreeMemory()
        {
            if (!bar.InCall) { Reload(); return; }
            if (lowMemory) return;
            lowMemory = true;
            ApplyMemoryLevel();
            await CollectGarbageAsync();
            await Task.Delay(3000);
            if (WindowState == FormWindowState.Minimized || !Visible) return;
            lowMemory = false;
            ApplyMemoryLevel();
        }

        private void OnRamTick()
        {
            long physical, committed;
            try { Native.MeasureMemory(out physical, out committed); } catch { return; }
            DateTime now = DateTime.UtcNow;
            bool idle = lowMemory || now - inactiveSince > TimeSpan.FromMinutes(1);

            // Einmal nach dem Laden: was nur zum Start gebraucht wurde, muss nicht im RAM bleiben
            if (now > trimAfterLoad) { trimAfterLoad = DateTime.MaxValue; CleanUp(); }
            if (idle && now - lastTrim > TimeSpan.FromMinutes(5)) { if (bar.InCall) Trim(); else CleanUp(); }
            if (settings.Sleep && ready && !sleeping && lowMemory && now > hiddenSince && now - hiddenSince > SleepAfter && !Busy) { FallAsleep(); return; }
            if (settings.RamGuard && idle && !Busy && committed > RamGuardLimit && now - lastReload > TimeSpan.FromMinutes(15)) Reload();

            bar.RamDetail = "Insgesamt angefordert: " + (committed / MB) + " MB";
            string text = (physical / MB) + " MB";
            Color color = physical < 450 * MB ? Theme.Green : physical < 800 * MB ? Theme.Amber : Theme.Red;
            if (Visible && (bar.RamText != text || bar.RamColor != color))
            {
                bar.RamText = text;
                bar.RamColor = color;
                bar.Invalidate(bar.BoundsOf("ram"));
            }
        }

        // ------------------------------------------------------------------ Discord

        private async Task StartWebAsync()
        {
            ready = sleeping = false;
            scriptId = vencordId = null;
            string args =
#if TEST
                "--remote-debugging-port=9333 " + Environment.GetEnvironmentVariable("DLITE_TEST_ARGS") + " " +
#endif
                (settings.HardwareAcceleration ? "" : "--disable-gpu --disable-gpu-compositing ") +
                "--enable-low-end-device-mode " +
                "--js-flags=\"--max-old-space-size=512 --optimize-for-size\" " +
                "--renderer-process-limit=1 " +
                "--disk-cache-size=52428800 --media-cache-size=10485760 " +
                "--disable-extensions --disable-background-networking --disable-sync --disable-default-apps " +
                "--disable-component-update --disable-domain-reliability --disable-breakpad --no-pings " +
                "--autoplay-policy=no-user-gesture-required " +
                "--disable-features=MediaRouter,HardwareMediaKeyHandling,Translate,OptimizationHints,msEdgeSidebarV2," +
                "AutofillServerCommunication,InterestFeedContentSuggestions,BackForwardCache,Prerender2,SpareRendererForSitePerProcess"
#if TEST
                + Environment.GetEnvironmentVariable("DLITE_TEST_DISABLE")
#endif
                ;

            string data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
            for (int attempt = 1; ; attempt++)
            {
                Exception error = null;
                try
                {
                    Directory.CreateDirectory(data);
                    CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, data, new CoreWebView2EnvironmentOptions(args));
                    web = new WebView2();
                    web.Dock = DockStyle.Fill;
                    web.DefaultBackgroundColor = Theme.Bar;
                    Controls.Add(web);
                    Controls.SetChildIndex(web, 1); // unter der Statusanzeige, bis die Seite da ist
                    Controls.SetChildIndex(status, 0);
                    await web.EnsureCoreWebView2Async(env);
                    break;
                }
                catch (Exception ex) { error = ex; }

                if (web != null) { Controls.Remove(web); web.Dispose(); web = null; }
                if (exiting || IsDisposed) return;
                if (attempt >= 5)
                {
                    status.Text = "Discord konnte nicht gestartet werden.\n\n" + error.Message;
                    return;
                }
                await Task.Delay(1500); // z. B. wenn die vorherige Instanz ihre Daten noch nicht freigegeben hat
            }

            CoreWebView2 core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.PermissionRequested += OnPermission;
            core.NewWindowRequested += OnNewWindow;
            core.WebMessageReceived += OnWebMessage;
            core.DocumentTitleChanged += delegate { UpdateTitle(core.DocumentTitle); };
            core.ProcessFailed += OnProcessFailed;
            core.NavigationCompleted += OnNavigated;
            VencordNet.Attach(core);
            blockedHosts = true;
            web.ZoomFactor = settings.Zoom;
            web.ZoomFactorChanged += delegate { settings.Zoom = web.ZoomFactor; };

            ready = true;
            ApplyMemoryLevel();
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ReadResource("share.js")); // vor Vencord
            await InstallScriptAsync();
            core.Navigate(StartUrl);
        }

        private async void InstallScript() { try { await InstallScriptAsync(); } catch { } }

        /// <summary>Hinterlegt das Skript mit der aktuellen Ansicht, damit beim Neuladen nichts umspringt.</summary>
        private async Task InstallScriptAsync()
        {
            if (!ready) return;
            CoreWebView2 core = web.CoreWebView2;
            await InstallVencordAsync(core);
            string js = ReadResource("lite.js")
                .Replace("__CSS__", JsString(ReadResource("lite.css")))
                .Replace("__MODE__", JsString(settings.Mode));
            string old = scriptId;
            scriptId = null;
            if (old != null) core.RemoveScriptToExecuteOnDocumentCreated(old);
            string id = await core.AddScriptToExecuteOnDocumentCreatedAsync(js);
            if (scriptId != null) core.RemoveScriptToExecuteOnDocumentCreated(scriptId);
            scriptId = id;
        }

        /// <summary>Offizielle Web-Version von Vencord aus dem Ordner „vencord“; läuft nur auf discord.com selbst, nicht in eingebetteten Seiten.</summary>
        private async Task InstallVencordAsync(CoreWebView2 core)
        {
            if (blockedHosts == settings.Vencord)
            {
                try { await VencordNet.SetEnabledAsync(core, settings.Vencord); blockedHosts = !settings.Vencord; } catch { }
            }
            if (!settings.Vencord)
            {
                if (vencordId != null) core.RemoveScriptToExecuteOnDocumentCreated(vencordId);
                vencordId = null;
                return;
            }
            if (vencordId != null) return;
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vencord"), code, css, defaults;
            try
            {
                code = File.ReadAllText(Path.Combine(dir, "browser.js"));
                css = File.ReadAllText(Path.Combine(dir, "browser.css"));
                defaults = File.ReadAllText(Path.Combine(dir, "startwerte.json"));
            }
            catch { return; } // ohne Vencord-Dateien läuft die App normal weiter
            vencordId = "";
            vencordId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "if (window.top === window && location.origin === 'https://discord.com') {\n" +
                "if (!localStorage.getItem('VencordSettings')) localStorage.setItem('VencordSettings', " + JsString(defaults) + ");\n" +
                "document.addEventListener('DOMContentLoaded', function () { var s = document.createElement('style'); s.id = 'dlite-vencord'; s.textContent = " +
                JsString(css) + "; document.documentElement.appendChild(s); });\n" + code + "\n}");
        }

        private static string ReadResource(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        private static string JsString(string s)
        {
            return "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\r", "").Replace("\n", "\\n") + "'";
        }

        private static bool IsDiscord(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
#if TEST
            if (u.IsLoopback) return true;
#endif
            return u.Scheme == "https" && (u.Host == "discord.com" || u.Host.EndsWith(".discord.com", StringComparison.Ordinal));
        }

        private void OnPermission(object sender, CoreWebView2PermissionRequestedEventArgs e)
        {
            if (!IsDiscord(e.Uri)) return;
            if (e.PermissionKind == CoreWebView2PermissionKind.Microphone || e.PermissionKind == CoreWebView2PermissionKind.Camera ||
                e.PermissionKind == CoreWebView2PermissionKind.Notifications || e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead)
                e.State = CoreWebView2PermissionState.Allow;
        }

        private void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            // Abgedockte Streams und Calls öffnet Discord als leeres Fenster: die dürfen aufgehen
            if (string.IsNullOrEmpty(e.Uri) || e.Uri.StartsWith("about:blank", StringComparison.Ordinal)) return;
            e.Handled = true;
            Uri u;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http"))
                try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!IsDiscord(e.Source)) return;
            string msg;
            try { msg = e.TryGetWebMessageAsString(); } catch { return; }
            if (msg == "mode:call" || msg == "mode:server" || msg == "mode:all") { SetMode(msg.Substring(5)); return; }
            if (msg == "share:1") { ShareAudio.Begin(web.Handle); return; }
            if (msg == "share:0") { ShareAudio.End(); return; }
            if (msg == null || !Regex.IsMatch(msg, "^voice:[01]{2}$")) return;
            bar.InCall = msg[7] == '1';
            bar.Relayout();
            // Call zu Ende: zurück zur vorherigen Ansicht (nur wenn Discord fertig geladen ist)
            if (msg[6] == '1' && !bar.InCall && settings.Mode == "call") SetMode(lastMode);
        }

        private void OnNavigated(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (sleeping) { CleanUp(); return; }
            if (web.CoreWebView2.Source == "about:blank") return; // gerade aufgeweckt, Discord kommt gleich
            if (e.IsSuccess || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            {
                status.Visible = false;
                trimAfterLoad = DateTime.UtcNow.AddSeconds(20);
                if (game != null) SendGame(); // nach dem Neuladen weiss die Seite nichts mehr davon
                return;
            }
            status.Text = "Keine Verbindung zu Discord.\nNeuer Versuch in wenigen Sekunden …";
            status.Visible = true;
            status.BringToFront();
            retryTimer.Start();
        }

        private async void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            bool browser = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
            if (!browser && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
            if (exiting) return;

            crashes = DateTime.UtcNow - lastCrash < TimeSpan.FromMinutes(1) ? crashes + 1 : 1;
            lastCrash = DateTime.UtcNow;
            bar.InCall = false;
            bar.Relayout();
            status.Visible = true;
            status.BringToFront();
            if (crashes > 3)
            {
                status.Text = "Discord stürzt wiederholt ab.\nBitte Discord Lite über das Menü beenden und neu starten.";
                return;
            }
            status.Text = "Discord wird neu gestartet …";
            await Task.Delay(500);
            if (exiting) return;
            if (!browser) { Reload(); return; }
            ready = false;
            Controls.Remove(web);
            web.Dispose();
            web = null;
            await StartWebAsync();
        }

        private void UpdateTitle(string title)
        {
            if (sleeping) return; // Zahl der Erwähnungen bleibt stehen
            Match m = Regex.Match(title ?? "", @"^\s*(?:\((\d+)\)|•)?\s*(?:Discord\s*(?:\|\s*)?)?(.*)$");
            int count = 0;
            if (m.Groups[1].Success) int.TryParse(m.Groups[1].Value, out count);
            string caption = m.Groups[2].Value.Replace(" | ", "  ·  ").Trim();
            if (bar.Caption != caption) { bar.Caption = caption; bar.Invalidate(); }
            if (count == unread) return;
            unread = count;
            Text = count > 0 ? "(" + count + ") Discord Lite" : "Discord Lite";
            tray.Text = count > 0 ? "Discord Lite – " + count + " ungelesen" : "Discord Lite";
            SetBadge(count);
        }

        private void SetBadge(int count)
        {
            if (count <= 0) { Native.SetOverlayIcon(Handle, IntPtr.Zero, null); return; }
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                using (SolidBrush red = new SolidBrush(Theme.Red))
                using (Font f = new Font("Segoe UI", count > 9 ? 17f : 21f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat())
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.FillEllipse(red, 0, 0, 31, 31);
                    sf.Alignment = sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(count > 99 ? "99" : count.ToString(), f, Brushes.White, new RectangleF(0, 1, 32, 32), sf);
                }
                IntPtr icon = bmp.GetHicon();
                Native.SetOverlayIcon(Handle, icon, count + " ungelesen");
                Native.DestroyIcon(icon);
            }
        }
    }
}
