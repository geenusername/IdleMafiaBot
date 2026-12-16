using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
#if !LINUX
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
#endif

namespace IdleMafiaBot
{

    sealed partial class PhoneRemote
    {

        internal sealed class NewPhone
        {
            public string Id, Name, Pub, Word;
        }

        readonly object signGate = new object();
        volatile bool looking;
        DateTime lastLook = DateTime.MinValue, knockAt = DateTime.MaxValue;
        readonly HashSet<string> askedNow = new HashSet<string>();
        readonly List<NewPhone> toAsk = new List<NewPhone>();
        volatile NewPhone asking;
        volatile string phoneSaid = "";
        bool lookFailed;

        internal NewPhone Asking { get { return asking; } }

        internal string PhoneSaid { get { return phoneSaid; } }

        static bool SignedIn { get { return License.SignedInAs(null).Length > 0; } }

        void SignInLook(bool force)
        {
            if (!On || !SignedIn) return;
            lock (signGate)
            {
                if (looking || DateTime.UtcNow - lastLook < TimeSpan.FromSeconds(20)) return;
                looking = true; lastLook = DateTime.UtcNow;
            }
            string code = s.PhoneKey;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Offer(code); }
                catch (Exception e) { try { log("Phone remote: couldn't look for signed-in phones (" + Short(e) + ")"); } catch (Exception) { } }
                finally { looking = false; }
            });
        }

        void SignInTick(DateTime now)
        {
            if (now >= knockAt) { knockAt = DateTime.MaxValue; SignInLook(false); }
            else if (now - lastLook > TimeSpan.FromMinutes(30)) SignInLook(false);
        }

        void Knocked() { if (SignedIn && knockAt == DateTime.MaxValue) knockAt = DateTime.UtcNow.AddSeconds(4); }

        void HelloHeard() { if (phones <= 1) knockAt = DateTime.MaxValue; }

        void Offer(string code)
        {
            byte[] k = Key(code);
            if (k == null) return;
            string room = Room(k);
            int status;
            string body;
            try { body = License.AskPhoneSite("offer", "\"room\":\"" + room + "\"", out status); }
            catch (Exception e)
            {
                if (!lookFailed) log("Phone remote: couldn't reach afkmacro.com for signed-in phones (" + Short(e) + ")");
                lookFailed = true;
                return;
            }
            lookFailed = false;
            if (body == null || !Regex.IsMatch(body, "\"ok\"\\s*:\\s*true")) return;
            foreach (var p in PhonesIn(body))
            {
                if (p.Item2 != "new") continue;
                var n = p.Item1;
                lock (signGate)
                {
                    if (askedNow.Contains(n.Id) || toAsk.Any(x => x.Id == n.Id) || (asking != null && asking.Id == n.Id)) continue;
                    toAsk.Add(n);
                }
            }
            AskNext();
        }

        internal static List<Tuple<NewPhone, string>> PhonesIn(string body)
        {
            var list = new List<Tuple<NewPhone, string>>();
            string arr = StatsCard.TopLevel(body, "phones") ?? "";
            foreach (Match m in Regex.Matches(arr, @"\{[^{}]*\}"))
            {
                string id = StatsCard.TopLevel(m.Value, "id") ?? "", pub = StatsCard.TopLevel(m.Value, "pub") ?? "", state = StatsCard.TopLevel(m.Value, "state") ?? "";
                string name = Regex.Replace(StatsCard.TopLevel(m.Value, "name") ?? "", @"[^A-Za-z0-9 ]", " ").Trim();
                if (!Regex.IsMatch(id, "^[0-9a-f]{64}$") || PubBytes(pub) == null) continue;
                list.Add(Tuple.Create(new NewPhone { Id = id, Pub = pub, Name = name.Length > 0 ? (name.Length > 30 ? name.Substring(0, 30) : name) : "Phone", Word = Word(pub) }, state));
            }
            return list;
        }

        void AskNext()
        {
            NewPhone a;
            lock (signGate)
            {
                if (asking != null || toAsk.Count == 0) return;
                a = toAsk[0];
                toAsk.RemoveAt(0);
                askedNow.Add(a.Id);
                asking = a;
            }
            log("Phone remote: a phone signed in with your Discord (" + a.Name + "). Allow it in the macro's window, it shows the word " + a.Word);
            Fire();
            ShowAsk(a);
        }

        internal string AllowPhone(string id) { return Answer(id, true); }

        internal string DenyPhone(string id) { return Answer(id, false); }

        internal void LaterPhone(string id)
        {
            lock (signGate) { if (asking == null || asking.Id != id) return; asking = null; }
            Fire();
            AskNext();
        }

        string Answer(string id, bool allow)
        {
            var a = asking;
            if (a == null || a.Id != id) return "That phone isn't asked about any more.";
            string code = s.PhoneKey;
            byte[] k = Key(code);
            if (!On || k == null) return "Switch the phone remote on first.";
            string rest = "\"room\":\"" + Room(k) + "\",\"phone\":\"" + a.Id + "\"";
            if (allow)
            {
                string box = SealFor(a.Pub, code, PcLabel());
                if (box == null) return "That phone's key isn't right. Sign in on the phone again.";
                rest += ",\"box\":\"" + box + "\"";
            }
            int status;
            string body;
            try { body = License.AskPhoneSite(allow ? "grant" : "deny", rest, out status); }
            catch (Exception e) { return "Couldn't reach afkmacro.com (" + Short(e).TrimEnd('.') + "). Try again."; }
            if (body == null) return "Sign in with Discord in the macro first.";
            if (!Regex.IsMatch(body, "\"ok\"\\s*:\\s*true"))
            {
                string why = StatsCard.TopLevel(body, "why");
                return why == "old code" ? "The code changed meanwhile. Wait a moment, it asks again."
                     : why == "no phone" ? "That phone signed out meanwhile."
                     : why == "signed out" || why == "other pc" ? "This macro was signed out of Discord. Sign in again in Pro."
                     : "afkmacro.com said no (" + (why ?? status.ToString(CultureInfo.InvariantCulture)) + ").";
            }
            log("Phone remote: " + (allow ? "allowed" : "said no to") + " the phone signed in with your Discord (" + a.Name + ")");
            phoneSaid = allow ? "Allowed. The phone pairs in a few seconds." : "That phone won't be asked about again.";
            lock (signGate) { if (asking == a) asking = null; }
            Fire();
            AskNext();
            return null;
        }

        static string PcLabel()
        {
            string n = "";
            try { n = Environment.MachineName ?? ""; } catch (Exception) { }
            n = Regex.Replace(n, @"[\u0000-\u001f]", "").Trim();
            if (n.Length > 40) n = n.Substring(0, 40);
            return n.Length > 0 ? n : "Your PC";
        }

        static byte[] PubBytes(string n)
        {
            if (n == null || !Regex.IsMatch(n, "^[A-Za-z0-9_-]{342,343}$")) return null;
            string b = n.Replace('-', '+').Replace('_', '/');
            while (b.Length % 4 != 0) b += "=";
            byte[] m;
            try { m = Convert.FromBase64String(b); } catch (FormatException) { return null; }
            return m.Length == 256 && m[0] >= 0x80 ? m : null;
        }

        internal static string SealFor(string pub, string code, string label)
        {
            byte[] mod = PubBytes(pub);
            if (mod == null) return null;
            string c = Regex.Replace((code ?? "").ToUpperInvariant(), @"[\s-]", "");
            label = label ?? "";
            byte[] data;

            while (true)
            {
                data = Encoding.UTF8.GetBytes("{\"c\":" + StatsCard.Q(c) + ",\"l\":" + StatsCard.Q(label) + "}");
                if (data.Length <= 200 || label.Length == 0) break;
                label = label.Substring(0, label.Length - 1);
            }
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.ImportParameters(new RSAParameters { Modulus = mod, Exponent = new byte[] { 1, 0, 1 } });
                return Convert.ToBase64String(rsa.Encrypt(data, true));
            }
        }

        internal static string Word(string pub)
        {
            const string letters = "ABCDEFGHJKMNPQRSTUVWXYZ", digits = "23456789";
            byte[] h;
            using (var sha = SHA256.Create()) h = sha.ComputeHash(Encoding.UTF8.GetBytes("afk-phone-word|" + (pub ?? "")));
            var w = new StringBuilder();
            for (int i = 0; i < 4; i++) w.Append(letters[h[i] % letters.Length]);
            for (int i = 4; i < 6; i++) w.Append(digits[h[i] % digits.Length]);
            return w.ToString();
        }

