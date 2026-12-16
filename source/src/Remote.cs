using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    sealed class RemoteControl
    {
        const int Timeout = 20000;

        readonly Settings s;
        readonly Action<string> log;
        readonly Action save;

        public Action<string, string, Action<bool, string>> Handler;

        public Func<List<string>> PresetNames;

        public Picture Shot;
        public delegate byte[] Picture(out string why);

        public volatile string ReportZip;

        public RemoteControl(Settings settings, Action<string> log, Action save, StatsCard stats)
        {
            s = settings;
            this.log = log;
            this.save = save;
        }

        public void Begin()
        {
            string saved = (s.RemoteMessage ?? "").Trim();
            if (saved.Length == 0) return;
            new Thread(() => { try { Forget(saved); } catch (Exception) { } }) { IsBackground = true, Name = "remote gone" }.Start();
        }

        public void Wake() { }

        public void End() { }

        void Forget(string saved)
        {
            string own = (s.StatsLink ?? "").Trim(), link = own.Length > 0 ? own : License.SignedStatsLink;
            int slash = saved.IndexOf('/');
            string wid = StatsCard.WebhookOf(link);
            if (slash > 0 && wid.Length > 0 && saved.Substring(0, slash) == wid && StatsCard.IsLink(link))
            {
                string mid = saved.Substring(slash + 1), answer, after;
                if (Regex.IsMatch(mid, @"^\d{5,30}$"))
                {
                    int code = StatsCard.Call("DELETE", StatsCard.Base(link) + "/messages/" + mid, null, Timeout, out answer, out after);
                    if (code == 204 || code == 200 || code == 404) log("Our Discord: the old remote control message deleted");
                    else return;
                }
            }
            s.RemoteMessage = "";
            save();
        }
    }
}
