using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// 새 버전을 배포할 때마다 이 두 줄의 숫자를 올립니다.
[assembly: AssemblyVersion("1.6.0.0")]
[assembly: AssemblyFileVersion("1.6.0.0")]

namespace CocoMemo
{
    static class Updater
    {
        // ▼ 처음 한 번만 채웁니다. 비어 있으면 업데이트 기능은 꺼집니다.
        const string Repo = "bincco/CocoMemo";        // 예: "honggildong/cocomemo"
        const string PublicKey = "<RSAKeyValue><Modulus>pFCXKAI0dgKzMSZXCje6TRC3fnOD+HAMMq+8Xyl1cz6REEeghg2LXob/R2LubHTh9l4ZxP7j9TAUegYBLwuMp5DH7vg71AbtQTL2o+VJzxMOkA6akMmGNHbiVqx09al2A6azgxvkd4KoqGIZkGmqNcTGRLqV9TPLnh7FREmszW80ChyCvRvxyc+JYVSri2jelOrSdaxwt4fTHn270PaIlTQqLekm7jGpFK5r/QhQerl3sreFaTqoApV5cJSPPMoPPu4H4HIi5vWat1Vv3KP1onyGB+mGwzfY4QskW1NzaMNpClLg6iXIFgV+U2AXfBXfoETKxXH3v4yq81ikqeSrHayVHcEW2AMd6KkSSo1oBR6/kBqnZMKVjilQeW8h1RE0CHl+QBF4xcHqSiMM77Q3SfA5ibUdp3Wj3eOJ5NnLutun5fVwusb7WSTq3ODw30Xv+d1h9oxsU63UCaayyUJC95LtQHcaoEd38blu/3jIGfUnzSaLdhv8mgO2r1iVlm09</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";   // --make-key 로 만든 cocomemo-public-key.txt 의 내용
        // ▲

        const string Asset = "cocomemo.exe";

        public static bool Enabled { get { return Repo.Length > 0 && PublicKey.Length > 0; } }
        static string Exe { get { return Application.ExecutablePath; } }
        static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        class Release { public Version Version; public string Url, Signature; }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var c = new WebClient { Encoding = Encoding.UTF8 };
            c.Headers[HttpRequestHeader.UserAgent] = "cocomemo";
            return c;
        }

        // Returns the newer release, or null when this is already the latest.
        static Release Latest()
        {
            string json;
            using (var c = Client()) json = c.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
            var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
            var parts = ((string)root["tag_name"]).TrimStart('v', 'V').Split('.');
            var n = new int[4];
            for (int i = 0; i < parts.Length && i < 4; i++) n[i] = int.Parse(parts[i]);
            var found = new Release { Version = new Version(n[0], n[1], n[2], n[3]) };
            if (found.Version <= Current) return null;
            foreach (Dictionary<string, object> a in (IEnumerable)root["assets"])
            {
                string name = (string)a["name"], url = (string)a["browser_download_url"];
                if (name == Asset) found.Url = url;
                if (name == Asset + ".sig") found.Signature = url;
            }
            if (found.Url == null || found.Signature == null) throw new InvalidDataException("릴리스에 " + Asset + " 또는 .sig 파일이 없습니다.");
            return found;
        }

        // Check in the background; `ui` brings us back to the window thread.
        public static void Check(Control ui, bool manual, Action<Action> dialog, Action quit)
        {
            if (!Enabled)
            {
                if (manual) dialog(() => MessageBox.Show("업데이트 주소가 아직 설정되지 않았습니다.", "cocomemo"));
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                Release r = null; string error = null;
                try { r = Latest(); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    ui.BeginInvoke((Action)(() => dialog(() =>
                    {
                        if (error != null) { if (manual) MessageBox.Show("업데이트를 확인하지 못했습니다.\n" + error, "cocomemo"); }
                        else if (r == null) { if (manual) MessageBox.Show("최신 버전입니다. (" + Current.ToString(3) + ")", "cocomemo"); }
                        else if (MessageBox.Show("새 버전 " + r.Version.ToString(3) + " 이 있습니다. 지금 업데이트할까요?", "cocomemo",
                                 MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                            Install(r, quit);
                    })));
                }
                catch (InvalidOperationException) { }   // the program is closing
            });
        }

        static void Install(Release r, Action quit)
        {
            string fresh = Exe + ".new", old = Exe + ".old";
            try
            {
                byte[] file, signature;
                using (var c = Client()) { file = c.DownloadData(r.Url); signature = c.DownloadData(r.Signature); }
                // Only a file signed with the developer's private key is installed.
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(PublicKey);
                    if (!rsa.VerifyData(file, "SHA256", signature)) throw new CryptographicException("서명이 맞지 않아 설치하지 않았습니다.");
                }
                File.WriteAllBytes(fresh, file);
                // An older signed file must not be passed off as a new one.
                if (new Version(FileVersionInfo.GetVersionInfo(fresh).FileVersion ?? "0.0") <= Current && Environment.OSVersion.Platform == PlatformID.Win32NT)
                    throw new InvalidDataException("내려받은 파일의 버전이 새 버전이 아닙니다.");
                if (File.Exists(old)) File.Delete(old);
                File.Move(Exe, old);              // a running program can be renamed, not overwritten
                try { File.Move(fresh, Exe); }
                catch { File.Move(old, Exe); throw; }
                Process.Start(Exe, "--updated");
                quit();
            }
            catch (Exception ex)
            {
                try { if (File.Exists(fresh)) File.Delete(fresh); } catch { }
                MessageBox.Show("업데이트하지 못했습니다.\n" + ex.Message, "cocomemo");
            }
        }

        public static void CleanUp()
        {
            try { if (File.Exists(Exe + ".old")) File.Delete(Exe + ".old"); } catch { }
        }

        // ---- 개발자용 ----
        static string KeyFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "cocomemo-signing-key.xml"); } }

        public static void MakeKey()
        {
            if (File.Exists(KeyFile)) { MessageBox.Show("이미 키가 있습니다.\n" + KeyFile, "cocomemo"); return; }
            using (var rsa = new RSACryptoServiceProvider(3072))
            {
                rsa.PersistKeyInCsp = false;
                File.WriteAllText(KeyFile, rsa.ToXmlString(true));
                string pub = Path.Combine(Path.GetDirectoryName(KeyFile), "cocomemo-public-key.txt");
                File.WriteAllText(pub, rsa.ToXmlString(false));
                MessageBox.Show("키를 만들었습니다.\n\n공개키(코드에 붙여넣기):\n" + pub + "\n\n개인키(절대 공유 금지, 백업 필수):\n" + KeyFile, "cocomemo");
            }
        }

        public static void Sign(string path)
        {
            try
            {
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(File.ReadAllText(KeyFile));
                    File.WriteAllBytes(path + ".sig", rsa.SignData(File.ReadAllBytes(path), "SHA256"));
                }
                MessageBox.Show("서명했습니다.\n" + path + ".sig", "cocomemo");
            }
            catch (Exception ex) { MessageBox.Show("서명하지 못했습니다.\n" + ex.Message, "cocomemo"); }
        }
    }
}
