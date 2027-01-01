using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CocoMemo
{
    // The window that unfolds from a tab: text memo, checklist, or search.
    class MemoPanel : ToolWindow
    {
        public Memo Memo;
        public bool Searching;
        public DateTime LastKey = DateTime.MinValue;
        public Action Changed, CloseRequested, LockRequested;
        public Action<ContextMenuStrip> MenuShown;
        public Action<Control, Point> ShowContext;   // right-click on header / toolbar / status bar
        public Action<Memo, string> ResultChosen;
        public List<Memo> All;
        public bool Floating;                  // true for a detached sticker
        public Action PinRequested, Moved, Resized;
        public bool Resizing { get { return grip.Capture; } }
        public static int DialogsOpen;      // modal dialogs opened from a checklist row pause auto-close
        readonly Font pillFont = new Font("맑은 고딕", 7.5f, FontStyle.Bold);

        readonly Panel header = new Panel(), body = new Panel();
        readonly FlowLayoutPanel tools = new FlowLayoutPanel();
        readonly TextBox title = new TextBox(), query = new TextBox();
        readonly FlatBtn lockBtn = new FlatBtn("잠금", 58, FontStyle.Regular), closeBtn = new FlatBtn("✕", 24, FontStyle.Regular);
        readonly FlatBtn pinBtn = new FlatBtn("떼기", 46, FontStyle.Regular);
        readonly CheckBox onTop = new CheckBox { Text = "맨 위에 고정", AutoSize = true, Visible = false };
        readonly Grip grip = new Grip();
        Point dragAt; bool moving;
        readonly Rich text = new Rich { Dock = DockStyle.Fill, AcceptsTab = true };
        readonly Panel rows = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        readonly Label status = new Label();
        readonly ListBox results = new ListBox();
        readonly List<Memo> hits = new List<Memo>();
        Rich active;
        bool loading;

        static int S(int v) { return Theme.S(v); }

        public MemoPanel()
        {
            Size = new Size(S(290), S(310));
            header.Dock = DockStyle.Top; header.Height = S(34);
            header.Paint += PaintHeader;
            tools.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Theme.Line(0), 1f))
                    e.Graphics.DrawLine(pen, 0, tools.Height - 1, tools.Width, tools.Height - 1);
            };
            tools.Paint += PaintFramePart;
            status.Paint += PaintFramePart;
            body.Paint += PaintFramePart;
            rows.Paint += delegate(object s, PaintEventArgs e)
            {
                if (Theme.Design != Theme.Planner) return;
                int step = S(26);
                if (step <= 0) return;
                int off = ((rows.AutoScrollPosition.Y % step) + step) % step;
                using (var pen = new Pen(Theme.Line(0), 1f))
                    for (int yy = off + step - 1; yy < rows.ClientSize.Height; yy += step)
                        e.Graphics.DrawLine(pen, 0, yy, rows.ClientSize.Width, yy);
            };
            title.BorderStyle = BorderStyle.None;
            title.Font = new Font("맑은 고딕", 10.5f, FontStyle.Bold);
            title.MaxLength = 40;
            title.ForeColor = Theme.Ink;
            header.Controls.Add(title); header.Controls.Add(pinBtn); header.Controls.Add(lockBtn); header.Controls.Add(closeBtn);
            pinBtn.Click += delegate { PinRequested(); };
            // a sticker is moved by dragging its coloured header
            header.MouseDown += (s, e) => { if (Floating && e.Button == MouseButtons.Left) { moving = true; dragAt = e.Location; } };
            header.MouseMove += (s, e) => { if (moving) Location = new Point(Left + e.X - dragAt.X, Top + e.Y - dragAt.Y); };
            header.MouseUp += (s, e) => { if (moving) { moving = false; Moved(); } };
            header.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && Memo != null && ShowContext != null) ShowContext(header, Cursor.Position);
            };
            tools.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && Memo != null && ShowContext != null) ShowContext(tools, Cursor.Position);
            };
            status.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && Memo != null && ShowContext != null) ShowContext(status, Cursor.Position);
            };
            closeBtn.Click += delegate { CloseRequested(); };
            lockBtn.Click += delegate { LockRequested(); };

            tools.Dock = DockStyle.Top; tools.Height = S(34); tools.Padding = new Padding(S(6), S(3), 0, 0); tools.WrapContents = false;
            AddTool("가−", 32, FontStyle.Regular, () => Resize_(-1));
            AddTool("가+", 32, FontStyle.Regular, () => Resize_(1));
            AddTool("B", 24, FontStyle.Bold, () => Toggle(FontStyle.Bold));
            AddTool("U", 24, FontStyle.Underline, () => Toggle(FontStyle.Underline));
            AddTool("S", 24, FontStyle.Strikeout, () => Toggle(FontStyle.Strikeout));
            FlatBtn ink = null, marker = null;
            ink = AddTool("글자색", 52, FontStyle.Regular, () => Palette(ink, false));
            marker = AddTool("형광펜", 52, FontStyle.Regular, () => Palette(marker, true));

            status.Dock = DockStyle.Bottom; status.Height = S(18); status.Padding = new Padding(S(10), 0, 0, 0);
            status.Font = new Font("맑은 고딕", 8f); status.ForeColor = Color.FromArgb(120, 110, 90);

            body.Dock = DockStyle.Fill; body.Padding = new Padding(S(10), S(6), S(10), S(2));
            body.Controls.Add(text); body.Controls.Add(rows); body.Controls.Add(results);
            results.Dock = DockStyle.Fill; results.BorderStyle = BorderStyle.None; results.IntegralHeight = false;
            results.Font = new Font("맑은 고딕", 9.5f);

            query.Dock = DockStyle.Top; query.Font = new Font("맑은 고딕", 11f);
            body.Controls.Add(query);

            Controls.Add(body); Controls.Add(status); Controls.Add(tools); Controls.Add(header);
            onTop.Font = status.Font;
            Controls.Add(onTop); Controls.Add(grip);
            grip.Done = () => { if (Memo != null && Memo.IsChecklist) BuildRows(-1); Resized(); };
            onTop.CheckedChanged += delegate
            {
                if (loading || Memo == null) return;
                Memo.OnTop = onTop.Checked; ApplyOnTop(); Changed();
            };
            Deactivate += delegate { if (Floating && Memo != null && !Memo.OnTop) SendBack(); };

            title.TextChanged += delegate { if (!loading && Memo != null) { Memo.Title = Store.Clean(title.Text); Arrange_(); Touch(); } };
            title.KeyDown += Keys_;
            query.KeyDown += Keys_;
            query.TextChanged += delegate { LastKey = DateTime.Now; Find(); };
            query.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Choose(); } };
            results.Click += delegate { Choose(); };
            text.KeyDown += Keys_;
            text.Enter += delegate { active = text; };
            flushTimer.Tick += delegate { Flush(false); };
            text.TextChanged += delegate { if (!loading && Memo != null) Defer(text, SaveText); };
            ApplyTheme();
        }

        // Header/paper painting for the three design themes.
        void PaintHeader(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            int c = Memo == null ? 0 : Memo.Color;
            Rectangle hr = header.ClientRectangle;
            if (Theme.Design == Theme.Glass)
            {
                using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, hr);
            }
            else if (Theme.Design == Theme.Planner)
            {
                using (var b = new SolidBrush(Theme.From(c))) g.FillRectangle(b, hr);
                // cute semi-transparent masking tape strip at the top center
                int th = S(11), tw = S(78), tx = (hr.Width - tw) / 2;
                if (tw > hr.Width - S(10)) tw = Math.Max(S(20), hr.Width - S(10));
                if (tx < S(5)) tx = S(5);
                Color tape = Theme.Mix(Theme.Accent(c), Color.FromArgb(250, 240, 205), 0.62f);
                using (var b = new SolidBrush(Color.FromArgb(150, tape)))
                    g.FillRectangle(b, tx, 0, tw, th);
                using (var pen = new Pen(Color.FromArgb(70, 160, 140, 100)))
                {
                    g.DrawLine(pen, tx, th - 1, tx + tw - 1, th - 1);
                    g.DrawLine(pen, tx, 1, tx + tw - 1, 1);
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(Theme.From(c)))
                {
                    g.FillPolygon(b, new[] { new Point(tx, 0), new Point(tx - S(3), 0), new Point(tx, S(4)) });
                    g.FillPolygon(b, new[] { new Point(tx + tw, 0), new Point(tx + tw + S(3), 0), new Point(tx + tw, S(4)) });
                }
            }
            else
            {
                using (var b = new LinearGradientBrush(hr, Theme.From(c), Theme.To(c), 0f))
                    g.FillRectangle(b, hr);
            }
            using (var pen = new Pen(Theme.Line(c), 1f))
                g.DrawLine(pen, 0, hr.Height - 1, hr.Width, hr.Height - 1);
            PaintFramePart(sender, e);
            if (Theme.Design == Theme.Glass)
                using (var b = new SolidBrush(Theme.Accent(c)))
                    g.FillRectangle(b, 0, 0, hr.Width, S(4));
        }

        // Draw the 1px outer frame of the unfolded memo on top of each section's own background.
        void PaintFramePart(object sender, PaintEventArgs e)
        {
            if (!Theme.Framed) return;
            var part = sender as Control;
            if (part == null) return;
            var g = e.Graphics;
            g.TranslateTransform(-part.Left, -part.Top);
            Theme.PaintFrame(g, ClientRectangle, Memo != null ? Memo.Color : 0);
            g.TranslateTransform(part.Left, part.Top);
        }

        // Apply the current design theme: glass opacity, header height and colors.
        public void ApplyTheme()
        {
            try { Opacity = Theme.FrameOpacity; } catch { }
            int hh = Theme.Design == Theme.Planner ? S(46) : S(34);
            if (header.Height != hh) header.Height = hh;
            Paint_(Memo != null ? Memo.Color : 0);
            var old = Region;
            using (var p = Theme.Note(new Rectangle(0, 0, Width, Height), S(18)))
                Region = new Region(p);
            if (old != null) old.Dispose();
        }

        FlatBtn AddTool(string label, int w, FontStyle style, Action act)
        {
            var b = new FlatBtn(label, w, style);
            b.Click += delegate { act(); };
            tools.Controls.Add(b);
            return b;
        }

        void Keys_(object s, KeyEventArgs e)
        {
            LastKey = DateTime.Now;
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseRequested(); }
            else if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; ((TextBoxBase)s).SelectAll(); }
        }

        void Touch() { LastKey = DateTime.Now; Changed(); }
        // Saving reads the formatted text, which interrupts Hangul composition,
        // so typing only schedules a save that runs once typing pauses.
        readonly Dictionary<Rich, Action> pending = new Dictionary<Rich, Action>();
        readonly System.Windows.Forms.Timer flushTimer = new System.Windows.Forms.Timer { Interval = 700 };
        void Defer(Rich box, Action save)
        {
            LastKey = DateTime.Now;
            pending[box] = save;
            flushTimer.Stop(); flushTimer.Start();
        }
        public void Flush(bool force)
        {
            foreach (var box in new List<Rich>(pending.Keys))
            {
                if (!force && box.Composing) continue;
                Action save = pending[box];
                pending.Remove(box);
                save();
            }
            if (pending.Count == 0) flushTimer.Stop();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) Flush(true);
            base.OnVisibleChanged(e);
        }

        void SaveText() { Memo.Body = Store.Clean(text.Text); Memo.Rtf = text.Rtf; Touch(); }
        void SaveItem(Item item, Rich box) { item.Text = Store.Clean(box.Text); item.Rtf = box.Rtf; Touch(); }

        // ---- formatting toolbar ----
        void AfterFormat()
        {
            if (active == null || Memo == null) return;
            if (active == text) SaveText();
            else SaveItem((Item)active.Tag, active);
        }
        void Toggle(FontStyle style) { if (active == null) return; active.SetStyle(style, !active.Has(style)); AfterFormat(); }
        void Resize_(int step)
        {
            if (active == null) return;
            active.Restyle(f => new Font(f.FontFamily, Math.Max(8f, Math.Min(32f, f.Size + step * 1.5f)), f.Style));
            AfterFormat();
        }
        void Palette(Control at, bool background)
        {
            if (active == null) return;
            var target = active;
            var menu = new ContextMenuStrip();
            string[] names = background ? new[] { "없음", "노랑", "연두", "하늘", "분홍" } : new[] { "검정", "빨강", "파랑", "초록", "주황", "보라" };
            Color[] colors = background
                ? new[] { Theme.Paper(Memo.Color), Color.FromArgb(255, 240, 90), Color.FromArgb(190, 245, 130), Color.FromArgb(170, 225, 255), Color.FromArgb(255, 190, 215) }
                : new[] { Theme.Ink, Color.FromArgb(220, 40, 40), Color.FromArgb(30, 90, 210), Color.FromArgb(20, 140, 70), Color.FromArgb(230, 120, 0), Color.FromArgb(130, 70, 200) };
            for (int i = 0; i < names.Length; i++)
            {
                Color c = colors[i];
                var swatch = new Bitmap(16, 16);
                using (var g = Graphics.FromImage(swatch)) g.Clear(c);
                menu.Items.Add(names[i], swatch, delegate
                {
                    if (background) target.SelectionBackColor = c; else target.SelectionColor = c;
                    active = target; AfterFormat();
                });
            }
            MenuShown(menu);
            menu.Show(at, new Point(0, at.Height));
        }

        // ---- showing things ----
        void Mode(bool editor, bool list, bool search)
        {
            title.ReadOnly = search;
            lockBtn.Visible = !search;
            if (search) { pinBtn.Visible = false; closeBtn.Visible = true; onTop.Visible = false; }
            tools.Visible = !search;
            status.Visible = !search;
            text.Visible = editor;
            rows.Visible = list;
            results.Visible = query.Visible = search;
        }
        void Paint_(int color)
        {
            Color paper = Theme.Paper(color);
            BackColor = body.BackColor = tools.BackColor = status.BackColor = text.BackColor = rows.BackColor = results.BackColor = query.BackColor = paper;
            title.BackColor = Theme.Design == Theme.Glass ? Color.White : Theme.From(color);
            onTop.BackColor = paper; grip.Color_ = color; grip.Invalidate();
            Arrange_();
            header.Invalidate(); tools.Invalidate(); body.Invalidate(); rows.Invalidate();
            Invalidate();
        }

        public void ShowMemo(Memo m, bool locked, string find)
        {
            Flush(true);
            loading = true;
            Memo = m; Searching = false; active = null;
            title.Text = m.Title;
            pinBtn.Visible = !locked;
            pinBtn.Text = Floating ? "붙이기" : "떼기";
            closeBtn.Visible = !Floating;
            onTop.Visible = Floating; onTop.Checked = m.OnTop;
            lockBtn.Text = locked ? "잠금해제" : "잠금";
            Mode(!m.IsChecklist, m.IsChecklist, false);
            Paint_(m.Color);
            if (m.IsChecklist) { BuildRows(-1); }
            else
            {
                text.Load(m.Rtf, m.Body);
                text.BackColor = Theme.Paper(m.Color);
                active = text;
                status.Text = Floating ? "" : "글자를 끌어 선택한 뒤 위 버튼으로 꾸밉니다";
                text.Select(text.TextLength, 0);
                if (!string.IsNullOrEmpty(find))
                {
                    int at = text.Text.IndexOf(find, StringComparison.CurrentCultureIgnoreCase);
                    if (at >= 0) { text.Select(at, find.Length); text.ScrollToCaret(); }
                }
            }
            loading = false;
        }

        public void ShowSearch()
        {
            Flush(true);
            loading = true;
            Memo = null; Searching = true;
            title.Text = "단어 검색";
            Mode(false, false, true);
            Paint_(0);
            query.Text = "";
            loading = false;
            Find();
        }
        public void FocusSearch() { Activate(); query.Focus(); }
        public void FocusTitle() { Activate(); title.Focus(); title.SelectAll(); }

        void Find()
        {
            results.Items.Clear(); hits.Clear();
            string q = query.Text.Trim();
            foreach (var m in All)
                if (q.Length == 0 || m.Matches(q))
                {
                    string where = "";
                    if (q.Length > 0)
                    {
                        string hay = m.IsChecklist ? string.Join(" / ", m.Items.ConvertAll(i => i.Text).ToArray()) : m.Body.Replace('\n', ' ');
                        int at = hay.IndexOf(q, StringComparison.CurrentCultureIgnoreCase);
                        if (at >= 0) where = "  —  " + hay.Substring(Math.Max(0, at - 6), Math.Min(hay.Length - Math.Max(0, at - 6), 24));
                    }
                    hits.Add(m);
                    results.Items.Add((m.IsChecklist ? "☑ " : "") + m.Title + where);
                }
            if (results.Items.Count > 0) results.SelectedIndex = 0;
        }
        void Choose()
        {
            int i = results.SelectedIndex;
            if (i >= 0 && i < hits.Count) ResultChosen(hits[i], query.Text.Trim());
        }

        // ---- checklist ----
        void Progress()
        {
            int done = Memo.Items.FindAll(i => i.Done).Count;
            status.Text = Memo.Group + " 체크리스트 · " + done + "/" + Memo.Items.Count + " 완료";
        }

        void BuildRows(int focus)
        {
            Flush(true);
            bool was = loading; loading = true;
            var memo = Memo;
            rows.SuspendLayout();
            var old = new List<Control>();
            foreach (Control c in rows.Controls) old.Add(c);
            rows.Controls.Clear();
            active = null;
            int y = 0, width = Math.Max(S(200), ClientSize.Width - S(40));
            Rich target = null;
            for (int i = 0; i < memo.Items.Count; i++)
            {
                var item = memo.Items[i];
                int at = i;
                var row = new Panel { Bounds = new Rectangle(0, y, width, S(26)), BackColor = rows.BackColor };
                row.Paint += delegate(object s2, PaintEventArgs pe)
                {
                    using (var pen = new Pen(Theme.Line(0), Math.Max(1f, Theme.Scale * 0.8f)))
                        pe.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
                };
                var check = new CheckBox { Checked = item.Done, Bounds = new Rectangle(0, S(3), S(20), S(20)) };
                int right = width - S(22);
                string badgeText; Color badgeFill, badgeInk; bool badgeRepeat;
                Pill badge = null;
                if (DueBadge(item, DateTime.Today, out badgeText, out badgeFill, out badgeInk, out badgeRepeat))
                {
                    int tw = TextRenderer.MeasureText(badgeText, pillFont).Width;
                    int bw = tw + S(11) + (badgeRepeat ? S(13) : 0);
                    badge = new Pill { Caption = badgeText, Fill = badgeFill, InkColor = badgeInk, Repeat = badgeRepeat, Font = pillFont,
                        Bounds = new Rectangle(right - bw, S(4), bw, S(17)), BackColor = rows.BackColor };
                    right -= bw + S(2);
                }
                var box = new Rich { Multiline = false, Tag = item, Bounds = new Rectangle(S(22), S(4), Math.Max(S(50), right - S(23)), S(21)), BackColor = rows.BackColor };
                var del = new FlatBtn("✕", 20, FontStyle.Regular) { Location = new Point(width - S(22), S(1)), ForeColor = Color.Gray };
                box.Load(item.Rtf, item.Text);
                box.BackColor = rows.BackColor;
                box.ContentsResized += (s, e) =>
                {
                    int h = Math.Max(S(21), Math.Min(S(56), e.NewRectangle.Height + 2));
                    if (h == box.Height) return;
                    box.Height = h; row.Height = h + S(5); Stack();
                };
                box.Enter += delegate { active = box; };
                box.TextChanged += delegate
                {
                    if (loading) return;
                    int br = box.Text.IndexOfAny(new[] { '\r', '\n' });
                    if (br >= 0) { box.Select(br, 1); box.SelectedText = ""; return; }   // one line per item
                    Defer(box, () => SaveItem(item, box));
                };
                box.KeyDown += Keys_;
                box.EnterPressed = () => { LastKey = DateTime.Now; Later(() => AddItem(at + 1)); };
                box.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Back && box.TextLength == 0 && memo.Items.Count > 1) { e.SuppressKeyPress = true; Later(() => Remove(item)); }
                };
                check.CheckedChanged += delegate
                {
                    item.Done = check.Checked;
                    if (item.Repeat != RepeatKind.None) item.DoneOn = item.Done ? DateTime.Today : DateTime.MinValue;
                    int start = box.SelectionStart, len = box.SelectionLength;
                    box.SelectAll(); box.SetStyle(FontStyle.Strikeout, item.Done); box.Select(start, len);
                    SaveItem(item, box); Progress();
                    RefreshBadge(badge, item);
                };
                del.Click += delegate { Later(() => Remove(item)); };
                var itemMenu = ItemMenu(item);
                box.ContextMenuStrip = itemMenu;
                row.ContextMenuStrip = itemMenu;
                row.Controls.Add(check); row.Controls.Add(box); row.Controls.Add(del);
                if (badge != null) row.Controls.Add(badge);
                rows.Controls.Add(row);
                if (i == focus) target = box;
                y += row.Height;
            }
            var add = new FlatBtn("+ 항목 추가", 110, FontStyle.Regular) { Location = new Point(0, y + S(2)), ForeColor = Color.FromArgb(120, 110, 90), TextAlign = ContentAlignment.MiddleLeft };
            add.Click += delegate { Later(() => AddItem(Memo.Items.Count)); };
            rows.Controls.Add(add);
            rows.ResumeLayout();
            foreach (var c in old) c.Dispose();
            Progress();
            loading = was;
            if (target != null) { target.Focus(); target.Select(target.TextLength, 0); active = target; }
        }
        void Stack()
        {
            int y = rows.AutoScrollPosition.Y;
            foreach (Control c in rows.Controls) { c.Top = c is Panel ? y : y + S(2); y += c.Height; }
        }
        // Rows cannot be rebuilt while one of them is still handling its own event.
        void Later(Action a)
        {
            var memo = Memo;
            BeginInvoke((Action)(() => { if (Memo == memo && memo != null) a(); }));
        }
        void AddItem(int at)
        {
            Memo.Items.Insert(Math.Min(at, Memo.Items.Count), new Item());
            Touch();
            Activate();
            BuildRows(at);
        }
        void Remove(Item item)
        {
            int at = Memo.Items.IndexOf(item);
            if (at < 0) return;
            Memo.Items.RemoveAt(at);
            Touch();
            BuildRows(Math.Max(0, at - 1));
        }

        // ── checklist due date badge & row menu ──
        static Color Hex(string h) { return ColorTranslator.FromHtml(h); }

        // Badge text for a checklist item: 오늘 / D-3 / 지남, with repeat glyph when repeating.
        public static bool DueBadge(Item item, DateTime today, out string text, out Color fill, out Color ink, out bool repeat)
        {
            text = ""; fill = Color.Empty; ink = Color.Empty;
            repeat = item.Repeat != RepeatKind.None;
            if (item.Due == DateTime.MinValue) return false;
            today = today.Date;
            DateTime when;
            if (item.Repeat == RepeatKind.None)
            {
                if (item.Done) return false;
                when = item.Due.Date;
            }
            else
            {
                when = Agenda.NextOnOrAfter(item.Due, item.Repeat, today);
                if (when == DateTime.MaxValue) return false;
                if (item.Done && item.DoneOn.Date == when)
                    when = Agenda.NextOnOrAfter(item.Due, item.Repeat, when.AddDays(1));
                if (when == DateTime.MaxValue) return false;
            }
            int days = (int)(when - today).TotalDays;
            if (days < 0) { text = "지남"; fill = Hex("#F3BFB8"); ink = Hex("#8C2F24"); }
            else if (days == 0) { text = "오늘"; fill = Hex("#FFD3CB"); ink = Hex("#8B3F33"); }
            else { text = "D-" + days; fill = Hex("#CFE8FB"); ink = Hex("#245B85"); }
            return true;
        }

        void RefreshBadge(Pill badge, Item item)
        {
            if (badge == null) return;
            string text; Color fill, ink; bool repeat;
            if (!DueBadge(item, DateTime.Today, out text, out fill, out ink, out repeat)) { badge.Visible = false; return; }
            badge.Visible = true;
            badge.Caption = text; badge.Fill = fill; badge.InkColor = ink; badge.Repeat = repeat;
            int tw = TextRenderer.MeasureText(text, pillFont).Width;
            int bw = tw + S(11) + (repeat ? S(13) : 0);
            badge.Bounds = new Rectangle(badge.Right - bw, badge.Top, bw, badge.Height);
            badge.Invalidate();
        }

        ContextMenuStrip ItemMenu(Item item)
        {
            var menu = new ContextMenuStrip();
            menu.Opening += delegate
            {
                if (MenuShown != null) MenuShown(menu);   // tells the app a menu is open, so the panel stays put
                menu.Items.Clear();
                string dueLabel = item.Due == DateTime.MinValue ? "마감일 설정..." : "마감일 설정... (" + item.Due.ToString("yyyy-MM-dd") + ")";
                menu.Items.Add(dueLabel, null, delegate { Later(() => EditDue(item)); });
                var rep = new ToolStripMenuItem("반복");
                RepeatKind[] kinds = { RepeatKind.None, RepeatKind.Weekly, RepeatKind.Monthly };
                string[] kindNames = { "없음", "매주", "매월" };
                for (int k = 0; k < kinds.Length; k++)
                {
                    RepeatKind kind = kinds[k];
                    var mi = new ToolStripMenuItem(kindNames[k]) { Checked = item.Repeat == kind };
                    mi.Click += delegate
                    {
                        Later(() =>
                        {
                            if (kind != RepeatKind.None && item.Due == DateTime.MinValue) item.Due = DateTime.Today;
                            item.Repeat = kind;
                            item.DoneOn = DateTime.MinValue;
                            Touch();
                            BuildRows(-1);
                        });
                    };
                    rep.DropDownItems.Add(mi);
                }
                menu.Items.Add(rep);
                var clear = new ToolStripMenuItem("지우기") { Enabled = item.Due != DateTime.MinValue || item.Repeat != RepeatKind.None };
                clear.Click += delegate
                {
                    Later(() =>
                    {
                        item.Due = DateTime.MinValue;
                        item.Repeat = RepeatKind.None;
                        item.DoneOn = DateTime.MinValue;
                        Touch();
                        BuildRows(-1);
                    });
                };
                menu.Items.Add(clear);
            };
            return menu;
        }

        void EditDue(Item item)
        {
            DialogsOpen++;
            try
            {
                DateTime? d = Dialogs.DueDate(item.Text, item.Due);
                if (d == null) return;
                item.Due = d.Value.Date;
                item.DoneOn = DateTime.MinValue;
                Touch();
                BuildRows(-1);
            }
            finally { DialogsOpen--; }
        }

        void Arrange_()
        {
            int off = Theme.Design == Theme.Planner ? S(10) : 0;   // room for the masking tape
            int x = Width - S(4);
            closeBtn.Location = new Point(x - closeBtn.Width, S(3) + off);
            if (!Floating) x -= closeBtn.Width;
            lockBtn.Location = new Point(x - lockBtn.Width, S(3) + off);
            if (!Searching) x -= lockBtn.Width;
            pinBtn.Location = new Point(x - pinBtn.Width, S(3) + off);
            if (Memo != null && pinBtn.Text.Length > 0) x -= pinBtn.Width;
            int room = x - S(14);
            int wide = Floating ? TextRenderer.MeasureText(title.Text + "  ", title.Font).Width + S(8) : room;
            title.Bounds = new Rectangle(S(10), S(7) + off, Math.Max(S(50), Math.Min(room, wide)), S(20));
            grip.Location = new Point(Width - grip.Width, Height - grip.Height);
            onTop.Location = new Point(Width - grip.Width - onTop.Width - S(4), Height - S(19));
            grip.BringToFront(); onTop.BringToFront();
        }

        public void ApplyOnTop()
        {
            TopMost = Memo == null || Memo.OnTop;
            if (!TopMost) SendBack();
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        void SendBack()
        {
            try { SetWindowPos(Handle, (IntPtr)1, 0, 0, 0, 0, 0x13); } catch { }   // bottom, no move/size/activate
        }
        public void Highlight(string find)
        {
            if (string.IsNullOrEmpty(find) || Memo == null || Memo.IsChecklist) return;
            int at = text.Text.IndexOf(find, StringComparison.CurrentCultureIgnoreCase);
            if (at >= 0) { text.Select(at, find.Length); text.ScrollToCaret(); }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Arrange_();
            using (var p = Theme.Note(new Rectangle(0, 0, Width, Height), S(18))) Region = new Region(p);
        }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); }
    }
}
