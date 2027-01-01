using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CocoMemo
{
    static class Guide
    {
        public const string Title = "사용법";
        public const string Body =
            "■ 열기\n제목에 마우스를 올리면 내용이 보입니다.\n제목을 끌면 위치가 바뀝니다.\n제목을 오른쪽 클릭하면 메뉴가 나옵니다.\n\n" +
            "■ 화면에 계속 띄우기 (플로팅)\n제목 오른쪽 클릭 → '떼어내서 스티커로'\n되돌릴 때는 '다시 붙이기'\n\n" +
            "■ 단축키\n새 메모 Ctrl+Alt+N, 검색 Ctrl+Alt+F (처음 값)\n오른쪽 클릭 → '단축키 설정'에서 바꿉니다.\n\n" +
            "■ 알림\n제목 오른쪽 클릭 → '알림 설정'\n코코메모가 켜져 있을 때 울립니다.\n\n" +
            "■ 삭제한 메모 되살리기\n오른쪽 클릭 → '휴지통' (30일 보관)\n\n" +
            "■ 자동 실행\n오른쪽 클릭 → '윈도우 시작할 때 실행'";
    }

    // Receives the system-wide hotkeys.
    class Hotkeys : NativeWindow
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        const int WM_HOTKEY = 0x0312;
        public Action<int> Pressed;

        public Hotkeys() { CreateHandle(new CreateParams { Caption = "" }); }

        // False when another program already uses the combination. 0 means "not set".
        public bool Set(int id, int keys)
        {
            UnregisterHotKey(Handle, id);
            if (keys == 0) return true;
            var k = (Keys)keys;
            uint mod = 0x4000;   // no auto-repeat
            if ((k & Keys.Alt) != 0) mod |= 1;
            if ((k & Keys.Control) != 0) mod |= 2;
            if ((k & Keys.Shift) != 0) mod |= 4;
            return RegisterHotKey(Handle, id, mod, (uint)(k & Keys.KeyCode));
        }
        public void Clear(int id) { UnregisterHotKey(Handle, id); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && Pressed != null) Pressed((int)m.WParam);
            base.WndProc(ref m);
        }

        public static string Name(int keys)
        {
            if (keys == 0) return "없음";
            var k = (Keys)keys;
            Keys code = k & Keys.KeyCode;
            string s = "";
            if ((k & Keys.Control) != 0) s += "Ctrl+";
            if ((k & Keys.Alt) != 0) s += "Alt+";
            if ((k & Keys.Shift) != 0) s += "Shift+";
            return s + (code >= Keys.D0 && code <= Keys.D9 ? ((int)(code - Keys.D0)).ToString() : code.ToString());
        }
    }

    // Does not take the focus, so it never interrupts typing.
    class AlarmWindow : Form
    {
        public object Target;          // the Memo or Sealed that rang
        public DateTime Due;
        public bool? Snooze;           // null: closed by the program, so the alarm stays

        public AlarmWindow(string title, string detail, object target, DateTime due, int index)
        {
            Target = target; Due = due;
            Text = "cocomemo 알림";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = true; TopMost = true; AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Paper(0);
            Font = new Font("맑은 고딕", 9f);
            ClientSize = new Size(Theme.S(300), Theme.S(130));
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - Theme.S(12), Math.Max(wa.Top, wa.Bottom - (Height + Theme.S(8)) * (index % 5 + 1)));
            Controls.Add(new Label { Text = title, Font = new Font("맑은 고딕", 11f, FontStyle.Bold), UseMnemonic = false, AutoEllipsis = true,
                Bounds = new Rectangle(Theme.S(16), Theme.S(12), Theme.S(268), Theme.S(26)) });
            Controls.Add(new Label { Text = detail, UseMnemonic = false, Bounds = new Rectangle(Theme.S(16), Theme.S(42), Theme.S(268), Theme.S(40)) });
            var later = new Button { Text = "10분 뒤 다시", Bounds = new Rectangle(Theme.S(90), Theme.S(90), Theme.S(105), Theme.S(28)) };
            var ok = new Button { Text = "확인", Bounds = new Rectangle(Theme.S(203), Theme.S(90), Theme.S(81), Theme.S(28)) };
            later.Click += delegate { Snooze = true; Close(); };
            ok.Click += delegate { Snooze = false; Close(); };
            Controls.Add(later); Controls.Add(ok);
            FormClosing += (s, e) => { if (Snooze == null && e.CloseReason == CloseReason.UserClosing) Snooze = false; };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    static partial class Dialogs
    {
        // Null on cancel, DateTime.MinValue to remove the alarm.
        public static DateTime? Alarm(string memoTitle, DateTime current)
        {
            DateTime start = current > DateTime.Now ? current : DateTime.Now.AddHours(1);
            using (var f = Make("알림 설정", 300, 170))
            {
                var label = new Label { Text = memoTitle, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(Theme.S(16), Theme.S(12), Theme.S(268), Theme.S(22)) };
                var date = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd (ddd)", Value = start,
                    Bounds = new Rectangle(Theme.S(16), Theme.S(44), Theme.S(268), Theme.S(26)) };
                var time = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true, Value = start,
                    Bounds = new Rectangle(Theme.S(16), Theme.S(80), Theme.S(268), Theme.S(26)) };
                f.Controls.Add(label); f.Controls.Add(date); f.Controls.Add(time);
                if (current != DateTime.MinValue) Ok(f, "알림 끄기", 16, 128, DialogResult.No);
                f.AcceptButton = Ok(f, "확인", 118, 128, DialogResult.OK);
                f.CancelButton = Ok(f, "취소", 204, 128, DialogResult.Cancel);
                f.Shown += delegate { f.Activate(); };
                while (true)
                {
                    var r = f.ShowDialog();
                    if (r == DialogResult.No) return DateTime.MinValue;
                    if (r != DialogResult.OK) return null;
                    DateTime at = date.Value.Date.AddHours(time.Value.Hour).AddMinutes(time.Value.Minute);
                    if (at > DateTime.Now) return at;
                    MessageBox.Show("지금보다 뒤의 시간을 골라 주세요.", "cocomemo");
                }
            }
        }

        // Press the wanted combination inside a box. False on cancel.
        public static bool HotkeySettings(ref int newKey, ref int searchKey, ref int calKey)
        {
            int a = newKey, b = searchKey, c = calKey;
            using (var f = Make("단축키 설정", 320, 190))
            {
                Func<string, int, Func<int>, Action<int>, TextBox> add = (name, y, get, set) =>
                {
                    f.Controls.Add(new Label { Text = name, Bounds = new Rectangle(Theme.S(16), Theme.S(y + 4), Theme.S(70), Theme.S(22)) });
                    var box = new TextBox { ReadOnly = true, BackColor = Color.White, ImeMode = ImeMode.Disable, ShortcutsEnabled = false,
                        Text = Hotkeys.Name(get()), Bounds = new Rectangle(Theme.S(92), Theme.S(y), Theme.S(212), Theme.S(24)) };
                    box.KeyDown += (s, e) =>
                    {
                        Keys code = e.KeyCode;
                        if (code == Keys.Tab || code == Keys.Escape || code == Keys.Enter) return;
                        e.SuppressKeyPress = true;
                        if ((code == Keys.Back || code == Keys.Delete) && e.Modifiers == Keys.None) set(0);
                        else if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu || code == Keys.ProcessKey) return;
                        else if (e.Control || e.Alt || (code >= Keys.F1 && code <= Keys.F11)) set((int)e.KeyData);
                        else return;
                        box.Text = Hotkeys.Name(get());
                    };
                    f.Controls.Add(box);
                    return box;
                };
                add("새 메모", 16, () => a, v => a = v);
                add("검색", 48, () => b, v => b = v);
                add("달력", 80, () => c, v => c = v);
                f.Controls.Add(new Label { Text = "칸을 누르고 Ctrl 또는 Alt와 함께 원하는 키를 누르세요.\n지우려면 Delete", ForeColor = Color.Gray,
                    Bounds = new Rectangle(Theme.S(16), Theme.S(112), Theme.S(292), Theme.S(36)) });
                f.AcceptButton = Ok(f, "확인", 138, 152, DialogResult.OK);
                f.CancelButton = Ok(f, "취소", 224, 152, DialogResult.Cancel);
                f.Shown += delegate { f.Activate(); };
                while (true)
                {
                    if (f.ShowDialog() != DialogResult.OK) return false;
                    int[] keys = { a, b, c };
                    bool dup = false;
                    for (int i = 0; i < keys.Length; i++)
                        for (int j = i + 1; j < keys.Length; j++)
                            if (keys[i] != 0 && keys[i] == keys[j]) dup = true;
                    if (!dup) break;
                    MessageBox.Show("단축키는 서로 다르게 정해 주세요.", "cocomemo");
                }
            }
            newKey = a; searchKey = b; calKey = c;
            return true;
        }

        // Due date for a checklist item. Null on cancel.
        public static DateTime? DueDate(string itemText, DateTime current)
        {
            DateTime start = current == DateTime.MinValue ? DateTime.Today : current.Date;
            using (var f = Make("마감일 설정", 300, 132))
            {
                var label = new Label { Text = itemText ?? "", UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(Theme.S(16), Theme.S(12), Theme.S(268), Theme.S(22)) };
                var date = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd (ddd)", Value = start,
                    Bounds = new Rectangle(Theme.S(16), Theme.S(44), Theme.S(268), Theme.S(26)) };
                f.Controls.Add(label); f.Controls.Add(date);
                f.AcceptButton = Ok(f, "확인", 118, 90, DialogResult.OK);
                f.CancelButton = Ok(f, "취소", 204, 90, DialogResult.Cancel);
                f.Shown += delegate { f.Activate(); };
                if (f.ShowDialog() != DialogResult.OK) return null;
                return date.Value.Date;
            }
        }

        public enum TrashAction { Close, Restore, Delete, Empty }
        public static TrashAction TrashList(List<Trashed> items, out int chosen)
        {
            using (var f = Make("휴지통 (30일 보관)", 364, 330))
            {
                var list = new ListBox { Bounds = new Rectangle(Theme.S(12), Theme.S(12), Theme.S(340), Theme.S(270)), IntegralHeight = false };
                foreach (var t in items) list.Items.Add(t.At.ToString("MM/dd HH:mm") + "  " + t.Memo.Title);
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                f.Controls.Add(list);
                var restore = Ok(f, "되살리기", 12, 292, DialogResult.Yes);
                Ok(f, "완전 삭제", 96, 292, DialogResult.No);
                Ok(f, "비우기", 180, 292, DialogResult.Abort);
                f.CancelButton = Ok(f, "닫기", 272, 292, DialogResult.Cancel);
                f.AcceptButton = restore;
                list.DoubleClick += delegate { if (list.SelectedIndex >= 0) f.DialogResult = DialogResult.Yes; };
                f.Shown += delegate { f.Activate(); };
                var r = f.ShowDialog();
                chosen = list.SelectedIndex;
                if (r == DialogResult.Abort) return TrashAction.Empty;
                if (chosen < 0) return TrashAction.Close;
                return r == DialogResult.Yes ? TrashAction.Restore : r == DialogResult.No ? TrashAction.Delete : TrashAction.Close;
            }
        }
    }
}
