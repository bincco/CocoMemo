using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;

namespace CocoMemo
{
    public class Item { public string Text = ""; public string Rtf = ""; public bool Done; }
    public class Memo
    {
        public string Title = "새 메모";
        public string Body = "";          // plain text (search; also what version 1 stored)
        public string Rtf = "";           // formatted text
        public int Color = 0;
        public bool IsChecklist;
        public string Group = "";         // checklist: 업무 / 개인
        public List<Item> Items = new List<Item>();
        public bool Floating;             // detached from the bar as a sticker
        public bool OnTop = true;
        public int X, Y, W, H;
        public DateTime Alarm;              // MinValue: no alarm

        public bool Matches(string q)
        {
            Func<string, bool> has = s => s != null && s.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
            return has(Title) || has(Group) || (IsChecklist ? Items.Exists(i => has(i.Text)) : has(Body));
        }
    }
    public enum Edge { Top, Left, Right }
    public class LockInfo { public string Salt, PublicKey, Iv, Cipher, Mac; }
    public class Sealed
    {
        public string Key, Iv, Cipher, Mac;
        public DateTime Alarm;   // kept readable so a locked memo can still ring (without its content)
    }
    public class Trashed { public Memo Memo; public DateTime At; }
    public class Data
    {
        public Edge Edge = Edge.Right;
        public double Offset = 0.2;
        public string Screen = "";
        public bool AutoStart = true;
        public bool BarOnTop = true;
        public int Design = 0;                    // 0 모던 포스트잇, 1 윈도우 글래스, 2 미니멀 플래너
        public int TabW = 84, TabH = 23;          // size of the docked tabs
        public int PanelW = 290, PanelH = 310;    // size of the unfolded memo
        public List<Memo> Memos = new List<Memo>();
        public LockInfo Lock;
        public List<Sealed> Vault = new List<Sealed>();
        public List<Trashed> Trash = new List<Trashed>();
        public int NewKey = 0x60000 | 'N';        // Ctrl+Alt+N  (System.Windows.Forms.Keys value)
        public int SearchKey = 0x60000 | 'F';     // Ctrl+Alt+F

        public void PurgeTrash(DateTime now) { Trash.RemoveAll(t => (now - t.At).TotalDays > 30); }
    }

    static class Store
    {
        static string AppData { get { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } }
        public static string Dir = Path.Combine(AppData, "cocomemo");
        static string FilePath { get { return Path.Combine(Dir, "cocomemo.xml"); } }
        static string OldPath { get { return Path.Combine(Path.Combine(AppData, "EdgeMemo"), "memos.xml"); } }  // earlier name

