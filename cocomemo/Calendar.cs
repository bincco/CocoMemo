using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace CocoMemo
{
    // Projects events, memo alarms and checklist due dates onto a day/month grid
    // without changing the stored records.
    static class Agenda
    {
        public static string Show(string s, string fallback)
        {
            s = (s ?? "").Trim();
            return s.Length == 0 ? fallback : s;
        }

        public static bool Occurs(DateTime start, RepeatKind repeat, DateTime day)
        {
            if (start == DateTime.MinValue) return false;
            DateTime s = start.Date, d = day.Date;
            if (d < s) return false;
            if (repeat == RepeatKind.None) return d == s;
            if (repeat == RepeatKind.Weekly) return d.DayOfWeek == s.DayOfWeek;
            return d.Day == s.Day;   // Monthly
        }

        // The first occurrence on or after `from`. DateTime.MaxValue when there is none.
        public static DateTime NextOnOrAfter(DateTime start, RepeatKind repeat, DateTime from)
        {
            if (start == DateTime.MinValue) return DateTime.MaxValue;
            DateTime s = start.Date, d = from.Date;
            if (repeat == RepeatKind.None) return s >= d ? s : DateTime.MaxValue;
            if (d <= s) return s;
            if (repeat == RepeatKind.Weekly)
            {
                int diff = ((int)d.DayOfWeek - (int)s.DayOfWeek + 7) % 7;
                return d.AddDays((7 - diff) % 7);
            }
            int day = s.Day;
            DateTime c = new DateTime(d.Year, d.Month, 1);
            for (int k = 0; k < 48; k++)
            {
                int dim = DateTime.DaysInMonth(c.Year, c.Month);
                if (day <= dim)
                {
                    var cand = new DateTime(c.Year, c.Month, day);
                    if (cand >= d && cand >= s) return cand;
                }
                c = c.AddMonths(1);
            }
            return DateTime.MaxValue;
        }

        public static List<DayEntry> ForDay(Data data, DateTime day)
        {
            var list = new List<DayEntry>();
            DateTime d = day.Date;
            var timed = new List<DayEntry>();
            if (data.Events != null)
                foreach (var e in data.Events)
                {
                    if (e == null || e.Date == DateTime.MinValue) continue;
                    if (!Occurs(e.Date, e.Repeat, d)) continue;
                    timed.Add(new DayEntry { Kind = DayEntry.Event, Ev = e, Title = e.Title, Time = e.Time ?? "", Repeat = e.Repeat != RepeatKind.None });
                }
            if (data.Memos != null)
                foreach (var m in data.Memos)
                {
                    if (m.Alarm != DateTime.MinValue && m.Alarm.Date == d)
                        timed.Add(new DayEntry { Kind = DayEntry.Alarm, Memo = m, Title = m.Title, Time = m.Alarm.ToString("HH:mm") });
                }
            timed.Sort(delegate(DayEntry a, DayEntry b) { return string.CompareOrdinal(a.Time ?? "", b.Time ?? ""); });
            list.AddRange(timed);
            if (data.Memos != null)
                foreach (var m in data.Memos)
                {
                    if (!m.IsChecklist || m.Items == null) continue;
                    foreach (var it in m.Items)
                    {
                        if (it == null || it.Due == DateTime.MinValue) continue;
                        if (!Occurs(it.Due, it.Repeat, d)) continue;
                        bool done = it.Done && (it.Repeat == RepeatKind.None || it.DoneOn.Date == d);
                        list.Add(new DayEntry { Kind = DayEntry.Todo, Memo = m, Item = it, Title = it.Text, Done = done, Repeat = it.Repeat != RepeatKind.None });
                    }
                }
            return list;
        }

        public static string ChipText(DayEntry en)
        {
            string title = Show(en.Title, en.Kind == DayEntry.Todo ? "(빈 항목)" : "(제목 없음)");
            if (en.Kind == DayEntry.Todo) return title;
            return (string.IsNullOrEmpty(en.Time) ? "" : en.Time + " ") + title;
        }

        public static string RowText(DayEntry en)
        {
            string text = ChipText(en);
            if (en.Kind == DayEntry.Event && en.Ev != null)
            {
                string note = (en.Ev.Note ?? "").Trim();
                if (note.Length > 0) text += "  ·  " + note;
            }
            return text;
        }

        // Nearest upcoming event or unfinished checklist due date on or after today.
        public static Upcoming Next(Data data, DateTime today)
        {
            today = today.Date;
            Upcoming best = null;
            if (data.Events != null)
                foreach (var e in data.Events)
                {
                    if (e == null || e.Date == DateTime.MinValue) continue;
                    DateTime occ = NextOnOrAfter(e.Date, e.Repeat, today);
                    if (occ == DateTime.MaxValue) continue;
                    if (best == null || occ < best.Date) best = new Upcoming { Date = occ, Title = e.Title };
                }
            if (data.Memos != null)
                foreach (var m in data.Memos)
                {
                    if (m == null || !m.IsChecklist || m.Items == null) continue;
                    foreach (var it in m.Items)
                    {
                        if (it == null || it.Due == DateTime.MinValue) continue;
                        DateTime when;
                        if (it.Repeat == RepeatKind.None)
                        {
                            if (it.Done || it.Due.Date < today) continue;
                            when = it.Due.Date;
                        }
                        else
                        {
                            when = NextOnOrAfter(it.Due, it.Repeat, today);
                            if (when == DateTime.MaxValue) continue;
                            if (it.Done && it.DoneOn.Date == when) when = NextOnOrAfter(it.Due, it.Repeat, when.AddDays(1));
                            if (when == DateTime.MaxValue) continue;
                        }
                        if (best == null || when < best.Date) best = new Upcoming { Date = when, Title = it.Text };
                    }
                }
            return best;
        }

        public static string Badge(DateTime when, DateTime today, string title)
        {
            int diff = (int)(when.Date - today.Date).TotalDays;
            string prefix = diff <= 0 ? "D-Day" : "D-" + diff;
            string t = Show(title, "");
            return t.Length == 0 ? prefix : prefix + " " + t;
        }

        // Compact line for the calendar header: "오늘 일정 2 · 할 일 1 · D-3 ..."
        public static string TodayLine(Data data, DateTime today)
        {
            var entries = ForDay(data, today);
            int ev = 0, todo = 0, al = 0;
            foreach (var e in entries)
            {
                if (e.Kind == DayEntry.Event) ev++;
                else if (e.Kind == DayEntry.Todo) todo++;
                else al++;
            }
            string s = "오늘 일정 " + ev + " · 할 일 " + todo;
            if (al > 0) s += " · 알림 " + al;
            var next = Next(data, today);
            if (next != null) s += "   ·   " + Badge(next.Date, today, next.Title);
            return s;
        }

        // Tooltip over the tab-bar calendar button.
        public static string TodayTip(Data data, DateTime today)
        {
            var entries = ForDay(data, today);
            int ev = 0, todo = 0, al = 0;
            foreach (var e in entries)
            {
                if (e.Kind == DayEntry.Event) ev++;
                else if (e.Kind == DayEntry.Todo) todo++;
                else al++;
            }
            string s = "오늘 일정 " + ev + "개 · 할 일 " + todo + "개";
            if (al > 0) s += " · 알림 " + al + "개";
            var next = Next(data, today);
            if (next != null) s += "\n" + Badge(next.Date, today, next.Title);
            s += "\n클릭해서 달력 열기 · 닫기";
            return s;
        }
    }

    class Upcoming { public DateTime Date; public string Title; }

    class DayEntry
    {
        public const int Alarm = 0, Event = 1, Todo = 2;
        public int Kind;
        public CalendarEvent Ev;
        public Memo Memo;
        public Item Item;
        public string Time = "";
        public string Title = "";
        public bool Done;
        public bool Repeat;
    }

    class CellInfo
    {
        public Rectangle Rect;
        public DateTime Date;
        public bool InMonth;
        public List<DayEntry> Entries;
        public List<Rectangle> ChipRects;
        public int Overflow;
        public Rectangle OverflowRect;
    }

    // A warm paper desk calendar that rests on the desktop, with spiral binder rings.
    class CalendarWindow : Form
    {
        readonly Data data;
        public Action Changed;            // data changed: save + repaint tab bar
        public Action ArrangeNeeded;      // a memo was added: re-layout the tab bar
        public Action<Memo> OpenMemo;     // jump to a memo

        int year, month;
        DateTime today = DateTime.Today;
        readonly List<CellInfo> cells = new List<CellInfo>();
        Rectangle gridRect;
        readonly Rectangle[] btnRects = new Rectangle[5];
        const int BtnPrev = 0, BtnNext = 1, BtnToday = 2, BtnPin = 3, BtnClose = 4;
        int hotBtn = -1, pressedBtn = -1;
        bool dragging, movedByDrag;
        Point dragAt;
        CellInfo pressedCell;
        int pressedChip = -1;
        DayPopup pop;
        Bitmap logo;
        Font fTitle, fSmall, fWeek, fDayNum, fChip, fBtn, fPlus;

        public CalendarWindow(Data data)
        {
            this.data = data;
            var t = DateTime.Today;
            year = t.Year; month = t.Month; today = t;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = Cream();
            KeyPreview = true;
            Font = new Font("맑은 고딕", 9f);
            ClientSize = new Size(S(760), S(592));
            TopMost = data.CalPinned;
            fTitle = new Font("맑은 고딕", 19f, FontStyle.Bold);
            fSmall = new Font("맑은 고딕", 8.5f);
            fWeek = new Font("맑은 고딕", 8.5f, FontStyle.Bold);
            fDayNum = new Font("맑은 고딕", 9.5f, FontStyle.Bold);
            fChip = new Font("맑은 고딕", 7.5f);
            fBtn = new Font("맑은 고딕", 9f, FontStyle.Bold);
            fPlus = new Font("맑은 고딕", 7.5f, FontStyle.Bold);
            logo = LoadLogo(S(36));
            RebuildLayout();
        }

        static int S(int v) { return Theme.S(v); }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x80;          // tool window
                p.ClassStyle |= 0x20000;    // CS_DROPSHADOW
                return p;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (logo != null) { logo.Dispose(); logo = null; }
                Font[] fonts = { fTitle, fSmall, fWeek, fDayNum, fChip, fBtn, fPlus };
                foreach (var f in fonts) if (f != null) f.Dispose();
            }
            base.Dispose(disposing);
        }

        static Bitmap LoadLogo(int size)
        {
            try
            {
                var asm = typeof(CalendarWindow).Assembly;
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
                using (res)
                using (var icon = new Icon(res, new Size(size, size)))
                    return icon.ToBitmap();
            }
            catch { return null; }
        }

        // ── palette ──
        internal static Color Hex(string h) { return ColorTranslator.FromHtml(h); }
        internal static Color Cream()
        {
            return Theme.Design == Theme.Glass ? Hex("#F8FAFD") : Theme.Design == Theme.Planner ? Hex("#FBF7EC") : Hex("#FFF9EC");
        }
        internal static Color TopStrip()
        {
            return Theme.Design == Theme.Glass ? Hex("#EEF3F9") : Theme.Design == Theme.Planner ? Hex("#F3EBDA") : Hex("#F7EBD2");
        }
        internal static Color Edge()
        {
            if (Theme.Design == Theme.Glass) return Hex("#D0D7E2");
            if (Theme.Design == Theme.Planner) return Hex("#E5DEC9");
            return Hex("#E3D4B6");
        }
        internal static Color Line()
        {
            if (Theme.Design == Theme.Glass) return Hex("#E4E9F1");
            if (Theme.Design == Theme.Planner) return Hex("#E7DFCB");
            return Hex("#EBDFC7");
        }
        internal static Color Muted() { return Hex("#9C9078"); }
        internal static Color Faded() { return Hex("#C6BBA4"); }
        internal static Color Coral() { return Hex("#FF9480"); }
        internal static Color Sun() { return Hex("#D87365"); }
        internal static Color Sat() { return Hex("#5B93C7"); }

        internal static void ChipColors(DayEntry en, out Color bg, out Color ink)
        {
            if (en.Kind == DayEntry.Alarm) { bg = Hex("#FFEDAD"); ink = Hex("#7A5C12"); return; }
            if (en.Kind == DayEntry.Todo) { bg = Hex("#CDEFD9"); ink = Hex("#256B44"); return; }
            int c = en.Ev != null ? en.Ev.Color : 0;
            switch (((c % 3) + 3) % 3)
            {
                case 0: bg = Hex("#CFE8FB"); ink = Hex("#245B85"); return;
                case 1: bg = Hex("#FFD3CB"); ink = Hex("#8B3F33"); return;
                default: bg = Hex("#E3DBFB"); ink = Hex("#4E3D8A"); return;
            }
        }

        internal static readonly Color[] EvFill = { Hex("#CFE8FB"), Hex("#FFD3CB"), Hex("#E3DBFB") };
        internal static readonly Color[] EvInk = { Hex("#245B85"), Hex("#8B3F33"), Hex("#4E3D8A") };

        // ── layout ──
        void RebuildLayout()
        {
            today = DateTime.Today;
            cells.Clear();
            int pad = S(12);
            int gridTop = S(112);
            int gridBottom = ClientSize.Height - S(12);
            int cw = (ClientSize.Width - pad * 2) / 7;
            int ch = (gridBottom - gridTop) / 6;
            gridRect = new Rectangle(pad, gridTop, cw * 7, ch * 6);
            var first = new DateTime(year, month, 1);
            int lead = (int)first.DayOfWeek;
            int maxChips = Math.Max(1, Math.Min(3, (ch - S(27)) / S(17)));
            for (int i = 0; i < 42; i++)
            {
                var date = first.AddDays(i - lead);
                var ci = new CellInfo
                {
                    Date = date,
                    InMonth = date.Month == month && date.Year == year,
                    Rect = new Rectangle(pad + (i % 7) * cw, gridTop + (i / 7) * ch, cw, ch)
                };
                ci.Entries = Agenda.ForDay(data, date);
                int show = ci.Entries.Count;
                ci.Overflow = 0;
                if (show > maxChips) { show = maxChips - 1; ci.Overflow = ci.Entries.Count - show; }
                ci.ChipRects = new List<Rectangle>();
                int y0 = ci.Rect.Y + S(27);
                for (int k = 0; k < show; k++)
                    ci.ChipRects.Add(new Rectangle(ci.Rect.X + S(4), y0 + k * S(17), cw - S(8), S(15)));
                ci.OverflowRect = new Rectangle(ci.Rect.X + S(7), y0 + show * S(17), cw - S(12), S(14));
                cells.Add(ci);
            }
            int bh = S(26), by = S(42);
            int x = ClientSize.Width - S(14);
            btnRects[BtnClose] = new Rectangle(x - S(26), by, S(26), bh); x -= S(26) + S(2);
            btnRects[BtnPin] = new Rectangle(x - S(46), by, S(46), bh); x -= S(46) + S(2);
            btnRects[BtnToday] = new Rectangle(x - S(42), by, S(42), bh); x -= S(42) + S(4);
            btnRects[BtnNext] = new Rectangle(x - S(26), by, S(26), bh); x -= S(26) + S(2);
            btnRects[BtnPrev] = new Rectangle(x - S(26), by, S(26), bh);
        }

        public void ReloadData()
        {
            ClosePopup();
            TopMost = data.CalPinned;
            RebuildLayout();
            Invalidate();
        }

        public void ShowWindow()
        {
            RebuildLayout();
            Show();
            Activate();
            BringToFront();
            Invalidate();
        }

        public void HideWindow()
        {
            ClosePopup();
            data.CalX = Left; data.CalY = Top;
            Hide();
        }

        public void CloseForExit()
        {
            ClosePopup();
            Close();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            using (var p = Theme.Round(new Rectangle(0, 0, Width, Height), S(16))) Region = new Region(p);
            if (cells.Count > 0 || gridRect.Width > 0) RebuildLayout();
        }

        void NotifyChanged()
        {
            RebuildLayout();
            Invalidate();
            if (Changed != null) Changed();
        }

        // ── painting ──
        protected override void OnPaint(PaintEventArgs e)
        {
            if (today != DateTime.Today || cells.Count == 0) RebuildLayout();
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Cream());
            using (var b = new SolidBrush(TopStrip())) g.FillRectangle(b, 1, 1, ClientSize.Width - 2, S(32));
            using (var pen = new Pen(Line(), 1f)) g.DrawLine(pen, 1, S(33), ClientSize.Width - 1, S(33));
            PaintRings(g);
            PaintHeader(g);
            PaintWeekdays(g);
            foreach (var ci in cells) PaintCell(g, ci);
            using (var p = Theme.Round(new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), S(16)))
            using (var pen = new Pen(Edge(), Math.Max(1.4f, 1.5f * Theme.Scale)))
                g.DrawPath(pen, p);
        }

        void PaintRings(Graphics g)
        {
            int top = S(3);
            int margin = S(46), count = 15;
            float step = (ClientSize.Width - margin * 2) / (float)(count - 1);
            Color wire = Hex("#9C958B");
            for (int i = 0; i < count; i++)
            {
                float cx = margin + i * step;
                var ring = new Rectangle((int)Math.Round(cx) - S(5), top, S(10), S(19));
                using (var path = Theme.Round(ring, S(5)))
                using (var pen = new Pen(wire, Math.Max(1.4f, 1.7f * Theme.Scale)))
                    g.DrawPath(pen, path);
                using (var pen = new Pen(Color.FromArgb(150, 255, 255, 255), Math.Max(1f, S(1))))
                    g.DrawLine(pen, ring.Left + S(3), ring.Top + S(4), ring.Left + S(3), ring.Bottom - S(5));
                using (var b = new SolidBrush(Color.FromArgb(180, 92, 80, 62)))
                    g.FillEllipse(b, cx - S(4), ring.Bottom - S(2), S(8), S(5));
            }
        }

        void PaintHeader(Graphics g)
        {
            int lx = S(16), ly = S(38), ls = S(36);
            if (logo != null) g.DrawImage(logo, new Rectangle(lx, ly, ls, ls));
            TextRenderer.DrawText(g, year + "." + month.ToString("00"), fTitle, new Rectangle(S(60), S(28), S(280), S(34)), Theme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            int right = btnRects[BtnPrev].Left - S(10);
            string line = Agenda.TodayLine(data, today);
            TextRenderer.DrawText(g, line, fSmall, new Rectangle(S(62), S(62), Math.Max(S(60), right - S(62)), S(18)), Muted(),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            PaintHeaderBtn(g, BtnPrev, "<");
            PaintHeaderBtn(g, BtnNext, ">");
            PaintHeaderBtn(g, BtnToday, "오늘");
            PaintHeaderBtn(g, BtnPin, data.CalPinned ? "고정됨" : "고정");
            PaintHeaderBtn(g, BtnClose, "✕");
        }

        void PaintHeaderBtn(Graphics g, int i, string label)
        {
            var r = btnRects[i];
            bool hot = hotBtn == i;
            bool on = i == BtnPin && data.CalPinned;
            using (var p = Theme.Round(r, S(6)))
            {
                if (hot || on)
                    using (var b = new SolidBrush(on ? Hex("#FFE6DE") : Theme.Hover)) g.FillPath(b, p);
                using (var pen = new Pen(Edge(), 1f)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, label, fBtn, r, on ? Hex("#8B3F33") : Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        void PaintWeekdays(Graphics g)
        {
            string[] names = { "일", "월", "화", "수", "목", "금", "토" };
            int cw = gridRect.Width / 7;
            for (int c = 0; c < 7; c++)
            {
                var r = new Rectangle(gridRect.X + c * cw, S(86), cw, S(22));
                Color col = c == 0 ? Sun() : c == 6 ? Sat() : Muted();
                TextRenderer.DrawText(g, names[c], fWeek, r, col,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        void PaintCell(Graphics g, CellInfo ci)
        {
            var r = ci.Rect;
            bool sunday = ci.Date.DayOfWeek == DayOfWeek.Sunday, sat = ci.Date.DayOfWeek == DayOfWeek.Saturday;
            if (ci.InMonth && sunday) using (var b = new SolidBrush(Color.FromArgb(18, 232, 120, 100))) g.FillRectangle(b, r);
            else if (ci.InMonth && sat) using (var b = new SolidBrush(Color.FromArgb(16, 90, 150, 210))) g.FillRectangle(b, r);
            using (var pen = new Pen(Line(), 1f))
            {
                g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
                g.DrawLine(pen, r.Right - 1, r.Y, r.Right - 1, r.Bottom);
            }
            bool isToday = ci.Date.Date == today;
            if (isToday)
            {
                using (var p = Theme.Round(new Rectangle(r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3), S(8)))
                using (var pen = new Pen(Coral(), Math.Max(1.5f, 1.6f * Theme.Scale)))
                    g.DrawPath(pen, p);
            }
            var nr = new Rectangle(r.X + S(5), r.Y + S(4), S(22), S(22));
            string num = ci.Date.Day.ToString();
            if (isToday)
            {
                using (var b = new SolidBrush(Coral())) g.FillEllipse(b, nr);
                TextRenderer.DrawText(g, num, fDayNum, nr, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            else
            {
                Color col = !ci.InMonth ? Faded() : sunday ? Sun() : sat ? Sat() : Theme.Ink;
                TextRenderer.DrawText(g, num, fDayNum, nr, col,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            for (int k = 0; k < ci.ChipRects.Count && k < ci.Entries.Count; k++)
                PaintChip(g, ci.ChipRects[k], ci.Entries[k], ci.InMonth);
            if (ci.Overflow > 0)
                TextRenderer.DrawText(g, "+" + ci.Overflow, fPlus, ci.OverflowRect, Muted(),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        void PaintChip(Graphics g, Rectangle r, DayEntry en, bool inMonth)
        {
            Color bg, ink;
            ChipColors(en, out bg, out ink);
            if (!inMonth) { bg = Theme.Mix(bg, Cream(), 0.55f); ink = Theme.Mix(ink, Cream(), 0.45f); }
            if (en.Kind == DayEntry.Todo && en.Done) bg = Theme.Mix(bg, Color.White, 0.45f);
            using (var p = Theme.Round(new Rectangle(r.X, r.Y, r.Width, r.Height), S(4)))
            using (var b = new SolidBrush(bg))
                g.FillPath(b, p);
            int textX = r.X + S(4), textRight = r.Right - S(3);
            if (en.Kind == DayEntry.Todo)
            {
                var box = new Rectangle(r.X + S(4), r.Y + (r.Height - S(9)) / 2, S(9), S(9));
                using (var pen = new Pen(ink, Math.Max(1f, 1.15f * Theme.Scale)))
                {
                    if (en.Done)
                    {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        g.DrawLines(pen, new[] { new Point(box.X + S(1), box.Y + S(5)), new Point(box.X + S(4), box.Y + S(8)), new Point(box.X + S(8), box.Y + S(1)) });
                    }
                    else
                    {
                        using (var bp = Theme.Round(box, S(2))) g.DrawPath(pen, bp);
                    }
                }
                textX = box.Right + S(3);
            }
            if (en.Repeat)
            {
                int gs = S(9);
                var gr = new Rectangle(r.Right - gs - S(3), r.Y + (r.Height - gs) / 2, gs, gs);
                Theme.DrawRepeat(g, gr, ink);
                textRight = gr.X - S(1);
            }
            var tr = new Rectangle(textX, r.Y, Math.Max(S(8), textRight - textX), r.Height);
            TextRenderer.DrawText(g, Agenda.ChipText(en), fChip, tr, ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        // ── hit testing ──
        int HitButton(Point p)
        {
            for (int i = 0; i < btnRects.Length; i++)
                if (btnRects[i].Contains(p)) return i;
            return -1;
        }

        CellInfo HitCell(Point p)
        {
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].Rect.Contains(p)) return cells[i];
            return null;
        }

        int HitChipIndex(CellInfo ci, Point p)
        {
            for (int k = 0; k < ci.ChipRects.Count; k++)
                if (ci.ChipRects[k].Contains(p)) return k;
            return -1;
        }

        // ── mouse / keyboard ──
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(cur.X - dragAt.X, cur.Y - dragAt.Y);
                movedByDrag = true;
                return;
            }
            int b = HitButton(e.Location);
            if (b != hotBtn) { hotBtn = b; Invalidate(); }
            Cursor = b >= 0 || HitCell(e.Location) != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotBtn != -1) { hotBtn = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Activate();
            int b = HitButton(e.Location);
            if (b >= 0) { pressedBtn = b; return; }
            var ci = HitCell(e.Location);
            if (ci != null)
            {
                pressedCell = ci;
                pressedChip = HitChipIndex(ci, e.Location);
                return;
            }
            if (e.Y <= S(88))
            {
                dragging = true; movedByDrag = false; dragAt = e.Location;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (dragging)
            {
                dragging = false;
                if (movedByDrag)
                {
                    data.CalX = Left; data.CalY = Top;
                    if (Changed != null) Changed();
                }
                movedByDrag = false;
                return;
            }
            if (pressedBtn >= 0)
            {
                int b = pressedBtn; pressedBtn = -1;
                if (HitButton(e.Location) == b) ClickButton(b);
                return;
            }
            if (pressedCell != null)
            {
                var ci = pressedCell; int chip = pressedChip;
                pressedCell = null; pressedChip = -1;
                if (!ci.Rect.Contains(e.Location)) return;
                int chipNow = HitChipIndex(ci, e.Location);
                if (chip >= 0 && chip == chipNow && chip < ci.Entries.Count) ClickChip(ci, ci.Entries[chip]);
                else if (chipNow < 0) OpenDay(ci, null);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta == 0) return;
            ShiftMonth(e.Delta > 0 ? -1 : 1);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { e.Handled = true; ClosePopup(); HideWindow(); }
            else if (e.KeyCode == Keys.PageUp) { e.Handled = true; ShiftMonth(-1); }
            else if (e.KeyCode == Keys.PageDown) { e.Handled = true; ShiftMonth(1); }
        }

        void ClickButton(int b)
        {
            if (b == BtnPrev) ShiftMonth(-1);
            else if (b == BtnNext) ShiftMonth(1);
            else if (b == BtnToday)
            {
                var t = DateTime.Today;
                year = t.Year; month = t.Month;
                ClosePopup();
                NotifyChanged();
            }
            else if (b == BtnPin)
            {
                data.CalPinned = !data.CalPinned;
                TopMost = data.CalPinned;
                Invalidate();
                if (Changed != null) Changed();
            }
            else if (b == BtnClose) HideWindow();
        }

        void ShiftMonth(int delta)
        {
            var d = new DateTime(year, month, 1).AddMonths(delta);
            year = d.Year; month = d.Month;
            ClosePopup();
            RebuildLayout();
            Invalidate();
        }

        void ClickChip(CellInfo ci, DayEntry en)
        {
            if (en.Kind == DayEntry.Alarm)
            {
                if (en.Memo != null && data.Memos.Contains(en.Memo)) Jump(en.Memo);
            }
            else if (en.Kind == DayEntry.Event)
            {
                OpenDay(ci, en.Ev);
            }
            else if (en.Kind == DayEntry.Todo && en.Item != null)
            {
                var it = en.Item;
                if (it.Repeat == RepeatKind.None) it.Done = !it.Done;
                else if (it.Done && it.DoneOn.Date == ci.Date) { it.Done = false; it.DoneOn = DateTime.MinValue; }
                else { it.Done = true; it.DoneOn = ci.Date; }
                NotifyChanged();
            }
        }

        void Jump(Memo m)
        {
            ClosePopup();
            if (OpenMemo != null) OpenMemo(m);
        }

        // ── day detail / quick-add popup ──
        void OpenDay(CellInfo ci, CalendarEvent edit)
        {
            ClosePopup();
            var p = new DayPopup(data, ci.Date);
            p.Changed = NotifyChanged;
            p.ArrangeNeeded = () => { if (ArrangeNeeded != null) ArrangeNeeded(); };
            p.OpenMemo = m => { ClosePopup(); if (OpenMemo != null) OpenMemo(m); };
            p.FormClosed += delegate(object s, FormClosedEventArgs e) { if (pop == s) pop = null; };
            pop = p;
            PositionPopup(p, ci.Rect);
            p.Show(this);
            if (edit != null) p.BeginEdit(edit);
        }

        void PositionPopup(DayPopup p, Rectangle cell)
        {
            Point cellScreen = PointToScreen(new Point(cell.X, cell.Y));
            var wa = Screen.FromPoint(cellScreen).WorkingArea;
            int y = Math.Min(cellScreen.Y - S(4), wa.Bottom - p.Height - S(8));
            y = Math.Max(wa.Top + S(8), y);
            int rightX = PointToScreen(new Point(ClientSize.Width + S(6), 0)).X;
            int leftX = PointToScreen(new Point(0, 0)).X - p.Width - S(6);
            int x;
            if (rightX + p.Width <= wa.Right) x = rightX;
            else if (leftX >= wa.Left) x = leftX;
            else
            {
                x = cellScreen.X + cell.Width + S(4);
                if (x + p.Width > wa.Right) x = wa.Right - p.Width - S(8);
                x = Math.Max(wa.Left + S(8), x);
            }
            p.Location = new Point(x, y);
        }

        void ClosePopup()
        {
            if (pop == null) return;
            var p = pop;
            pop = null;
            try { p.Close(); p.Dispose(); } catch { }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) ClosePopup();
            base.OnVisibleChanged(e);
        }
    }

    // Compact popup listing a date's events / memo alarms / checklist due items and editing them.
    class DayPopup : Form
    {
        readonly Data data;
        readonly DateTime day;
        public Action Changed, ArrangeNeeded;
        public Action<Memo> OpenMemo;
        CalendarEvent editing;
        int colorPick;

        readonly Panel list = new Panel();
        readonly Label emptyLabel = new Label();
        readonly Label editorTitle = new Label();
        readonly Label msg = new Label();
        readonly TextBox titleBox = new TextBox(), timeBox = new TextBox(), noteBox = new TextBox(), checkText = new TextBox();
        readonly ComboBox repeatBox = new ComboBox(), checkTarget = new ComboBox();
        readonly Button saveBtn = new Button(), cancelBtn = new Button(), addCheckBtn = new Button();
        readonly FlatBtn closeBtn = new FlatBtn("✕", 24, FontStyle.Regular);
        readonly Button[] swatches = new Button[3];
        readonly List<Memo> checkMemos = new List<Memo>();
        readonly Font fHead = new Font("맑은 고딕", 11f, FontStyle.Bold);
        readonly Font fLbl = new Font("맑은 고딕", 8f);
        readonly Font fLblB = new Font("맑은 고딕", 8.5f, FontStyle.Bold);
        readonly Font fUi = new Font("맑은 고딕", 9f);
        readonly Font fSmallBtn = new Font("맑은 고딕", 7.5f);
        readonly Font fInput = new Font("맑은 고딕", 9.5f);

        public DayPopup(Data data, DateTime day)
        {
            this.data = data;
            this.day = day.Date;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = CalendarWindow.Cream();
            Font = fUi;
            KeyPreview = true;
            ClientSize = new Size(S(372), S(400));

            closeBtn.Location = new Point(S(340), S(6));
            closeBtn.Click += delegate { Close(); };
            Controls.Add(closeBtn);

            list.Location = new Point(S(10), S(42));
            list.Size = new Size(S(352), S(132));
            list.AutoScroll = true;
            list.BackColor = CalendarWindow.Cream();
            Controls.Add(list);

            emptyLabel.Text = "이 날 일정이 없습니다";
            emptyLabel.AutoSize = true;
            emptyLabel.Font = fLbl;
            emptyLabel.ForeColor = CalendarWindow.Muted();
            emptyLabel.Location = new Point(S(16), S(48));
            emptyLabel.BackColor = CalendarWindow.Cream();
            Controls.Add(emptyLabel);
            emptyLabel.BringToFront();

            editorTitle.Location = new Point(S(14), S(180));
            editorTitle.Size = new Size(S(300), S(18));
            editorTitle.Font = fLblB;
            editorTitle.ForeColor = CalendarWindow.Muted();
            editorTitle.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(editorTitle);

            Controls.Add(MkLabel("제목", 14, 206, 34));
            titleBox.Bounds = new Rectangle(S(52), S(200), S(306), S(24));
            StyleInput(titleBox);
            Controls.Add(titleBox);

            Controls.Add(MkLabel("시간", 14, 238, 34));
            timeBox.Bounds = new Rectangle(S(52), S(232), S(58), S(24));
            StyleInput(timeBox);
            timeBox.MaxLength = 8;
            Controls.Add(timeBox);

            Controls.Add(MkLabel("반복", 120, 238, 32));
            repeatBox.Bounds = new Rectangle(S(156), S(232), S(78), S(24));
            repeatBox.DropDownStyle = ComboBoxStyle.DropDownList;
            repeatBox.Font = fUi;
            repeatBox.Items.AddRange(new object[] { "없음", "매주", "매월" });
            repeatBox.SelectedIndex = 0;
            Controls.Add(repeatBox);

            Controls.Add(MkLabel("색", 244, 238, 18));
            for (int k = 0; k < 3; k++)
            {
                int idx = k;
                var sw = new Button
                {
                    Bounds = new Rectangle(S(264 + k * 30), S(232), S(26), S(24)),
                    FlatStyle = FlatStyle.Flat, BackColor = CalendarWindow.EvFill[k], TabStop = false,
                    UseVisualStyleBackColor = false, Text = ""
                };
                sw.FlatAppearance.BorderSize = 1;
                sw.Click += delegate { colorPick = idx; UpdateSwatches(); };
                swatches[k] = sw;
                Controls.Add(sw);
            }

            Controls.Add(MkLabel("메모", 14, 270, 34));
            noteBox.Bounds = new Rectangle(S(52), S(264), S(306), S(24));
            StyleInput(noteBox);
            Controls.Add(noteBox);

            saveBtn.Text = "추가";
            saveBtn.Bounds = new Rectangle(S(52), S(296), S(84), S(28));
            StyleButton(saveBtn);
            saveBtn.Click += delegate { SaveEvent(); };
            Controls.Add(saveBtn);

            cancelBtn.Text = "취소";
            cancelBtn.Bounds = new Rectangle(S(142), S(296), S(60), S(28));
            StyleButton(cancelBtn);
            cancelBtn.Visible = false;
            cancelBtn.Click += delegate { FillEditor(null); };
            Controls.Add(cancelBtn);

            msg.Bounds = new Rectangle(S(208), S(300), S(154), S(20));
            msg.Font = fLbl;
            msg.ForeColor = CalendarWindow.Hex("#B0453A");
            msg.TextAlign = ContentAlignment.MiddleLeft;
            msg.AutoEllipsis = true;
            Controls.Add(msg);

            Controls.Add(MkLabel("체크리스트에 추가", 14, 338, 200, true));

            checkTarget.Bounds = new Rectangle(S(14), S(360), S(142), S(24));
            checkTarget.DropDownStyle = ComboBoxStyle.DropDownList;
            checkTarget.Font = fUi;
            Controls.Add(checkTarget);

            checkText.Bounds = new Rectangle(S(162), S(360), S(128), S(24));
            StyleInput(checkText);
            Controls.Add(checkText);

            addCheckBtn.Text = "추가";
            addCheckBtn.Bounds = new Rectangle(S(296), S(360), S(62), S(28));
            StyleButton(addCheckBtn);
            addCheckBtn.Click += delegate { AddCheck(); };
            Controls.Add(addCheckBtn);

            FillCheckTargets();
            BuildList();
            FillEditor(null);
            UpdateSwatches();

            Deactivate += delegate { Close(); };
        }

        static int S(int v) { return Theme.S(v); }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x80;
                p.ClassStyle |= 0x20000;
                return p;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            using (var p = Theme.Round(new Rectangle(0, 0, Width, Height), S(12))) Region = new Region(p);
        }

        Label MkLabel(string text, int x, int y, int w)
        {
            return MkLabel(text, x, y, w, false);
        }

        Label MkLabel(string text, int x, int y, int w, bool bold)
        {
            var l = new Label
            {
                Text = text, Bounds = new Rectangle(S(x), S(y), S(w), S(18)),
                Font = bold ? fLblB : fLbl, ForeColor = CalendarWindow.Muted(), BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
            Controls.Add(l);
            return l;
        }

        void StyleInput(TextBox t)
        {
            t.Font = fInput;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.ForeColor = Theme.Ink;
            t.BackColor = Color.White;
        }

        void StyleButton(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.White;
            b.ForeColor = Theme.Ink;
            b.Font = fUi;
            b.TabStop = false;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderColor = CalendarWindow.Edge();
            b.FlatAppearance.BorderSize = 1;
        }

        Button SmallBtn(string text)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Theme.Ink, Font = fSmallBtn, TabStop = false, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderColor = CalendarWindow.Edge();
            b.FlatAppearance.BorderSize = 1;
            return b;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            string title = day.Month + "월 " + day.Day + "일 (" + WeekName(day.DayOfWeek) + ")";
            TextRenderer.DrawText(g, title, fHead, new Rectangle(S(14), S(8), S(310), S(24)), Theme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            using (var pen = new Pen(CalendarWindow.Line(), 1f))
            {
                g.DrawLine(pen, S(12), S(38), Width - S(12), S(38));
                g.DrawLine(pen, S(12), S(176), Width - S(12), S(176));
                g.DrawLine(pen, S(12), S(332), Width - S(12), S(332));
            }
            using (var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), S(12)))
            using (var pen = new Pen(CalendarWindow.Edge(), Math.Max(1.4f, 1.5f * Theme.Scale)))
                g.DrawPath(pen, p);
        }

        static string WeekName(DayOfWeek d)
        {
            switch (d)
            {
                case DayOfWeek.Sunday: return "일";
                case DayOfWeek.Monday: return "월";
                case DayOfWeek.Tuesday: return "화";
                case DayOfWeek.Wednesday: return "수";
                case DayOfWeek.Thursday: return "목";
                case DayOfWeek.Friday: return "금";
                default: return "토";
            }
        }

        void Delayed(Action a)
        {
            if (!IsHandleCreated || IsDisposed) { a(); return; }
            try { BeginInvoke((Action)(() => { if (!IsDisposed) a(); })); }
            catch (InvalidOperationException) { }
        }

        void Notify()
        {
            if (Changed != null) Changed();
        }

        // ── list of entries for the day ──
        void BuildList()
        {
            list.SuspendLayout();
            var old = new List<Control>();
            foreach (Control c in list.Controls) old.Add(c);
            list.Controls.Clear();
            var entries = Agenda.ForDay(data, day);
            emptyLabel.Visible = entries.Count == 0;
            if (emptyLabel.Visible) emptyLabel.BringToFront();
            int width = S(332);
            int y = 0;
            foreach (var en in entries)
            {
                var entry = en;
                var row = new Panel { Bounds = new Rectangle(0, y, width, S(30)), BackColor = CalendarWindow.Cream() };
                row.Paint += delegate(object s, PaintEventArgs pe) { PaintRow(pe.Graphics, row, entry); };
                if (entry.Kind == DayEntry.Event)
                {
                    row.Cursor = Cursors.Hand;
                    var del = SmallBtn("✕");
                    del.Bounds = new Rectangle(width - S(26), S(5), S(24), S(20));
                    del.ForeColor = Color.Gray;
                    del.Click += delegate { Delayed(() => { DeleteEvent(entry.Ev); }); };
                    row.Controls.Add(del);
                    row.Click += delegate(object s, EventArgs ce) { FillEditor(entry.Ev); };
                }
                else if (entry.Kind == DayEntry.Alarm)
                {
                    var go = SmallBtn("메모");
                    go.Bounds = new Rectangle(width - S(42), S(5), S(40), S(20));
                    go.Click += delegate { Jump(entry.Memo); };
                    row.Controls.Add(go);
                }
                else
                {
                    var chk = new CheckBox
                    {
                        Checked = entry.Done, Bounds = new Rectangle(S(4), S(6), S(18), S(18)),
                        BackColor = CalendarWindow.Cream(), TabStop = false
                    };
                    chk.CheckedChanged += delegate(object s, EventArgs ce) { Delayed(() => { ToggleItem(entry, chk.Checked); }); };
                    row.Controls.Add(chk);
                    var go = SmallBtn("메모");
                    go.Bounds = new Rectangle(width - S(42), S(5), S(40), S(20));
                    go.Click += delegate { Jump(entry.Memo); };
                    row.Controls.Add(go);
                }
                list.Controls.Add(row);
                y += S(30);
            }
            list.ResumeLayout();
            foreach (var c in old) c.Dispose();
        }

        void PaintRow(Graphics g, Panel row, DayEntry en)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg, ink;
            CalendarWindow.ChipColors(en, out bg, out ink);
            if (en.Kind == DayEntry.Todo && en.Done) bg = Theme.Mix(bg, Color.White, 0.45f);
            int x = en.Kind == DayEntry.Todo ? S(24) : S(2);
            using (var p = Theme.Round(new Rectangle(x, S(7), S(4), S(16)), S(2)))
            using (var b = new SolidBrush(bg))
                g.FillPath(b, p);
            int tx = x + S(9), tr = row.Width - S(46);
            Color tc = en.Kind == DayEntry.Todo && en.Done ? CalendarWindow.Muted() : Theme.Ink;
            TextRenderer.DrawText(g, Agenda.RowText(en), fUi, new Rectangle(tx, 0, Math.Max(S(20), tr - tx), row.Height), tc,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        // ── editor ──
        public void BeginEdit(CalendarEvent ev)
        {
            FillEditor(ev);
            if (titleBox.CanFocus) titleBox.Focus();
        }

        void FillEditor(CalendarEvent ev)
        {
            editing = ev;
            msg.Text = "";
            if (ev == null)
            {
                editorTitle.Text = "새 일정";
                saveBtn.Text = "추가";
                titleBox.Text = ""; timeBox.Text = ""; noteBox.Text = "";
                repeatBox.SelectedIndex = 0;
                colorPick = 0;
                cancelBtn.Visible = false;
            }
            else
            {
                editorTitle.Text = "일정 수정";
                saveBtn.Text = "저장";
                titleBox.Text = ev.Title ?? "";
                timeBox.Text = ev.Time ?? "";
                noteBox.Text = ev.Note ?? "";
                repeatBox.SelectedIndex = (int)ev.Repeat;
                colorPick = ((ev.Color % 3) + 3) % 3;
                cancelBtn.Visible = true;
            }
            UpdateSwatches();
        }

        void UpdateSwatches()
        {
            for (int k = 0; k < 3; k++)
            {
                swatches[k].BackColor = CalendarWindow.EvFill[k];
                swatches[k].FlatAppearance.BorderColor = k == colorPick ? CalendarWindow.EvInk[k] : CalendarWindow.Edge();
                swatches[k].FlatAppearance.BorderSize = k == colorPick ? 3 : 1;
                swatches[k].Invalidate();
            }
        }

        static bool TryParseTime(string s, out string norm)
        {
            norm = "";
            s = (s ?? "").Trim().Replace('.', ':').Replace('：', ':');
            if (s.Length == 0) return true;
            int h, m;
            string[] parts = s.Split(':');
            if (parts.Length == 2)
            {
                if (!int.TryParse(parts[0], out h) || !int.TryParse(parts[1], out m)) return false;
            }
            else if (parts.Length == 1 && s.Length >= 3 && s.Length <= 4)
            {
                int v;
                if (!int.TryParse(s, out v)) return false;
                h = v / 100; m = v % 100;
            }
            else return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            norm = h.ToString("00") + ":" + m.ToString("00");
            return true;
        }

        void SaveEvent()
        {
            string title = titleBox.Text.Trim();
            if (title.Length == 0) { msg.Text = "제목을 입력하세요"; titleBox.Focus(); return; }
            string time;
            if (!TryParseTime(timeBox.Text, out time)) { msg.Text = "시간은 09:30처럼 입력하세요"; timeBox.Focus(); return; }
            var ev = editing;
            if (ev == null)
            {
                ev = new CalendarEvent { Id = Guid.NewGuid().ToString("N"), Date = day };
                data.Events.Add(ev);
            }
            else if (!data.Events.Contains(ev))
            {
                data.Events.Add(ev);
            }
            ev.Title = title;
            ev.Time = time;
            ev.Note = noteBox.Text.Trim();
            ev.Color = colorPick;
            ev.Repeat = (RepeatKind)Math.Max(0, Math.Min(2, repeatBox.SelectedIndex));
            msg.Text = "";
            BuildList();
            FillEditor(null);
            Notify();
        }

        void DeleteEvent(CalendarEvent ev)
        {
            if (ev == null) return;
            data.Events.Remove(ev);
            if (editing == ev) FillEditor(null);
            BuildList();
            Notify();
        }

        void ToggleItem(DayEntry en, bool on)
        {
            if (en == null || en.Item == null) return;
            var it = en.Item;
            if (it.Repeat == RepeatKind.None)
            {
                it.Done = on;
            }
            else
            {
                it.Done = on;
                it.DoneOn = on ? day : DateTime.MinValue;
            }
            BuildList();
            Notify();
        }

        void Jump(Memo m)
        {
            var cb = OpenMemo;
            Close();
            if (cb != null && m != null) cb(m);
        }

        // ── quick-add checklist item due on this day ──
        void FillCheckTargets()
        {
            FillCheckTargets(null);
        }

        void FillCheckTargets(Memo select)
        {
            checkMemos.Clear();
            checkTarget.Items.Clear();
            checkTarget.Items.Add("＋ 새 체크리스트");
            if (data.Memos != null)
                foreach (var m in data.Memos)
                {
                    if (m == null || !m.IsChecklist) continue;
                    checkMemos.Add(m);
                    checkTarget.Items.Add("[체크] " + Agenda.Show(m.Title, "제목 없음"));
                }
            int pick = 1;
            if (select != null)
            {
                int at = checkMemos.IndexOf(select);
                pick = at >= 0 ? at + 1 : (checkMemos.Count > 0 ? 1 : 0);
            }
            else
            {
                pick = checkMemos.Count > 0 ? 1 : 0;
            }
            checkTarget.SelectedIndex = pick;
        }

        void AddCheck()
        {
            string text = checkText.Text.Trim();
            if (text.Length == 0) { msg.Text = "추가할 할 일을 입력하세요"; checkText.Focus(); return; }
            int idx = checkTarget.SelectedIndex;
            Memo target = null;
            bool created = false;
            if (idx >= 1 && idx - 1 < checkMemos.Count) target = checkMemos[idx - 1];
            if (target == null)
            {
                target = new Memo { Title = "할 일", IsChecklist = true, Group = "개인", Color = data.Memos.Count % Theme.Names.Length };
                data.Memos.Add(target);
                created = true;
            }
            target.Items.Add(new Item { Text = text, Due = day });
            checkText.Text = "";
            msg.Text = "";
            checkText.Focus();
            if (created && ArrangeNeeded != null) ArrangeNeeded();
            FillCheckTargets(target);
            BuildList();
            Notify();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter)
            {
                if (checkText.Focused || checkTarget.Focused) AddCheck();
                else SaveEvent();
                return true;
            }
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Font[] fonts = { fHead, fLbl, fLblB, fUi, fSmallBtn, fInput };
                foreach (var f in fonts) if (f != null) f.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
