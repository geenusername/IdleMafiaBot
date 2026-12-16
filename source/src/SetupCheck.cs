using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
#if !LINUX
using Microsoft.Win32;
#endif

namespace IdleMafiaBot
{

    sealed class SetupLine
    {
        public string Id, Title, Text;
        public SetupMark Mark;
        public SetupLine(string id, SetupMark mark, string title, string text) { Id = id; Mark = mark; Title = title; Text = text; }
    }

    enum SetupMark { Good, Warn, Unknown }

    static class SetupCheck
    {

        const int SmallW = 1100, SmallH = 700;

        public static List<SetupLine> Run(string dir, IntPtr pinned)
        {
            var list = new List<SetupLine>();
#if !LINUX
            list.Add(Program.InTempFolder(dir)
                ? new SetupLine("unzip", SetupMark.Warn, "Unzipped", "The macro runs from inside its zip, so its settings and log get lost. Close it, right-click the zip, pick Extract All and start the macro from that folder.")
                : new SetupLine("unzip", SetupMark.Good, "Unzipped", "The macro runs from its own folder."));
#endif
            string ocr;
            try { ocr = Ocr.Check(); } catch (Exception) { ocr = "?"; }
            if (ocr != null)
                list.Add(new SetupLine("text", SetupMark.Warn, "Text Reading",
#if LINUX
                    "The macro's reader doesn't answer. Start the macro again with bot.sh, and if it stays, post a report in the Discord."));
#else
                    "Windows can't read English text on this PC. Add English (United States) in Windows Settings, Time and language, Language and region, then restart the macro."));
#endif
            else if (Ocr.Warning != null)
                list.Add(new SetupLine("text", SetupMark.Warn, "Text Reading", "Windows reads text in another language than English, so some words can be missed. Add English (United States) in Windows Settings, Time and language, Language and region."));
            else
                list.Add(new SetupLine("text", SetupMark.Good, "Text Reading", "Text is read in " + (Ocr.Language ?? "English") + "."));

