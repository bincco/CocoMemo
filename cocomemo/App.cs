using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CocoMemo
{
    enum Kind { Search, New, Memo, Locked, Size, Calendar }
    class Tab { public Kind Kind; public Memo Memo; public Rectangle Bounds; }

    class App : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        readonly Data data;
        readonly ToolWindow bar = new ToolWindow();
        readonly MemoPanel panel;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        readonly List<Tab> tabs = new List<Tab>();
        Font tabFont;
        readonly Dictionary<Memo, MemoPanel> floats = new Dictionary<Memo, MemoPanel>();
        bool sizing;
        Size sizeFrom;

        Sealed openSealed;                 // set while a locked memo is being viewed
        Tab hover, anchor, pressedTab;
        DateTime hoverSince, outSince = DateTime.MaxValue, dirtySince = DateTime.MaxValue;
        bool pressed, dragging, saveWarned, waitForPointer;
        int busy;                          // open dialogs
        ContextMenuStrip openMenu;
        Point pressAt, dragFrom;
        readonly Hotkeys hotkeys = new Hotkeys();
        readonly List<AlarmWindow> alarms = new List<AlarmWindow>();
        DateTime alarmChecked;
        CalendarWindow cal;
        readonly ToolTip calTip = new ToolTip { ShowAlways = true };
        bool calTipShown;
        Font calNumFont;

        static int S(int v) { return Theme.S(v); }

        public App()
        {
            data = Store.Load();
            Theme.Design = data.Design;
            using (var g = bar.CreateGraphics()) Theme.Scale = g.DpiX / 96f;
            calNumFont = new Font("맑은 고딕", Math.Max(7.5f, 8f * Theme.Scale), FontStyle.Bold);

            panel = new MemoPanel();
            panel.All = data.Memos;
            panel.Changed = () => { dirtySince = DateTime.Now; bar.Invalidate(); };
            panel.CloseRequested = ClosePanel;
            panel.MenuShown = menu => openMenu = menu;
            panel.ShowContext = (owner, pt) =>
            {
                var menu = new ContextMenuStrip();
                FillMenu(menu, openSealed == null ? panel.Memo : null);
                openMenu = menu;
                menu.Show(pt);
            };
            panel.LockRequested = () => bar.BeginInvoke((Action)ToggleLock);
            panel.ResultChosen = (m, q) => bar.BeginInvoke((Action)(() =>
            {
                ClosePanel();
                if (m.Floating) { Front(m); floats[m].Highlight(q); }
                else { Open(m, q); waitForPointer = true; }
            }));
            panel.PinRequested = () => bar.BeginInvoke((Action)(() => { var m = panel.Memo; if (m != null) Detach(m); }));
            panel.Moved = () => { };
            panel.Resized = () => { data.PanelW = Unscale(panel.Width); data.PanelH = Unscale(panel.Height); waitForPointer = true; SaveNow(); };

            bar.Paint += PaintBar;
            bar.MouseDown += BarDown;
            bar.MouseMove += BarMove;
            bar.MouseUp += BarUp;
            bar.FormClosing += OnClosing;

            tray.Icon = MakeIcon();
            tray.Text = "cocomemo";
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Opening += (s, e) => { FillMenu(tray.ContextMenuStrip, null); e.Cancel = false; };
            tray.Visible = true;

            SystemEvents.DisplaySettingsChanged += delegate { if (bar.IsHandleCreated) bar.BeginInvoke((Action)Arrange); };
            SystemEvents.SessionEnding += delegate { SaveNow(); };

            bar.TopMost = data.BarOnTop;
            bar.Show();
            try { bar.Opacity = Theme.FrameOpacity; } catch { }
            Arrange();
            SetAutoStart(data.AutoStart);
            data.PurgeTrash(DateTime.Now);
            SaveNow();
            hotkeys.Pressed = OnHotkey;
            RegisterKeys();
            Store.RemoveOld();
            foreach (var m in data.Memos) if (m.Floating) ShowFloat(m);
            tick.Interval = 80;
            tick.Tick += Tick;
            tick.Start();
            Updater.CleanUp();
            CheckUpdate(false);
        }

        static Icon MakeIcon()
        {
            // The tray icon uses the CocoMemo icon (cocomemo.ico) embedded in the program itself,
            // so it still works when only cocomemo.exe is shared with someone.
            Icon embedded = LoadEmbeddedIcon();
            if (embedded != null) return embedded;
            // Fall back to the icon attached to cocomemo.exe.
            try
            {
                var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null) return exeIcon;
            }
            catch { }
            // Last resort: draw the classic sticky note.
            try
            {
                var bmp = new Bitmap(32, 32);
                int keep = Theme.Design;
                Theme.Design = Theme.Modern;   // the tray icon always keeps the classic sticky-note look
                try { using (var g = Graphics.FromImage(bmp)) Theme.PaintNote(g, new Rectangle(2, 2, 28, 28), 0, 10); }
                finally { Theme.Design = keep; }
                return Icon.FromHandle(bmp.GetHicon());
            }
            catch { return SystemIcons.Information; }
        }

        // Loads the multi-size cocomemo.ico (16/24/32/48/64/128/256px) from the assembly resources
        // and picks the frame that fits the Windows notification area at the current DPI.
        static Icon LoadEmbeddedIcon()
        {
            try
            {
                var asm = typeof(App).Assembly;
                Stream res = asm.GetManifestResourceStream("cocomemo.ico");
                if (res == null)
                {
                    foreach (var name in asm.GetManifestResourceNames())
                        if (name.EndsWith("cocomemo.ico", StringComparison.OrdinalIgnoreCase))
                        {
                            res = asm.GetManifestResourceStream(name);
                            break;
                        }
                }
                if (res == null) return null;
                byte[] bytes;
                using (res)
                {
                    bytes = new byte[res.Length];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = res.Read(bytes, read, bytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read == 0) return null;
                    if (read < bytes.Length) Array.Resize(ref bytes, read);
                }
                // The Icon reads from this stream for as long as it lives, so keep the MemoryStream (memory only).
                var source = new MemoryStream(bytes, false);
                try { return new Icon(source, SystemInformation.SmallIconSize); }
                catch { source.Dispose(); throw; }
            }
            catch { return null; }
        }

        Screen CurrentScreen()
        {
            foreach (var s in Screen.AllScreens) if (s.DeviceName == data.Screen) return s;
            return Screen.PrimaryScreen;
        }

        // Lay the tabs out along the chosen edge. The gaps are cut out of the window, so they are see-through.
        void Arrange()
        {
            Rectangle wa = CurrentScreen().WorkingArea;
            tabs.Clear();
            tabs.Add(new Tab { Kind = Kind.Search });
            foreach (var m in data.Memos) tabs.Add(new Tab { Kind = Kind.Memo, Memo = m });
            if (data.Vault.Count > 0) tabs.Add(new Tab { Kind = Kind.Locked });
            tabs.Add(new Tab { Kind = Kind.New });
            var calTab = new Tab { Kind = Kind.Calendar };
            tabs.Add(calTab);

            bool top = data.Edge == Edge.Top;
            int gap = S(3), w = S(data.TabW), h = S(data.TabH), grip = S(13);
            int calSize = top ? Math.Max(S(18), Math.Min(S(26), S(data.TabH))) : S(26);
            int calGap = S(7);
            int lead = calSize + calGap;   // room taken by the mini calendar button before the tabs
            int wide = tabs.FindAll(t => t.Kind == Kind.Memo || t.Kind == Kind.Locked).Count;
            if (wide > 0)
            {
                // shrink when there are too many to fit
                if (top) w = Math.Max(S(20), Math.Min(w, (wa.Width - lead - S(data.TabW) - grip - gap * tabs.Count) / wide));
                else h = Math.Max(S(14), Math.Min(h, (wa.Height - lead - S(data.TabH) - grip - gap * tabs.Count) / wide));
            }
            tabs.Add(new Tab { Kind = Kind.Size });
            // search and new share the first slot, which is as wide as a title tab
            int half = (S(data.TabW) - gap) / 2, headH = S(data.TabH);
            if (top)
            {
                calTab.Bounds = new Rectangle(0, (headH - calSize) / 2, calSize, calSize);
                tabs[0].Bounds = new Rectangle(lead, 0, half, headH);
                tabs.Find(t => t.Kind == Kind.New).Bounds = new Rectangle(lead + half + gap, 0, S(data.TabW) - half - gap, headH);
            }
            else
            {
                calTab.Bounds = new Rectangle((S(data.TabW) - calSize) / 2, 0, calSize, calSize);
                tabs[0].Bounds = new Rectangle(0, lead, half, headH);
                tabs.Find(t => t.Kind == Kind.New).Bounds = new Rectangle(half + gap, lead, S(data.TabW) - half - gap, headH);
            }
            int pos = top ? lead + S(data.TabW) + gap : lead + headH + gap;
            foreach (var t in tabs)
            {
                if (t.Kind == Kind.Search || t.Kind == Kind.New || t.Kind == Kind.Calendar) continue;
                bool size = t.Kind == Kind.Size;
                if (top) { t.Bounds = new Rectangle(pos, 0, size ? grip : w, headH); pos += t.Bounds.Width + gap; }
                else { t.Bounds = new Rectangle(0, pos, S(data.TabW), size ? grip : h); pos += t.Bounds.Height + gap; }
            }
            if (tabFont != null) tabFont.Dispose();
            tabFont = new Font("맑은 고딕", Math.Max(7.5f, Math.Min(13f, data.TabH * 0.35f)), FontStyle.Bold);
            int totalW = top ? pos - gap : S(data.TabW), totalH = top ? headH : pos - gap;
            int x, y;
            if (top) { x = wa.Left + (int)(data.Offset * Math.Max(0, wa.Width - totalW)); y = wa.Top; }
            else
            {
                x = data.Edge == Edge.Left ? wa.Left : wa.Right - totalW;
                y = wa.Top + (int)(data.Offset * Math.Max(0, wa.Height - totalH));
            }
            bar.MinimumSize = Size.Empty;
            bar.Bounds = new Rectangle(x, y, totalW, totalH);
            var region = new Region(Rectangle.Empty);
            foreach (var t in tabs)
                using (var p = t.Kind == Kind.Calendar ? Theme.Round(t.Bounds, S(6)) : Theme.Note(t.Bounds, S(8)))
                    region.Union(p);
            bar.Region = region;
            bar.Invalidate();
        }

        void PaintBar(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            foreach (var t in tabs)
            {
                Rectangle r = t.Bounds;
                if (t.Kind == Kind.Calendar) { PaintCalButton(g, r); continue; }
                int color = t.Kind == Kind.Memo ? t.Memo.Color : 0;
                if (Theme.Design == Theme.Glass)
                {
                    Theme.PaintNote(g, r, color, S(8));
                    // slimmer, minimal accent stripe on the inner edge of the tab
                    Color accent = t.Kind == Kind.Memo ? Theme.Accent(color) : Color.FromArgb(160, 172, 188);
                    using (var b = new SolidBrush(accent))
                    {
                        if (data.Edge == Edge.Top) g.FillRectangle(b, r.X + S(6), r.Bottom - S(4), Math.Max(1, r.Width - S(12)), S(3));
                        else if (data.Edge == Edge.Left) g.FillRectangle(b, r.Right - S(4), r.Y + S(5), S(3), Math.Max(1, r.Height - S(10)));
                        else g.FillRectangle(b, r.X + S(1), r.Y + S(5), S(3), Math.Max(1, r.Height - S(10)));
                    }
                }
                else
                {
                    // Fill past the outline so the cut edges show no background fringe.
                    using (var b = new LinearGradientBrush(new Rectangle(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), Theme.From(color), Theme.To(color), 0f))
                        g.FillRectangle(b, Rectangle.Inflate(r, 1, 1));
                    Theme.PaintNote(g, r, color, S(8));
                }
                int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                using (var pen = new Pen(Theme.Ink, 1.6f * Theme.Scale))
                {
                    if (t.Kind == Kind.Search) { g.DrawEllipse(pen, cx - S(6), cy - S(6), S(9), S(9)); g.DrawLine(pen, cx + S(2), cy + S(2), cx + S(6), cy + S(6)); }
                    else if (t.Kind == Kind.Size) { for (int k = -1; k <= 1; k++) if (data.Edge == Edge.Top) g.FillEllipse(Brushes.Black, cx - S(2), cy + k * S(6) - S(1), S(3), S(3)); else g.FillEllipse(Brushes.Black, cx + k * S(6) - S(1), cy - S(2), S(3), S(3)); }
                    else if (t.Kind == Kind.New) { g.DrawLine(pen, cx - S(5), cy, cx + S(5), cy); g.DrawLine(pen, cx, cy - S(5), cx, cy + S(5)); }
                    else
                    {
                        string label = t.Kind == Kind.Locked ? "잠김 " + data.Vault.Count : t.Memo.Title;
                        var area = new Rectangle(r.X + S(3), r.Y, r.Width - S(8), r.Height);
                        if (t.Kind == Kind.Locked || t.Memo.IsChecklist)
                        {
                            int x = r.X + S(5);
                            if (t.Kind == Kind.Locked) { g.FillRectangle(Brushes.Black, x, cy - S(1), S(9), S(7)); g.DrawArc(pen, x + S(1), cy - S(6), S(7), S(9), 180, 180); }
                            else { g.DrawRectangle(pen, x, cy - S(4), S(8), S(8)); g.DrawLines(pen, new[] { new Point(x + S(2), cy), new Point(x + S(4), cy + S(2)), new Point(x + S(9), cy - S(5)) }); }
                            area.X += S(12); area.Width -= S(12);
                        }
                        TextRenderer.DrawText(g, label, tabFont, area, Theme.Ink, flags);
                        if (t.Kind == Kind.Memo && t.Memo.Floating) g.FillEllipse(Brushes.Firebrick, r.Right - S(8), r.Y + S(3), S(5), S(5));
                    }
                }
            }
        }

        // Small square mini-calendar button at the top of the tab bar, showing today's day number.
        void PaintCalButton(Graphics g, Rectangle r)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool open = cal != null && cal.Visible;
            bool hot = hover != null && hover.Kind == Kind.Calendar;
            if (open || hot)
            {
                var back = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
                if (back.Width > 2 && back.Height > 2)
                    using (var p = Theme.Round(back, S(7)))
                    using (var b = new SolidBrush(open ? Color.FromArgb(74, 255, 150, 128) : Theme.Hover))
                        g.FillPath(b, p);
            }
            int pad = S(3);
            var body = new Rectangle(r.X + pad, r.Y + pad + S(1), r.Width - pad * 2, r.Height - pad * 2 - S(1));
            if (body.Width < 6 || body.Height < 6) return;
            int rad = S(4);
            int hh = Math.Max(S(5), body.Height * 32 / 100);
            Color head = Theme.Design == Theme.Glass ? ColorTranslator.FromHtml("#8CC4F2")
                       : Theme.Design == Theme.Planner ? ColorTranslator.FromHtml("#E2B0BC")
                       : ColorTranslator.FromHtml("#FFA28F");
            using (var path = Theme.Round(body, rad))
            {
                using (var fill = new SolidBrush(Color.FromArgb(255, 253, 247))) g.FillPath(fill, path);
                var state = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                using (var hb = new SolidBrush(head)) g.FillRectangle(hb, body.X, body.Y, body.Width, hh);
                g.Restore(state);
                using (var pen = new Pen(Color.FromArgb(220, 180, 160, 140), Math.Max(1f, Theme.Scale)))
                    g.DrawPath(pen, path);
            }
            // two tiny binder loops on the pastel header
            using (var pen = new Pen(Color.FromArgb(200, 130, 122, 112), Math.Max(1.2f, 1.5f * Theme.Scale)))
            {
                int ly = body.Y - S(2), lh = S(5);
                g.DrawLine(pen, body.X + body.Width / 3, ly, body.X + body.Width / 3, ly + lh);
                g.DrawLine(pen, body.X + body.Width * 2 / 3, ly, body.X + body.Width * 2 / 3, ly + lh);
            }
            string num = DateTime.Today.Day.ToString();
            var nr = new Rectangle(body.X, body.Y + hh, body.Width, Math.Max(S(6), body.Height - hh));
            TextRenderer.DrawText(g, num, calNumFont, nr, Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        Tab TabAt(Point p) { return tabs.Find(t => t.Bounds.Contains(p)); }
        static bool Same(Tab a, Tab b) { return a == b || (a != null && b != null && a.Kind == b.Kind && a.Memo == b.Memo); }

        void Activate(Tab t)
        {
            if (t.Kind == Kind.Memo) { if (!t.Memo.Floating) Open(t.Memo, null); }
            else if (t.Kind == Kind.Search) OpenSearch();
        }

        void Open(Memo m, string find)
        {
            if (panel.Visible && panel.Memo == m) return;
            SaveNow();
            openSealed = null;
            anchor = tabs.Find(t => t.Memo == m) ?? tabs[0];
            panel.Size = new Size(S(data.PanelW), S(data.PanelH));
            panel.ShowMemo(m, false, find);
            ShowPanel();
        }
        void OpenSearch()
        {
            if (panel.Visible && panel.Searching) return;
            SaveNow();
            openSealed = null;
            anchor = tabs[0];
            panel.Size = new Size(S(data.PanelW), S(data.PanelH));
            panel.ShowSearch();
            ShowPanel();
        }
        void ShowPanel()
        {
            Rectangle wa = CurrentScreen().WorkingArea, t = anchor.Bounds;
            t.Offset(bar.Location);
            int w = panel.Width, h = panel.Height, x, y;
            if (data.Edge == Edge.Top) { x = t.Left; y = bar.Bottom + S(2); }
            else { x = data.Edge == Edge.Left ? bar.Right + S(2) : bar.Left - w - S(2); y = t.Top; }
            panel.Location = new Point(Math.Max(wa.Left, Math.Min(x, wa.Right - w)), Math.Max(wa.Top, Math.Min(y, wa.Bottom - h)));
            if (!panel.Visible) panel.Show();
            try { panel.Opacity = Theme.FrameOpacity; } catch { }
            outSince = DateTime.MaxValue;
            waitForPointer = false;
        }

        static int Unscale(int px) { return (int)Math.Round(px / Theme.Scale); }

        // ---- hotkeys ----
        void RegisterKeys()
        {
            string failed = "";
            if (!hotkeys.Set(1, data.NewKey)) failed += " " + Hotkeys.Name(data.NewKey);
            if (!hotkeys.Set(2, data.SearchKey)) failed += " " + Hotkeys.Name(data.SearchKey);
            if (!hotkeys.Set(3, data.CalKey)) failed += " " + Hotkeys.Name(data.CalKey);
            if (failed.Length > 0) tray.ShowBalloonTip(5000, "단축키를 쓸 수 없습니다", "다른 프로그램이 사용 중입니다:" + failed + "\n'단축키 설정'에서 바꿔 주세요.", ToolTipIcon.Warning);
        }
        void OnHotkey(int id)
        {
            if (busy > 0 || pressed) return;
            if (id == 1) Add(new Memo());
            else if (id == 3) ToggleCalendar();
            else
            {
                OpenSearch();
                waitForPointer = true;
                panel.FocusSearch();
            }
        }
        void HotkeySettings()
        {
            ClosePanel();
            busy++;
            try
            {
                hotkeys.Clear(1); hotkeys.Clear(2); hotkeys.Clear(3);   // so the keys reach the dialog
                if (Dialogs.HotkeySettings(ref data.NewKey, ref data.SearchKey, ref data.CalKey)) SaveNow();
                RegisterKeys();
            }
            finally { busy--; }
        }

        // ---- alarms ----
        void CheckAlarms(DateTime now)
        {
            foreach (var m in data.Memos)
                if (m.Alarm != DateTime.MinValue && m.Alarm <= now) Ring(m, m.Title, m.Alarm);
            foreach (var s in data.Vault)
                if (s != openSealed && s.Alarm != DateTime.MinValue && s.Alarm <= now) Ring(s, "잠긴 메모", s.Alarm);
        }
        void Ring(object target, string title, DateTime due)
        {
            if (alarms.Exists(a => a.Target == target)) return;
            string detail = due.ToString("M월 d일 HH:mm") + ((DateTime.Now - due).TotalMinutes > 2 ? "\n(코코메모가 꺼져 있는 동안 지난 알림)" : "");
            var w = new AlarmWindow(title, detail, target, due, alarms.Count);
            w.FormClosed += delegate
            {
                alarms.Remove(w);
                if (w.Snooze == null) return;
                bool snooze = w.Snooze == true;
                DateTime next = snooze ? DateTime.Now.AddMinutes(10) : DateTime.MinValue;
                var memo = w.Target as Memo;
                var locked = w.Target as Sealed;
                // leave it alone if the time was changed while the window was open
                if (memo != null && memo.Alarm == w.Due) memo.Alarm = next;
                if (locked != null && locked.Alarm == w.Due) locked.Alarm = next;
                SaveNow();
            };
            alarms.Add(w);
            System.Media.SystemSounds.Exclamation.Play();
            w.Show();
        }
        // The memo is leaving (deleted, locked, opened from the vault): close its window, keep its alarm.
        void Dismiss(object target)
        {
            foreach (var w in alarms.FindAll(a => a.Target == target)) w.Close();
        }
        void SetAlarm(Memo m)
        {
            busy++;
            try
            {
                DateTime? at = Dialogs.Alarm(m.Title, m.Alarm);
                if (at == null || !data.Memos.Contains(m)) return;
                Dismiss(m);
                m.Alarm = at.Value;
                SaveNow();
            }
            finally { busy--; }
        }

        // ---- trash ----
        void MoveToTrash(Memo m)
        {
            Dismiss(m);
            CloseFloat(m);
            m.Floating = false;
            data.Memos.Remove(m);
            data.Trash.Insert(0, new Trashed { Memo = m, At = DateTime.Now });
            data.PurgeTrash(DateTime.Now);
            Arrange(); SaveNow();
        }
        void Restore(Trashed t)
        {
            data.Trash.Remove(t);
            if (t.Memo.Alarm <= DateTime.Now) t.Memo.Alarm = DateTime.MinValue;
            data.Memos.Add(t.Memo);
            Arrange(); SaveNow();
        }
        void ShowTrash()
        {
            if (busy > 0) return;
            busy++;
            try
            {
                data.PurgeTrash(DateTime.Now);
                while (data.Trash.Count > 0)
                {
                    int i;
                    var action = Dialogs.TrashList(data.Trash, out i);
                    if (action == Dialogs.TrashAction.Close) return;
                    if (action == Dialogs.TrashAction.Restore) Restore(data.Trash[i]);
                    else if (action == Dialogs.TrashAction.Delete)
                    {
                        if (!Confirm("'" + data.Trash[i].Memo.Title + "' 메모를 완전히 삭제할까요? 되살릴 수 없습니다.")) continue;
                        data.Trash.RemoveAt(i); Store.SaveAndPurge(data);
                    }
                    else if (Confirm("휴지통을 비울까요? 되살릴 수 없습니다.")) { data.Trash.Clear(); Store.SaveAndPurge(data); }
                }
            }
            finally { busy--; }
        }

        // ---- guide ----
        void ShowGuide()
        {
            Memo m = data.Memos.Find(x => x.Title == Guide.Title && x.Body == Guide.Body);
            if (m == null) { Add(new Memo { Title = Guide.Title, Body = Guide.Body }); return; }
            if (m.Floating) { Front(m); return; }
            ClosePanel(); Open(m, null); waitForPointer = true;
        }

        // ---- detached stickers ----
        void Detach(Memo m)
        {
            Point at = panel.Visible && panel.Memo == m ? panel.Location : Point.Empty;
            ClosePanel();
            if (at == Point.Empty)
            {
                Rectangle wa = CurrentScreen().WorkingArea;
                at = new Point(wa.Left + wa.Width / 3 + floats.Count * S(24), wa.Top + wa.Height / 4 + floats.Count * S(24));
            }
            m.Floating = true; m.OnTop = true;
            m.X = at.X; m.Y = at.Y; m.W = data.PanelW; m.H = data.PanelH;
            ShowFloat(m);
            bar.Invalidate(); SaveNow();
        }
        void ShowFloat(Memo m)
        {
            if (floats.ContainsKey(m)) return;
            var f = new MemoPanel { Floating = true, All = data.Memos };
            f.Changed = () => { dirtySince = DateTime.Now; bar.Invalidate(); };
            f.MenuShown = menu => openMenu = menu;
            f.ShowContext = (owner, pt) =>
            {
                var menu = new ContextMenuStrip();
                FillMenu(menu, m);
                openMenu = menu;
                menu.Show(pt);
            };
            f.CloseRequested = () => { };                     // Esc does not remove a sticker
            f.PinRequested = () => bar.BeginInvoke((Action)(() => Attach(m)));
            f.LockRequested = () => bar.BeginInvoke((Action)(() => Lock(new List<Memo> { m })));
            f.Moved = () => { m.X = f.Left; m.Y = f.Top; SaveNow(); };
            f.Resized = () => { m.W = Unscale(f.Width); m.H = Unscale(f.Height); SaveNow(); };
            f.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            f.Size = new Size(S(Math.Max(270, m.W)), S(Math.Max(200, m.H)));
            var box = new Rectangle(new Point(m.X, m.Y), f.Size);
            if (!Array.Exists(Screen.AllScreens, s => s.WorkingArea.IntersectsWith(box)))
                box.Location = Screen.PrimaryScreen.WorkingArea.Location;   // that monitor is gone
            f.Location = box.Location;
            floats[m] = f;
            f.ShowMemo(m, false, null);
            f.Show();
            try { f.Opacity = Theme.FrameOpacity; } catch { }
            f.ApplyOnTop();
        }
        void CloseFloat(Memo m)
        {
            MemoPanel f;
            if (!floats.TryGetValue(m, out f)) return;
            floats.Remove(m);
            f.Hide(); f.Dispose();
        }
        void Attach(Memo m)
        {
            CloseFloat(m);
            m.Floating = false;
            Arrange(); SaveNow();
        }
        void Front(Memo m)
        {
            ShowFloat(m);
            var f = floats[m];
            f.TopMost = true; f.Activate(); f.BringToFront();
            f.TopMost = m.OnTop;
        }

        void ClosePanel()
        {
            if (!panel.Visible) return;
            panel.Hide();
            SaveNow();
            openSealed = null;
            panel.Memo = null;
            waitForPointer = false;
        }

        void Tick(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            if ((now - dirtySince).TotalMilliseconds > 800) SaveNow();
            if (busy == 0 && Math.Abs((now - alarmChecked).TotalSeconds) >= 1) { alarmChecked = now; CheckAlarms(now); }
            if (busy > 0 || pressed || panel.Resizing || MemoPanel.DialogsOpen > 0 || tray.ContextMenuStrip.Visible || (openMenu != null && openMenu.Visible)) return;

            Point p = Cursor.Position;
            Point local = new Point(p.X - bar.Left, p.Y - bar.Top);
            Tab over = bar.Bounds.Contains(p) ? TabAt(local) : null;
            if (!Same(over, hover))
            {
                hover = over; hoverSince = now;
                if (calTipShown) { calTipShown = false; calTip.Hide(bar); }
                bar.Invalidate();
            }
            bool overCal = over != null && over.Kind == Kind.Calendar;
            if (overCal && !calTipShown && (now - hoverSince).TotalMilliseconds > 420)
            {
                calTipShown = true;
                calTip.Show(CalendarTip(), bar, new Point(over.Bounds.Left, over.Bounds.Bottom + S(4)), 7000);
            }
            bool typingNow = panel.Visible && (now - panel.LastKey).TotalSeconds < 2;
            if (over != null && over.Kind != Kind.Calendar && (now - hoverSince).TotalMilliseconds > 180 && !typingNow) Activate(over);

            if (!panel.Visible) return;
            bool inPanel = panel.Bounds.Contains(p);
            if (inPanel) waitForPointer = false;
            bool inside = inPanel || bar.Bounds.Contains(p) || (Control.MouseButtons != MouseButtons.None && panel.ContainsFocus);
            if (inside || waitForPointer) { outSince = DateTime.MaxValue; return; }
            if (outSince == DateTime.MaxValue) outSince = now;
            bool typing = panel.ContainsFocus && (now - panel.LastKey).TotalSeconds < 2;
            if (!typing && (now - outSince).TotalMilliseconds > 400) ClosePanel();
        }

        // ---- mouse on the tabs ----
        void BarDown(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            pressed = true; dragging = false; pressedTab = TabAt(e.Location);
            pressAt = Cursor.Position; dragFrom = bar.Location;
            sizing = pressedTab != null && pressedTab.Kind == Kind.Size;
            sizeFrom = new Size(data.TabW, data.TabH);
            if (sizing) ClosePanel();
        }
        void BarMove(object s, MouseEventArgs e)
        {
            if (!pressed) return;
            Point p = Cursor.Position;
            int dx = p.X - pressAt.X, dy = p.Y - pressAt.Y;
            if (sizing) { ResizeTabs(dx, dy); return; }
            if (!dragging && Math.Abs(dx) + Math.Abs(dy) < S(6)) return;
            if (!dragging) { dragging = true; ClosePanel(); }
            bar.Location = new Point(dragFrom.X + dx, dragFrom.Y + dy);
        }
        void BarUp(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                var menu = new ContextMenuStrip();
                var t = TabAt(e.Location);
                FillMenu(menu, t != null ? t.Memo : null);
                openMenu = menu;
                menu.Show(Cursor.Position);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            pressed = false;
            if (sizing) { sizing = false; SaveNow(); return; }
            if (dragging) { dragging = false; Snap(Cursor.Position); return; }
            if (pressedTab == null) return;
            if (pressedTab.Kind == Kind.Calendar) { calTipShown = false; calTip.Hide(bar); ToggleCalendar(); }
            else if (pressedTab.Kind == Kind.Locked) { ClosePanel(); bar.BeginInvoke((Action)ShowVault); }
            else if (pressedTab.Kind == Kind.Memo && pressedTab.Memo.Floating) Front(pressedTab.Memo);
            else if (pressedTab.Kind == Kind.New)
            {
                var menu = new ContextMenuStrip();
                AddNewItems(menu);
                openMenu = menu;
                menu.Show(Cursor.Position);
            }
            else
            {
                Activate(pressedTab);
                waitForPointer = true;
                if (pressedTab.Kind == Kind.Search) panel.FocusSearch();
            }
        }

        // Dragging the dotted handle changes the size of the docked tabs.
        void ResizeTabs(int dx, int dy)
        {
            bool top = data.Edge == Edge.Top;
            int count = Math.Max(1, tabs.FindAll(t => t.Kind == Kind.Memo || t.Kind == Kind.Locked).Count);
            int w = sizeFrom.Width + Unscale(data.Edge == Edge.Right ? -dx : dx) / (top ? count + 1 : 1);
            int h = sizeFrom.Height + Unscale(dy) / (top ? 1 : count + 1);
            data.TabW = Math.Max(60, Math.Min(220, w));
            data.TabH = Math.Max(18, Math.Min(44, h));
            Arrange();
            KeepAt(dragFrom);
        }
        // Keep the bar where it is along its edge while its size changes.
        void KeepAt(Point where)
        {
            Rectangle wa = CurrentScreen().WorkingArea;
            double free = data.Edge == Edge.Top ? wa.Width - bar.Width : wa.Height - bar.Height;
            double at = data.Edge == Edge.Top ? where.X - wa.Left : where.Y - wa.Top;
            data.Offset = free <= 0 ? 0 : Math.Max(0, Math.Min(1, at / free));
            Arrange();
        }

        void Snap(Point p)
        {
            var screen = Screen.FromPoint(p);
            Rectangle wa = screen.WorkingArea;
            int top = p.Y - wa.Top, left = p.X - wa.Left, right = wa.Right - p.X;
            Point dropped = bar.Location;
            data.Screen = screen.DeviceName;
            data.Edge = top <= left && top <= right ? Edge.Top : (left <= right ? Edge.Left : Edge.Right);
            Arrange();   // first to learn the new size
            double free = data.Edge == Edge.Top ? wa.Width - bar.Width : wa.Height - bar.Height;
            double at = data.Edge == Edge.Top ? dropped.X - wa.Left : dropped.Y - wa.Top;
            data.Offset = free <= 0 ? 0 : Math.Max(0, Math.Min(1, at / free));
            Arrange();
            SaveNow();
        }

        // ---- menus ----
        // Switch the visual design theme and repaint every open tab, panel and sticker.
        void ApplyDesign(int d)
        {
            if (d < 0 || d >= Theme.DesignNames.Length) d = 0;
            if (Theme.Design == d && data.Design == d) return;
            Theme.Design = d;
            data.Design = d;
            try { bar.Opacity = Theme.FrameOpacity; } catch { }
            Arrange();
            panel.ApplyTheme();
            if (panel.Visible)
            {
                if (panel.Searching) panel.ShowSearch();
                else if (panel.Memo != null) panel.ShowMemo(panel.Memo, openSealed != null, null);
            }
            foreach (var kv in floats)
            {
                kv.Value.ApplyTheme();
                kv.Value.ShowMemo(kv.Key, false, null);
            }
            if (cal != null) cal.ReloadData();
            SaveNow();
        }

        void Add(Memo m)
        {
            ClosePanel();
            m.Color = data.Memos.Count % Theme.Names.Length;
            data.Memos.Add(m);
            if (m.IsChecklist) m.Items.Add(new Item());
            Arrange(); SaveNow();
            Open(m, null);
            waitForPointer = true;
            panel.FocusTitle();
        }
        void AddNewItems(ContextMenuStrip menu)
        {
            menu.Items.Add("새 메모", null, delegate { Add(new Memo()); });
            menu.Items.Add("새 체크리스트 (업무)", null, delegate { Add(new Memo { Title = "업무", IsChecklist = true, Group = "업무" }); });
            menu.Items.Add("새 체크리스트 (개인)", null, delegate { Add(new Memo { Title = "개인", IsChecklist = true, Group = "개인" }); });
        }

        void FillMenu(ContextMenuStrip menu, Memo m)
        {
            menu.Items.Clear();
            AddNewItems(menu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(cal != null && cal.Visible ? "달력 숨기기" : "달력 열기", null, delegate { bar.BeginInvoke((Action)ToggleCalendar); });
            if (m != null)
            {
                menu.Items.Add(new ToolStripSeparator());
                if (m.Floating) menu.Items.Add("다시 붙이기", null, delegate { bar.BeginInvoke((Action)(() => Attach(m))); });
                else menu.Items.Add("떼어내서 스티커로", null, delegate { bar.BeginInvoke((Action)(() => Detach(m))); });
                string alarmText = m.Alarm == DateTime.MinValue ? "알림 설정" : "알림 설정 (" + m.Alarm.ToString("M/d HH:mm") + ")";
                menu.Items.Add(alarmText, null, delegate { ClosePanel(); bar.BeginInvoke((Action)(() => SetAlarm(m))); });
                menu.Items.Add("이 메모 잠그기", null, delegate { bar.BeginInvoke((Action)(() => Lock(new List<Memo> { m }))); });
                var color = new ToolStripMenuItem("색 바꾸기");
                for (int c = 0; c < Theme.Names.Length; c++)
                {
                    int chosen = c;
                    color.DropDownItems.Add(Theme.Names[c], null, delegate { ClosePanel(); m.Color = chosen; bar.Invalidate(); SaveNow();
                        MemoPanel f;
                        if (floats.TryGetValue(m, out f)) f.ShowMemo(m, false, null); });
                }
                menu.Items.Add(color);
                if (data.Memos.IndexOf(m) > 0) menu.Items.Add("순서 앞으로", null, delegate
                {
                    ClosePanel();
                    int i = data.Memos.IndexOf(m);
                    data.Memos.RemoveAt(i); data.Memos.Insert(i - 1, m);
                    Arrange(); SaveNow();
                });
                menu.Items.Add("이 메모 삭제", null, delegate
                {
                    bar.BeginInvoke((Action)(() =>
                    {
                        ClosePanel();
                        if (!Confirm("'" + m.Title + "' 메모를 휴지통으로 보낼까요?\n30일 안에는 되살릴 수 있습니다.")) return;
                        MoveToTrash(m);
                    }));
                });
            }
            menu.Items.Add(new ToolStripSeparator());
            if (data.Memos.Count > 0) menu.Items.Add("모든 메모 잠그기", null, delegate { bar.BeginInvoke((Action)(() => Lock(new List<Memo>(data.Memos)))); });
            if (data.Vault.Count > 0) menu.Items.Add("잠긴 메모 보기", null, delegate { ClosePanel(); bar.BeginInvoke((Action)ShowVault); });
            if (data.Lock != null) menu.Items.Add("비밀번호 바꾸기", null, delegate { bar.BeginInvoke((Action)ChangePassword); });
            menu.Items.Add(new ToolStripSeparator());
            string[] names = { "위에 붙이기", "왼쪽에 붙이기", "오른쪽에 붙이기" };
            for (int k = 0; k < 3; k++)
            {
                Edge edge = (Edge)k;
                var item = new ToolStripMenuItem(names[k]) { Checked = data.Edge == edge };
                item.Click += delegate { ClosePanel(); data.Edge = edge; Arrange(); SaveNow(); };
                menu.Items.Add(item);
            }
            var design = new ToolStripMenuItem("디자인 테마");
            for (int k = 0; k < Theme.DesignNames.Length; k++)
            {
                int chosen = k;
                var item = new ToolStripMenuItem(Theme.DesignNames[k]) { Checked = Theme.Design == k };
                item.Click += delegate { bar.BeginInvoke((Action)(() => ApplyDesign(chosen))); };
                design.DropDownItems.Add(item);
            }
            menu.Items.Add(design);
            menu.Items.Add(new ToolStripSeparator());
            if (data.Trash.Count > 0) menu.Items.Add("휴지통 (" + data.Trash.Count + ")", null, delegate { ClosePanel(); bar.BeginInvoke((Action)ShowTrash); });
            menu.Items.Add("백업 저장...", null, delegate { bar.BeginInvoke((Action)BackupSave); });
            menu.Items.Add("백업 불러오기...", null, delegate { bar.BeginInvoke((Action)BackupLoad); });
            menu.Items.Add("단축키 설정", null, delegate { bar.BeginInvoke((Action)HotkeySettings); });
            menu.Items.Add("사용법 보기", null, delegate { bar.BeginInvoke((Action)ShowGuide); });
            var top = new ToolStripMenuItem("다른 창 위에 항상 표시") { Checked = data.BarOnTop };
            top.Click += delegate { data.BarOnTop = !data.BarOnTop; bar.TopMost = data.BarOnTop; SaveNow(); };
            menu.Items.Add(top);
            var auto = new ToolStripMenuItem("윈도우 시작할 때 실행") { Checked = data.AutoStart };
            auto.Click += delegate { data.AutoStart = !data.AutoStart; SetAutoStart(data.AutoStart); SaveNow(); };
            menu.Items.Add(auto);
            menu.Items.Add("탭 크기 원래대로", null, delegate { ClosePanel(); data.TabW = 84; data.TabH = 23; Arrange(); SaveNow(); });
            menu.Items.Add("업데이트 확인", null, delegate { CheckUpdate(true); });
            menu.Items.Add("종료", null, delegate { bar.Close(); });
        }

        // ---- locking ----
        bool Confirm(string question)
        {
            busy++;
            try
            {
                return MessageBox.Show(question, "cocomemo", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }
            finally { busy--; }
        }
        bool EnsurePassword()
        {
            if (data.Lock != null) return true;
            busy++;
            try
            {
                string pw = Dialogs.Password("잠금에 쓸 비밀번호를 정하세요.\n잊어버리면 잠긴 메모를 다시 볼 수 없습니다.", true);
                if (pw == null) return false;
                data.Lock = Vault.Create(pw);
                return true;
            }
            finally { busy--; }
        }
        void Lock(List<Memo> memos)
        {
            ClosePanel();
            if (!EnsurePassword()) return;
            try
            {
                foreach (var m in memos) { Dismiss(m); CloseFloat(m); m.Floating = false; }
                var sealedNow = memos.ConvertAll(m => Vault.Seal(data.Lock, m));
                data.Vault.AddRange(sealedNow);
                foreach (var m in memos) data.Memos.Remove(m);
                Arrange();
                Store.SaveAndPurge(data);
            }
            catch (Exception ex) { MessageBox.Show("잠그지 못했습니다: " + ex.Message); }
        }
        void Unlock(Memo m, Sealed s)
        {
            Dismiss(s);
            m.Alarm = s.Alarm;
            data.Vault.Remove(s);
            data.Memos.Add(m);
            Arrange(); SaveNow();
        }
        void ToggleLock()
        {
            var m = panel.Memo;
            if (m == null) return;
            if (openSealed == null) { Lock(new List<Memo> { m }); return; }
            var s = openSealed;
            openSealed = null;
            panel.Hide(); panel.Memo = null;
            Unlock(m, s);
        }
        string AskPrivateKey()
        {
            string pw = Dialogs.Password("비밀번호를 입력하세요.", false);
            if (pw == null) return null;
            string key = Vault.Open(data.Lock, pw);
            if (key == null) MessageBox.Show("비밀번호가 맞지 않습니다.");
            return key;
        }
        void ShowVault()
        {
            if (data.Lock == null || data.Vault.Count == 0 || busy > 0) return;
            busy++;
            try
            {
                string key = AskPrivateKey();
                if (key == null) return;
                var entries = new List<Sealed>(); var memos = new List<Memo>();
                int damaged = 0;
                foreach (var s in data.Vault)
                    try { memos.Add(Vault.Unseal(key, s)); entries.Add(s); }
                    catch { damaged++; }
                if (damaged > 0) MessageBox.Show(damaged + "개의 잠긴 메모를 읽지 못했습니다.");
                while (memos.Count > 0)
                {
                    int i;
                    var action = Dialogs.VaultList(memos, out i);
                    if (action == Dialogs.VaultAction.Close) return;
                    if (action == Dialogs.VaultAction.Open)
                    {
                        Dismiss(entries[i]);
                        memos[i].Alarm = entries[i].Alarm;
                        openSealed = entries[i];
                        anchor = tabs.Find(t => t.Kind == Kind.Locked) ?? tabs[0];
                        panel.ShowMemo(memos[i], true, null);
                        ShowPanel();
                        waitForPointer = true;
                        return;
                    }
                    if (action == Dialogs.VaultAction.Unlock) Unlock(memos[i], entries[i]);
                    else
                    {
                        if (!Confirm("'" + memos[i].Title + "' 메모를 삭제할까요?")) continue;
                        Dismiss(entries[i]); data.Vault.Remove(entries[i]); Arrange(); Store.SaveAndPurge(data);
                    }
                    memos.RemoveAt(i); entries.RemoveAt(i);
                }
            }
            finally { busy--; }
        }
        void ChangePassword()
        {
            busy++;
            try
            {
                string key = AskPrivateKey();
                if (key == null) return;
                string pw = Dialogs.Password("새 비밀번호를 정하세요.", true);
                if (pw == null) return;
                data.Lock = Vault.ChangePassword(data.Lock, key, pw);
                Store.SaveAndPurge(data);
                MessageBox.Show("비밀번호를 바꿨습니다.");
            }
            finally { busy--; }
        }

        // ---- desk calendar ----
        string CalendarTip()
        {
            return Agenda.TodayTip(data, DateTime.Today);
        }

        void ToggleCalendar()
        {
            if (cal == null)
            {
                cal = new CalendarWindow(data);
                cal.Changed = () => { dirtySince = DateTime.Now; bar.Invalidate(); };
                cal.ArrangeNeeded = () => { Arrange(); dirtySince = DateTime.Now; };
                cal.OpenMemo = m =>
                {
                    if (m == null) return;
                    if (m.Floating) Front(m);
                    else { Open(m, null); waitForPointer = true; }
                };
                cal.FormClosed += delegate { cal = null; bar.Invalidate(); };
                cal.Location = CalendarHome(cal.Size);
                cal.Show();
            }
            else if (cal.Visible)
            {
                cal.HideWindow();
            }
            else
            {
                cal.Location = CalendarHome(cal.Size);
                cal.ShowWindow();
            }
            bar.Invalidate();
            SaveNow();
        }

        // Remembered position if it is still on a screen; otherwise the centre of the current screen.
        Point CalendarHome(Size size)
        {
            Rectangle wa = CurrentScreen().WorkingArea;
            if (data.CalX != int.MinValue && data.CalY != int.MinValue)
            {
                var box = new Rectangle(new Point(data.CalX, data.CalY), size);
                if (Array.Exists(Screen.AllScreens, s => s.WorkingArea.IntersectsWith(box))) return box.Location;
            }
            return new Point(wa.Left + Math.Max(0, (wa.Width - size.Width) / 2), wa.Top + Math.Max(0, (wa.Height - size.Height) / 2));
        }

        // ---- backup / restore ----
        void SyncOpenSealed()
        {
            if (openSealed != null && panel.Memo != null)
            {
                int i = data.Vault.IndexOf(openSealed);
                if (i >= 0) data.Vault[i] = openSealed = Vault.Seal(data.Lock, panel.Memo);
            }
        }

        void FlushAll()
        {
            panel.Flush(true);
            foreach (var f in floats.Values) f.Flush(true);
            SyncOpenSealed();
        }

        void BackupSave()
        {
            if (busy > 0) return;
            busy++;
            try
            {
                FlushAll();
                using (var dlg = new SaveFileDialog
                {
                    Title = "백업 저장", Filter = "코코메모 백업 (*.xml)|*.xml", DefaultExt = "xml",
                    FileName = "cocomemo-backup-" + DateTime.Now.ToString("yyyyMMdd") + ".xml", OverwritePrompt = true
                })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    try { Store.Export(data, dlg.FileName); }
                    catch (Exception ex) { MessageBox.Show("백업을 저장하지 못했습니다.\n" + ex.Message, "cocomemo"); return; }
                    MessageBox.Show("백업을 저장했습니다.\n" + dlg.FileName + "\n메모 " + data.Memos.Count + "개 · 일정 " + data.Events.Count +
                        "개 · 잠긴 메모 " + data.Vault.Count + "개", "cocomemo");
                }
            }
            finally { busy--; }
        }

        void BackupLoad()
        {
            if (busy > 0) return;
            busy++;
            try
            {
                using (var dlg = new OpenFileDialog
                {
                    Title = "백업 불러오기", Filter = "코코메모 백업 (*.xml)|*.xml|모든 파일 (*.*)|*.*", CheckFileExists = true
                })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    Data loaded = Store.TryImport(dlg.FileName);
                    if (loaded == null)
                    {
                        MessageBox.Show("코코메모 백업 파일이 아니거나 읽을 수 없습니다.\n" + dlg.FileName, "cocomemo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    FlushAll();
                    string counts = "메모 " + loaded.Memos.Count + "개 · 일정 " + loaded.Events.Count + "개 · 잠긴 메모 " + loaded.Vault.Count + "개 · 휴지통 " + loaded.Trash.Count + "개";
                    if (MessageBox.Show("현재 내용을 이 백업으로 바꿉니다.\n\n백업 내용: " + counts +
                        "\n\n지금 내용은 cocomemo.xml.bak 으로 따로 보관한 뒤 바꿉니다. 계속할까요?", "cocomemo",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    try
                    {
                        SaveNow();
                        if (File.Exists(Store.FilePath)) File.Copy(Store.FilePath, Store.FilePath + ".bak", true);
                    }
                    catch { }
                    Store.CopyInto(data, loaded);
                    ReloadFromData();
                    MessageBox.Show("백업을 불러왔습니다.\n메모 " + data.Memos.Count + "개 · 일정 " + data.Events.Count + "개", "cocomemo");
                }
            }
            finally { busy--; }
        }

        // Refresh every window after the data object's contents were replaced.
        void ReloadFromData()
        {
            openSealed = null;
            ClosePanel();
            foreach (var f in new List<MemoPanel>(floats.Values)) { try { f.Hide(); f.Dispose(); } catch { } }
            floats.Clear();
            Theme.Design = data.Design;
            try { bar.Opacity = Theme.FrameOpacity; } catch { }
            bar.TopMost = data.BarOnTop;
            SetAutoStart(data.AutoStart);
            Arrange();
            RegisterKeys();
            foreach (var m in data.Memos) if (m.Floating) ShowFloat(m);
            data.PurgeTrash(DateTime.Now);
            if (cal != null) cal.ReloadData();
            SaveNow();
        }

        void CheckUpdate(bool manual)
        {
            Updater.Check(bar, manual, show => { busy++; try { show(); } finally { busy--; } }, () => bar.Close());
        }

        static void SetAutoStart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    k.DeleteValue("EdgeMemo", false);   // earlier name
                    if (on) k.SetValue("cocomemo", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("cocomemo", false);
                }
            }
            catch { }
        }

        void SaveNow()
        {
            dirtySince = DateTime.MaxValue;
            try
            {
                SyncOpenSealed();
                Store.Save(data);
                saveWarned = false;
            }
            catch (Exception ex)
            {
                dirtySince = DateTime.Now.AddSeconds(5);
                if (saveWarned) return;
                saveWarned = true;
                tray.ShowBalloonTip(5000, "저장 실패", ex.Message, ToolTipIcon.Warning);
            }
        }

        void OnClosing(object s, FormClosingEventArgs e)
        {
            tick.Stop();
            panel.Flush(true);
            foreach (var f in floats.Values) f.Flush(true);
            if (cal != null) { cal.CloseForExit(); cal = null; }
            SaveNow();
            tray.Visible = false;
            ExitThread();
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--make-key") { Updater.MakeKey(); return; }
            if (args.Length > 1 && args[0] == "--sign") { Updater.Sign(args[1]); return; }
            // after an update, give the previous copy a moment to close
            if (args.Length > 0 && args[0] == "--updated") Thread.Sleep(2000);
            bool first;
            bool noOld;
            using (var old = new Mutex(true, "EdgeMemo.SingleInstance", out noOld))
            using (var mutex = new Mutex(true, "cocomemo.SingleInstance", out first))
            {
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!first || !noOld)
                {
                    MessageBox.Show("cocomemo가 이미 실행 중입니다.\n새 버전을 쓰려면 기존 것을 먼저 종료해 주세요.", "cocomemo");
                    return;
                }
                Application.Run(new App());
            }
        }
    }
}
