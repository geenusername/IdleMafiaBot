using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
#if !LINUX
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
#endif

[assembly: AssemblyTitle("Idle Mafia Bot")]
[assembly: AssemblyProduct("Idle Mafia Bot")]
[assembly: AssemblyVersion(IdleMafiaBot.Program.Version)]
[assembly: AssemblyFileVersion(IdleMafiaBot.Program.Version)]

namespace IdleMafiaBot
{
    static class Program
    {

        public const string Version = "2.0.9";

        public static bool Whale;

#if REROLLER
        public const bool Reroller = true;
#else
        public const bool Reroller = false;
#endif
        public static string Name { get { return Whale ? "Whale Hunter" : Reroller ? "Reroller" : "Idle Mafia Bot"; } }

#if LINUX
        static void Main(string[] args) { LinuxMain.Run(args); }
#else
        [STAThread]
        static void Main(string[] args)
        {

            Whale = Array.IndexOf(args, "--whale") >= 0;
            bool first;
            using (var one = new Mutex(true, "IdleMafiaBot.SingleInstance", out first))
            {

                if (!first && Array.IndexOf(args, "--restarted") >= 0)
                    try { first = one.WaitOne(30000); } catch (AbandonedMutexException) { first = true; }
                if (!first)
                {
                    MessageBox.Show("Idle Mafia Bot is already running.", "Idle Mafia Bot");
                    return;
                }

                try { File.Delete(Updater.OldCopy(Assembly.GetEntryAssembly().Location)); } catch (Exception) { }

                if (Install.Offer(args, AppDomain.CurrentDomain.BaseDirectory) && Install.AskAndRun(Assembly.GetEntryAssembly().Location)) return;

                string dpi = SetDpiAware();

                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

                System.Text.RegularExpressions.Regex.CacheSize = 512;

                RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

                System.Windows.Media.Animation.Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(System.Windows.Media.Animation.Timeline),
                    new FrameworkPropertyMetadata { DefaultValue = 30 });
                app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                dpiLine = dpi;
                var told = new System.Collections.Generic.HashSet<string>();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    e.Handled = true;

                    if (DrawingFailed(e.Exception) && ui != null && ui.RestartAfterDrawingFailed(e.Exception)) return;

                    if (UiWindow.FontTrouble(e.Exception) && UiWindow.PlainFonts())
                    {
                        if (bot != null) { bot.Log("The window's font couldn't be read (" + e.Exception.Message + ") - it uses Windows' fonts until the bot starts again"); bot.LogDetails(e.Exception.ToString()); }
                        return;
                    }

                    if (!told.Add(e.Exception.GetType().Name + ": " + e.Exception.Message)) return;
                    if (bot != null) { bot.Log("Problem in the window: " + e.Exception.Message); bot.LogDetails(e.Exception.ToString()); bot.NoteMemory(e.Exception); }

                    if (ui != null && ui.Closing) return;

                    if (CompositionTrouble(e.Exception)) return;

                    if (!(e.Exception is OutOfMemoryException)) CrashReports.Record(e.Exception, "window", false);
                    MessageBox.Show(DrawingFailed(e.Exception) ? DrawingText : e.Exception.Message, "Idle Mafia Bot");
                };

                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                {
                    if (bot == null) return;
                    var ex = e.ExceptionObject as Exception;
                    bot.LogDetails(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  Idle Mafia Bot stopped because of an error"
                                   + (Thread.CurrentThread.Name != null ? " (" + Thread.CurrentThread.Name + " thread)" : "") + ": " + (ex != null ? ex.Message : "" + e.ExceptionObject));
                    if (ex != null) bot.LogDetails(ex.ToString());

                    if (ex != null && !(ex is OutOfMemoryException)) CrashReports.Record(ex, "process", e.IsTerminating);
                };
                try
                {
                    app.Resources = (ResourceDictionary)UiWindow.LoadXaml("Theme.xaml");

                    if (Program.Whale)
                    {
                        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                        if (!License.Gate(License.Whale, DataDir)) return;
                        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    }
                    Open(args);
                    app.Run(ui.Window);
                }
                catch (Exception e)
                {

                    if (ui != null && ui.Closing)
                    {
                        if (bot != null)
                        {
                            bot.Log(DrawingFailed(e) ? "The window's drawing had failed (a problem in Windows' graphics) - closed anyway, nothing lost"
                                                     : "A problem as the window closed (" + e.Message + ") - nothing lost");
                            bot.LogDetails(e.ToString());
                        }
                        return;
                    }
                    if (DrawingFailed(e) && ui != null && ui.RestartAfterDrawingFailed(e)) return;
                    string what = shown ? "Idle Mafia Bot stopped because of an error" : "Idle Mafia Bot couldn't start";
                    if (bot != null) { bot.Log(what + ": " + e.Message); bot.LogDetails(e.ToString()); bot.NoteMemory(e); }
                    if (!(e is OutOfMemoryException)) CrashReports.Record(e, "process", true);
                    MessageBox.Show(what + ":\n\n" + e, "Idle Mafia Bot");
                }
            }
        }

        static Application app;
        static Bot bot;
        static UiWindow ui;
        static bool shown;
        static string dpiLine;

        internal static string DataDir
        {
            get { return Whale ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, License.Whale.Folder) : AppDomain.CurrentDomain.BaseDirectory; }
        }

        static void Open(string[] args)
        {
            string dir = DataDir;
            if (Whale) Directory.CreateDirectory(dir);
            var settings = Settings.Load(Path.Combine(dir, "IdleMafiaBot.ini"));
            var b = new Bot(settings, dir);
            if (dpiLine != null) b.Log(dpiLine);

            CrashReports.Init(Path.Combine(dir, "problems"), () => b.S, b.Log);
            var u = new UiWindow(settings, b, dir, args);

            if (settings.Unreadable != null)
                b.Log("Couldn't read your settings file (" + settings.Unreadable + "). Nothing is saved over it this time. Close the bot and start it again.");
            u.Window.ContentRendered += (s, e) => shown = true;
            bot = b; ui = u;
        }

        internal static bool SwitchTo(bool whale, UiWindow from, string[] args)
        {
            var oldBot = bot; var oldUi = ui;
            var w = from.Window;
            bool was = Whale;
            string what = whale ? "Whale Hunter" : "the free macro";
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                Whale = whale;
                app.Resources = (ResourceDictionary)UiWindow.LoadXaml("Theme.xaml");
                Open(args);
            }
            catch (Exception e)
            {
                Whale = was;
                try { app.Resources = (ResourceDictionary)UiWindow.LoadXaml("Theme.xaml"); } catch (Exception) { }
                bot = oldBot; ui = oldUi;
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                oldBot.Log("Couldn't open " + what + ": " + e.Message);
                oldBot.LogDetails(e.ToString());
                MessageBox.Show("Couldn't open " + what + ". " + e.Message, Name);
                return false;
            }
            var n = ui.Window;
            var place = w.WindowState == WindowState.Normal ? new Rect(w.Left, w.Top, w.Width, w.Height) : w.RestoreBounds;
            var state = w.WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;

            var oldHwnd = new WindowInteropHelper(w).Handle;
            Native.NoTransitions(oldHwnd);
            try { Native.UnregisterHotKey(oldHwnd, 1); } catch (Exception) { }
            w.Topmost = true;
            n.WindowStartupLocation = WindowStartupLocation.Manual;
            n.Left = place.Left; n.Top = place.Top; n.Width = place.Width; n.Height = place.Height;
            n.WindowState = state;
            n.ShowActivated = false;
            Native.NoTransitions(new WindowInteropHelper(n).EnsureHandle());
            app.MainWindow = n;
            bool swapped = false, drawn = false;
            System.Windows.Threading.DispatcherTimer late = null, settle = null;
            Action swap = () =>
            {
                if (swapped) return;
                swapped = true;
                if (late != null) late.Stop();
                if (settle != null) settle.Stop();
                n.Activate();
                w.Topmost = false;
                w.Close();
                oldBot.Retire();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            };

            settle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            settle.Tick += (a, b) => swap();
            n.ContentRendered += (a, b) => { if (!drawn) { drawn = true; settle.Start(); } };

            late = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            late.Tick += (a, b) => swap();
            late.Start();
            n.Show();
            return true;
        }

        internal static bool DrawingFailed(Exception e)
        {
            for (; e != null; e = e.InnerException)
                if (e.HResult == unchecked((int)0x88980406) || (e.Message ?? "").Contains("UCEERR_")) return true;
            return false;
        }

        internal const string DrawingText = "The bot's window stopped drawing (a problem in Windows' graphics, for example after sleep or a driver update). "
                                          + "The bot keeps playing. Close it and start it again to see the window.";

        internal static bool CompositionTrouble(Exception e)
        {
            for (; e != null; e = e.InnerException)
                if ((e.HResult & unchecked((int)0xFFFFF000)) == unchecked((int)0x80263000) || (e.Message ?? "").IndexOf("desktop composition", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static string SetDpiAware()
        {
            try { if (Native.SetProcessDpiAwarenessContext(new IntPtr(-4))) return null; }
            catch (EntryPointNotFoundException)
            {
                try { if (Native.SetProcessDpiAwareness(2) == 0) return null; }
                catch (Exception) { }
            }
            catch (Exception) { }
            try { if (Native.IsProcessDPIAware() || Native.SetProcessDPIAware()) return null; }
            catch (Exception) { }
            return "Windows' display scaling couldn't be turned off for the bot - if its clicks land in the wrong place, set the screen's scale to 100% "
                 + "or remove the high DPI setting in IdleMafiaBot.exe's Properties > Compatibility";
        }

        internal static bool InTempFolder(string dir)
        {
            try
            {
                string temp = Native.LongPath(Path.GetTempPath()).TrimEnd('\\') + "\\", here = Native.LongPath(dir).TrimEnd('\\') + "\\";
                return here.StartsWith(temp, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }
#endif
    }
}