            var w = new RobloxWindow { Pinned = pinned };
            bool found;
            try { found = w.Find(); } catch (Exception) { found = false; }
            const string first = "Open Roblox first, then press Check again.";
            if (!found)
            {
                list.Add(new SetupLine("roblox", SetupMark.Warn, "Roblox", "Roblox isn't open. Open Idle Mafia Game in Roblox, then press Check again."));
                AddGameLines(list, null, first, null);
                return list;
            }
            if (w.Minimized)
            {
                list.Add(new SetupLine("roblox", SetupMark.Warn, "Roblox", "Roblox is minimized. Open its window, then press Check again."));
                AddGameLines(list, null, "Open Roblox's window first, then press Check again.", w);
                return list;
            }
#if LINUX
            string other = null;
            try { other = RobloxWindow.OtherWindow(); } catch (Exception) { }
            if (other != null)
                list.Add(new SetupLine("roblox-check", SetupMark.Warn, "Roblox Check", "Roblox opened its own \"" + other + "\" window. Join the game once with this account on a phone or another PC, then restart Roblox here."));
#endif
            View v = null;
            try { using (var f = w.Capture()) v = View.Read(f); }
            catch (Exception) { v = null; }
            AddGameLines(list, v, null, w);
            return list;
        }

        static void AddGameLines(List<SetupLine> list, View v, string why, RobloxWindow w)
        {
            if (why != null)
            {
                list.Add(new SetupLine("game", SetupMark.Unknown, "In The Game", why));
                list.Add(new SetupLine("size", SetupMark.Unknown, "Window Size", why));
#if !LINUX
                list.Add(new SetupLine("scale", SetupMark.Unknown, "Screen Scale", why));
                list.Add(new SetupLine("hdr", SetupMark.Unknown, "HDR", why));
                AddSmartAppControl(list);
#endif
                return;
            }
            list.Add(new SetupLine("roblox", SetupMark.Good, "Roblox", "Roblox is open."));
            if (v == null)
                list.Add(new SetupLine("game", SetupMark.Warn, "In The Game", "Roblox's window couldn't be read just now. Make sure Idle Mafia Game shows, then press Check again."));
            else if (v.Language != null)
                list.Add(new SetupLine("game", SetupMark.Warn, "Game Language", "The game shows in " + v.Language + ", and the macro only reads English. Set Roblox to English (roblox.com, Settings, Account Info, Language), then rejoin the game."));
            else if (v.Problem != null)
                list.Add(new SetupLine("game", SetupMark.Warn, "In The Game", "Roblox is open, but the game's top bar and menu don't show. Join Idle Mafia Game, close Roblox's menu and any window over the game, then press Check again."));
            else
                list.Add(new SetupLine("game", SetupMark.Good, "In The Game", "The game's top bar and menu read fine, in English."));

            int ww = w.Width, wh = w.Height;
            list.Add(ww < SmallW || wh < SmallH
                ? new SetupLine("size", SetupMark.Warn, "Window Size", "Roblox's window is " + ww + "x" + wh + ". Below " + SmallW + "x" + SmallH + " some screens read worse. Make it bigger or maximize it.")
                : new SetupLine("size", SetupMark.Good, "Window Size", "Roblox's window is " + ww + "x" + wh + ", big enough."));
#if !LINUX
            int scale = ProblemReport.MonitorScale(w.Handle);
            list.Add(scale < 0 ? new SetupLine("scale", SetupMark.Unknown, "Screen Scale", "Windows didn't say the scale of Roblox's screen. The macro works at any scale.")
                   : scale > 200 ? new SetupLine("scale", SetupMark.Warn, "Screen Scale", "Roblox's screen is at " + scale + "%. Big screens at a big scale need a lot of memory. If the macro runs out of it, make Roblox's window smaller.")
                   : new SetupLine("scale", SetupMark.Good, "Screen Scale", "Roblox's screen is at " + scale + "%. The macro works at any scale."));

            bool? hdr = null;
            bool sure = false;
            try { hdr = Hdr.On(ProblemReport.MonitorDevice(w.Handle), out sure); } catch (Exception) { }
            list.Add(hdr == true && sure ? new SetupLine("hdr", SetupMark.Warn, "HDR", "HDR is on for Roblox's screen. It changes the game's colours, so some buttons can be missed. Turn HDR off in Windows Settings, System, Display.")
                   : hdr == true ? new SetupLine("hdr", SetupMark.Warn, "HDR", "HDR might be on for Roblox's screen. If buttons are missed, turn HDR off in Windows Settings, System, Display.")
                   : hdr == false ? new SetupLine("hdr", SetupMark.Good, "HDR", "HDR is off for Roblox's screen.")
                   : new SetupLine("hdr", SetupMark.Unknown, "HDR", "Windows didn't say whether HDR is on. If buttons are missed, check that HDR is off in Windows Settings, System, Display."));

            AddSmartAppControl(list);
#endif
        }

#if !LINUX

        static void AddSmartAppControl(List<SetupLine> list)
        {
            int state = -1;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy"))
                {
                    var o = k == null ? null : k.GetValue("VerifiedAndReputablePolicyState");
                    if (o is int) state = (int)o;
                }
            }
            catch (Exception) { }
            if (state == 1)
                list.Add(new SetupLine("sac", SetupMark.Warn, "Smart App Control", "Smart App Control is on. It can stop a new version of the macro from starting. If an update says Windows blocked it, download it again from afkmacro.com."));
            else if (state == 2)
                list.Add(new SetupLine("sac", SetupMark.Warn, "Smart App Control", "Smart App Control is trying things out and may turn on. Then it can stop a new version of the macro from starting."));
            else if (state == 0)
                list.Add(new SetupLine("sac", SetupMark.Good, "Smart App Control", "Smart App Control is off."));
        }