        static Data Read(string path)
        {
            using (var r = new StreamReader(path)) return (Data)new XmlSerializer(typeof(Data)).Deserialize(r);
        }
        public static Data Load()
        {
            foreach (var p in new[] { FilePath, FilePath + ".bak", OldPath, OldPath + ".bak" })
                try
                {
                    if (File.Exists(p))
                    {
                        var loaded = Read(p);
                        if (loaded.Design < 0 || loaded.Design >= Theme.DesignNames.Length) loaded.Design = 0;
                        return loaded;
                    }
                }
                catch { try { File.Copy(p, p + ".broken", true); } catch { } }
            var d = new Data();
            d.Memos.Add(new Memo { Title = Guide.Title, Body = Guide.Body });
            d.Memos.Add(new Memo { Title = "할 일", Color = 1, IsChecklist = true, Group = "업무" });
            return d;
        }
        public static void Save(Data d)
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            using (var w = new StreamWriter(tmp)) new XmlSerializer(typeof(Data)).Serialize(w, d);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak");
            else File.Move(tmp, FilePath);
        }
        // Once the memos are saved under the new name, remove the old copies (they may hold readable text).
        public static void RemoveOld()
        {
            if (!File.Exists(FilePath)) return;
            foreach (var p in new[] { OldPath, OldPath + ".bak", OldPath + ".tmp", OldPath + ".broken", OldPath + ".bak.broken" })
                try { if (File.Exists(p)) File.Delete(p); } catch { }
        }
        // After locking, no older copy may keep the readable text.
        public static void SaveAndPurge(Data d)
        {
            Save(d); Save(d);
            foreach (var p in new[] { FilePath + ".broken", FilePath + ".bak.broken", FilePath + ".tmp" })
                if (File.Exists(p)) File.Delete(p);
        }
        // Characters such as vertical tab cannot be written to XML.
        public static string Clean(string s)
        {
            var b = new StringBuilder(s.Length);
            foreach (char c in s)
                if (c == '\v') b.Append('\n');
                else if (c >= 0x20 || c == '\t' || c == '\n' || c == '\r') b.Append(c);
            return b.ToString();
        }
    }

    // Locked memos are encrypted with a public key, so locking needs no password.
    // Reading them needs the private key, which is encrypted with the password.
    static class Vault
    {
        static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        static byte[] Part(byte[] a, int from, int n) { var b = new byte[n]; Buffer.BlockCopy(a, from, b, 0, n); return b; }
        static byte[] Derive(string password, byte[] salt)
        {
            using (var k = new Rfc2898DeriveBytes(password, salt, 200000)) return k.GetBytes(64);
        }
        static byte[] Aes_(byte[] key, byte[] iv, byte[] input, bool encrypt)
        {
            using (var a = Aes.Create())
            using (var t = encrypt ? a.CreateEncryptor(key, iv) : a.CreateDecryptor(key, iv))
                return t.TransformFinalBlock(input, 0, input.Length);
        }
        static string Mac(byte[] key, byte[] iv, byte[] cipher)
        {
            var all = new byte[iv.Length + cipher.Length];
            iv.CopyTo(all, 0); cipher.CopyTo(all, iv.Length);
            using (var h = new HMACSHA256(key)) return Convert.ToBase64String(h.ComputeHash(all));
        }
        static RSACryptoServiceProvider Rsa()
        {
            var r = new RSACryptoServiceProvider(2048);
            r.PersistKeyInCsp = false;
            return r;
        }
        static LockInfo Wrap(string privateXml, string publicXml, string password)
        {
            byte[] salt = Random(16), iv = Random(16), k = Derive(password, salt);
            byte[] cipher = Aes_(Part(k, 0, 32), iv, Encoding.UTF8.GetBytes(privateXml), true);
            return new LockInfo { PublicKey = publicXml, Salt = Convert.ToBase64String(salt), Iv = Convert.ToBase64String(iv),
                Cipher = Convert.ToBase64String(cipher), Mac = Mac(Part(k, 32, 32), iv, cipher) };
        }
        public static LockInfo Create(string password)
        {
            using (var r = Rsa()) return Wrap(r.ToXmlString(true), r.ToXmlString(false), password);
        }
        // Returns the private key, or null when the password is wrong.
        public static string Open(LockInfo l, string password)
        {
            byte[] salt = Convert.FromBase64String(l.Salt), iv = Convert.FromBase64String(l.Iv), c = Convert.FromBase64String(l.Cipher);
            byte[] k = Derive(password, salt);
            if (Mac(Part(k, 32, 32), iv, c) != l.Mac) return null;
            return Encoding.UTF8.GetString(Aes_(Part(k, 0, 32), iv, c, false));
        }
        public static LockInfo ChangePassword(LockInfo l, string privateXml, string password)
        {
            return Wrap(privateXml, l.PublicKey, password);
        }
        public static Sealed Seal(LockInfo l, Memo m)
        {
            var text = new StringWriter();
            new XmlSerializer(typeof(Memo)).Serialize(text, m);
            byte[] k = Random(64), iv = Random(16);
            byte[] cipher = Aes_(Part(k, 0, 32), iv, Encoding.UTF8.GetBytes(text.ToString()), true);
            using (var r = Rsa())
            {
                r.FromXmlString(l.PublicKey);
                return new Sealed { Alarm = m.Alarm, Key = Convert.ToBase64String(r.Encrypt(k, true)), Iv = Convert.ToBase64String(iv),
                    Cipher = Convert.ToBase64String(cipher), Mac = Mac(Part(k, 32, 32), iv, cipher) };
            }
        }
        public static Memo Unseal(string privateXml, Sealed s)
        {
            using (var r = Rsa())
            {
                r.FromXmlString(privateXml);
                byte[] k = r.Decrypt(Convert.FromBase64String(s.Key), true);
                byte[] iv = Convert.FromBase64String(s.Iv), c = Convert.FromBase64String(s.Cipher);
                if (Mac(Part(k, 32, 32), iv, c) != s.Mac) throw new CryptographicException("damaged");
                string xml = Encoding.UTF8.GetString(Aes_(Part(k, 0, 32), iv, c, false));
                var memo = (Memo)new XmlSerializer(typeof(Memo)).Deserialize(new StringReader(xml));
                memo.Alarm = s.Alarm;   // it may have rung or been snoozed while locked
                return memo;
            }
        }
    }
}
