using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CocoMemo
{
    static class Theme
    {
        public static float Scale = 1f;
        public static int S(int v) { return (int)Math.Round(v * Scale); }
        public static readonly string[] Names = { "노랑", "파랑", "초록", "분홍", "보라" };
        // gradient start, gradient end, folded corner, paper
        static readonly string[][] Hex = {
            new[] { "#F9AE1C", "#FDE614", "#FFF34D", "#FFFBE8" },
            new[] { "#5BA8F5", "#9BDCFB", "#C9EEFF", "#F2F9FF" },
            new[] { "#4CC38A", "#A9E87C", "#D2F7B0", "#F3FCEF" },
            new[] { "#F77FA4", "#FFBBC4", "#FFDDE2", "#FFF4F6" },
            new[] { "#9D86F0", "#CDB8FA", "#E6DBFF", "#F8F5FF" } };
        static Color C(int i, int k) { return ColorTranslator.FromHtml(Hex[((i % Hex.Length) + Hex.Length) % Hex.Length][k]); }
        public static Color From(int i) { return C(i, 0); }
        public static Color To(int i) { return C(i, 1); }
        public static Color Fold(int i) { return C(i, 2); }
        public static Color Paper(int i) { return C(i, 3); }
        public static readonly Color Ink = Color.FromArgb(45, 40, 30);

        // Sticky-note outline: square with the bottom-right corner folded up.
        public static GraphicsPath Note(Rectangle r, int fold)
        {
            var p = new GraphicsPath();
            int d = S(6);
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
            using (var path = Note(r, fold))
            using (var b = new LinearGradientBrush(new Rectangle(r.X - 1, r.Y, r.Width + 2, r.Height), From(color), To(color), 0f))
                g.FillPath(b, path);
            using (var b = new SolidBrush(Fold(color)))
                g.FillPolygon(b, new[] { new Point(r.Right - fold, r.Bottom), new Point(r.Right - fold, r.Bottom - fold), new Point(r.Right, r.Bottom - fold) });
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
            get { var p = base.CreateParams; p.ExStyle |= 0x80; return p; }
        }
    }

    // The folded corner doubles as a resize handle.
    class Grip : Control
    {
        public int Color_;
        public Action Done;
        Point press; Size start; bool down;
        public Grip() { SetStyle(ControlStyles.Selectable, false); DoubleBuffered = true; Cursor = Cursors.SizeNWSE; Size = new Size(Theme.S(18), Theme.S(18)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(Theme.From(Color_)))
                e.Graphics.FillPolygon(b, new[] { new Point(0, Height), new Point(0, 0), new Point(Width, 0) });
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
        public FlatBtn(string text, int width, FontStyle style)
        {
            SetStyle(ControlStyles.Selectable, false);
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
    }

    class Rich : RichTextBox
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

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
            Font = new Font("맑은 고딕", 10f);
            ForeColor = Theme.Ink;
            DetectUrls = false;
            HideSelection = false;
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { LanguageOption = RichTextBoxLanguageOptions.UIFonts; } catch { }  // keep the font while typing Korean
        }
        void Redraw(bool on)
        {
            try { SendMessage(Handle, 0x000B, (IntPtr)(on ? 1 : 0), IntPtr.Zero); } catch { }
            if (on) Invalidate();
        }
        public void Load(string rtf, string plain)
        {
            Clear();
            if (!string.IsNullOrEmpty(rtf))
                try
                {
                    Rtf = rtf;
                    // a one-line box must not keep a line ending
                    while (!Multiline && TextLength > 0 && Text[TextLength - 1] < ' ') { int n = TextLength; Select(n - 1, 1); SelectedText = ""; if (TextLength >= n) break; }
                    return;
                }
                catch { }
            Text = plain ?? "";
        }
        // Change the font character by character so other formatting survives.
        public void Restyle(Func<Font, Font> change)
        {
            int start = SelectionStart, length = SelectionLength;
            if (length == 0) { SelectionFont = change(SelectionFont ?? Font); return; }
            Redraw(false);
            for (int i = start; i < start + length; i++)
            {
                Select(i, 1);
                SelectionFont = change(SelectionFont ?? Font);
            }
            Select(start, length);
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