#endif

        public static IEnumerable<string> LogLines(List<SetupLine> list)
        {
            foreach (var l in list) yield return "Setup check - " + (l.Mark == SetupMark.Good ? "ok" : l.Mark == SetupMark.Warn ? "warning" : "not checked") + " - " + l.Title + " - " + l.Text;
        }

        public static int Warnings(List<SetupLine> list) { int n = 0; foreach (var l in list) if (l.Mark == SetupMark.Warn) n++; return n; }
    }

#if !LINUX

    static class Hdr
    {
        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }

        [StructLayout(LayoutKind.Sequential)]
        struct PathSource { public LUID Adapter; public uint Id; public uint ModeIdx; public uint Status; }

        [StructLayout(LayoutKind.Sequential)]
        struct PathTarget
        {
            public LUID Adapter; public uint Id; public uint ModeIdx; public uint Tech; public uint Rotation; public uint Scaling;
            public uint RefreshN, RefreshD; public uint ScanLine; public int Available; public uint Status;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }

        [StructLayout(LayoutKind.Sequential, Size = 64)]
        struct ModeInfo { public uint Type; public uint Id; public LUID Adapter; }

        [StructLayout(LayoutKind.Sequential)]
        struct Header { public uint Type; public uint Size; public LUID Adapter; public uint Id; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SourceName { public Header Head; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Gdi; }

        [StructLayout(LayoutKind.Sequential)]
        struct ColorInfo { public Header Head; public uint Value; public uint Encoding; public uint Bits; }

        [StructLayout(LayoutKind.Sequential)]
        struct ColorInfo2 { public Header Head; public uint Value; public uint Encoding; public uint Bits; public uint Mode; }

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PathInfo[] pathArray, ref uint modes, [Out] ModeInfo[] modeArray, IntPtr topology);
        [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int GetName(ref SourceName info);
        [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int GetColor(ref ColorInfo info);
        [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] static extern int GetColor2(ref ColorInfo2 info);

        const uint OnlyActive = 2;
        const uint GetSourceName = 1, GetAdvancedColor = 9, GetAdvancedColor2 = 15;

        public static bool? On(string device, out bool sure)
        {
            sure = false;
            uint np, nm;
            if (GetDisplayConfigBufferSizes(OnlyActive, out np, out nm) != 0 || np == 0) return null;
            var paths = new PathInfo[np];
            var modes = new ModeInfo[nm];
            if (QueryDisplayConfig(OnlyActive, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return null;
            bool? any = null;
            for (int i = 0; i < np; i++)
            {
                var p = paths[i];
                bool s;
                bool? on = PathHdr(p, out s);
                if (on == null) continue;
                var name = new SourceName { Head = new Header { Type = GetSourceName, Size = (uint)Marshal.SizeOf(typeof(SourceName)), Adapter = p.Source.Adapter, Id = p.Source.Id } };
                bool named = GetName(ref name) == 0;
                if (named && device != null && string.Equals(name.Gdi, device, StringComparison.OrdinalIgnoreCase)) { sure = s; return on; }
                any = (any ?? false) || on.Value;
            }
            return any;
        }

        static bool? PathHdr(PathInfo p, out bool sure)
        {
            sure = false;
            var two = new ColorInfo2 { Head = new Header { Type = GetAdvancedColor2, Size = (uint)Marshal.SizeOf(typeof(ColorInfo2)), Adapter = p.Target.Adapter, Id = p.Target.Id } };
            try
            {
                if (GetColor2(ref two) == 0) { sure = true; return two.Mode == 2; }
            }
            catch (Exception) { }
            var one = new ColorInfo { Head = new Header { Type = GetAdvancedColor, Size = (uint)Marshal.SizeOf(typeof(ColorInfo)), Adapter = p.Target.Adapter, Id = p.Target.Id } };
            if (GetColor(ref one) != 0) return null;
            return (one.Value & 2) != 0;
        }
    }
#endif
}
