using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CocoMemo
{
    static class Theme
    {
        public static float Scale = 1f;
        public static int S(int v) { return (int)Math.Round(v * Scale); }

        // ── 고를 수 있는 디자인 테마 ──
        public const int Modern = 0, Glass = 1, Planner = 2;
        public static int Design = Modern;           // 0 모던 포스트잇(기본), 1 윈도우 글래스, 2 미니멀 플래너
        public static readonly string[] DesignNames = { "모던 포스트잇", "윈도우 글래스", "미니멀 플래너" };
        public static readonly string[] Names = { "노랑", "파랑", "초록", "분홍", "보라" };

        // gradient start, gradient end, folded corner, paper
        static readonly string[][] ModernHex = {
            new[] { "#FFE394", "#FFF0BA", "#F5D26B", "#FFFDF2" },
            new[] { "#B8DCFB", "#D8EEFE", "#96C8F5", "#F5FAFF" },
            new[] { "#B4E8CB", "#D8F5E3", "#8ED8AF", "#F4FCF7" },
            new[] { "#FBC3D4", "#FEE0E9", "#F3A2BB", "#FFF7F9" },
            new[] { "#D5C8FB", "#EAE4FE", "#BCAAF5", "#F9F7FF" } };
        static readonly string[][] PlannerHex = {
            new[] { "#F7E7BC", "#FAF0D4", "#E6D19B", "#FBF8F1" },
            new[] { "#D8E7F3", "#E9F2F9", "#B9D2E6", "#FBF8F1" },
            new[] { "#D8EDDF", "#E8F5EC", "#B7DCC4", "#FBF8F1" },
            new[] { "#F4DEE4", "#FAEDF0", "#E0BAC4", "#FBF8F1" },
            new[] { "#E4DDF2", "#EFEBF8", "#C7BCE2", "#FBF8F1" } };
        static readonly string[] GlassHex = { "#F2B01E", "#4A9EEA", "#3DBE8B", "#EE6C93", "#8E74E8" };
        static readonly string[] PlannerAccentHex = { "#E3C36A", "#8FB6D8", "#8BC9A8", "#D99CB0", "#A796D8" };

        static readonly Color[][] ModernPal = Palette(ModernHex);
        static readonly Color[][] PlannerPal = Palette(PlannerHex);
        static readonly Color[] GlassAcc = Colors(GlassHex);
        static readonly Color[] PlannerAcc = Colors(PlannerAccentHex);
        static readonly Color White = Color.White;
        static readonly Color GlassTo = ColorTranslator.FromHtml("#F1F6FB");
        static readonly Color GlassPaper = ColorTranslator.FromHtml("#FBFCFE");
        static readonly Color GlassEdge = ColorTranslator.FromHtml("#D0D7E2");
        static readonly Color GlassLine = ColorTranslator.FromHtml("#E4E9F1");
        static readonly Color PlannerEdge = ColorTranslator.FromHtml("#E5DEC9");
        static readonly Color PlannerLine = ColorTranslator.FromHtml("#E7DFCB");

        static Color[] Colors(string[] hex)
        {
            var c = new Color[hex.Length];
            for (int i = 0; i < hex.Length; i++) c[i] = ColorTranslator.FromHtml(hex[i]);
            return c;
        }
        static Color[][] Palette(string[][] hex)
        {
            var p = new Color[hex.Length][];
            for (int i = 0; i < hex.Length; i++) p[i] = Colors(hex[i]);
            return p;
        }
        static int Idx(int i) { return ((i % Names.Length) + Names.Length) % Names.Length; }
        static Color[][] Pal { get { return Design == Planner ? PlannerPal : ModernPal; } }

        public static Color From(int i) { return Design == Glass ? White : Pal[Idx(i)][0]; }
        public static Color To(int i) { return Design == Glass ? GlassTo : Pal[Idx(i)][1]; }
        public static Color Fold(int i) { return Design == Glass ? GlassEdge : Pal[Idx(i)][2]; }
        public static Color Paper(int i) { return Design == Glass ? GlassPaper : Pal[Idx(i)][3]; }
        public static Color Accent(int i)
        {
            if (Design == Glass) return GlassAcc[Idx(i)];
            if (Design == Planner) return PlannerAcc[Idx(i)];
            return Fold(i);
        }
        public static Color FoldLight(int i) { return Mix(Fold(i), White, 0.55f); }
        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }
        public static Color Border(int i) { return Design == Glass ? GlassEdge : PlannerEdge; }
        public static Color Line(int i)
        {
            if (Design == Glass) return GlassLine;
            if (Design == Planner) return PlannerLine;
            return Color.FromArgb(30, 110, 95, 60);
        }
        public static Color Hover { get { return Color.FromArgb(36, 90, 90, 90); } }
        public static Color HoverDown { get { return Color.FromArgb(58, 80, 80, 80); } }
        public static float FrameOpacity { get { return Design == Glass ? 0.94f : 1f; } }
        public static bool Framed { get { return Design != Modern; } }
        public static readonly Color Ink = Color.FromArgb(45, 40, 30);

        // Rounded rectangle path (윈도우 글래스).
        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int max = Math.Max(1, Math.Min(r.Width, r.Height) / 2);
            int d = Math.Max(1, Math.Min(rad, max)) * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // Sticky-note outline: rounded top corners with the bottom-right corner folded up.
        // 윈도우 글래스 uses a soft rounded card instead.
        public static GraphicsPath Note(Rectangle r, int fold)
        {
            if (Design == Glass) return Round(r, Math.Min(fold, S(10)));
            int d = Math.Max(2, Math.Min(S(8), Math.Min(r.Width, r.Height) / 2));
            var p = new GraphicsPath();
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddLine(r.Right, r.Bottom - fold, r.Right - fold, r.Bottom);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void PaintNote(Graphics g, Rectangle r, int color, int fold)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Design == Glass)
            {
                using (var path = Note(r, fold))
                {
                    using (var b = new LinearGradientBrush(new Rectangle(r.X, r.Y, r.Width, r.Height + 1), From(color), To(color), 90f))
                        g.FillPath(b, path);
                    using (var pen = new Pen(Border(color), 1f))
                        g.DrawPath(pen, path);
                }
                return;
            }
            using (var path = Note(r, fold))
            using (var b = new LinearGradientBrush(new Rectangle(r.X - 1, r.Y, r.Width + 2, r.Height), From(color), To(color), 0f))
                g.FillPath(b, path);
            if (Design == Planner)
            {
                using (var path = Note(r, fold))
                using (var pen = new Pen(Border(color), 1f))
                    g.DrawPath(pen, path);
            }
            if (fold <= 1) return;
            int fx = r.Right - fold, fy = r.Bottom - fold;
            // folded-back flap with a soft highlight on top and a crease shadow
            using (var b = new LinearGradientBrush(new Rectangle(fx, fy, Math.Max(1, fold), Math.Max(1, fold)), FoldLight(color), Fold(color), 45f))
                g.FillPolygon(b, new[] { new Point(fx, r.Bottom), new Point(fx, fy), new Point(r.Right, fy) });
            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1f, Scale)))
                g.DrawLine(pen, fx + 1, fy + 1, r.Right - 2, fy + 1);
            using (var pen = new Pen(Color.FromArgb(54, 70, 55, 25), Math.Max(1f, Scale)))
                g.DrawLine(pen, fx, r.Bottom - 1, r.Right - 1, fy);
        }

        // Small circular-arrow glyph used for repeating schedules (no font dependency).
        public static void DrawRepeat(Graphics g, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Math.Max(1f, Math.Max(1, r.Width) * 0.15f);
            using (var pen = new Pen(color, w))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                var box = new RectangleF(r.X + w / 2, r.Y + w / 2, r.Width - w, r.Height - w);
                if (box.Width <= 0.5f || box.Height <= 0.5f) return;
                g.DrawArc(pen, box, 30, 285);
                double a = 315 * Math.PI / 180.0;
                float cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
                float px = cx + (box.Width / 2) * (float)Math.Cos(a), py = cy + (box.Height / 2) * (float)Math.Sin(a);
                float tx = -(float)Math.Sin(a), ty = (float)Math.Cos(a);
                float s = Math.Max(2.5f, r.Width * 0.42f);
                var tip = new PointF(px + tx * s * 0.9f, py + ty * s * 0.9f);
                var n = new PointF(-ty, tx);
                var p1 = new PointF(px + n.X * s * 0.6f, py + n.Y * s * 0.6f);
                var p2 = new PointF(px - n.X * s * 0.6f, py - n.Y * s * 0.6f);
                using (var b = new SolidBrush(color)) g.FillPolygon(b, new[] { tip, p1, p2 });
            }
        }

        // 1px frame around the unfolded memo (윈도우 글래스 / 미니멀 플래너).
        public static void PaintFrame(Graphics g, Rectangle r, int color)
        {
            if (!Framed) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Note(r, S(18)))
            using (var pen = new Pen(Border(color), 2f))
                g.DrawPath(pen, path);
        }
    }

    class ToolWindow : Form
    {
        public ToolWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x80;         // tool window
                p.ClassStyle |= 0x20000;   // CS_DROPSHADOW: subtle drop shadow under floating notes
                return p;
            }
        }
    }

    // The folded corner doubles as a resize handle.
    class Grip : Control
    {
        public int Color_;
        public Action Done;
        Point press; Size start; bool down;
        public Grip()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true; Cursor = Cursors.SizeNWSE; Size = new Size(Theme.S(18), Theme.S(18));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var form = FindForm();
            if (form != null && Theme.Framed)
                Theme.PaintFrame(g, new Rectangle(-Left, -Top, form.ClientSize.Width, form.ClientSize.Height), Color_);
            if (Theme.Design == Theme.Glass)
            {
                // tiny clean diagonal resize marks instead of a paper fold
                using (var pen = new Pen(Color.FromArgb(170, 150, 166, 186), Math.Max(1f, Theme.Scale)))
                    for (int i = 1; i <= 3; i++)
                    {
                        int off = Theme.S(4) + i * Theme.S(3);
                        g.DrawLine(pen, Width - off, Height - Theme.S(4), Width - Theme.S(4), Height - off);
                    }
                return;
            }
            var tri = new[] { new Point(0, Height), new Point(0, 0), new Point(Width, 0) };
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, Width + 1, Height + 1), Theme.FoldLight(Color_), Theme.Fold(Color_), 45f))
                g.FillPolygon(b, tri);
            using (var pen = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1f, Theme.Scale)))
                g.DrawLine(pen, 1, 1, Width - 2, 1);
            using (var pen = new Pen(Color.FromArgb(60, 70, 55, 25), Math.Max(1f, Theme.Scale)))
                g.DrawLine(pen, 0, Height - 1, Width - 1, 0);
        }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; press = System.Windows.Forms.Cursor.Position; start = FindForm().Size; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!down) return;
            Point p = System.Windows.Forms.Cursor.Position;
            FindForm().Size = new Size(Math.Max(Theme.S(270), start.Width + p.X - press.X), Math.Max(Theme.S(200), start.Height + p.Y - press.Y));
        }
        protected override void OnMouseUp(MouseEventArgs e) { if (down) { down = false; Done(); } }
    }

    // A button that leaves the text selection (and focus) where it is.
    class FlatBtn : Button
    {
        bool hot, down;
        public FlatBtn(string text, int width, FontStyle style)
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            Text = text;
            Size = new Size(Theme.S(width), Theme.S(28));
            Margin = new Padding(0, 0, Theme.S(2), 0);
            Font = new Font("맑은 고딕", 8.5f, style);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Theme.Ink;
            TabStop = false;
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { if (down) { down = false; Invalidate(); } base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (hot || down)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(Theme.S(1), Theme.S(1), Width - Theme.S(2) - 1, Height - Theme.S(2) - 1);
                if (r.Width > 2 && r.Height > 2)
                    using (var p = Theme.Round(r, Theme.S(6)))
                    using (var b = new SolidBrush(down ? Theme.HoverDown : Theme.Hover))
                        g.FillPath(b, p);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var area = new Rectangle(0, 0, Width, Height);
            if (TextAlign == ContentAlignment.MiddleLeft) { flags |= TextFormatFlags.Left; area.X += Theme.S(2); }
            else flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g, Text, Font, area, Enabled ? ForeColor : SystemColors.GrayText, flags);
        }
    }

    // Small rounded badge for a checklist item's due date (오늘 / D-3 / 지남) with an optional repeat glyph.
    class Pill : Control
    {
        public string Caption = "";
        public Color Fill = Color.Gainsboro, InkColor = Color.Gray;
        public bool Repeat;
        public Pill()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width < 2 || r.Height < 2) return;
            using (var p = Theme.Round(r, r.Height / 2))
            using (var b = new SolidBrush(Fill))
                g.FillPath(b, p);
            int right = Width;
            if (Repeat)
            {
                int gs = Math.Max(6, Math.Min(Height - 5, 10));
                var gr = new Rectangle(Width - gs - 4, (Height - gs) / 2, gs, gs);
                Theme.DrawRepeat(g, gr, InkColor);
                right = gr.X - 1;
            }
            TextRenderer.DrawText(g, Caption, Font, new Rectangle(0, 0, Math.Max(1, right), Height), InkColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    class Rich : RichTextBox
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // RichEdit 4.1+ extended character format (EM_SETCHARFORMAT). Layout matches native CHARFORMAT2W (116 bytes).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct CHARFORMAT2W
        {
            public int cbSize;
            public uint dwMask;
            public uint dwEffects;
            public int yHeight;
            public int yOffset;
            public int crTextColor;
            public byte bCharSet;
            public byte bPitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szFaceName;
            public ushort wWeight;
            public short sSpacing;
            public int crBackColor;
            public int lcid;
            public int dwReserved;
            public short sStyle;
            public ushort wKerning;
            public byte bUnderlineType;
            public byte bAnimation;
            public byte bRevAuthor;
            public byte bUnderlineColor;
        }

        const int EM_SETLANGOPTIONS = 0x0478;
        const int EM_SETCHARFORMAT = 0x0444;
        const int SCF_SELECTION = 0x0001, SCF_ALL = 0x0004, SCF_ASSOCIATEFONT = 0x0010;
        const uint CFM_FACE = 0x20000000, CFM_SIZE = 0x80000000, CFM_CHARSET = 0x08000000,
                   CFM_SPACING = 0x00200000, CFM_LCID = 0x02000000;
        const byte HangulCharset = 129;              // HANGUL_CHARSET
        const int LcidKorean = 0x0412, LcidEnglish = 0x0409;
        public const string BodyFace = "맑은 고딕";
        public const float BodyPoint = 10f;

        [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr h);
        [DllImport("imm32.dll")] static extern int ImmGetCompositionString(IntPtr himc, int index, byte[] buf, int len);
        [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr h, IntPtr himc);
        // True while a syllable is still being composed (reading the formatted text now would break it).
        public bool Composing
        {
            get
            {
                try
                {
                    IntPtr c = ImmGetContext(Handle);
                    if (c == IntPtr.Zero) return false;
                    try { return ImmGetCompositionString(c, 0x8, null, 0) > 0; } finally { ImmReleaseContext(Handle, c); }
                }
                catch { return false; }
            }
        }

        public Rich()
        {
            BorderStyle = BorderStyle.None;
            Font = new Font(BodyFace, BodyPoint);
            ForeColor = Theme.Ink;
            DetectUrls = false;
            HideSelection = false;
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyFontPolicy();
        }

        static CHARFORMAT2W Cf(string face, float point, byte charset, int lcid)
        {
            var cf = new CHARFORMAT2W();
            cf.cbSize = Marshal.SizeOf(typeof(CHARFORMAT2W));
            cf.yHeight = (int)Math.Round(point * 20f);
            cf.bCharSet = charset;
            cf.bPitchAndFamily = 0x22;
            cf.szFaceName = face;
            cf.sSpacing = 0;
            cf.lcid = lcid;
            return cf;
        }

        static IntPtr SendFormat(IntPtr h, int wParam, CHARFORMAT2W cf)
        {
            int size = Marshal.SizeOf(typeof(CHARFORMAT2W));
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(cf, buf, false);
                return SendMessage(h, EM_SETCHARFORMAT, (IntPtr)wParam, buf);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // Keep one font for Korean and Latin: no automatic font switching, dual-font or UI-font
        // substitution (those mixed in Gulim/fallback fonts with wider letter spacing), and tell
        // RichEdit's font binding that the Hangul and Western scripts both use the body font.
        void ApplyFontPolicy()
        {
            if (!IsHandleCreated) return;
            try { LanguageOption = (RichTextBoxLanguageOptions)0; } catch { }
            try { SendMessage(Handle, EM_SETLANGOPTIONS, IntPtr.Zero, IntPtr.Zero); } catch { }
            try
            {
                var k = Cf(BodyFace, BodyPoint, HangulCharset, LcidKorean);
                k.dwMask = CFM_FACE | CFM_SIZE | CFM_CHARSET | CFM_LCID;
                SendFormat(Handle, SCF_ASSOCIATEFONT, k);
                var w = Cf(BodyFace, BodyPoint, 0, LcidEnglish);
                w.dwMask = CFM_FACE | CFM_SIZE | CFM_CHARSET | CFM_LCID;
                SendFormat(Handle, SCF_ASSOCIATEFONT, w);
                var d = Cf(BodyFace, BodyPoint, HangulCharset, 0);
                d.dwMask = CFM_FACE | CFM_SIZE | CFM_CHARSET | CFM_SPACING;
                SendFormat(Handle, 0, d);   // default character format (wParam 0 = SCF_DEFAULT)
            }
            catch { }
        }

        // Stamp the body font's charset and zero character expansion (sSpacing = 0) so typed
        // Hangul never gets bound to another font with wider spacing, and legacy expanded runs heal.
        void NormalizeRuns(bool all)
        {
            if (!IsHandleCreated || TextLength == 0) return;
            try
            {
                var cf = new CHARFORMAT2W();
                cf.cbSize = Marshal.SizeOf(typeof(CHARFORMAT2W));
                cf.dwMask = CFM_CHARSET | CFM_SPACING;
                cf.bCharSet = HangulCharset;
                cf.sSpacing = 0;
                SendFormat(Handle, all ? SCF_ALL : SCF_SELECTION, cf);
            }
            catch { }
        }

        static bool Starts(string s, int at, string token)
        {
            if (at < 0 || at + token.Length > s.Length) return false;
            for (int k = 0; k < token.Length; k++) if (s[at + k] != token[k]) return false;
            return true;
        }
        static bool IsBodyFace(string name)
        {
            return string.Equals(name, BodyFace, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Malgun Gothic", StringComparison.OrdinalIgnoreCase);
        }
        // Whether a saved RTF mentions the Korean fallback fonts RichEdit's font binding used to insert.
        static bool HasBoundFont(string rtf)
        {
            if (string.IsNullOrEmpty(rtf)) return false;
            string[] names = { "Gulim", "굴림", "Batang", "바탕", "Dotum", "돋움", "Gungsuh", "궁서" };
            for (int k = 0; k < names.Length; k++)
                if (rtf.IndexOf(names[k], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
        // Earlier saves could contain runs that font binding put into Gulim/Batang (9pt, wider spacing).
        // Put those runs back into the body font, keeping their bold/italic/underline/strikeout and colour.
        void RepairBoundFonts()
        {
            int len = TextLength;
            if (len <= 0) return;
            int start = SelectionStart, selLen = SelectionLength;
            Redraw(false);
            try
            {
                for (int i = 0; i < len; i++)
                {
                    Select(i, 1);
                    var f = SelectionFont;
                    if (f == null || IsBodyFace(f.FontFamily.Name)) continue;
                    float size = Math.Abs(f.Size - 9f) < 0.01f ? BodyPoint : f.Size;
                    SelectionFont = new Font(BodyFace, size, f.Style);
                }
                NormalizeRuns(true);
            }
            catch { }
            finally
            {
                Redraw(true);
                int at = Math.Min(start, TextLength);
                Select(at, Math.Min(selLen, Math.Max(0, TextLength - at)));
            }
        }
        // Legacy RTF may carry character expansion (\expndtw / \expnd) which widens letter spacing.
        static string StripExpand(string rtf)
        {
            if (string.IsNullOrEmpty(rtf) || rtf.IndexOf("\\expnd", StringComparison.Ordinal) < 0) return rtf;
            var sb = new StringBuilder(rtf.Length);
            int i = 0;
            while (i < rtf.Length)
            {
                if (rtf[i] == '\\' && Starts(rtf, i, "\\expnd"))
                {
                    i += 6;
                    if (Starts(rtf, i, "tw")) i += 2;
                    if (i < rtf.Length && rtf[i] == '-') i++;
                    while (i < rtf.Length && rtf[i] >= '0' && rtf[i] <= '9') i++;
                    if (i < rtf.Length && rtf[i] == ' ') i++;
                    continue;
                }
                sb.Append(rtf[i++]);
            }
            return sb.ToString();
        }
        void Redraw(bool on)
        {
            try { SendMessage(Handle, 0x000B, (IntPtr)(on ? 1 : 0), IntPtr.Zero); } catch { }
            if (on) Invalidate();
        }
        public void Load(string rtf, string plain)
        {
            Clear();
            bool loaded = false;
            if (!string.IsNullOrEmpty(rtf))
                try { Rtf = StripExpand(rtf); loaded = true; }
                catch { }
            if (!loaded) Text = plain ?? "";
            // a one-line box must not keep a line ending
            while (!Multiline && TextLength > 0 && Text[TextLength - 1] < ' ') { int n = TextLength; Select(n - 1, 1); SelectedText = ""; if (TextLength >= n) break; }
            if (IsHandleCreated)
            {
                ApplyFontPolicy();
                NormalizeRuns(true);
                if (loaded && HasBoundFont(rtf)) RepairBoundFonts();
                Select(TextLength, 0);
            }
        }
        // Change the font character by character so other formatting survives.
        public void Restyle(Func<Font, Font> change)
        {
            int start = SelectionStart, length = SelectionLength;
            if (length == 0) { SelectionFont = change(SelectionFont ?? Font); NormalizeRuns(false); return; }
            Redraw(false);
            for (int i = start; i < start + length; i++)
            {
                Select(i, 1);
                SelectionFont = change(SelectionFont ?? Font);
            }
            Select(start, length);
            NormalizeRuns(false);
            Redraw(true);
        }
        public bool Has(FontStyle style)
        {
            int start = SelectionStart, length = SelectionLength;
            if (length > 1) Select(start, 1);
            bool has = SelectionFont != null && (SelectionFont.Style & style) != 0;
            if (length > 1) Select(start, length);
            return has;
        }
        public void SetStyle(FontStyle style, bool on)
        {
            Restyle(f => new Font(f, on ? f.Style | style : f.Style & ~style));
        }
        public Action EnterPressed;
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (EnterPressed != null && (e.KeyChar == '\r' || e.KeyChar == '\n')) { e.Handled = true; return; }
            base.OnKeyPress(e);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Enter && EnterPressed != null) { EnterPressed(); return true; }
            if (key == (Keys.Control | Keys.B)) { SetStyle(FontStyle.Bold, !Has(FontStyle.Bold)); OnTextChanged(EventArgs.Empty); return true; }
            if (key == (Keys.Control | Keys.U)) { SetStyle(FontStyle.Underline, !Has(FontStyle.Underline)); OnTextChanged(EventArgs.Empty); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }
    }

    static partial class Dialogs
    {
        static Form Make(string title, int w, int h)
        {
            return new Form { Text = title, ClientSize = new Size(Theme.S(w), Theme.S(h)), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, TopMost = true, StartPosition = FormStartPosition.CenterScreen,
                Font = new Font("맑은 고딕", 9f), AutoScaleMode = AutoScaleMode.None, BackColor = Color.White };
        }
        static Button Ok(Form f, string text, int x, int y, DialogResult result)
        {
            var b = new Button { Text = text, DialogResult = result, Bounds = new Rectangle(Theme.S(x), Theme.S(y), Theme.S(80), Theme.S(28)) };
            f.Controls.Add(b);
            return b;
        }
        // One box, or two that must match when choosing a new password. Null on cancel.
        public static string Password(string prompt, bool isNew)
        {
            while (true)
            {
                using (var f = Make("cocomemo", 300, isNew ? 190 : 120))
                {
                    var label = new Label { Text = prompt, Bounds = new Rectangle(Theme.S(16), Theme.S(12), Theme.S(270), Theme.S(isNew ? 52 : 22)) };
                    var a = new TextBox { UseSystemPasswordChar = true, Bounds = new Rectangle(Theme.S(16), Theme.S(isNew ? 70 : 40), Theme.S(268), Theme.S(24)) };
                    var b = new TextBox { UseSystemPasswordChar = true, Visible = isNew, Bounds = new Rectangle(Theme.S(16), Theme.S(105), Theme.S(268), Theme.S(24)) };
                    f.Controls.Add(label); f.Controls.Add(a); f.Controls.Add(b);
                    f.AcceptButton = Ok(f, "확인", 118, isNew ? 148 : 80, DialogResult.OK);
                    f.CancelButton = Ok(f, "취소", 204, isNew ? 148 : 80, DialogResult.Cancel);
                    f.Shown += delegate { f.Activate(); a.Focus(); };
                    if (f.ShowDialog() != DialogResult.OK) return null;
                    if (!isNew) return a.Text;
                    if (a.Text.Length < 4) MessageBox.Show("비밀번호는 4자 이상이어야 합니다.");
                    else if (a.Text != b.Text) MessageBox.Show("두 비밀번호가 서로 다릅니다.");
                    else return a.Text;
                }
            }
        }

        public enum VaultAction { Close, Open, Unlock, Delete }
        public static VaultAction VaultList(List<Memo> memos, out int chosen)
        {
            using (var f = Make("잠긴 메모", 364, 330))
            {
                var search = new TextBox { Bounds = new Rectangle(Theme.S(12), Theme.S(12), Theme.S(340), Theme.S(24)) };
                var list = new ListBox { Bounds = new Rectangle(Theme.S(12), Theme.S(44), Theme.S(340), Theme.S(238)), IntegralHeight = false };
                var index = new List<int>();
                Action fill = () =>
                {
                    list.Items.Clear(); index.Clear();
                    for (int i = 0; i < memos.Count; i++)
                        if (search.Text.Length == 0 || memos[i].Matches(search.Text))
                        {
                            index.Add(i);
                            list.Items.Add((memos[i].IsChecklist ? "[체크 " + memos[i].Group + "] " : "") + memos[i].Title);
                        }
                    if (list.Items.Count > 0) list.SelectedIndex = 0;
                };
                search.TextChanged += delegate { fill(); };
                f.Controls.Add(search); f.Controls.Add(list);
                var open = Ok(f, "열기", 12, 292, DialogResult.Yes);
                Ok(f, "잠금 해제", 96, 292, DialogResult.No);
                Ok(f, "삭제", 180, 292, DialogResult.Abort);
                f.CancelButton = Ok(f, "닫기", 272, 292, DialogResult.Cancel);
                f.AcceptButton = open;
                list.DoubleClick += delegate { f.DialogResult = DialogResult.Yes; };
                f.Shown += delegate { f.Activate(); search.Focus(); };
                fill();
                var r = f.ShowDialog();
                chosen = list.SelectedIndex >= 0 ? index[list.SelectedIndex] : -1;
                if (chosen < 0) return VaultAction.Close;
                return r == DialogResult.Yes ? VaultAction.Open : r == DialogResult.No ? VaultAction.Unlock :
                       r == DialogResult.Abort ? VaultAction.Delete : VaultAction.Close;
            }
        }
    }
}