#if !LINUX

        void ShowAsk(NewPhone a)
        {
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(new Action(() => { try { AllowBox.Open(this, a); } catch (Exception e) { log("Phone remote: the allow box didn't open (" + Short(e) + ")"); } }));
        }

        sealed class AllowBox : Window
        {
            readonly PhoneRemote remote;
            readonly NewPhone phone;
            readonly TextBlock said;
            readonly Button yes, no;
            bool answered;

            internal static void Open(PhoneRemote remote, NewPhone phone)
            {
                var w = new AllowBox(remote, phone);
                var owner = Application.Current != null ? Application.Current.MainWindow : null;
                if (owner != null && owner != w && owner.IsVisible) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
                w.Show();
            }

            static object Res(string k) { return Application.Current != null ? Application.Current.TryFindResource(k) : null; }

            static Button Btn(string text, string style)
            {
                var b = new Button { Content = new TextBlock { Text = text, FontSize = 15 }, Padding = new Thickness(16, 7, 16, 7), MinWidth = 110 };
                var st = Res(style) as Style;
                if (st != null) b.Style = st;
                return b;
            }

            AllowBox(PhoneRemote remote, NewPhone phone)
            {
                this.remote = remote; this.phone = phone;
                Title = "Phone remote";
                Width = 460; SizeToContent = SizeToContent.Height;
                ResizeMode = ResizeMode.NoResize;
                ShowActivated = false;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Background = Res("Bg") as Brush ?? Brushes.Black;
                var stack = new StackPanel { Margin = new Thickness(28, 22, 28, 22) };
                stack.Children.Add(new TextBlock { Text = "Allow this phone?", FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Res("GoldHi") as Brush ?? Brushes.Gold });
                stack.Children.Add(new TextBlock
                {
                    Text = "A phone signed in with your Discord (" + phone.Name + ") wants to start, stop and watch this macro.",
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12), FontSize = 14, Foreground = Res("Text") as Brush ?? Brushes.White,
                });
                stack.Children.Add(new TextBlock { Text = "Check that your phone shows this word", FontSize = 14, Foreground = Res("Text2") as Brush ?? Brushes.White });
                stack.Children.Add(new TextBlock
                {
                    Text = phone.Word, FontSize = 34, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 6),
                    Foreground = Res("GoldHi") as Brush ?? Brushes.Gold, FontFamily = Res("Deco") as FontFamily ?? new FontFamily("Segoe UI"),
                });
                stack.Children.Add(new TextBlock
                {
                    Text = "Only allow your own phone. Not yours, or another word? Press No.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Res("Text2") as Brush ?? Brushes.White,
                });
                said = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontSize = 14, Foreground = Res("GoldHi") as Brush ?? Brushes.Gold };
                stack.Children.Add(said);
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
                no = Btn("No", "GhostBtn");
                yes = Btn("Allow", "PrimaryBtn");
                yes.Margin = new Thickness(8, 0, 0, 0);
                no.Click += (a, e) => Go(false);
                yes.Click += (a, e) => Go(true);
                row.Children.Add(no); row.Children.Add(yes);
                stack.Children.Add(row);
                Content = stack;
                Closed += (a, e) => { if (!answered) remote.LaterPhone(phone.Id); };
            }

            void Go(bool allow)
            {
                yes.IsEnabled = no.IsEnabled = false;
                said.Text = allow ? "Allowing..." : "One moment...";
                new Thread(() =>
                {
                    string why = allow ? remote.AllowPhone(phone.Id) : remote.DenyPhone(phone.Id);
                    try
                    {
                        Dispatcher.Invoke(() =>
                        {
                            if (why == null) { answered = true; Close(); return; }
                            said.Text = why;
                            yes.IsEnabled = no.IsEnabled = true;
                        });
                    }
                    catch (Exception) { }
                }) { IsBackground = true, Name = "phone allow" }.Start();
            }
        }
#else

        void ShowAsk(NewPhone a) { }
#endif
    }
}
