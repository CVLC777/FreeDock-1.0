using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace FreeDock
{
    static class Log
    {
        public static void W(string msg)
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                File.AppendAllText(Path.Combine(Store.Dir, "error.log"),
                    DateTime.Now.ToString("HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        public static void E(Exception ex)
        {
            W(ex.GetType().Name + ": " + ex.Message + " @ " + ex.StackTrace);
        }
    }

    static class Program
    {
        static DockWindow W;
        static bool _shot;
        static bool _openAll;
        static string _shotPath;
        static string _liveShotPath;
        static string _menuShotPath;

        // ---------- v1.6 多开 ----------
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        public static List<Rect> OtherRects(IntPtr self, double sx, double sy)
        {
            List<Rect> list = new List<Rect>();
            if (sx <= 0) sx = 1;
            if (sy <= 0) sy = 1;
            try
            {
                foreach (Process p in Process.GetProcessesByName("自由收纳"))
                {
                    IntPtr h = p.MainWindowHandle;
                    if (h == IntPtr.Zero || h == self) continue;
                    RECT r;
                    if (!GetWindowRect(h, out r)) continue;
                    list.Add(new Rect(r.Left * sx, r.Top * sy, (r.Right - r.Left) * sx, (r.Bottom - r.Top) * sy));
                }
            }
            catch (Exception ex) { Log.E(ex); }
            return list;
        }

        public static int RunningCount()
        {
            int n = 0;
            try
            {
                int me = Process.GetCurrentProcess().Id;
                foreach (Process p in Process.GetProcessesByName("自由收纳"))
                {
                    if (p.Id == me) { n++; continue; }
                    if (p.MainWindowHandle != IntPtr.Zero) n++;
                }
            }
            catch { }
            return n;
        }

        static bool SlotBusy(int n)
        {
            try
            {
                using (System.Threading.Mutex m = System.Threading.Mutex.OpenExisting("FreeDock_AcrylicBar_v6_" + n)) { return true; }
            }
            catch { return false; }
        }

        // 新实例：只继承区域结构（常用 / 工具 / 娱乐…），图标不重复带过去，背景各自选
        static void SeedConfig(int n)
        {
            try
            {
                string dst = Store.CfgFor(n);
                if (File.Exists(dst)) return;
                string src = Store.CfgFor(1);
                if (!File.Exists(src)) return;
                StringBuilder sb = new StringBuilder();
                foreach (string ln in File.ReadAllLines(src, Encoding.UTF8))
                {
                    if (ln.StartsWith("ITEM")) continue;
                    if (ln.StartsWith("BAR"))
                    {
                        string[] p = ln.Split('\t');
                        if (p.Length >= 3) p[2] = "我的收纳 " + n;
                        sb.AppendLine(string.Join("\t", p));
                        continue;
                    }
                    sb.AppendLine(ln);
                }
                File.WriteAllText(dst, sb.ToString(), new UTF8Encoding(false));
                Directory.CreateDirectory(Path.Combine(Store.Dir, "Storage_" + n));
            }
            catch (Exception ex) { Log.E(ex); }
        }

        public static void SpawnExtra()
        {
            int slot = 0;
            for (int n = 2; n <= 7; n++) { if (!SlotBusy(n)) { slot = n; break; } }
            if (slot == 0) return;
            try
            {
                SeedConfig(slot);
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                ProcessStartInfo psi = new ProcessStartInfo(exe, "--inst " + slot);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
                SyncAutoStart(slot);   // v1.7：开了自启动，新开的这个也跟着自启动
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // ---------- v1.7：多开同步自启动 ----------
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "自由收纳";

        public static bool AutoStartOn()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                    return k != null && k.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        static void SyncAutoStart(int slot)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (k == null || k.GetValue(RunName) == null) return;
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    k.SetValue(RunName + "_" + slot, "\"" + exe + "\" --inst " + slot, RegistryValueKind.String);
                }
            }
            catch (Exception ex) { Log.W("autostart sync: " + ex.Message); }
        }

        // 主程序的自启动被关掉时，多开留下的启动项一并清掉
        public static void ReconcileAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (k == null) return;
                    if (k.GetValue(RunName) != null) return;
                    foreach (string n in k.GetValueNames())
                        if (n.StartsWith(RunName + "_")) k.DeleteValue(n, false);
                }
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            bool menutest = false;
            bool bench = false;
            bool resizetest = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--shot" && i + 1 < args.Length) { _shot = true; _shotPath = args[i + 1]; }
                else if (args[i] == "--open") _openAll = true;
                else if (args[i] == "--menutest") menutest = true;
                else if (args[i] == "--bench") bench = true;
                else if (args[i] == "--resizetest") resizetest = true;
                else if (args[i] == "--menushot" && i + 1 < args.Length) _menuShotPath = args[i + 1];
                else if (args[i] == "--liveshot" && i + 1 < args.Length) _liveShotPath = args[i + 1];
                else if (args[i] == "--inst" && i + 1 < args.Length)
                {
                    int ins; int.TryParse(args[i + 1], out ins);
                    if (ins < 1) ins = 1; if (ins > 7) ins = 7;
                    Store.Inst = ins;
                }
            }

            if (!_shot)
            {
                bool created = false;
                new System.Threading.Mutex(true, "FreeDock_AcrylicBar_v6" + (Store.Inst > 1 ? "_" + Store.Inst : ""), out created);
                if (!created) return;
            }
            try { ReconcileAutoStart(); } catch { }

            // 自测：多开 + 自启动同步
            if (args != null && Array.IndexOf(args, "--spawntest") >= 0)
            {
                StringBuilder sbr = new StringBuilder();
                try
                {
                    sbr.AppendLine("自启动是否打开=" + AutoStartOn());
                    SpawnExtra();
                    System.Threading.Thread.Sleep(3000);
                    sbr.AppendLine("当前实例数=" + RunningCount());
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                    {
                        if (k != null)
                            foreach (string nm in k.GetValueNames())
                                if (nm.StartsWith(RunName)) sbr.AppendLine(nm + " = " + k.GetValue(nm));
                    }
                }
                catch (Exception ex) { sbr.AppendLine("ERR " + ex.Message); }
                try { File.WriteAllText(Path.Combine(Store.Dir, "_spawntest.txt"), sbr.ToString(), Encoding.UTF8); } catch { }
                return;
            }

            // 多开的新实例第一次启动：把第 1 个实例的区域结构抄一份（不带图标）
            if (Store.Inst > 1 && !File.Exists(Store.Cfg))
            {
                try
                {
                    string src = Store.CfgFor(1);
                    if (File.Exists(src))
                    {
                        StringBuilder sbx = new StringBuilder();
                        foreach (string ln in File.ReadAllLines(src, Encoding.UTF8))
                        {
                            if (ln.StartsWith("ITEM")) continue;
                            if (ln.StartsWith("BAR"))
                            {
                                string[] pp = ln.Split('\t');
                                if (pp.Length >= 3) pp[2] = "我的收纳 " + Store.Inst;
                                sbx.AppendLine(string.Join("\t", pp));
                                continue;
                            }
                            sbx.AppendLine(ln);
                        }
                        Directory.CreateDirectory(Store.Dir);
                        File.WriteAllText(Store.Cfg, sbx.ToString(), new UTF8Encoding(false));
                    }
                }
                catch (Exception ex) { Log.E(ex); }
            }

            // 自测用：按名字启动某个收纳项（验证「图标能不能正常把程序拉起来」）
            if (args != null)
            {
                int oi = Array.IndexOf(args, "--openitem");
                if (oi >= 0 && oi + 1 < args.Length)
                {
                    try
                    {
                        BarData ob = Store.Load();
                        string want = args[oi + 1];
                        for (int i = 0; i < ob.ZC; i++)
                        {
                            if (ob.Z[i] == null) continue;
                            foreach (ItemData it in ob.Z[i].Items)
                            {
                                if (it.Name == want)
                                {
                                    bool ok = Open.Go(it.Path);
                                    File.WriteAllText(Path.Combine(Store.Dir, "_openitem.txt"),
                                        "name=" + want + "\npath=" + it.Path + "\nok=" + ok, new UTF8Encoding(false));
                                    break;
                                }
                            }
                        }
                    }
                    catch (Exception ex) { Log.E(ex); }
                    System.Threading.Thread.Sleep(1500);
                    Environment.Exit(0);
                }
            }

            if (args != null && Array.IndexOf(args, "--healtest") >= 0)
            {
                try
                {
                    BarData bb = Store.Load();
                    StringBuilder sb2 = new StringBuilder();
                    sb2.AppendLine("dir=" + Store.Dir);
                    for (int i = 0; i < bb.ZC; i++)
                    {
                        if (bb.Z[i] == null) continue;
                        foreach (ItemData it in bb.Z[i].Items)
                            sb2.AppendLine("zone" + i + " exists=" + (File.Exists(it.Path) || Directory.Exists(it.Path)) + " " + it.Name + " -> " + it.Path);
                    }
                    File.WriteAllText(Path.Combine(Store.Dir, "_heal.txt"), sb2.ToString(), Encoding.UTF8);
                }
                catch (Exception ex) { Log.E(ex); }
                Environment.Exit(0);
            }

            if (args != null && Array.IndexOf(args, "--zonetest") >= 0)
            {
                try
                {
                    StringBuilder sb3 = new StringBuilder();
                    BarData bb = Store.Load();
                    sb3.AppendLine("start ZC=" + bb.ZC);
                    int nz = bb.AddZone("测试区", 5);
                    sb3.AppendLine("after add ZC=" + bb.ZC + " idx=" + nz + " name=" + bb.Z[nz].Name + " color=" + bb.Z[nz].Color);
                    Store.Save(bb);
                    BarData b2 = Store.Load();
                    sb3.AppendLine("reload ZC=" + b2.ZC + " last=" + (b2.Z[b2.ZC - 1] == null ? "null" : b2.Z[b2.ZC - 1].Name));
                    StringBuilder raw = new StringBuilder();
                    foreach (string ln in File.ReadAllLines(Store.Cfg, Encoding.UTF8)) if (ln.StartsWith("ZONE")) raw.AppendLine(ln);
                    sb3.AppendLine("---- ZONE lines ----");
                    sb3.Append(raw.ToString());
                    // 真实重建一次视图，确认新增区域后界面不会炸
                    try
                    {
                        DockWindow dw2 = new DockWindow();
                        dw2.RebuildView();
                        sb3.AppendLine("rebuild view OK, ZC=" + dw2.D.ZC);
                    }
                    catch (Exception ex2) { sb3.AppendLine("rebuild view FAIL: " + ex2.GetType().Name + " " + ex2.Message); }
                    File.WriteAllText(Path.Combine(Store.Dir, "_zone.txt"), sb3.ToString(), Encoding.UTF8);
                }
                catch (Exception ex) { Log.E(ex); }
                Environment.Exit(0);
            }

            if (args != null && Array.IndexOf(args, "--dragtest") >= 0)
            {
                try
                {
                    BarData bb = Store.Load();
                    string src = Path.Combine(Store.ZoneDir(bb.Id, 0, bb.Z[0].Name), "拖拽测试.txt");
                    Directory.CreateDirectory(Path.GetDirectoryName(src));
                    File.WriteAllText(src, "x", Encoding.UTF8);
                    ItemData it = new ItemData();
                    it.Name = "拖拽测试";
                    it.Path = src;
                    bb.Z[0].Items.Add(it);
                    Store.Save(bb);
                    DockWindow dw = new DockWindow();
                    dw.MoveItemToZone(bb, bb.Z[0], bb.Z[1], it);
                    StringBuilder sb4 = new StringBuilder();
                    sb4.AppendLine("after move: zone0=" + bb.Z[0].Items.Count + " zone1=" + bb.Z[1].Items.Count);
                    sb4.AppendLine("item path=" + it.Path);
                    sb4.AppendLine("file exists in zone1 dir=" + File.Exists(it.Path));
                    sb4.AppendLine("moved out of zone0 dir=" + !File.Exists(src));
                    File.WriteAllText(Path.Combine(Store.Dir, "_drag.txt"), sb4.ToString(), Encoding.UTF8);
                }
                catch (Exception ex) { Log.E(ex); }
                Environment.Exit(0);
            }

            if (_shot || menutest || bench || resizetest || _menuShotPath != null || _liveShotPath != null) Store.ReadOnly = true;
            Store.ApplyRenderMode();
            System.Windows.Application app = new System.Windows.Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            W = new DockWindow();
            if (args != null && Array.IndexOf(args, "--box") >= 0) { W.D.Shape = 1; W.ForceBox(); }
            int sti = args == null ? -1 : Array.IndexOf(args, "--snaptest");
            if (sti >= 0 && sti + 1 < args.Length)
            {
                string outp = args[sti + 1];
                W.ContentRendered += delegate
                {
                    DispatcherTimer st = new DispatcherTimer();
                    st.Interval = TimeSpan.FromMilliseconds(1000);
                    st.Tick += delegate
                    {
                        st.Stop();
                        StringBuilder sb = new StringBuilder();
                        try
                        {
                            sb.AppendLine("自己=" + (int)W.Left + "," + (int)W.Top + " 宽=" + (int)W.ActualWidth);
                            DpiScale ds = VisualTreeHelper.GetDpi(W); List<Rect> rs = Program.OtherRects(new WindowInteropHelper(W).Handle, 1.0 / ds.DpiScaleX, 1.0 / ds.DpiScaleY);
                            sb.AppendLine("其它实例窗口=" + rs.Count);
                            if (rs.Count > 0)
                            {
                                W.Left = rs[0].Left - W.ActualWidth - 12;
                                W.Top = rs[0].Top + 14;
                                sb.AppendLine("故意摆在=" + (int)W.Left + "," + (int)W.Top + "（邻居左边=" + (int)rs[0].Left + " 顶=" + (int)rs[0].Top + "）");
                                W.SnapToOthers();
                                sb.AppendLine("吸附后=" + (int)W.Left + "," + (int)W.Top);
                                sb.AppendLine("贴边=" + (Math.Abs((W.Left + W.ActualWidth) - rs[0].Left) < 1.5) + " 顶对齐=" + (Math.Abs(W.Top - rs[0].Top) < 1.5));
                            }
                        }
                        catch (Exception ex) { sb.AppendLine("ERR " + ex.Message); }
                        try { File.WriteAllText(outp, sb.ToString(), Encoding.UTF8); } catch { }
                        Environment.Exit(0);
                    };
                    st.Start();
                };
            }
            int fti = args == null ? -1 : Array.IndexOf(args, "--fittest");
            if (fti >= 0 && fti + 3 < args.Length)
            {
                W.ContentRendered += delegate
                {
                    DispatcherTimer ft = new DispatcherTimer();
                    ft.Interval = TimeSpan.FromMilliseconds(1200);
                    ft.Tick += delegate
                    {
                        ft.Stop();
                        StringBuilder sb = new StringBuilder();
                        try
                        {
                            double aw = 0, ah = 0;
                            double.TryParse(args[fti + 1], out aw);
                            double.TryParse(args[fti + 2], out ah);
                            sb.AppendLine("素材=" + aw + "x" + ah + " 比例=" + Math.Round(aw / ah, 3));
                            try { W.ExpandAll(); W.UpdateLayout(); } catch { }
                            sb.AppendLine("展开后=" + (int)W.ActualWidth + "x" + (int)W.ActualHeight + " 调整前 Length=" + (int)W.D.Length);
                            W.FitToAspect(aw, ah);
                            W.UpdateLayout();
                            sb.AppendLine("调整后 Length=" + (int)W.D.Length + " 窗口=" + (int)W.ActualWidth + "x" + (int)W.ActualHeight);
                            if (W.ActualHeight > 50) sb.AppendLine("实测比例=" + Math.Round((double)W.ActualWidth / W.ActualHeight, 3));
                        }
                        catch (Exception ex) { sb.AppendLine("ERR " + ex.Message); }
                        try { File.WriteAllText(args[fti + 3], sb.ToString(), Encoding.UTF8); } catch { }
                        Environment.Exit(0);
                    };
                    ft.Start();
                };
            }
            if (args != null && Array.IndexOf(args, "--probe") >= 0)
            {
                ZoneView.ProbePath = Path.Combine(Store.Dir, "_probe.txt");
                W.ContentRendered += delegate
                {
                    DispatcherTimer pt = new DispatcherTimer();
                    pt.Interval = TimeSpan.FromMilliseconds(900);
                    pt.Tick += delegate
                    {
                        pt.Stop();
                        try { W.ExpandAll(); } catch { }
                        DispatcherTimer p2 = new DispatcherTimer();
                        p2.Interval = TimeSpan.FromMilliseconds(700);
                        p2.Tick += delegate
                        {
                            p2.Stop();
                            try { W.SettleNow(); W.Probe(); } catch (Exception ex) { Log.E(ex); }
                            Environment.Exit(0);
                        };
                        p2.Start();
                    };
                    pt.Start();
                };
            }
            if (_menuShotPath != null)
            {
                try { W.MenuShot(_menuShotPath); }
                catch (Exception ex) { Log.E(ex); }
                Environment.Exit(0);
            }
            if (args != null && Array.IndexOf(args, "--bench2") >= 0)
            {
                W.ContentRendered += delegate
                {
                    DispatcherTimer tt2 = new DispatcherTimer();
                    tt2.Interval = TimeSpan.FromMilliseconds(300);
                    tt2.Tick += delegate { tt2.Stop(); W.RunBench2(); };
                    tt2.Start();
                };
            }
            if (args != null && Array.IndexOf(args, "--timertest") >= 0)
            {
                W.ContentRendered += delegate
                {
                    DispatcherTimer tt = new DispatcherTimer();
                    tt.Interval = TimeSpan.FromMilliseconds(400);
                    tt.Tick += delegate { tt.Stop(); W.RunTimerTest(); };
                    tt.Start();
                };
            }
            if (bench)
            {
                W.ContentRendered += delegate
                {
                    DispatcherTimer bt = new DispatcherTimer();
                    bt.Interval = TimeSpan.FromMilliseconds(200);
                    bt.Tick += delegate { bt.Stop(); W.RunBench(); };
                    bt.Start();
                };
            }
            if (resizetest)
            {
                W.ContentRendered += delegate
                {
                    DispatcherTimer rt = new DispatcherTimer();
                    rt.Interval = TimeSpan.FromMilliseconds(300);
                    rt.Tick += delegate { rt.Stop(); W.RunResizeTest(); };
                    rt.Start();
                };
            }
            if (args != null && Array.IndexOf(args, "--stress") >= 0)
            {
                int sIdx = Array.IndexOf(args, "--stress");
                int secs = 300;
                if (args.Length > sIdx + 1) int.TryParse(args[sIdx + 1], out secs);
                string lp = args.Length > sIdx + 2 ? args[sIdx + 2] : Path.Combine("F:\\自由收纳", "压力测试.txt");
                W.ContentRendered += delegate
                {
                    DispatcherTimer st = new DispatcherTimer();
                    st.Interval = TimeSpan.FromSeconds(1);
                    st.Tick += delegate { st.Stop(); W.RunStress(secs, lp); };
                    st.Start();
                };
            }
            if (args != null && Array.IndexOf(args, "--collecttest") >= 0)
            {
                int cIdx = Array.IndexOf(args, "--collecttest");
                int rounds = 50;
                if (args.Length > cIdx + 1) int.TryParse(args[cIdx + 1], out rounds);
                string clp = args.Length > cIdx + 2 ? args[cIdx + 2] : Path.Combine("F:\\自由收纳", "收纳释放测试.txt");
                DockWindow.Silent = true;
                W.ContentRendered += delegate
                {
                    DispatcherTimer ct = new DispatcherTimer();
                    ct.Interval = TimeSpan.FromSeconds(1);
                    ct.Tick += delegate
                    {
                        ct.Stop();
                        try { W.RunCollectTest(rounds, clp); }
                        catch (Exception ex) { Log.E(ex); }
                        Environment.Exit(0);
                    };
                    ct.Start();
                };
            }
            if (args != null && Array.IndexOf(args, "--audit") >= 0)
            {
                int aIdx = Array.IndexOf(args, "--audit");
                string ap = args.Length > aIdx + 1 ? args[aIdx + 1] : Path.Combine("F:\\自由收纳", "体检.txt");
                W.ContentRendered += delegate
                {
                    DispatcherTimer at = new DispatcherTimer();
                    at.Interval = TimeSpan.FromSeconds(1);
                    at.Tick += delegate
                    {
                        at.Stop();
                        try
                        {
                            string dir = Path.GetDirectoryName(ap);
                            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                            File.WriteAllText(ap, W.Audit(), Encoding.UTF8);
                        }
                        catch (Exception ex) { Log.E(ex); }
                        Environment.Exit(0);
                    };
                    at.Start();
                };
            }
            if (menutest)
            {
                W.ContentRendered += delegate
                {
                    DispatcherTimer t = new DispatcherTimer();
                    t.Interval = TimeSpan.FromMilliseconds(300);
                    t.Tick += delegate { t.Stop(); W.RunMenuTest(); };
                    t.Start();
                };
            }
            if (_shot)
            {
                W.ShowInTaskbar = false;
                W.WindowStartupLocation = WindowStartupLocation.Manual;
                W.Left = -6000;
                W.Top = -6000;
                W.ContentRendered += delegate
                {
                    try
                    {
                        W.SettleNow();
                        if (_openAll) { W.ExpandAll(); W.SettleNow(); }
                        W.UpdateLayout();
                        Shot.Save(W, _shotPath);
                    }
                    catch (Exception ex) { Log.E(ex); }
                    try { W.Close(); } catch { }
                    Environment.Exit(0);
                };
            }

            if (_liveShotPath != null)
            {
                W.ShowInTaskbar = false;
                W.WindowStartupLocation = WindowStartupLocation.Manual;
                W.Left = 40;
                W.Top = 40;
                W.Topmost = true;
                W.ContentRendered += delegate
                {
                    DispatcherTimer l1 = new DispatcherTimer();
                    l1.Interval = TimeSpan.FromMilliseconds(1500);
                    l1.Tick += delegate
                    {
                        l1.Stop();
                        try { if (_openAll) W.ExpandAll(); } catch (Exception ex) { Log.E(ex); }
                        DispatcherTimer l2 = new DispatcherTimer();
                        l2.Interval = TimeSpan.FromMilliseconds(2000);
                        l2.Tick += delegate
                        {
                            l2.Stop();
                            try
                            {
                                W.UpdateLayout();
                                int x = (int)W.Left, y = (int)W.Top;
                                Point p0 = W.PointToScreen(new Point(0, 0));
                                x = (int)Math.Round(p0.X); y = (int)Math.Round(p0.Y);
                                Matrix m = PresentationSource.FromVisual(W).CompositionTarget.TransformToDevice;
                                int ww = (int)Math.Ceiling(W.ActualWidth * m.M11), hh = (int)Math.Ceiling(W.ActualHeight * m.M22);
                                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(ww, hh))
                                {
                                    using (System.Drawing.Graphics gr = System.Drawing.Graphics.FromImage(bmp))
                                        gr.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(ww, hh));
                                    bmp.Save(_liveShotPath, System.Drawing.Imaging.ImageFormat.Png);
                                }
                            }
                            catch (Exception ex) { Log.E(ex); }
                            try { W.Close(); } catch { }
                            Environment.Exit(0);
                        };
                        l2.Start();
                    };
                    l1.Start();
                };
            }

            app.Run(W);        }
    }

    // ---------- 弹簧 ----------
    // 时间驱动的缓出动画：固定时长、按真实帧间隔推进，不依赖帧率，收尾无回弹抖动
    class Spring
    {
        const double DUR = 0.24;   // 秒
        public double V, T, Vel;
        double from, el;
        bool run;

        public Spring(double k, double d, double v)
        {
            V = v; T = v; from = v; el = DUR; run = false;
        }

        public void Set(double t)
        {
            if (run && Math.Abs(T - t) < 0.5) return;
            if (!run && Math.Abs(V - t) < 0.5) { V = t; T = t; return; }
            from = V; T = t; el = 0; run = true;
        }

        public void Snap(double t) { T = t; V = t; from = t; el = DUR; run = false; }

        public bool Step(double dt)
        {
            if (!run) return false;
            el += dt;
            double u = el / DUR;
            if (u >= 1) { V = T; from = T; run = false; return false; }
            double e = 1 - Math.Pow(1 - u, 3);
            V = from + (T - from) * e;
            return true;
        }

        public bool Busy { get { return run; } }
    }

    static class Palette
    {
        public static readonly Color[] Colors = new Color[]
        {
            Color.FromRgb(70,120,235), Color.FromRgb(96,100,240), Color.FromRgb(148,96,232), Color.FromRgb(206,92,220),
            Color.FromRgb(238,96,150), Color.FromRgb(240,106,106), Color.FromRgb(244,138,86), Color.FromRgb(246,178,76),
            Color.FromRgb(238,208,88), Color.FromRgb(168,208,80), Color.FromRgb(104,196,112), Color.FromRgb(58,192,158),
            Color.FromRgb(56,192,196), Color.FromRgb(64,168,214), Color.FromRgb(128,140,158), Color.FromRgb(196,202,212)
        };
    }

    // ---------- 图标（预缩放到 30px） ----------
    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        int SetOverlayImage(int iImage, int iOverlay);
        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        int Draw(IntPtr pimldp);
        int Remove(int i);
        int GetIcon(int i, int flags, ref IntPtr picon);
    }

    static class Icons
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwAttr, ref SHFILEINFO psfi, uint cb, uint flags);

        [DllImport("shell32.dll")]
        static extern int SHGetImageList(int iImageList, ref Guid riid, ref IImageList ppv);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);

        const uint SHGFI_SYSICONINDEX = 0x4000;
        const int SHIL_JUMBO = 0x4;

        static readonly Dictionary<string, BitmapSource> cache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        public static BitmapSource Get(string path)
        {
            string key = path ?? "";
            BitmapSource bs;
            if (cache.TryGetValue(key, out bs)) return bs;

            BitmapSource result = null;
            try
            {
                SHFILEINFO fi = new SHFILEINFO();
                IntPtr ret = SHGetFileInfo(path, 0, ref fi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_SYSICONINDEX);
                if (ret != IntPtr.Zero)
                {
                    Guid iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
                    IImageList list = null;
                    if (SHGetImageList(SHIL_JUMBO, ref iid, ref list) == 0 && list != null)
                    {
                        IntPtr h = IntPtr.Zero;
                        list.GetIcon(fi.iIcon, 1, ref h);
                        if (h != IntPtr.Zero)
                        {
                            result = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            result.Freeze();
                            DestroyIcon(h);
                        }
                    }
                }
            }
            catch { }

            if (result == null)
            {
                try
                {
                    Drawing.Icon ico = Drawing.Icon.ExtractAssociatedIcon(path);
                    if (ico != null)
                    {
                        result = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        result.Freeze();
                    }
                }
                catch { }
            }

            result = Small(Crop(result), 30);
            cache[key] = result;
            return result;
        }

        static BitmapSource Crop(BitmapSource src)
        {
            if (src == null) return null;
            try
            {
                int w = src.PixelWidth, h = src.PixelHeight;
                if (w < 8 || h < 8) return src;
                FormatConvertedBitmap fcb = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int stride = w * 4;
                byte[] buf = new byte[stride * h];
                fcb.CopyPixels(buf, stride, 0);
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        if (buf[row + x * 4 + 3] > 10)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (maxX < 0 || maxY < 0) return src;
                CroppedBitmap cb = new CroppedBitmap(fcb, new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1));
                cb.Freeze();
                return cb;
            }
            catch { return src; }
        }

        static BitmapSource Small(BitmapSource src, double px)
        {
            if (src == null) return null;
            try
            {
                double f = px / Math.Max(src.PixelWidth, src.PixelHeight);
                if (f >= 0.98) return src;
                TransformedBitmap tb = new TransformedBitmap(src, new ScaleTransform(f, f));
                tb.Freeze();
                return tb;
            }
            catch { return src; }
        }
    }

    // ---------- 数据 ----------
    class ItemData
    {
        public string Name;
        public string Path;
    }

    class ZoneData
    {
        public string Name = "区域";
        public int Color = 0;
        public int Opacity = 70;
        public double H = 0;                 // 0 = 按图标数量自动
        public List<ItemData> Items = new List<ItemData>();
    }

    class BarData
    {
        public const int ZN = 7;             // 区域数量：常用 工具 娱乐 影音 文本 图片 音视频
        public const int Opacity0 = 70;      // 所有区域默认不透明度
        public static readonly string[] ZNames = new string[] { "常用", "工具", "娱乐", "影音", "文本", "图片", "音视频" };
        public static readonly int[] ZColors = new int[] { 11, 0, 3, 2, 13, 6, 12 };
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name = "我的收纳";
        public double Length = 430;
        public bool Locked = false;
        public int TextMode = 0;            // 0=自动 1=亮色 2=深色
        public double BarH = 40;            // 收起时横条自身的高度（可拖动 32 ~ 屏幕高）
        public string Bg = "";              // 自定义背景图片（空 = 不用）
        public int BgOp = 35;               // 背景图片浓度 0~100
        public string BgVid = "";           // 自定义视频背景（空 = 不用）
        public string Sig = "";             // 加密后的所有者印记
        public int Shape = 0;               // 0=横条  1=方框（区域两列排布）
        public int ZC = ZN;                 // 实际区域个数（可自定义新增，>= ZN）
        public ZoneData[] Z = new ZoneData[ZN + 8];

        // 区域数组扩容（新增自定义区域时用）
        public void EnsureCap(int n)
        {
            if (n <= 0) return;
            if (Z.Length < n) Array.Resize(ref Z, n + 4);
        }

        public int AddZone(string name, int color)
        {
            EnsureCap(ZC + 1);
            ZoneData z = new ZoneData();
            z.Name = string.IsNullOrEmpty(name) ? ("区域" + (ZC + 1)) : name;
            z.Color = color;
            z.Opacity = Opacity0;
            z.H = 0;
            Z[ZC] = z;
            ZC++;
            return ZC - 1;
        }
    }

    static class Store
    {
        // 测试用：设置环境变量 FREEDOCK_DIR 可以把数据目录挪到别处，不碰真实配置
        // v1.6：多开。第 2~7 个实例各用一套 config_N.tsv / Storage_N，互不干扰
        public static int Inst = 1;
        static string dirCache;
        public static string Dir
        {
            get
            {
                if (dirCache == null) dirCache = ResolveDir();
                return dirCache;
            }
        }

        // v1.4：数据目录优先放在「桌面所在的那个盘」上。
        // 桌面在 E:、收纳在 C: 属于跨盘，搬文件只能复制，且 578MB 的文件夹会把 C 盘占掉一份。
        // 放到同一块盘以后收纳 / 释放都是同盘移动，几十毫秒完成，C 盘也不再变胖。
        static string prodStorage;
        public static string ProdStorageDir
        {
            get
            {
                if (prodStorage == null) prodStorage = Path.Combine(ResolveDir(true), "Storage");
                return prodStorage;
            }
        }

        static string ResolveDir(bool ignoreEnv = false)
        {
            string env = Environment.GetEnvironmentVariable("FREEDOCK_DIR");
            if (!ignoreEnv && !string.IsNullOrEmpty(env)) return env;
            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "自由收纳");
            try
            {
                string root = Path.GetPathRoot(Desktop);
                if (string.IsNullOrEmpty(root)) return appData;
                string alt = Path.Combine(root, "自由收纳数据");
                if (Directory.Exists(alt)) return alt;
                string oldStore = Path.Combine(appData, "Storage");
                string oldCfg = Path.Combine(appData, "config.tsv");
                if (!Directory.Exists(oldStore) && !File.Exists(oldCfg)) return appData;
                Directory.CreateDirectory(alt);
                string newStore = Path.Combine(alt, "Storage");
                if (Directory.Exists(oldStore) && !Directory.Exists(newStore)) CopyTree(oldStore, newStore);
                if (File.Exists(oldCfg))
                {
                    string txt = File.ReadAllText(oldCfg, Encoding.UTF8);
                    if (!string.IsNullOrEmpty(oldStore)) txt = txt.Replace(oldStore, newStore);
                    File.WriteAllText(Path.Combine(alt, "config.tsv"), txt, new UTF8Encoding(false));
                }
                string st = Path.Combine(appData, "settings.ini");
                if (File.Exists(st)) File.Copy(st, Path.Combine(alt, "settings.ini"), true);
                if (File.Exists(Path.Combine(alt, "config.tsv"))) return alt;
            }
            catch { }
            return appData;
        }

        public static readonly string OldDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HiveDock");
        public static string StorageDir
        {
            get { return Path.Combine(Dir, Inst <= 1 ? "Storage" : "Storage_" + Inst); }
        }
        public static string SafeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "区域";
            string r = s;
            char[] bad = Path.GetInvalidFileNameChars();
            for (int i = 0; i < bad.Length; i++) r = r.Replace(bad[i], '_');
            r = r.Trim();
            if (r.Length == 0) r = "区域";
            return r;
        }

        // 目标已存在时生成不冲突的路径：名字 (2).ext、名字 (3).ext … 递增，避免 File.Move 抛「文件已存在」
        public static string UniquePath(string dir, string fileName)
        {
            string p = Path.Combine(dir, fileName);
            if (!File.Exists(p)) return p;
            string b0 = Path.GetFileNameWithoutExtension(fileName);
            string e0 = Path.GetExtension(fileName);
            int k = 2;
            do { p = Path.Combine(dir, b0 + " (" + k + ")" + e0); k++; }
            while (File.Exists(p));
            return p;
        }

        // 收纳目录按区域名字建：区域名_序号（如 文本_4），好找
        public static string ZoneDir(string barId, int idx, string zoneName)
        {
            return Path.Combine(StorageDir, barId, SafeName(zoneName) + "_" + idx);
        }

        // v1.4：Directory.Move / File.Move 跨盘会直接抛异常（桌面在 E:、收纳在 C: 就会失败），
        // 以前文件夹「收纳完桌面还在」就是这个原因。这里统一改成「同盘直接搬，跨盘先整份复制再删原件」。
        public static bool MoveFolder(string src, string dst)
        {
            try
            {
                Directory.Move(src, dst);
                return true;
            }
            catch
            {
                try
                {
                    int n1 = CountFiles(src);
                    Directory.CreateDirectory(dst);
                    CopyTree(src, dst);
                    int n2 = CountFiles(dst);
                    if (n2 < n1) return false;
                    Directory.Delete(src, true);
                    return true;
                }
                catch (Exception ex) { Log.E(ex); return false; }
            }
        }

        public static bool MoveFileSafe(string src, string dst)
        {
            try
            {
                File.Move(src, dst);
                return true;
            }
            catch
            {
                try
                {
                    File.Copy(src, dst, false);
                    if (!File.Exists(dst)) return false;
                    if (new FileInfo(dst).Length != new FileInfo(src).Length) return false;
                    File.Delete(src);
                    return true;
                }
                catch (Exception ex) { Log.E(ex); return false; }
            }
        }

        static int CountFiles(string dir)
        {
            try { return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length; }
            catch { return 0; }
        }

        static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src))
                CopyTree(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        // 老条目如果还指着桌面（当年只记路径没搬文件），这里把它真正收进收纳目录，桌面立刻不再显示
        public static bool RepairDeskItems(BarData b)
        {
            if (b == null || ReadOnly) return false;
            bool changed = false;
            try
            {
                string desk = Desktop.TrimEnd('\\') + "\\";
                for (int i = 0; i < b.ZC; i++)
                {
                    if (b.Z[i] == null) continue;
                    foreach (ItemData it in b.Z[i].Items.ToArray())
                    {
                        if (string.IsNullOrEmpty(it.Path)) continue;
                        if (!it.Path.StartsWith(desk, StringComparison.OrdinalIgnoreCase)) continue;
                        bool isDir = Directory.Exists(it.Path);
                        if (!isDir && !File.Exists(it.Path)) continue;
                        string dir = ZoneDir(b.Id, i, b.Z[i].Name);
                        try { Directory.CreateDirectory(dir); } catch { }
                        string target = Path.Combine(dir, Path.GetFileName(it.Path));
                        if (File.Exists(target) || Directory.Exists(target)) continue;
                        bool ok = isDir ? MoveFolder(it.Path, target) : MoveFileSafe(it.Path, target);
                        if (ok) { it.Path = target; changed = true; }
                    }
                }
                if (changed) RefreshDesktop();
            }
            catch (Exception ex) { Log.E(ex); }
            return changed;
        }

        // 老版本按 0..6 建目录，这里改名成「区域名_序号」并同步修正配置里的路径
        public static void MigrateZoneDirs(BarData b)
        {
            if (b == null) return;
            if (ReadOnly) return;   // 测试模式不动磁盘
            try
            {
                string baseDir = Path.Combine(StorageDir, b.Id);
                if (!Directory.Exists(baseDir)) return;
                bool changed = false;
                char sep = Path.DirectorySeparatorChar;
                for (int i = 0; i < b.ZC; i++)
                {
                    if (b.Z[i] == null) continue;
                    string oldDir = Path.Combine(baseDir, i.ToString());
                    string newDir = ZoneDir(b.Id, i, b.Z[i].Name);
                    if (!Directory.Exists(oldDir)) continue;
                    if (!string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(newDir))
                        Directory.Move(oldDir, newDir);
                    foreach (ItemData it in b.Z[i].Items)
                    {
                        if (it.Path == null) continue;
                        if (it.Path.StartsWith(oldDir, StringComparison.OrdinalIgnoreCase))
                        {
                            string rel = it.Path.Substring(oldDir.Length).TrimStart(sep);
                            string np = Path.Combine(newDir, rel);
                            if (File.Exists(np) || Directory.Exists(np)) { it.Path = np; changed = true; }
                        }
                    }
                }
                if (changed && !ReadOnly) Save(b);
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // v1.2：区域换位置后，把每个区域的文件搬回它该在的目录（目录名 = 区域名_序号）
        public static void NormalizeZoneDirs(BarData b)
        {
            if (b == null) return;
            if (ReadOnly) return;
            try
            {
                string baseDir = Path.Combine(StorageDir, b.Id);
                Directory.CreateDirectory(baseDir);
                char sep = Path.DirectorySeparatorChar;
                for (int i = 0; i < b.ZC; i++)
                {
                    if (b.Z[i] == null) continue;
                    string dir = ZoneDir(b.Id, i, b.Z[i].Name);
                    foreach (ItemData it in b.Z[i].Items.ToArray())
                    {
                        if (string.IsNullOrEmpty(it.Path)) continue;
                        if (!File.Exists(it.Path)) continue;      // 文件夹 / 外部文件原样不动
                        string pd = Path.GetDirectoryName(it.Path);
                        if (string.Equals(pd, dir, StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.CreateDirectory(dir);
                        string np = Path.Combine(dir, Path.GetFileName(it.Path));
                        if (string.Equals(np, it.Path, StringComparison.OrdinalIgnoreCase)) continue;
                        np = Store.UniquePath(dir, Path.GetFileName(it.Path));
                        if (Store.MoveFileSafe(it.Path, np)) it.Path = np;
                    }
                }
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // 测试沙箱：用 FREEDOCK_DIR 指向别的数据目录时，把图标路径也搬进沙箱，
// 免得压测 / 搬家把真实收纳目录里的文件挪走（踩过这个坑）
        public static void SandboxPaths(BarData b)
        {
            if (b == null) return;
            try
            {
                string env = Environment.GetEnvironmentVariable("FREEDOCK_DIR");
                if (string.IsNullOrEmpty(env)) return;
                // v1.5：真实收纳目录现在跟着桌面盘走（E:\自由收纳数据），这里必须按真实规则算，不能再写死 %AppData%
                string real = ProdStorageDir;
                if (!StorageDir.Contains("fd_") && string.Equals(Path.GetFullPath(StorageDir), Path.GetFullPath(real), StringComparison.OrdinalIgnoreCase)) return;
                if (string.Equals(Path.GetFullPath(StorageDir), Path.GetFullPath(real), StringComparison.OrdinalIgnoreCase)) return;
                for (int i = 0; i < b.ZC; i++)
                {
                    if (b.Z[i] == null) continue;
                    foreach (ItemData it in b.Z[i].Items)
                    {
                        if (string.IsNullOrEmpty(it.Path)) continue;
                        if (!it.Path.StartsWith(real, StringComparison.OrdinalIgnoreCase)) continue;
                        string rel = it.Path.Substring(real.Length).TrimStart(Path.DirectorySeparatorChar);
                        string np = Path.Combine(StorageDir, rel);
                        if (File.Exists(np)) { it.Path = np; continue; }
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(np));
                            if (File.Exists(it.Path)) File.Copy(it.Path, np, true);
                        }
                        catch { }
                        if (File.Exists(np)) it.Path = np;
                    }
                }
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // 按文件名在收纳目录里把文件找回来（路径过期 / 目录改名后自救）
        public static string Locate(string barId, int idx, string zoneName, string fileName)
        {
            try
            {
                if (string.IsNullOrEmpty(fileName)) return null;
                string p = Path.Combine(ZoneDir(barId, idx, zoneName), fileName);
                if (File.Exists(p)) return p;
                string root = Path.Combine(StorageDir, barId);
                if (!Directory.Exists(root)) return null;
                string[] hits = Directory.GetFiles(root, fileName, SearchOption.AllDirectories);
                if (hits.Length > 0) return hits[0];
            }
            catch (Exception ex) { Log.E(ex); }
            return null;
        }

        // 启动时自检：路径失效的图标重新挂到真实文件上（找不到的原样留着，绝不删除）
        public static bool HealPaths(BarData b)
        {
            if (b == null) return false;
            bool changed = false;
            for (int i = 0; i < b.ZC; i++)
            {
                if (b.Z[i] == null) continue;
                foreach (ItemData it in b.Z[i].Items)
                {
                    if (!string.IsNullOrEmpty(it.Path) && (File.Exists(it.Path) || Directory.Exists(it.Path))) continue;
                    string hit = Locate(b.Id, i, b.Z[i].Name, Path.GetFileName(it.Path));
                    if (hit != null) { it.Path = hit; changed = true; }
                }
            }
            return changed;
        }

        public static string Cfg
        {
            get { return CfgFor(Inst); }
        }

        public static string CfgFor(int n)
        {
            return Path.Combine(Dir, n <= 1 ? "config.tsv" : "config_" + n + ".tsv");
        }
        public static readonly string Ini = Path.Combine(Dir, "settings.ini");
        public static bool ReadOnly;

        public static string Desktop
        {
            get
            {
                // 测试时可以用 FREEDOCK_DESKTOP 指到沙箱，绝不碰真桌面
                string o = Environment.GetEnvironmentVariable("FREEDOCK_DESKTOP");
                if (!string.IsNullOrEmpty(o)) return o;
                return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
        }

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        // 收纳 / 释放之后让资源管理器立刻刷新桌面，不然图标要按 F5 才变
        public static void RefreshDesktop()
        {
            try
            {
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED
                SHChangeNotify(0x00001000, 0x1000, IntPtr.Zero, IntPtr.Zero);   // SHCNE_UPDATEDIR? -> folder refresh
            }
            catch { }
        }

        // 公共桌面（C:\Users\Public\Desktop）的图标：所有用户共用，没管理员权限搬不动，收纳时跳过
        public static string PublicDesktop
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory); }
        }

        public static void EnsureDirs()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                Directory.CreateDirectory(StorageDir);
            }
            catch { }
        }

        public static BarData Load()
        {
            EnsureDirs();
            BarData b = null;
            if (File.Exists(Cfg))
            {
                try { b = ParseNew(File.ReadAllLines(Cfg, Encoding.UTF8)); }
                catch (Exception ex) { Log.E(ex); }
            }
            if (b == null) b = Migrate();
            if (b == null)
            {
                b = Default();
                Save(b);
            }
            if (b != null) SandboxPaths(b);
            string[] names = BarData.ZNames;
            int[] cols = BarData.ZColors;
            bool legacy = (b.Z[2] == null);
            bool added = false;
            for (int i = 0; i < b.ZC; i++)
            {
                if (b.Z[i] == null)
                {
                    b.Z[i] = new ZoneData();
                    b.Z[i].Name = names[i];
                    b.Z[i].Color = cols[i];
                    b.Z[i].Opacity = BarData.Opacity0;
                    added = true;
                }
            }
            // v6.3：老配置补上新增的三个区域，并把所有区域不透明度统一成默认 70%
            if (added || ReadWin("v63", "0") != "1")
            {
                for (int i = 0; i < b.ZC; i++) b.Z[i].Opacity = BarData.Opacity0;
                WriteWin("v63", "1");
                Save(b);
            }
            if (legacy)
            {
                for (int i = 0; i < b.ZC; i++)
                {
                    b.Z[i].Name = names[i];
                    b.Z[i].Color = cols[i];
                    b.Z[i].H = 0;
                }
                b.Locked = false;
                Save(b);
            }
            MigrateZoneDirs(b);
            if (HealPaths(b)) Save(b);
            // v1.4：把「以前只记了路径、文件夹根本没搬走」的老条目真正收进收纳，桌面才不会还留着同一份
            if (RepairDeskItems(b)) Save(b);
            // v6.5：写入 / 修复所有者加密印记
            if (!Sig.Verify(b))
            {
                Sig.Stamp(b);
                Save(b);
            }
            return b;
        }

        static BarData Default()
        {
            string[] names = BarData.ZNames;
            int[] cols = BarData.ZColors;
            BarData b = new BarData();
            for (int i = 0; i < b.ZC; i++)
            {
                b.Z[i] = new ZoneData();
                b.Z[i].Name = names[i];
                b.Z[i].Color = cols[i];
                b.Z[i].Opacity = BarData.Opacity0;
            }
            return b;
        }

        static BarData ParseNew(string[] lines)
        {
            BarData bar = null;
            foreach (string raw in lines)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string[] p = raw.Split('\t');
                if (p.Length >= 6 && p[0] == "BAR")
                {
                    bar = new BarData();
                    bar.Id = p[1];
                    bar.Name = p[2];
                    bar.Length = Dbl(p[3], 430);
                    bar.Locked = p[4] != "0";
                    bar.TextMode = Int(p[5], 0);
                    if (p.Length >= 7) bar.BarH = Dbl(p[6], 40);
                    if (p.Length >= 8) bar.Bg = p[7];
                    if (p.Length >= 9) bar.BgOp = Int(p[8], 35);
                    if (p.Length >= 10) bar.BgVid = p[9];
                    if (p.Length >= 11) bar.Sig = p[10];
                    if (p.Length >= 12) bar.Shape = Int(p[11], 0);
                }
                else if (p.Length >= 7 && p[0] == "ZONE" && bar != null && p[1] == bar.Id)
                {
                    int zi = Int(p[2], 0);
                    if (zi < 0) continue;
                    bar.EnsureCap(zi + 1);
                    if (zi + 1 > bar.ZC) bar.ZC = zi + 1;
                    ZoneData z = new ZoneData();
                    z.Name = p[3];
                    z.Color = Int(p[4], 0);
                    z.Opacity = Int(p[5], BarData.Opacity0);
                    z.H = Dbl(p[6], 0);
                    bar.Z[zi] = z;
                }
                else if (p.Length >= 5 && p[0] == "ITEM" && bar != null && p[1] == bar.Id)
                {
                    int zi = Int(p[2], 0);
                    if (zi < 0 || zi >= bar.ZC || bar.Z[zi] == null) continue;
                    ItemData it = new ItemData();
                    it.Name = p[3];
                    it.Path = p[4];
                    bar.Z[zi].Items.Add(it);
                }
            }
            return bar;
        }

        // 从 v4 及更早的双横条配置迁移成「一条横条 + 两个区域」
        static BarData Migrate()
        {
            string oldCfg = Path.Combine(OldDir, "config.tsv");
            if (!File.Exists(oldCfg)) return null;
            try
            {
                List<KeyValuePair<string, string[]>> rows = new List<KeyValuePair<string, string[]>>();
                foreach (string raw in File.ReadAllLines(oldCfg, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(raw)) continue;
                    string[] p = raw.Split('\t');
                    if (p.Length >= 8 && p[0] == "BAR") rows.Add(new KeyValuePair<string, string[]>(p[1], p));
                }

                BarData bar = new BarData();
                bar.Name = "我的收纳";
                for (int zi = 0; zi < bar.ZC; zi++)
                {
                    ZoneData z = new ZoneData();
                    z.Name = zi == 0 ? "常用" : "备用";
                    z.Color = zi == 0 ? 15 : 0;
                    z.Opacity = BarData.Opacity0;
                    if (zi < rows.Count)
                    {
                        string[] p = rows[zi].Value;
                        z.Name = p[2];
                        z.Color = Int(p[3], 0);
                        z.Opacity = Int(p[4], 78);
                        if (p.Length >= 10 && Dbl(p[9], 0) > 40) z.H = Dbl(p[9], 0);
                    }
                    bar.Z[zi] = z;
                }

                // 迁移条目 + 移动本地区块文件
                for (int i = 0; i < rows.Count && i < 4; i++)
                {
                    string oldId = rows[i].Key;
                    string dstDir = Path.Combine(StorageDir, bar.Id, i.ToString());
                    foreach (string raw in File.ReadAllLines(oldCfg, Encoding.UTF8))
                    {
                        string[] p = raw.Split('\t');
                        if (p.Length < 4 || p[0] != "ITEM" || p[1] != oldId) continue;
                        string path = p[3];
                        try
                        {
                            string oldStore = Path.Combine(OldDir, "Storage");
                            if (path.StartsWith(oldStore, StringComparison.OrdinalIgnoreCase))
                            {
                                Directory.CreateDirectory(dstDir);
                                string target = Path.Combine(dstDir, Path.GetFileName(path));
                                if (File.Exists(path) && !File.Exists(target)) File.Move(path, target);
                                path = target;
                            }
                        }
                        catch (Exception ex) { Log.E(ex); }
                        ItemData it = new ItemData();
                        it.Name = p[2];
                        it.Path = path;
                        bar.Z[i].Items.Add(it);
                    }
                }

                Save(bar);
                Log.W("migrated from v4 config, zones=" + bar.Z[0].Name + "/" + bar.Z[1].Name);
                return bar;
            }
            catch (Exception ex) { Log.E(ex); return null; }
        }

        public static void Save(BarData b)
        {
            if (ReadOnly) return;
            try
            {
                EnsureDirs();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(string.Join("\t", new string[]
                {
                    "BAR", b.Id, Clean(b.Name), b.Length.ToString("0"),
                    b.Locked ? "1" : "0", b.TextMode.ToString(), b.BarH.ToString("0"), b.Bg == null ? "" : b.Bg, b.BgOp.ToString(),
                    b.BgVid == null ? "" : b.BgVid, b.Sig == null ? "" : b.Sig, b.Shape.ToString()
                }));
                for (int zi = 0; zi < b.ZC; zi++)
                {
                    ZoneData z = b.Z[zi];
                    if (z == null) continue;
                    sb.AppendLine(string.Join("\t", new string[]
                    {
                        "ZONE", b.Id, zi.ToString(), Clean(z.Name), z.Color.ToString(),
                        z.Opacity.ToString(), z.H.ToString("0")
                    }));
                    foreach (ItemData it in z.Items)
                        sb.AppendLine(string.Join("\t", new string[] { "ITEM", b.Id, zi.ToString(), Clean(it.Name), it.Path }));
                }
                File.WriteAllText(Cfg, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.E(ex); }
        }

        static string Clean(string s)
        {
            if (s == null) return "";
            return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        static int Int(string s, int d) { int v; return int.TryParse(s, out v) ? v : d; }

        static double Dbl(string s, double d)
        {
            double v; return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : d;
        }

        // 渲染模式：gpu=显卡，cpu=核显（软件渲染）
        public static string RenderMode
        {
            get { return ReadWin("render", "gpu") == "cpu" ? "cpu" : "gpu"; }
        }

        // v1.6：选背景后自动按素材比例调大小
        public static bool FitBg
        {
            get { return ReadWin("fitbg", "1") != "0"; }
            set { WriteWin("fitbg", value ? "1" : "0"); }
        }

        // v1.6：多开时窗口边贴边自动吸附
        public static bool SnapOn
        {
            get { return ReadWin("snap", "1") != "0"; }
            set { WriteWin("snap", value ? "1" : "0"); }
        }

        // 每个实例记住自己的位置，不抢别的实例的坐标
        public static string PKey(string k)
        {
            return Inst <= 1 ? k : k + Inst;
        }

        public static void SetRenderMode(string mode)
        {
            WriteWin("render", mode == "cpu" ? "cpu" : "gpu");
        }

        public static void ApplyRenderMode()
        {
            try
            {
                if (RenderMode == "cpu")
                    RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                else
                    RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
            }
            catch (Exception ex) { Log.W("render: " + ex.Message); }
        }

        public static string ReadWin(string key, string def)
        {
            try
            {
                if (!File.Exists(Ini)) return def;
                foreach (string line in File.ReadAllLines(Ini))
                {
                    int i = line.IndexOf('=');
                    if (i > 0 && line.Substring(0, i).Trim() == key) return line.Substring(i + 1).Trim();
                }
            }
            catch { }
            return def;
        }

        public static void WriteWin(string key, string val)
        {
            if (ReadOnly) return;
            try
            {
                EnsureDirs();
                List<string> keep = new List<string>();
                if (File.Exists(Ini))
                {
                    foreach (string line in File.ReadAllLines(Ini))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0 && line.Substring(0, i).Trim() == key) continue;
                        if (line.Trim().Length > 0) keep.Add(line);
                    }
                }
                keep.Add(key + "=" + val);
                File.WriteAllLines(Ini, keep.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

// ---------- 菜单主题（透明亚克力） ----------
    // v1.6：双击图标启动。以前直接 Process.Start(lnk) 会把「自由收纳」的工作目录塞给目标程序，
    // 豆包 / QQ（CEF 内核）这类程序启动时会崩，表现出来就是「闪一下就没了」。现在交给 shell 自己解析快捷方式。
    static class Open
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHELLEXECUTEINFO
        {
            public int cbSize;
            public uint fMask;
            public IntPtr hwnd;
            public string lpVerb;
            public string lpFile;
            public string lpParameters;
            public string lpDirectory;
            public int nShow;
            public IntPtr hInstApp;
            public IntPtr lpIDList;
            public string lpClass;
            public IntPtr hkeyClass;
            public uint dwHotKey;
            public IntPtr hIcon;
            public IntPtr hProcess;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO sei);

        public static bool Go(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (!File.Exists(path) && !Directory.Exists(path)) return false;
            try
            {
                SHELLEXECUTEINFO sei = new SHELLEXECUTEINFO();
                sei.cbSize = Marshal.SizeOf(typeof(SHELLEXECUTEINFO));
                sei.fMask = 0x00000040;      // SEE_MASK_NOCLOSEPROCESS
                sei.lpVerb = "open";
                sei.lpFile = path;
                // 关键：快捷方式不给 lpDirectory，让 shell 用 lnk 自己记的工作目录；
                // 普通程序则用它自己所在的文件夹
                sei.lpDirectory = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? null : Path.GetDirectoryName(path);
                sei.nShow = 1;
                if (ShellExecuteExW(ref sei)) return true;
            }
            catch (Exception ex) { Log.E(ex); }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(path);
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex) { Log.E(ex); }
            return false;
        }
    }

    static class Theme
    {
        public static readonly Brush Bg = new SolidColorBrush(Color.FromArgb(226, 18, 20, 27));
        public static readonly Brush Fg = new SolidColorBrush(Color.FromRgb(239, 242, 247));
        public static readonly Brush Line = new SolidColorBrush(Color.FromArgb(58, 255, 255, 255));

        static ControlTemplate _cmTpl, _miTpl, _sepTpl;
        static Style _itemStyle;

        const string CmXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
            "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ContextMenu}'>" +
            "<Border CornerRadius='12' Background='{TemplateBinding Background}' BorderBrush='#3DFFFFFF' " +
            "BorderThickness='1' Padding='6'>" +
            "<StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>" +
            "</Border></ControlTemplate>";

        const string MiXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
            "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type MenuItem}'>" +
            "<Grid>" +
            "<Border x:Name='Bd' CornerRadius='7' Background='Transparent' Padding='{TemplateBinding Padding}'>" +
            "<Grid><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>" +
            "<ContentPresenter Grid.Column='0' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>" +
            "<Path x:Name='Arrow' Grid.Column='1' Visibility='Collapsed' Data='M 0,0 L 4,4 L 0,8' " +
            "Stroke='#9EFFFFFF' StrokeThickness='1.4' Margin='12,0,0,0' VerticalAlignment='Center'/>" +
            "</Grid></Border>" +
            "<Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='-8' AllowsTransparency='True' Focusable='False' " +
            "PopupAnimation='Fade' IsOpen='{TemplateBinding IsSubmenuOpen}'>" +
            "<Border CornerRadius='12' Background='#F0141720' BorderBrush='#3DFFFFFF' BorderThickness='1' Padding='7'>" +
            "<StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>" +
            "</Border></Popup></Grid>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Bd' Property='Background' Value='#2BFFFFFF'/></Trigger>" +
            "<Trigger Property='Role' Value='SubmenuHeader'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>" +
            "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>";

        const string SepXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
            "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type Separator}'>" +
            "<Border Height='1' Margin='8,5' Background='#26FFFFFF'/></ControlTemplate>";

        static ControlTemplate Tmpl(string s)
        {
            return (ControlTemplate)XamlReader.Parse(s);
        }

        public static Style ItemStyle()
        {
            if (_itemStyle != null) return _itemStyle;
            if (_miTpl == null) _miTpl = Tmpl(MiXaml);
            Style s = new Style(typeof(MenuItem));
            s.Setters.Add(new Setter(MenuItem.TemplateProperty, _miTpl));
            s.Setters.Add(new Setter(MenuItem.ForegroundProperty, Fg));
            s.Setters.Add(new Setter(MenuItem.BackgroundProperty, Brushes.Transparent));
            s.Setters.Add(new Setter(MenuItem.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
            s.Setters.Add(new Setter(MenuItem.FontSizeProperty, 12.5));
            s.Setters.Add(new Setter(MenuItem.PaddingProperty, new Thickness(12, 7, 16, 7)));
            _itemStyle = s;
            return s;
        }

        public static void Apply(ContextMenu cm)
        {
            cm.Background = Bg;
            cm.Foreground = Fg;
            cm.BorderBrush = Line;
            cm.SnapsToDevicePixels = true;
            cm.FontFamily = new FontFamily("Microsoft YaHei UI");
            cm.FontSize = 12.5;
            cm.Padding = new Thickness(6);

            cm.Resources[SystemColors.MenuBrushKey] = Bg;
            cm.Resources[SystemColors.MenuBarBrushKey] = Bg;
            cm.Resources[SystemColors.MenuTextBrushKey] = Fg;
            cm.Resources[SystemColors.ControlBrushKey] = Bg;
            cm.Resources[SystemColors.ControlTextBrushKey] = Fg;
            cm.Resources[SystemColors.WindowBrushKey] = Bg;
            cm.Resources[SystemColors.WindowTextBrushKey] = Fg;
            cm.Resources[SystemColors.HighlightBrushKey] = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
            cm.Resources[SystemColors.HighlightTextBrushKey] = Fg;
            cm.Resources[SystemColors.GrayTextBrushKey] = new SolidColorBrush(Color.FromRgb(150, 156, 168));
            cm.Resources[SystemColors.ActiveBorderBrushKey] = Line;
            cm.Resources[SystemColors.InactiveBorderBrushKey] = Line;

            try
            {
                if (_cmTpl == null) _cmTpl = Tmpl(CmXaml);
                if (_sepTpl == null) _sepTpl = Tmpl(SepXaml);
                cm.Template = _cmTpl;
                cm.Resources[typeof(Separator)] = SepStyle();
            }
            catch (Exception ex) { Log.E(ex); }

            cm.Opened += delegate { Acrylic.Blur(cm); };
        }

        public static Style SepStyle()
        {
            if (_sepTpl == null) _sepTpl = Tmpl(SepXaml);
            Style s = new Style(typeof(Separator));
            s.Setters.Add(new Setter(Separator.TemplateProperty, _sepTpl));
            return s;
        }

        public static MenuItem Item(string text, RoutedEventHandler h)
        {
            MenuItem mi = new MenuItem();
            mi.Header = text;
            mi.Foreground = Fg;
            mi.Background = Brushes.Transparent;
            mi.FontFamily = new FontFamily("Microsoft YaHei UI");
            mi.FontSize = 12.5;
            mi.Padding = new Thickness(12, 7, 16, 7);
            mi.Style = ItemStyle();
            if (h != null) mi.Click += h;
            return mi;
        }

        public static MenuItem Disabled(string text)
        {
            MenuItem mi = Item(text, null);
            mi.IsEnabled = false;
            mi.Opacity = 0.55;
            return mi;
        }

        // 纯提示文字（不起作用，只是说明）
        public static MenuItem Tip(string text)
        {
            MenuItem mi = Item(text, null);
            mi.IsEnabled = false;
            mi.Opacity = 0.42;
            mi.FontSize = 11.5;
            return mi;
        }

        public static MenuItem Colors(BarView bar, ZoneView z)
        {
            MenuItem colorMenu = Item("颜色", null);
            WrapPanel wp = new WrapPanel();
            wp.Width = 196;
            wp.Margin = new Thickness(6);
            for (int i = 0; i < Palette.Colors.Length; i++)
            {
                int idx = i;
                Border sw = new Border();
                sw.Width = 22;
                sw.Height = 22;
                sw.CornerRadius = new CornerRadius(11);
                sw.Margin = new Thickness(4);
                sw.Background = Freeze(Palette.Colors[i]);
                sw.Cursor = Cursors.Hand;
                sw.MouseLeftButtonUp += delegate
                {
                    z.D.Color = idx;
                    z.ApplyLook();
                    bar.Refresh();
                    Store.Save(bar.D);
                    ContextMenu cm = FindCm(sw);
                    if (cm != null) cm.IsOpen = false;
                };
                wp.Children.Add(sw);
            }
            colorMenu.Items.Add(wp);
            return colorMenu;
        }

        public static MenuItem Opacity(BarView bar, ZoneView z)
        {
            MenuItem m = Item("不透明度", null);
            for (int v = 100; v >= 10; v -= 10)
            {
                int val = v;
                string suffix = v == 100 ? "  （最实）" : (v == 10 ? "  （最透明）" : "");
                m.Items.Add(Item(v + "%" + suffix, delegate
                {
                    z.D.Opacity = val;
                    z.ApplyLook();
                    Store.Save(bar.D);
                }));
            }
            return m;
        }

        public static ContextMenu FindCm(DependencyObject d)
        {
            while (d != null)
            {
                ContextMenu cm = d as ContextMenu;
                if (cm != null) return cm;
                try
                {
                    DependencyObject p = VisualTreeHelper.GetParent(d);
                    if (p == null) p = LogicalTreeHelper.GetParent(d);
                    d = p;
                }
                catch { return null; }
            }
            return null;
        }

        public static Brush Freeze(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    // ---------- 亚克力模糊（DWM，失败就退回半透明） ----------
    static class Acrylic
    {
        [StructLayout(LayoutKind.Sequential)]
        struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        public static void Blur(FrameworkElement fe)
        {
            try
            {
                PresentationSource ps = PresentationSource.FromVisual(fe);
                HwndSource hs = ps as HwndSource;
                if (hs == null) return;

                AccentPolicy ap = new AccentPolicy();
                ap.AccentState = 4;
                ap.AccentFlags = 2;
                ap.GradientColor = unchecked((int)0xC814161C);

                int size = Marshal.SizeOf(typeof(AccentPolicy));
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(ap, buf, false);
                    WindowCompositionAttributeData d = new WindowCompositionAttributeData();
                    d.Attribute = 19;
                    d.SizeOfData = size;
                    d.Data = buf;
                    if (SetWindowCompositionAttribute(hs.Handle, ref d) == 0)
                    {
                        ap.AccentState = 3;
                        Marshal.StructureToPtr(ap, buf, false);
                        SetWindowCompositionAttribute(hs.Handle, ref d);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch (Exception ex) { Log.W("acrylic: " + ex.Message); }
        }
    }

    // ---------- 区域 ----------
    class ZoneView
    {
        public const double ICON = 60;
        public const double IGAP = 9;
        public const double TITLE_H = 28;
        public const double SIDE = 16;

        public ZoneData D;
        public BarView Bar;
        public Border Shell;
        public TextBlock NameT, CountT;
        public WrapPanel ItemsHost;
        public static string ProbePath;
        public Border ScrollHost;
        TranslateTransform Shift;
        double scrollY;
        int visStart;
        int lastPer = -1, lastRows = -1, lastCnt = -1, lastStart = -1;
        Border accent;
        Brush fgLight = Theme.Freeze(Color.FromRgb(246, 248, 252));
        Brush fgDark = Theme.Freeze(Color.FromRgb(28, 30, 36));
        Brush tileBrush = Brushes.Transparent;
        Brush plateBrush = Theme.Freeze(Color.FromArgb(30, 255, 255, 255));
        Brush hoverBrush = Theme.Freeze(Color.FromArgb(112, 255, 255, 255));
        Brush hotLine = Theme.Freeze(Color.FromArgb(216, 150, 200, 255));

        // ---- v1.1：图标在区域之间拖动 ----
        public const string DragFmt = "FreeDock_Item_v1";
        public class DragPayload
        {
            public ZoneData From;
            public ItemData It;
            public DragPayload(ZoneData f, ItemData i) { From = f; It = i; }
        }

        // 算落点在「本区域列表」里的插入位置（用来自由排序）
        int DropSlot(DragEventArgs e)
        {
            try
            {
                Point p = e.GetPosition(ItemsHost);
                int per = Math.Max(1, PerRow);
                double cell = ICON + IGAP;
                int col = (int)Math.Floor(p.X / cell);
                int row = (int)Math.Floor(p.Y / cell);
                if (col < 0) col = 0;
                if (col > per - 1) col = per - 1;
                if (row < 0) row = 0;
                int idx = visStart + row * per + col;
                if (idx < 0) idx = 0;
                if (idx > D.Items.Count) idx = D.Items.Count;
                return idx;
            }
            catch { return D.Items.Count; }
        }

        void DropHot(bool on)
        {
            if (Shell == null) return;
            if (on)
            {
                Shell.BorderThickness = new Thickness(2);
                Shell.BorderBrush = Theme.Freeze(Color.FromArgb(230, 120, 200, 255));
            }
            else
            {
                Shell.BorderThickness = new Thickness(1);
                ApplyLook();
            }
        }

        public ZoneView(BarView bar, ZoneData d)
        {
            Bar = bar;
            D = d;
            Build();
            ApplyLook();
            RebuildItems();
        }

        // 给体检 / 压测用的公开入口
        public int VisibleRowsX() { return VisibleRows(); }
        public int StartIndex() { return visStart; }
        public void ScrollTest(int dir) { ScrollByRow(dir); }

        public int PerRow
        {
            get
            {
                double w = (Shell != null && Shell.Width > 1 ? Shell.Width : Bar.InnerWidth) - SIDE * 2;
                return Math.Max(1, (int)Math.Floor((w + IGAP) / (ICON + IGAP)));
            }
        }

        public double MinH
        {
            get
            {
                if (D.Items.Count == 0) return TITLE_H + 34;
                return TITLE_H + 22;
            }
        }

        public bool DarkInk
        {
            get { return Bar.D.TextMode == 2; }
        }

        public Brush Ink { get { return DarkInk ? fgDark : fgLight; } }

        public double H
        {
            get
            {
                double rowH = ICON + IGAP;
                if (D.H > 10)
                {
                    // 手动高度按整排取整；拖到很矮时给「只留标题的窄条」，不再强撑一排
                    int fit = (int)Math.Round((D.H - TITLE_H - 6) / rowH + 0.22);
                    if (fit < 0) fit = 0;
                    if (fit == 0) return Math.Max(MinH, D.H);
                    return TITLE_H + fit * rowH + 6;
                }
                int n = D.Items.Count;
                if (n == 0) return TITLE_H + 34;
                int per = PerRow;
                int rows = (n + per - 1) / per;
                return TITLE_H + rows * rowH + 22;
            }
        }

        void Build()
        {
            Shell = new Border();
            Shell.CornerRadius = new CornerRadius(9);
            Shell.BorderThickness = new Thickness(1);
            Shell.ClipToBounds = true;
            Shell.AllowDrop = true;
            Shell.Cursor = Cursors.Hand;

            Shell.DragOver += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DragFmt) || e.Data.GetDataPresent(BarView.ZoneDragFmt))
                {
                    e.Effects = DragDropEffects.Move;
                    DropHot(true);
                }
                else if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    DropHot(true);
                }
                else e.Effects = DragDropEffects.None;
                e.Handled = true;
            };
            Shell.DragLeave += delegate { DropHot(false); };
            Shell.Drop += delegate(object s, DragEventArgs e)
            {
                DropHot(false);
                // 拖的是「区域标题」：两个区域换个位置
                if (e.Data.GetDataPresent(BarView.ZoneDragFmt))
                {
                    BarView.ZoneDragPayload zp = e.Data.GetData(BarView.ZoneDragFmt) as BarView.ZoneDragPayload;
                    if (zp != null && zp.Bar == Bar && Bar != null && Bar.Win != null)
                        Bar.Win.SwapZones(zp.Index, Bar.ZoneIndex(D));
                    e.Handled = true;
                    return;
                }
                // 从别的区域拖过来的图标：按落点插到这一格
                if (e.Data.GetDataPresent(DragFmt))
                {
                    DragPayload dp = e.Data.GetData(DragFmt) as DragPayload;
                    if (dp != null && dp.From != null && Bar != null && Bar.Win != null)
                    {
                        int slot = DropSlot(e);
                        Bar.Win.MoveItemToZone(Bar.D, dp.From, D, dp.It, slot);
                    }
                    e.Handled = true;
                    return;
                }
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files == null) return;
                foreach (string f in files) Bar.Win.AddItem(Bar.D, Bar.ZoneIndex(D), f);
                RebuildItems();
                Bar.Refresh();
                Store.Save(Bar.D);
            };

            // 点区域体不触发收起，只处理右键
            Shell.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            Shell.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                try { BarView.Open(BuildContextMenu(), Shell); }
                catch (Exception ex) { Log.E(ex); }
            };

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TITLE_H) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Shell.Child = g;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(head);
            Grid.SetRow(head, 0);

            accent = new Border();
            accent.Width = 3;
            accent.Height = 12;
            accent.CornerRadius = new CornerRadius(1.5);
            accent.HorizontalAlignment = HorizontalAlignment.Center;
            accent.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(accent);
            Grid.SetColumn(accent, 0);

            NameT = new TextBlock();
            NameT.FontFamily = new FontFamily("Microsoft YaHei UI");
            NameT.FontSize = 12;
            NameT.FontWeight = FontWeights.Medium;
            NameT.VerticalAlignment = VerticalAlignment.Center;
            NameT.TextTrimming = TextTrimming.CharacterEllipsis;
            head.Children.Add(NameT);
            Grid.SetColumn(NameT, 1);

            CountT = new TextBlock();
            CountT.FontFamily = new FontFamily("Consolas");
            CountT.FontSize = 10.5;
            CountT.VerticalAlignment = VerticalAlignment.Center;
            CountT.Margin = new Thickness(0, 0, 6, 0);
            CountT.Opacity = 0.75;
            head.Children.Add(CountT);
            Grid.SetColumn(CountT, 2);

            ScrollHost = new Border();
            ScrollHost.ClipToBounds = true;
            ScrollHost.Background = Brushes.Transparent;
            g.Children.Add(ScrollHost);
            Grid.SetRow(ScrollHost, 1);

            // v1.2：按住区域标题拖动 → 跟别的区域换位置
            {
                bool canSwap = false;
                Point downH = new Point(0, 0);
                head.Cursor = Cursors.SizeAll;
                head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ClickCount == 2) { canSwap = false; e.Handled = true; return; }
                    downH = e.GetPosition(head);
                    canSwap = true;
                    e.Handled = true;
                };
                head.MouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (!canSwap || e.LeftButton != MouseButtonState.Pressed) return;
                    Point q = e.GetPosition(head);
                    if (Math.Abs(q.X - downH.X) + Math.Abs(q.Y - downH.Y) < 12) return;
                    canSwap = false;
                    try
                    {
                        if (Bar == null || Bar.Win == null) return;
                        int idx = Bar.ZoneIndex(D);
                        DataObject data = new DataObject(BarView.ZoneDragFmt, new BarView.ZoneDragPayload(Bar, idx));
                        DragDrop.DoDragDrop(head, data, DragDropEffects.Move);
                    }
                    catch (Exception ex) { Log.E(ex); }
                };
                head.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { canSwap = false; e.Handled = true; };
            }

            Shift = new TranslateTransform();
            ItemsHost = new WrapPanel();
            ItemsHost.Orientation = Orientation.Horizontal;
            ItemsHost.Margin = new Thickness(SIDE, 0, SIDE, 8);
            ItemsHost.RenderTransform = Shift;
            ScrollHost.Child = ItemsHost;

            Shell.MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                try
                {
                    ScrollByRow(-Math.Sign(e.Delta));
                    e.Handled = true;
                }
                catch (Exception ex) { Log.E(ex); }
            };
        }

        public void FlatFill()
        {
            Color c = Palette.Colors[D.Color % Palette.Colors.Length];
            Color tint = Blend(c, Color.FromRgb(16, 18, 24), 0.72);
            SolidColorBrush b = new SolidColorBrush(Color.FromRgb(tint.R, tint.G, tint.B));
            b.Freeze();
            Shell.Background = b;
        }

        public void ApplyLook()
        {
            Color c = Palette.Colors[D.Color % Palette.Colors.Length];
            Color tint = Blend(c, Color.FromRgb(16, 18, 24), 0.66);
            Color tilt = Blend(c, Color.FromRgb(34, 38, 48), 0.56);
            double k = D.Opacity / 100.0;

            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(0.35, 1);
            bg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(120 * k),
                (byte)Math.Min(255, tint.R + 26), (byte)Math.Min(255, tint.G + 26), (byte)Math.Min(255, tint.B + 28)), 0));
            bg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(74 * k), tilt.R, tilt.G, tilt.B), 0.55));
            bg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(96 * k), tint.R, tint.G, tint.B), 1));
            bg.Freeze();
            Shell.Background = bg;
            Shell.BorderBrush = Theme.Freeze(Color.FromArgb((byte)Math.Round(60 * k + 18), 255, 255, 255));

            accent.Background = Theme.Freeze(c);

            Brush fg = Ink;
            NameT.Foreground = fg;
            CountT.Foreground = fg;
            NameT.Text = D.Name;
            CountT.Text = D.Items.Count.ToString();
            UpdateViewport();
        }

        static Color Blend(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)(a.R * (1 - t) + b.R * t),
                (byte)(a.G * (1 - t) + b.G * t),
                (byte)(a.B * (1 - t) + b.B * t));
        }

        public void RebuildItems()
        {
            visStart = 0;
            lastPer = -1;
            lastRows = -1;
            if (Shift != null) Shift.Y = 0;
            UpdateViewport();
            RebuildVisible();
        }

        // v1.2：可视高度一律按「区域实际画出来多高」算
        // 以前用 H（目标高度）算，一旦被同行的高区域撑高，H 还是老值 → 行数算成 0 → 图标整片消失
        public double AvailH
        {
            get
            {
                double hh = (Shell != null && Shell.Height > 1) ? Shell.Height : H;
                // v1.4：留白统一按 +6 算、这里只扣 4，保证「给了整排就真能画出整排」，不会少算一排
                return hh - TITLE_H - 4;
            }
        }

        int VisibleRows()
        {
            double rowH = ICON + IGAP;
            double avail = AvailH;
            if (avail < ICON - 8) return 0;          // 真的太矮，只露标题
            int rows = (int)Math.Floor(avail / rowH);
            if (rows < 1) rows = 1;                  // 高度够放一排图标时，绝不能算成 0
            return rows;
        }

        public void UpdateViewport()
        {
            if (ScrollHost == null) return;
            double rowH = ICON + IGAP;
            int rows = VisibleRows();
            double vh = rows * rowH;
            ScrollHost.Height = vh;
            ScrollHost.VerticalAlignment = VerticalAlignment.Top;
            double vw = ScrollHost.ActualWidth > 1 ? ScrollHost.ActualWidth : Bar.InnerWidth;
            ScrollHost.Clip = new RectangleGeometry(new Rect(0, 0, vw, vh));

            int per = PerRow;
            int cnt = D.Items.Count;
            // 起点永远夹在合法范围里：区域变矮、图标被搬走之后不许停在空页上
            int totalRows = per > 0 ? (cnt + per - 1) / per : 0;
            int maxStart = Math.Max(0, totalRows - rows) * Math.Max(1, per);
            if (visStart >= cnt) visStart = 0;
            if (visStart > maxStart) visStart = maxStart;
            if (visStart < 0) visStart = 0;

            bool need = (rows != lastRows || per != lastPer || cnt != lastCnt || visStart != lastStart
                         || (ItemsHost.Children.Count == 0 && cnt > 0));
            lastRows = rows;
            lastPer = per;
            lastCnt = cnt;
            lastStart = visStart;
            if (need) RebuildVisible();
            else UpdateCount();
        }

        void UpdateCount()
        {
            if (CountT == null) return;
            int per = PerRow;
            int vis = VisibleRows() * per;
            int cnt = D.Items.Count;
            if (cnt <= vis) { CountT.Text = cnt.ToString(); return; }
            CountT.Text = (visStart > 0 ? "↑" : "") + cnt + (visStart + vis < cnt ? "▾" : "");
        }

        public void RebuildVisible()
        {
            ItemsHost.Children.Clear();
            int per = Math.Max(1, PerRow);
            int rows = VisibleRows();
            int cnt = D.Items.Count;
            if (visStart < 0 || visStart >= cnt) visStart = 0;
            visStart = (visStart / per) * per;
            if (visStart >= cnt) visStart = 0;
            int end = Math.Min(cnt, visStart + Math.Max(0, rows) * per);
            if (cnt > 0 && end <= visStart) { visStart = 0; end = Math.Min(cnt, Math.Max(1, rows) * per); }
            for (int i = visStart; i < end; i++) ItemsHost.Children.Add(Tile(D.Items[i]));
            lastCnt = cnt;
            lastStart = visStart;

            if (cnt == 0)
            {
                TextBlock hint = new TextBlock();
                hint.Text = "空 · 拖文件到这里，或右键添加";
                hint.FontFamily = new FontFamily("Microsoft YaHei UI");
                hint.FontSize = 10.5;
                hint.Opacity = 0.45;
                hint.Margin = new Thickness(2, 8, 0, 0);
                hint.Foreground = Ink;
                ItemsHost.Children.Add(hint);
            }
            UpdateCount();
        }

        void ScrollByRow(int dir)
        {
            int per = PerRow;
            int rows = VisibleRows();
            int cnt = D.Items.Count;
            int totalRows = (cnt + per - 1) / per;
            int maxStart = Math.Max(0, totalRows - rows) * per;
            visStart += dir * per;
            if (visStart < 0) visStart = 0;
            if (visStart > maxStart) visStart = maxStart;
            visStart = (visStart / per) * per;
            RebuildVisible();
        }
        UIElement Tile(ItemData it)
        {
            Border box = new Border();
            box.Width = ICON;
            box.Height = ICON;
            box.Margin = new Thickness(0, 0, IGAP, IGAP);
            box.CornerRadius = new CornerRadius(9);
            box.ClipToBounds = true;
            box.Background = tileBrush;
            box.BorderThickness = new Thickness(1);
            box.BorderBrush = plateBrush;
            box.Cursor = Cursors.Hand;
            box.ToolTip = it.Name + "\n" + it.Path;

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            box.Child = g;

            Image img = new Image();
            img.Width = 26;
            img.Height = 26;
            img.Stretch = Stretch.Uniform;
            img.IsHitTestVisible = false;
            BitmapSource bs = Icons.Get(it.Path);
            if (bs != null) img.Source = bs;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.LowQuality);
            g.Children.Add(img);
            Grid.SetRow(img, 0);

            TextBlock lab = new TextBlock();
            lab.Text = it.Name;
            lab.FontFamily = new FontFamily("Microsoft YaHei UI");
            lab.FontSize = 9;
            lab.TextAlignment = TextAlignment.Center;
            lab.TextWrapping = TextWrapping.Wrap;
            lab.TextTrimming = TextTrimming.CharacterEllipsis;
            lab.LineHeight = 11.5;
            lab.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            lab.Width = ICON - 2;
            lab.Height = 26;
            lab.VerticalAlignment = VerticalAlignment.Bottom;
            lab.Margin = new Thickness(0, 0, 0, 1);
            lab.IsHitTestVisible = false;
            lab.Foreground = Ink;
            g.Children.Add(lab);
            Grid.SetRow(lab, 1);

            Point downPt = new Point(0, 0);
            bool canDrag = false;
            box.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (e.ClickCount == 2)      // 双击才打开，单击只准备拖动，防误触
                {
                    canDrag = false;
                    try { Open.Go(it.Path); }
                    catch (Exception ex) { Log.E(ex); }
                    return;
                }
                downPt = e.GetPosition(box);
                canDrag = true;
            };
            // 按住左键拖出去：放到别的区域就搬过去（横条 / 方框都行）
            box.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!canDrag || e.LeftButton != MouseButtonState.Pressed) return;
                Point q = e.GetPosition(box);
                if (Math.Abs(q.X - downPt.X) + Math.Abs(q.Y - downPt.Y) < 9) return;
                canDrag = false;
                try
                {
                    DataObject data = new DataObject(DragFmt, new DragPayload(D, it));
                    DragDrop.DoDragDrop(box, data, DragDropEffects.Move);
                }
                catch (Exception ex) { Log.E(ex); }
            };
            box.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { canDrag = false; e.Handled = true; };
            box.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ContextMenu cm = new ContextMenu();
                Theme.Apply(cm);
                cm.Items.Add(Theme.Item("打开", delegate
                {
                    try { Open.Go(it.Path); } catch { }
                }));
                cm.Items.Add(Theme.Item("移出到桌面", delegate
                {
                    try
                    {
                        if (!File.Exists(it.Path))
                        {
                            D.Items.Remove(it); RebuildItems(); Bar.Refresh(); Store.Save(Bar.D);
                            return;
                        }
                        string dir = Store.Desktop;
                        string target = Path.Combine(dir, Path.GetFileName(it.Path));
                        bool moved = true;
                        if (string.Equals(it.Path, target, StringComparison.OrdinalIgnoreCase))
                        {
                            // 本来就在桌面，只移除记录
                        }
                        else if (File.Exists(target))
                        {
                            FileInfo a = new FileInfo(it.Path), b = new FileInfo(target);
                            if (a.Length == b.Length)
                            {
                                // 桌面已有同一份（大小一致）：只删收纳里的副本，不产生重复文件
                                try { File.Delete(it.Path); } catch { }
                            }
                            else
                            {
                                target = Store.UniquePath(dir, Path.GetFileName(it.Path));
                                moved = Store.MoveFileSafe(it.Path, target);
                            }
                        }
                        else
                        {
                            moved = Store.MoveFileSafe(it.Path, target);
                        }
                        if (!moved) { Log.E(new Exception("移出到桌面失败（目标路径冲突或跨盘复制失败）：" + it.Path)); return; }
                        D.Items.Remove(it);
                        RebuildItems();
                        Bar.Refresh();
                        Store.Save(Bar.D);
                    }
                    catch (Exception ex) { Log.E(ex); }
                }));
                int self = Bar.ZoneIndex(D);
                MenuItem moveTo = Theme.Item("搬到别的区域", null);
                for (int zi = 0; zi < Bar.D.ZC; zi++)
                {
                    int target = zi;
                    if (target == self) continue;
                    moveTo.Items.Add(Theme.Item(Bar.D.Z[target].Name, delegate
                    {
                        D.Items.Remove(it);
                        it.Path = Bar.Win.MoveStage(Bar.D, target, it.Path);
                        Bar.D.Z[target].Items.Add(it);
                        for (int q = 0; q < Bar.D.ZC; q++) Bar.ZV[q].RebuildItems();
                        Bar.Refresh();
                        Store.Save(Bar.D);
                    }));
                }
                cm.Items.Add(moveTo);
                cm.Items.Add(new Separator());
                cm.Items.Add(Theme.Item("从这个区域移除", delegate
                {
                    D.Items.Remove(it);
                    RebuildItems();
                    Bar.Refresh();
                    Store.Save(Bar.D);
                }));
                BarView.Open(cm, box);
            };

            box.MouseEnter += delegate
            {
                box.Background = hoverBrush;
                box.BorderBrush = hotLine;
                box.BorderThickness = new Thickness(1.6);
            };
            box.MouseLeave += delegate
            {
                box.Background = tileBrush;
                box.BorderBrush = plateBrush;
                box.BorderThickness = new Thickness(1);
            };
            return box;
        }

        public ContextMenu BuildContextMenu()
        {
            ContextMenu cm = new ContextMenu();
            Theme.Apply(cm);

            cm.Items.Add(Theme.Disabled(D.Name + "  ·  " + D.Items.Count + " 项"));
            cm.Items.Add(new Separator());

            cm.Items.Add(Theme.Item("改个名字…", delegate
            {
                InputBox box = new InputBox("重命名区域", D.Name);
                box.Owner = Bar.Win;
                if (box.ShowDialog() == true && box.Value != null && box.Value.Trim().Length > 0)
                {
                    D.Name = box.Value.Trim();
                    ApplyLook();
                    Store.Save(Bar.D);
                }
            }));

            cm.Items.Add(Theme.Colors(Bar, this));
            cm.Items.Add(Theme.Opacity(Bar, this));

            cm.Items.Add(new Separator());
            cm.Items.Add(Theme.Item("往里加文件…", delegate
            {
                WinForms.OpenFileDialog ofd = new WinForms.OpenFileDialog();
                ofd.Multiselect = true;
                ofd.Title = "选择要放进「" + D.Name + "」的项目";
                if (ofd.ShowDialog() == WinForms.DialogResult.OK)
                {
                    foreach (string f in ofd.FileNames) Bar.Win.AddItem(Bar.D, Bar.ZoneIndex(D), f);
                    RebuildItems();
                    Bar.Refresh();
                    Store.Save(Bar.D);
                }
            }));

            cm.Items.Add(Theme.Item("自动收桌面图标", delegate
            {
                if (WinForms.MessageBox.Show("按类型把桌面项目分到 图片 / 音视频 / 文本 / 工具 / 常用 五个区域？\n\n认不出类型的会留在桌面原地不动。",
                    "自由收纳", WinForms.MessageBoxButtons.OKCancel) != WinForms.DialogResult.OK) return;
                Bar.Win.AutoCollectDesktop();
            }));

            cm.Items.Add(Theme.Item("打开这个区域的文件夹", delegate
            {
                try
                {
                    string dir = Store.ZoneDir(Bar.D.Id, Bar.ZoneIndex(D), D.Name);
                    Directory.CreateDirectory(dir);
                    Process.Start("explorer.exe", "\"" + dir + "\"");
                }
                catch (Exception ex) { Log.E(ex); }
            }));

            cm.Items.Add(new Separator());
            cm.Items.Add(Theme.Item("恢复高度", delegate
            {
                D.H = 0;
                Bar.Refresh();
                Store.Save(Bar.D);
            }));
            cm.Items.Add(Theme.Item("清空这个区域（图标回桌面）", delegate
            {
                if (WinForms.MessageBox.Show("把「" + D.Name + "」里的 " + D.Items.Count + " 个文件放回桌面？", "自由收纳",
                    WinForms.MessageBoxButtons.OKCancel) != WinForms.DialogResult.OK) return;
                Bar.Win.ReleaseItems(Bar.D, Bar.ZoneIndex(D));
                RebuildItems();
                Bar.Refresh();
                Store.Save(Bar.D);
            }));
            return cm;
        }
    }

// ---------- 横条（唯一一条，内含四个区域） ----------
    class BarView
    {
        // v1.2：拖区域标题换位置
        public const string ZoneDragFmt = "FreeDock_Zone_v1";
        public class ZoneDragPayload
        {
            public BarView Bar;
            public int Index;
            public ZoneDragPayload(BarView b, int i) { Bar = b; Index = i; }
        }

        public const double BAR_H0 = 40;
        public double BAR_H { get { return D == null || D.BarH < 20 ? BAR_H0 : D.BarH; } }
        public const double SPLIT = 16;
        public const double BOTTOM = 12;
        public const double MIN_LEN = 220;
        const double EDGE = 10;

        public BarData D;
        public DockWindow Win;
        public Border Shell;
        Grid Host;
        RowDefinition HeadRow;
        Border BgB, VidB;
        string vidPath;
        TextBlock SigT;
        ImageBrush BgBrush;
        Border ItemsClip;
        Canvas Inner;
        TextBlock NameT, CountT;
        System.Windows.Shapes.Path Chev;
        System.Windows.Shapes.Path ModeIcon;
        Border[] Splits;
        public ZoneView[] ZV;

        public Spring H = new Spring(520, 45, 40);
        public Spring Op = new Spring(460, 38, 0);
        public bool AnimCache;
        public bool Expanded;

        bool dragging, moving, pendingToggle;
        int dragHit;
        Point p0;
        double dpi = 1, len0, wx0, wy0;
        double[] zh0 = new double[1];
        double barH0 = 40;
        Point moveStart;

        // v1.9：取景以「图片上的一个点」为锚，窗口怎么伸缩都钉在同一个位置，不再按像素余量换算
        bool panning;
        Point panStart;
        double panX, panY, panMaxX, panMaxY;      // 由锚点算出来的像素位移（只用来显示/兼容）
        double panNx = double.NaN, panNy = double.NaN;   // 老版本存的相对位置，第一次换算成锚点后就丢掉
        double bgCx = double.NaN, bgCy = double.NaN;     // 取景中心在图片上的归一化坐标（0~1）
        double bgZ = 1;                                  // 背景额外放大倍数，1 = 铺满不放大
        double bgCx0, bgCy0, bgZ0;                       // 拖动/缩放起点
        double lastW, lastH, lastHostW, lastHostH;       // ApplyPan 算出来的显示尺寸，滚轮/拖动都用它
        bool frameLock;                                  // 锁定取景：开着时拖不动、滚不动
        // v1.9：边缘判定统一加宽，横条/方框、展开/收起、放大后都用同一套（以前 7 像素，稍微手抖就抓不到）
        const double edgeGrip = 12;
        const double barBottomGrip = 20;
        const double barTopGrip = 16;
        double bgSW, bgSH;   // 背景图片/视频原始宽高
        bool fitOnce;        // 选完素材后只自动适配一次大小

        public BarView(DockWindow win, BarData d)
        {
            Win = win;
            D = d;
            Build();
            UpdateModeIcon();
            ApplyLook();
            H.Snap(BAR_H);
            HeadRow.Height = new GridLength(Math.Min(BAR_H, BAR_H0));
            Shell.Height = BAR_H;
            Layout();
        }

        public int ZoneIndex(ZoneData z)
        {
            for (int i = 0; i < D.ZC; i++)
                if (ZV[i] != null && ReferenceEquals(ZV[i].D, z)) return i;
            return 0;
        }

        public double InnerWidth { get { return Math.Max(80, D.Length - ZoneView.SIDE * 2); } }

        public int PerRow
        {
            get { return Math.Max(1, (int)Math.Floor((InnerWidth + ZoneView.IGAP) / (ZoneView.ICON + ZoneView.IGAP))); }
        }

        public double SumZones()
        {
            double s = 0;
            for (int i = 0; i < D.ZC; i++) if (ZV[i] != null) s += ZV[i].H;
            return s;
        }

        // v1.3：屏幕上真正还剩多少高度给内容（窗口已经在哪、任务栏多高、缩放多少都算进去）
        public double Room
        {
            get
            {
                double bottom = SystemParameters.WorkArea.Bottom - Win.Top - DockWindow.PAD * 2 - 4;
                return Math.Max(150, bottom - BAR_H);
            }
        }

        public double[] dH;      // 实际显示高度（横条=每区；方框=每行）
        public int dRows;
        public double dGap = SPLIT;   // 横条区域之间的实际间距（屏幕挤的时候会自动收窄）

        // 一个区域最矮也要保证「标题 + 一排图标」，否则图标会整片消失
        double MinDisp(int i)
        {
            ZoneView z = ZV[i];
            int n = (z != null && z.D != null) ? z.D.Items.Count : 0;
            if (n > 0) return ZoneView.TITLE_H + ZoneView.ICON + 6;
            return ZoneView.TITLE_H + 34;
        }

        // v1.3：算一遍「塞进屏幕」的显示高度，横条 / 方框都按比例压缩，缩到最矮也至少留一排图标
        public double FitHeights()
        {
            int zc = Math.Max(1, D.ZC);
            double room = Room;
            if (D.Shape == 1)
            {
                double gap = 10;
                int rows = (zc + 1) / 2;
                if (dH == null || dH.Length < rows + 1) dH = new double[rows + 1];
                double[] rh = new double[rows];
                double[] mn = new double[rows];
                double nat = 0;
                for (int r = 0; r < rows; r++)
                {
                    double h = 0, m = 0;
                    for (int k = 0; k < 2; k++)
                    {
                        int i = r * 2 + k;
                        if (i >= zc || ZV[i] == null) continue;
                        if (ZV[i].H > h) h = ZV[i].H;
                        if (MinDisp(i) > m) m = MinDisp(i);
                    }
                    if (m < ZoneView.TITLE_H + 24) m = ZoneView.TITLE_H + 24;
                    rh[r] = Math.Max(m, h);
                    mn[r] = m;
                    nat += rh[r];
                }
                double g = gap * (rows - 1);
                double k2 = 1;
                if (nat + g + 10 > room && nat > 0)
                {
                    k2 = (room - g - 10) / nat;
                    if (k2 > 1) k2 = 1;
                    if (k2 < 0.35) k2 = 0.35;
                }
                double tot = 0;
                for (int r = 0; r < rows; r++)
                {
                    dH[r] = Math.Max(mn[r], Math.Floor(rh[r] * k2));
                    tot += dH[r];
                }
                dRows = rows;
                // 第二遍：留了「最低一排」之后可能还超，继续只压那些高于最低的区域
                double excess = tot + g + 10 - room;
                if (excess > 0)
                {
                    double slack = 0;
                    for (int r = 0; r < rows; r++) slack += dH[r] - mn[r];
                    if (slack > 1)
                    {
                        double f = 1 - excess / slack;
                        if (f < 0) f = 0;
                        for (int r = 0; r < rows; r++)
                        {
                            double v = mn[r] + (dH[r] - mn[r]) * f;
                            dH[r] = Math.Floor(Math.Max(mn[r], v));
                        }
                    }
                }
                return dHSum(rows) + g + 10;
            }

            if (dH == null || dH.Length < zc) dH = new double[zc];
            // v1.4：横条不再「按比例压高度」（压完会出现「给了 149 高却只画一排」的浪费和半排切割），
            // 改成按整排分配：先按图标数量要够排数，装不下就先收窄区域间距，再不行就砍排数最多那块的一排。
            int[] zr = new int[zc];
            for (int i = 0; i < zc; i++)
            {
                ZoneView z = ZV[i];
                int n = (z != null && z.D != null) ? z.D.Items.Count : 0;
                if (z != null && z.D != null && z.D.H > 10)
                    zr[i] = Math.Max(1, (int)Math.Round((z.D.H - ZoneView.TITLE_H - 6) / (ZoneView.ICON + ZoneView.IGAP)));
                else if (n == 0) zr[i] = 0;
                else
                {
                    int per = (z != null ? z.PerRow : 1);
                    if (per < 1) per = 1;
                    zr[i] = Math.Max(1, (n + per - 1) / per);
                }
            }
            dGap = SPLIT;
            int guard = 0;
            while (guard++ < 500)
            {
                double need = BOTTOM + dGap * (zc - 1);
                for (int i = 0; i < zc; i++) need += RowH(zr[i]);
                if (need <= room) break;
                if (dGap > 6) { dGap -= 2; if (dGap < 6) dGap = 6; continue; }
                int bi = -1, br = 1;
                for (int i = 0; i < zc; i++) if (zr[i] > br) { br = zr[i]; bi = i; }
                if (bi < 0) break;
                zr[bi] = br - 1;
            }
            double tt = 0;
            for (int i = 0; i < zc; i++)
            {
                dH[i] = RowH(zr[i]);
                tt += dH[i];
            }
            return tt + dGap * (zc - 1) + BOTTOM;
        }

        // 一个区域「标题 + n 排图标」到底多高（n=0 就是只有标题的窄条）
        public static double RowH(int rows)
        {
            if (rows <= 0) return ZoneView.TITLE_H + 34;
            return ZoneView.TITLE_H + rows * (ZoneView.ICON + ZoneView.IGAP) + 6;
        }

        double dHSum(int n)
        {
            double s = 0;
            for (int i = 0; i < n && i < dH.Length; i++) s += dH[i];
            return s;
        }

        public double ContentH { get { return FitHeights(); } }

        public double TargetH { get { return Expanded ? BAR_H + ContentH : BAR_H; } }

        void Build()
        {
            int zc = Math.Max(2, D.ZC);
            ZV = new ZoneView[zc];
            Splits = new Border[zc - 1];
            zh0 = new double[zc];
            Shell = new Border();
            Shell.CornerRadius = new CornerRadius(11);
            Shell.BorderThickness = new Thickness(1);
            Shell.ClipToBounds = true;
            Shell.Width = D.Length;
            Shell.Height = BAR_H;

            Shell.PreviewMouseLeftButtonDown += OnDown;
            // v2.0：窗口四周还有一圈 4 像素留白（阴影边），以前点在这一圈上事件到不了 Shell，
            // 用户抓着看得见的边拖，结果一点反应都没有。这里在窗口层兜住，映射成对应的边
            Win.MouseLeftButtonDown += OnPadDown;
            Win.MouseMove += OnPadMove;
            Win.MouseWheel += OnWheel;
            Shell.MouseWheel += OnWheel;
            Shell.MouseMove += OnMove;
            Shell.MouseLeftButtonUp += OnUp;
            Shell.MouseRightButtonUp += OnRight;

            Host = new Grid();
            HeadRow = new RowDefinition { Height = new GridLength(BAR_H) };
            Host.RowDefinitions.Add(HeadRow);
            Host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Shell.Child = Host;

            LinearGradientBrush gloss = new LinearGradientBrush();
            gloss.StartPoint = new Point(0, 0);
            gloss.EndPoint = new Point(0.12, 1);
            gloss.GradientStops.Add(new GradientStop(Color.FromArgb(26, 255, 255, 255), 0));
            gloss.GradientStops.Add(new GradientStop(Color.FromArgb(6, 255, 255, 255), 0.4));
            gloss.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.6));
            gloss.Freeze();
            Host.Background = gloss;

            BgB = new Border();
            BgB.ClipToBounds = true;
            BgB.IsHitTestVisible = false;
            // v1.8：窗口一改大小就重算背景几何，否则收起时量出来的尺寸会被一直沿用，
            // 展开以后图只铺中间一条、两侧露出黑底（用户报的「左右缺失」就是这个）
            BgB.SizeChanged += delegate { ApplyPan(); };
            Host.Children.Add(BgB);
            Grid.SetRow(BgB, 0);
            Grid.SetRowSpan(BgB, 2);

            VidB = new Border();
            VidB.ClipToBounds = true;
            VidB.IsHitTestVisible = false;
            VidB.SizeChanged += delegate { ApplyPan(); };
            Host.Children.Add(VidB);
            Grid.SetRow(VidB, 0);
            Grid.SetRowSpan(VidB, 2);

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            Host.Children.Add(head);
            Grid.SetRow(head, 0);

            NameT = new TextBlock();
            NameT.FontFamily = new FontFamily("Microsoft YaHei UI");
            NameT.FontSize = 13;
            NameT.FontWeight = FontWeights.Medium;
            NameT.VerticalAlignment = VerticalAlignment.Center;
            NameT.TextTrimming = TextTrimming.CharacterEllipsis;
            NameT.Margin = new Thickness(14, 0, 0, 0);
            head.Children.Add(NameT);
            Grid.SetColumn(NameT, 0);

            CountT = new TextBlock();
            CountT.FontFamily = new FontFamily("Consolas");
            CountT.FontSize = 11;
            CountT.VerticalAlignment = VerticalAlignment.Center;
            CountT.Margin = new Thickness(0, 0, 2, 0);
            CountT.Opacity = 0.8;

            SigT = new TextBlock();
            SigT.FontFamily = new FontFamily("Microsoft YaHei UI");
            SigT.FontSize = 10;
            SigT.VerticalAlignment = VerticalAlignment.Center;
            SigT.Margin = new Thickness(0, 0, 8, 0);
            SigT.Opacity = 0.55;
            SigT.Text = Sig.Name;
            SigT.ToolTip = "本程序为 " + Sig.Name + " 专属定制版";

            // v2.0：形态切换从右键搬到标题栏——数字前面一个小图形，四叶草=方框，三横=横条
            ModeIcon = new System.Windows.Shapes.Path();
            ModeIcon.Stroke = Theme.Freeze(Color.FromArgb(190, 255, 255, 255));
            ModeIcon.StrokeThickness = 1.35;
            ModeIcon.StrokeStartLineCap = PenLineCap.Round;
            ModeIcon.StrokeEndLineCap = PenLineCap.Round;
            ModeIcon.Fill = null;                       // 只要形状，不填色，不挡背景
            ModeIcon.Width = 17;
            ModeIcon.Height = 17;
            ModeIcon.Stretch = Stretch.None;
            ModeIcon.HorizontalAlignment = HorizontalAlignment.Center;
            ModeIcon.VerticalAlignment = VerticalAlignment.Center;
            ModeIcon.Margin = new Thickness(0, 0, 7, 0);
            ModeIcon.Opacity = 0.85;
            ModeIcon.Cursor = Cursors.Hand;
            ModeIcon.ToolTip = "点一下切换形态：横条 ↔ 方框";
            ModeIcon.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ToggleShape();
            };
            head.Children.Add(ModeIcon);
            Grid.SetColumn(ModeIcon, 1);

            StackPanel hsp = new StackPanel();
            hsp.Orientation = Orientation.Horizontal;
            hsp.VerticalAlignment = VerticalAlignment.Center;
            // v1.8：横条尾部不再显示署名（只在右键「关于 / 用法」里出现）
            hsp.Children.Add(CountT);
            head.Children.Add(hsp);
            Grid.SetColumn(hsp, 2);

            Chev = new System.Windows.Shapes.Path();
            Chev.Data = Geometry.Parse("M 0,0 L 5,5 L 0,10");
            Chev.StrokeThickness = 1.6;
            Chev.HorizontalAlignment = HorizontalAlignment.Center;
            Chev.VerticalAlignment = VerticalAlignment.Center;
            Chev.RenderTransformOrigin = new Point(0.5, 0.5);
            Chev.RenderTransform = new RotateTransform(0);
            Chev.IsHitTestVisible = false;
            head.Children.Add(Chev);
            Grid.SetColumn(Chev, 3);

            Border rightGrip = new Border();
            rightGrip.Width = 3;
            rightGrip.Height = 18;
            rightGrip.CornerRadius = new CornerRadius(1.5);
            rightGrip.Background = Theme.Freeze(Color.FromArgb(60, 255, 255, 255));
            rightGrip.HorizontalAlignment = HorizontalAlignment.Center;
            rightGrip.VerticalAlignment = VerticalAlignment.Center;
            rightGrip.IsHitTestVisible = false;
            head.Children.Add(rightGrip);
            Grid.SetColumn(rightGrip, 4);

            ItemsClip = new Border();
            ItemsClip.ClipToBounds = true;
            ItemsClip.Background = Brushes.Transparent;
            ItemsClip.Opacity = 0;
            ItemsClip.IsHitTestVisible = false;
            Host.Children.Add(ItemsClip);
            Grid.SetRow(ItemsClip, 1);

            Inner = new Canvas();
            Inner.Background = Brushes.Transparent;
            ItemsClip.Child = Inner;

            for (int i = 0; i < D.ZC; i++)
            {
                ZV[i] = new ZoneView(this, D.Z[i]);
                Inner.Children.Add(ZV[i].Shell);
            }

            for (int i = 0; i < D.ZC - 1; i++)
            {
                int k = i;
                Border sp = new Border();
                sp.Background = Brushes.Transparent;
                sp.Cursor = Cursors.SizeNS;
                sp.ToolTip = "按住左键上下拖：调整这个分隔条上下的两个区域";
                sp.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    StartResize(10 + k, e);
                };
                Border pill = new Border();
                pill.Width = 56;
                pill.Height = 4;
                pill.CornerRadius = new CornerRadius(2);
                pill.Background = Theme.Freeze(Color.FromArgb(64, 255, 255, 255));
                pill.HorizontalAlignment = HorizontalAlignment.Center;
                pill.VerticalAlignment = VerticalAlignment.Center;
                pill.IsHitTestVisible = false;
                sp.Child = pill;
                sp.MouseEnter += delegate
                {
                    pill.Height = 6;
                    pill.Background = Theme.Freeze(Color.FromArgb(120, 255, 255, 255));
                };
                sp.MouseLeave += delegate
                {
                    pill.Height = 4;
                    pill.Background = Theme.Freeze(Color.FromArgb(64, 255, 255, 255));
                };
                Splits[i] = sp;
                Inner.Children.Add(sp);
            }
        }

        public void ApplyLook()
        {
            double k = 0.94;
            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(0.4, 1);
            bg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(238 * k), 30, 33, 41), 0));
            bg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(226 * k), 20, 22, 29), 0.5));
            bg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(236 * k), 22, 24, 31), 1));
            bg.Freeze();
            Shell.Background = bg;
            Shell.BorderBrush = Theme.Freeze(Color.FromArgb(104, 255, 255, 255));

            Brush fg = D.TextMode == 2
                ? (Brush)Theme.Freeze(Color.FromRgb(26, 28, 34))
                : Theme.Freeze(Color.FromRgb(246, 248, 252));
            ApplyBg();
            ApplyVideo();
            NameT.Foreground = fg;
            CountT.Foreground = fg;
            if (SigT != null) SigT.Foreground = fg;
            Chev.Stroke = fg;
            NameT.Text = D.Name;
            int n = 0;
            for (int i = 0; i < D.ZC; i++) if (D.Z[i] != null) n += D.Z[i].Items.Count;
            CountT.Text = n.ToString();
        }

        // ---------- 自定义背景图片 ----------
        public void ApplyBg()
        {
            if (BgB == null) return;
            if (D.Bg == null || D.Bg.Length == 0 || !File.Exists(D.Bg)) { BgB.Background = null; BgB.Child = null; return; }
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bi.UriSource = new Uri(D.Bg);
                bi.EndInit();
                bi.Freeze();
                bgSW = bi.PixelWidth; bgSH = bi.PixelHeight;

                // v1.7：图片放进 Canvas 里的 Image（不用画刷、也不用 RenderTransform），
                // 这样锁定时才能像拖「取景框」一样挪整张图，而且不会被布局裁剪吃掉
                Image im = new Image();
                im.Source = bi;
                im.Stretch = Stretch.Fill;
                im.Opacity = (D.BgOp <= 0 ? 35 : D.BgOp) / 100.0;
                im.IsHitTestVisible = false;
                RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                Canvas cv = new Canvas();
                cv.IsHitTestVisible = false;
                cv.Children.Add(im);
                BgB.Background = null;
                BgB.Child = cv;
                LoadPan();
                ApplyPan();
            }
            catch (Exception ex) { Log.E(ex); BgB.Background = null; BgB.Child = null; }
        }

        // 背景素材按「填满横条」算出的显示尺寸 + 可拖动余量
        void CoverBox(double sw, double sh, double bw, double bh, out double w, out double h, out double ox, out double oy)
        {
            if (bw < 2) bw = D.Length;
            if (bh < 2) bh = Math.Max(24, BAR_H);
            if (sw < 2 || sh < 2) { sw = bw; sh = bh; }
            double k = Math.Max(bw / sw, bh / sh);
            w = Math.Round(sw * k);
            h = Math.Round(sh * k);
            if (w < bw) w = bw;
            if (h < bh) h = bh;
            ox = Math.Max(0, (w - bw) / 2);
            oy = Math.Max(0, (h - bh) / 2);
        }

        void LoadPan()
        {
            panX = 0; panY = 0;
            try
            {
                double t;
                if (double.TryParse(Store.ReadWin("bgcx" + D.Id, ""), NumberStyles.Any, CultureInfo.InvariantCulture, out t)) bgCx = t;
                if (double.TryParse(Store.ReadWin("bgcy" + D.Id, ""), NumberStyles.Any, CultureInfo.InvariantCulture, out t)) bgCy = t;
                if (double.TryParse(Store.ReadWin("bgz" + D.Id, ""), NumberStyles.Any, CultureInfo.InvariantCulture, out t)) bgZ = Math.Max(1, Math.Min(6, t));
                if (double.TryParse(Store.ReadWin("bglock" + D.Id, ""), NumberStyles.Any, CultureInfo.InvariantCulture, out t)) frameLock = t > 0.5;
                // 老配置只有 bgpx/bgpy（相对余量），留着等第一次 ApplyPan 换算成锚点
                if (double.IsNaN(bgCx))
                {
                    if (double.TryParse(Store.ReadWin("bgpx" + D.Id, "0"), NumberStyles.Any, CultureInfo.InvariantCulture, out t)) panNx = t;
                    if (double.TryParse(Store.ReadWin("bgpy" + D.Id, "0"), NumberStyles.Any, CultureInfo.InvariantCulture, out t)) panNy = t;
                }
            }
            catch { }
        }

        public void SavePan()
        {
            try
            {
                Store.WriteWin("bgcx" + D.Id, (double.IsNaN(bgCx) ? 0.5 : bgCx).ToString("0.####", CultureInfo.InvariantCulture));
                Store.WriteWin("bgcy" + D.Id, (double.IsNaN(bgCy) ? 0.5 : bgCy).ToString("0.####", CultureInfo.InvariantCulture));
                Store.WriteWin("bgz" + D.Id, bgZ.ToString("0.###", CultureInfo.InvariantCulture));
                Store.WriteWin("bglock" + D.Id, frameLock ? "1" : "0");
            }
            catch { }
        }

        // 按「图片锚点」摆图：先按铺满×放大倍数算尺寸，再让锚点落在可视区正中，最后夹进边界
        public void ApplyPan()
        {
            try
            {
                Canvas cv = null; FrameworkElement fe = null;
                if (VidB != null && VidB.Child is Canvas && ((Canvas)VidB.Child).Children.Count > 0)
                {
                    cv = (Canvas)VidB.Child; fe = cv.Children[0] as FrameworkElement;
                }
                else if (BgB != null && BgB.Child is Canvas && ((Canvas)BgB.Child).Children.Count > 0)
                {
                    cv = (Canvas)BgB.Child; fe = cv.Children[0] as FrameworkElement;
                }
                if (fe == null || bgSW < 2 || bgSH < 2) return;

                double hostW = (Host != null && Host.ActualWidth > 1) ? Host.ActualWidth : D.Length;
                double hostH = (Host != null && Host.ActualHeight > 1) ? Host.ActualHeight : Math.Max(24, BAR_H);
                if (hostH < BAR_H) hostH = BAR_H;

                double k = Math.Max(hostW / bgSW, hostH / bgSH) * bgZ;
                double w = Math.Round(bgSW * k), h = Math.Round(bgSH * k);
                if (w < hostW) w = hostW;
                if (h < hostH) h = hostH;

                // 第一次：把老配置的「相对余量」换算成锚点。一律按「收起时的横条尺寸」换算，
                // 不跟着当前展开动画的中间尺寸走，否则启动瞬间的尺寸会把取景算歪
                if (double.IsNaN(bgCx))
                {
                    double bw0 = Math.Max(60, D.Length), bh0 = Math.Max(24, BAR_H);
                    double k0 = Math.Max(bw0 / bgSW, bh0 / bgSH) * bgZ;
                    double w0 = bgSW * k0, h0 = bgSH * k0;
                    if (w0 < bw0) w0 = bw0;
                    if (h0 < bh0) h0 = bh0;
                    double lx = (bw0 - w0) / 2 + (double.IsNaN(panNx) ? 0 : panNx) * (w0 - bw0) / 2;
                    double ly = (bh0 - h0) / 2 + (double.IsNaN(panNy) ? 0 : panNy) * (h0 - bh0) / 2;
                    bgCx = (bw0 / 2 - lx) / w0;
                    bgCy = (bh0 / 2 - ly) / h0;
                    panNx = double.NaN; panNy = double.NaN;
                }

                cv.Width = Math.Max(1, hostW);
                cv.Height = Math.Max(1, hostH);
                fe.Width = w; fe.Height = h;
                lastW = w; lastH = h; lastHostW = hostW; lastHostH = hostH;

                double hx = hostW / (2 * w), hy = hostH / (2 * h);   // 锚点合法区间，保证四边不留空
                // 只在「画」的时候夹，绝不改存下来的锚点：一改，展开动画每帧夹一次，
                // 收起后就停在展开时的位置（这就是「缩小后取景跑回默认」的真凶）
                double cx = bgCx, cy = bgCy;
                if (cx < hx) cx = hx;
                if (cx > 1 - hx) cx = 1 - hx;
                if (cy < hy) cy = hy;
                if (cy > 1 - hy) cy = 1 - hy;

                double left = Math.Round(hostW / 2 - cx * w);
                double top = Math.Round(hostH / 2 - cy * h);
                double minL = Math.Round(hostW - w), minT = Math.Round(hostH - h);
                if (left > 0) left = 0; if (left < minL) left = minL;
                if (top > 0) top = 0; if (top < minT) top = minT;
                Canvas.SetLeft(fe, left);
                Canvas.SetTop(fe, top);
                panX = left - (hostW - w) / 2;
                panY = top - (hostH - h) / 2;
                panMaxX = Math.Max(0, (w - hostW) / 2);
                panMaxY = Math.Max(0, (h - hostH) / 2);

                if (Environment.GetEnvironmentVariable("FREEDOCK_BGDIAG") != null)
                {
                    try
                    {
                        File.AppendAllText(Path.Combine(Store.Dir, "_bgdiag.txt"),
                            "apply exp=" + Expanded + " host=" + hostW.ToString("0") + "x" + hostH.ToString("0") +
                            " src=" + bgSW.ToString("0") + "x" + bgSH.ToString("0") +
                            " img=" + w.ToString("0") + "x" + h.ToString("0") +
                            " anchor=" + bgCx.ToString("0.000") + "," + bgCy.ToString("0.000") +
                            " z=" + bgZ.ToString("0.00") +
                            " t=" + left.ToString("0") + "," + top.ToString("0") + "\r\n", Encoding.UTF8);
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log.W("pan: " + ex.Message); }
        }

        // 滚轮在收起态缩放背景：以光标下的那个点为轴，缩放后这一点还在光标下面
        public void ZoomAt(Point p, double mul)
        {
            if (lastW < 2 || lastHostW < 2) { ApplyPan(); if (lastW < 2) return; }
            double nz = Math.Max(1, Math.Min(6, bgZ * mul));
            if (Math.Abs(nz - bgZ) < 0.002) return;
            double px = p.X - lastHostW / 2, py = p.Y - lastHostH / 2;
            double ix = bgCx + px / lastW, iy = bgCy + py / lastH;
            bgZ = nz;
            double k = Math.Max(lastHostW / bgSW, lastHostH / bgSH) * bgZ;
            double w = bgSW * k, h = bgSH * k;
            if (w < lastHostW) w = lastHostW;
            if (h < lastHostH) h = lastHostH;
            bgCx = ix - px / w;
            bgCy = iy - py / h;
            ApplyPan();
            SavePan();
        }

        public bool FrameLock { get { return frameLock; } }
        public void SetFrameLock(bool v) { frameLock = v; SavePan(); }
        public double BgZoom { get { return bgZ; } }

        public bool HasBg
        {
            get
            {
                bool img = D.Bg != null && D.Bg.Length > 0 && File.Exists(D.Bg);
                bool vid = D.BgVid != null && D.BgVid.Length > 0 && File.Exists(D.BgVid);
                return img || vid;
            }
        }

        public double PanX { get { return panX; } }
        public double PanY { get { return panY; } }
        public double PanMaxX { get { return panMaxX; } }
        public double PanMaxY { get { return panMaxY; } }
        public double BgSrcW { get { return bgSW; } }
        public double BgSrcH { get { return bgSH; } }

        public string BgBoxDebug
        {
            get
            {
                try
                {
                    FrameworkElement fe = (BgB != null && BgB.Child is Canvas && ((Canvas)BgB.Child).Children.Count > 0)
                        ? (FrameworkElement)((Canvas)BgB.Child).Children[0]
                        : (VidB != null && VidB.Child is Canvas && ((Canvas)VidB.Child).Children.Count > 0
                            ? (FrameworkElement)((Canvas)VidB.Child).Children[0] : null);
                    string s = "host=" + (BgB == null ? "null" : BgB.ActualWidth.ToString("0") + "x" + BgB.ActualHeight.ToString("0"));
                    if (fe != null)
                    {
                        s += " child=" + fe.ActualWidth.ToString("0") + "x" + fe.ActualHeight.ToString("0") + " vis=" + fe.Visibility;
                        TranslateTransform tt = fe.RenderTransform as TranslateTransform;
                        if (tt != null) s += " t=" + tt.X.ToString("0") + "," + tt.Y.ToString("0");
                    }
                    else s += " child=null";
                    return s;
                }
                catch { return "err"; }
            }
        }

        // v1.9：一条就是「恢复这张图原来的大小」——缩放归 1（铺满不放大）、取景回正中
        public void ResetPan()
        {
            bgZ = 1; bgCx = 0.5; bgCy = 0.5;
            panNx = double.NaN; panNy = double.NaN;
            ApplyPan(); SavePan();
        }


        public void PickBg()
        {
            WinForms.OpenFileDialog ofd = new WinForms.OpenFileDialog();
            ofd.Title = "选一张图片作为横条背景";
            ofd.Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|所有文件|*.*";
            if (ofd.ShowDialog() != WinForms.DialogResult.OK) return;
            D.Bg = ofd.FileName;
            ApplyBg();
            Store.Save(D);
            ResetPan();
            if (Store.FitBg)
            {
                try
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(ofd.FileName);
                    bi.EndInit();
                    Win.FitToAspect(bi.PixelWidth, bi.PixelHeight);
                }
                catch (Exception ex) { Log.E(ex); }
            }
        }

        // ---------- 视频背景 ----------
        public void ApplyVideo()
        {
            if (VidB == null) return;
            try
            {
                if (VidB.Child is Canvas)
                {
                    Canvas oc = (Canvas)VidB.Child;
                    foreach (object ch in oc.Children)
                    {
                        MediaElement om = ch as MediaElement;
                        if (om != null) { try { om.Stop(); om.Close(); } catch { } }
                    }
                    VidB.Child = null;
                }
                if (D.BgVid == null || D.BgVid.Length == 0 || !File.Exists(D.BgVid)) { vidPath = null; return; }
                if (VidB.Child is Canvas && ((Canvas)VidB.Child).Children.Count > 0 && vidPath == D.BgVid)
                {
                    MediaElement cm = ((Canvas)VidB.Child).Children[0] as MediaElement;
                    if (cm != null)
                    {
                        cm.Opacity = (D.BgOp <= 0 ? 35 : D.BgOp) / 100.0;
                        bgSW = cm.NaturalVideoWidth; bgSH = cm.NaturalVideoHeight;
                        ApplyPan();
                        return;
                    }
                }
                vidPath = D.BgVid;
                MediaElement m = new MediaElement();
                m.LoadedBehavior = MediaState.Manual;
                m.UnloadedBehavior = MediaState.Manual;
                m.Stretch = Stretch.Fill;
                m.IsMuted = true;
                m.IsHitTestVisible = false;
                m.Opacity = (D.BgOp <= 0 ? 35 : D.BgOp) / 100.0;
                m.MediaEnded += delegate { try { m.Position = TimeSpan.Zero; m.Play(); } catch { } };
                m.MediaFailed += delegate(object s, ExceptionRoutedEventArgs e) { Log.W("video bg failed: " + e.ErrorException.Message); };
                m.MediaOpened += delegate
                {
                    bgSW = m.NaturalVideoWidth; bgSH = m.NaturalVideoHeight;
                    ApplyPan();
                    // 只在「用户刚选了这段视频」时按比例调一次，启动时不再改用户设好的大小
                    if (fitOnce) { fitOnce = false; Win.FitToAspect(bgSW, bgSH); }
                };
                m.Source = new Uri(D.BgVid);
                Canvas cvv = new Canvas();
                cvv.IsHitTestVisible = false;
                cvv.Children.Add(m);
                VidB.Child = cvv;
                m.Play();
            }
            catch (Exception ex) { Log.E(ex); }
        }

        public void PickVideo()
        {
            WinForms.OpenFileDialog ofd = new WinForms.OpenFileDialog();
            ofd.Title = "选一个本地视频作为横条背景（会循环静音播放）";
            ofd.Filter = "视频|*.mp4;*.wmv;*.avi;*.mov;*.m4v;*.mkv|所有文件|*.*";
            if (ofd.ShowDialog() != WinForms.DialogResult.OK) return;
            D.BgVid = ofd.FileName;
            fitOnce = true;
            ApplyVideo();
            Store.Save(D);
            bgZ = 1; bgCx = 0.5; bgCy = 0.5; panNx = double.NaN; panNy = double.NaN; SavePan();
            if (!(VidB.Child is Canvas))
                WinForms.MessageBox.Show("这个视频系统解不了码（MKV/部分编码常见），换 MP4(WMV/H.264) 试试。",
                    "自由收纳", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
        }

        public void ClearVideo()
        {
            D.BgVid = "";
            ApplyVideo();
            Store.Save(D);
        }

        public void ClearBg()
        {
            D.Bg = "";
            ApplyBg();
            Store.Save(D);
        }

        public void Layout()
        {
            double w = InnerWidth;
            Inner.Width = w;
            double total = FitHeights();

            if (D.Shape == 1)
            {
                // 方框形态：两列排布，行高取该行较高的那个区域，超高按比例压进屏幕
                double gap = 10;
                double cw = (w - gap) / 2;
                int rows = dRows;
                for (int i = 0; i < D.ZC; i++) ZV[i].Shell.Width = cw;
                Inner.Height = total;
                double yy = 0;
                for (int r = 0; r < rows; r++)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        int i = r * 2 + k;
                        if (i >= D.ZC) continue;
                        ZV[i].Shell.Width = cw;
                        ZV[i].Shell.Height = dH[r];
                        Canvas.SetLeft(ZV[i].Shell, k * (cw + gap));
                        Canvas.SetTop(ZV[i].Shell, yy);
                        ZV[i].UpdateViewport();
                    }
                    yy += dH[r] + (r < rows - 1 ? gap : 0);
                }
                for (int i = 0; i < D.ZC - 1; i++) Splits[i].Visibility = Visibility.Collapsed;
                Shell.Width = D.Length;
                return;
            }

            Inner.Height = total;
            for (int i = 0; i < D.ZC - 1; i++) Splits[i].Visibility = Visibility.Visible;

            double y = 0;
            for (int i = 0; i < D.ZC; i++)
            {
                ZV[i].Shell.Width = w;
                ZV[i].Shell.Height = dH[i];
                ZV[i].UpdateViewport();
                Canvas.SetLeft(ZV[i].Shell, 0);
                Canvas.SetTop(ZV[i].Shell, y);
                y += dH[i];
                if (i < D.ZC - 1)
                {
                    Splits[i].Width = w;
                    Splits[i].Height = dGap;
                    Canvas.SetLeft(Splits[i], 0);
                    Canvas.SetTop(Splits[i], y);
                    y += dGap;
                }
            }
            Shell.Width = D.Length;
        }

        public void RebuildAll()
        {
            for (int i = 0; i < D.ZC; i++) if (ZV[i] != null) ZV[i].RebuildItems();
            Refresh();
        }

        public void Refresh()
        {
            Layout();
            ApplyLook();
            H.Set(TargetH);
            Win.Relayout();
            Win.EnsureRender();
            SafePan();
        }

        // v2.0：标题栏那个小图形就是形态开关，方框=四叶草，横条=三横
        void ToggleShape()
        {
            D.Shape = D.Shape == 1 ? 0 : 1;
            UpdateModeIcon();
            Refresh();
            Store.Save(D);
            Win.Relayout();
        }

        void UpdateModeIcon()
        {
            if (ModeIcon == null) return;
            if (D.Shape == 1)
            {
                // 四叶草：四片叶子，只有描边
                GeometryGroup gg = new GeometryGroup();
                gg.Children.Add(new EllipseGeometry(new Point(8.5, 5.6), 3.5, 3.5));
                gg.Children.Add(new EllipseGeometry(new Point(8.5, 11.4), 3.5, 3.5));
                gg.Children.Add(new EllipseGeometry(new Point(5.6, 8.5), 3.5, 3.5));
                gg.Children.Add(new EllipseGeometry(new Point(11.4, 8.5), 3.5, 3.5));
                gg.Freeze();
                ModeIcon.Data = gg;
            }
            else
            {
                ModeIcon.Data = Geometry.Parse("M 3,5 H 14 M 3,8.5 H 14 M 3,12 H 14");
            }
        }

        // 等这一轮布局量完尺寸再算拖动余量
        public void SafePan()
        {
            try
            {
                Win.Dispatcher.BeginInvoke(new Action(delegate { ApplyPan(); }),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
            catch { }
        }

        void HiDiag(string s)
        {
            try { File.AppendAllText(Path.Combine(Store.Dir, "_hitdiag.txt"), DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n", Encoding.UTF8); }
            catch { }
        }

        // 收起态上下抓边：条越矮抓边越窄，否则整条都会被当成抓边，点哪儿都是改大小、点不开
        double Bgrip(bool top)
        {
            double hh = (Shell != null && Shell.ActualHeight > 1) ? Shell.ActualHeight : BAR_H;
            double cap = Math.Max(6, hh * 0.22);
            return Math.Min(top ? barTopGrip : barBottomGrip, cap);
        }

        // 窗口留白圈里的点，换算成「抓的是哪条边」
        int PadHit(Point p)
        {
            double w = D.Length;
            double h = (Shell != null && Shell.ActualHeight > 1) ? Shell.ActualHeight : H.V;
            bool right = p.X >= w, left = p.X <= 0, bottom = p.Y >= h, top = p.Y <= 0;
            if (right && bottom) return 5;
            if (right) return 1;
            if (left) return 2;
            if (bottom) return Expanded ? 3 : 13;
            if (top) return Expanded ? 4 : 14;
            return 0;
        }

        void OnPadDown(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            Point p = e.GetPosition(Shell);
            int hit = PadHit(p);
            if (hit == 0) return;
            if (Environment.GetEnvironmentVariable("FREEDOCK_HITDIAG") != null) HiDiag("pad down hit=" + hit + " p=" + p);
            e.Handled = true;
            StartResize(hit, e);
        }

        void OnPadMove(object s, MouseEventArgs e)
        {
            if (dragging || moving || panning) return;
            int hit = PadHit(e.GetPosition(Shell));
            Cursor c = hit == 0 ? null : CursorFor(hit);
            if (c != null) Win.Cursor = c;
        }

        // ---------- 命中：1右 2左 3下 4上 5右下角 10/11/12 内部分隔条 ----------
        int Hit(Point p)
        {
            double w = D.Length;
            double h = (Shell != null && Shell.ActualHeight > 1) ? Shell.ActualHeight : H.V;
            if (dH == null || dH.Length < Math.Max(1, D.ZC)) FitHeights();
            double edge = edgeGrip;
            bool right = p.X > w - edge;
            bool left = p.X < edge;
            // 最外侧 12 像素永远是「改宽」，不再被内部分隔条抢走（以前横条模式在分隔条那一段抓右边缘没反应）
            if (right)
            {
                if (Expanded && p.Y > h - edge) return 5;
                return 1;
            }
            if (left) return 2;
            // 分隔条：只在离开左右边缘的中间区域判
            if (Expanded && D.Shape != 1)
            {
                double y = p.Y - BAR_H;
                double acc = 0;
                for (int i = 0; i < D.ZC - 1; i++)
                {
                    acc += dH[i];
                    if (y >= acc - 9 && y <= acc + dGap + 9) return 10 + i;
                    acc += dGap;
                }
            }
            // 方框形态：每个区域自己的下沿也能拖（只改这一个区域的高度）
            if (Expanded && D.Shape == 1 && dH != null)
            {
                double yy = BAR_H;
                int rows = dRows > 0 ? dRows : (D.ZC + 1) / 2;
                for (int r = 0; r < rows && r < dH.Length; r++)
                {
                    double bot = yy + dH[r];
                    if (Math.Abs(p.Y - bot) <= 10 && bot < h - 10 && p.X > edge && p.X < w - edge)
                    {
                        int i = r * 2 + (p.X > InnerWidth / 2 ? 1 : 0);
                        if (i >= D.ZC) i = r * 2;
                        return 20 + i;
                    }
                    yy = bot + 10;
                }
            }
            bool bottom = Expanded && p.Y > h - edge;
            bool top = Expanded && p.Y < edge;
            // 收起状态：底边 20 / 顶边 16（锁定后才有顶边，避免和挪窗口打架），条太矮时自动收窄，免得整条都点不开
            bool barBottom = !Expanded && p.Y > h - Bgrip(false) && !right && !left;
            bool barTop = !Expanded && D.Locked && p.Y < Bgrip(true) && !right && !left;
            if (right && bottom) return 5;
            if (right) return 1;
            if (left) return 2;
            if (bottom) return 3;
            if (top) return 4;
            if (barBottom) return 13;
            if (barTop) return 14;
            return 0;
        }

        static Cursor CursorFor(int z)
        {
            if (z == 1 || z == 2) return Cursors.SizeWE;
            if (z == 3 || z == 4) return Cursors.SizeNS;
            if (z >= 10 && z <= 50) return Cursors.SizeNS;
            if (z == 13 || z == 14) return Cursors.SizeNS;
            if (z == 5) return Cursors.SizeNWSE;
            return Cursors.Hand;
        }

        double Dpi()
        {
            try
            {
                PresentationSource ps = PresentationSource.FromVisual(Win);
                if (ps != null && ps.CompositionTarget != null) return ps.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            return 1;
        }

        void OnDown(object s, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            // 标题栏那个形态小图标：点它就是切形态，别当成拖动
            if (ModeIcon != null)
            {
                try
                {
                    Point q = e.GetPosition(ModeIcon);
                    if (q.X >= -2 && q.Y >= -2 && q.X <= ModeIcon.ActualWidth + 2 && q.Y <= ModeIcon.ActualHeight + 2)
                    {
                        e.Handled = true;
                        ToggleShape();
                        return;
                    }
                }
                catch { }
            }

            Point p = e.GetPosition(Shell);
            int hit = Hit(p);

            if (hit != 0)
            {
                e.Handled = true;
                StartResize(hit, e);
                return;
            }

            if (p.Y <= BAR_H)
            {
                e.Handled = true;
                pendingToggle = true;
                if (!D.Locked)
                {
                    moving = true;
                    dpi = Dpi();                    // v3.0：顺手修掉 125% 缩放下拖窗口比鼠标快 1.25 倍
                    if (dpi <= 0.1) dpi = 1;
                    moveStart = Win.PointToScreen(e.GetPosition(Win));
                    wx0 = Win.Left;
                    wy0 = Win.Top;
                    Shell.CaptureMouse();
                }
                else if (!Expanded && HasBg && !frameLock && p.Y > Bgrip(true) + 4 && p.Y < BAR_H - Bgrip(false) - 4)
                {
                    // 收起 + 锁定：在这条横条里挪「取景框」。v1.9 起按图片锚点算，缩放/展开都不会跳回默认
                    panning = true;
                    panStart = e.GetPosition(Shell);
                    bgCx0 = double.IsNaN(bgCx) ? 0.5 : bgCx;
                    bgCy0 = double.IsNaN(bgCy) ? 0.5 : bgCy;
                    bgZ0 = bgZ;
                    Shell.CaptureMouse();
                }
                return;
            }
            // 正文区域：不吞事件，交给图标自己处理（双击打开等）
        }

        void StartResize(int hit, MouseButtonEventArgs e)
        {
            if (Environment.GetEnvironmentVariable("FREEDOCK_HITDIAG") != null) HiDiag("down hit=" + hit + " p=" + e.GetPosition(Shell));
            dragging = true;
            pendingToggle = false;
            dragHit = hit;
            dpi = Dpi();
            if (dpi <= 0.1) dpi = 1;
            p0 = Win.PointToScreen(e.GetPosition(Win));
            len0 = D.Length;
            wx0 = Win.Left;
            wy0 = Win.Top;
            if (dH == null || dH.Length < Math.Max(1, D.ZC)) FitHeights();
            for (int i = 0; i < D.ZC; i++) zh0[i] = (dH != null && i < dH.Length && dH[i] > 1) ? dH[i] : ZV[i].H;

            // v1.3：只把「这次真被拖的那几个区域」钉成固定高度，其它保持自动。
            // 以前拖分隔条会连带整条一起变，现在只有相邻两块互换高度。
            if (hit == 3 || hit == 5) PinZone(D.ZC - 1);
            else if (hit == 13 || hit == 14) { barH0 = BAR_H; }
            else if (hit == 4) PinZone(0);
            else if (hit >= 10 && hit <= 10 + D.ZC - 2)
            {
                int k = hit - 10;
                PinZone(k); PinZone(k + 1);
            }
            else if (hit >= 20 && hit < 20 + D.ZC) PinZone(hit - 20);

            Shell.CaptureMouse();
        }

        void PinZone(int i)
        {
            if (i < 0 || i >= D.ZC || ZV[i] == null) return;
            double h = (dH != null && i < dH.Length && dH[i] > 1) ? dH[i] : ZV[i].H;
            ZV[i].D.H = Math.Max(MinDisp(i), h);
        }

        // v1.9：收起时滚轮 = 上下挪取景（跟拖动一个效果），按住 Ctrl 滚 = 缩放背景
        void OnWheel(object s, MouseWheelEventArgs e)
        {
            try
            {
                if (Expanded || !HasBg) return;
                if (frameLock) { e.Handled = true; return; }
                if (Environment.GetEnvironmentVariable("FREEDOCK_NOWHEEL") != null) return;
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                if (ctrl) ZoomAt(e.GetPosition(Shell), e.Delta > 0 ? 1.12 : 1 / 1.12);
                else
                {
                    if (lastH < 2) ApplyPan();
                    if (lastH < 2) return;
                    bgCy -= Math.Sign(e.Delta) * 26.0 / lastH;
                    ApplyPan();
                    ClampAnchor();
                    ApplyPan();
                    SavePan();
                }
                e.Handled = true;
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // 把存下来的锚点夹回合法范围（只在鼠标松开、滚轮停下这种「尺寸已经定住」的时候做）
        void ClampAnchor()
        {
            if (lastW < 2 || lastH < 2 || lastHostW < 2 || lastHostH < 2) return;
            double hx = lastHostW / (2 * lastW), hy = lastHostH / (2 * lastH);
            if (bgCx < hx) bgCx = hx;
            if (bgCx > 1 - hx) bgCx = 1 - hx;
            if (bgCy < hy) bgCy = hy;
            if (bgCy > 1 - hy) bgCy = 1 - hy;
        }

        void OnMove(object s, MouseEventArgs e)
        {
            if (moving)
            {
                Point now = Win.PointToScreen(e.GetPosition(Win));
                double dx = now.X - moveStart.X, dy = now.Y - moveStart.Y;
                if (Math.Abs(dx) + Math.Abs(dy) > 2)
                {
                    Win.Left = wx0 + dx / dpi;
                    Win.Top = wy0 + dy / dpi;
                    pendingToggle = false;
                }
                return;
            }
            if (!dragging)
            {
                if (panning)
                {
                    Point cur2 = e.GetPosition(Shell);
                    double dx2 = cur2.X - panStart.X, dy2 = cur2.Y - panStart.Y;
                    if (Math.Abs(dx2) + Math.Abs(dy2) > 2)
                    {
                        pendingToggle = false;
                        if (lastW > 2 && lastH > 2)
                        {
                            bgCx = bgCx0 - dx2 / lastW;
                            bgCy = bgCy0 - dy2 / lastH;
                            ApplyPan();
                        }
                    }
                    return;
                }
                Shell.Cursor = CursorFor(Hit(e.GetPosition(Shell)));
                return;
            }

            Point cur = Win.PointToScreen(e.GetPosition(Win));
            ApplyResize(dragHit, (cur.X - p0.X) / dpi, (cur.Y - p0.Y) / dpi);
        }

        // 按住左键 —— 以屏幕坐标为准，窗口同步改大小时不会抖
        public void ApplyResize(int hit, double mdx, double mdy)
        {
            if (Environment.GetEnvironmentVariable("FREEDOCK_HITDIAG") != null) HiDiag("resize hit=" + hit + " dx=" + mdx.ToString("0.0") + " dy=" + mdy.ToString("0.0") + " barH=" + D.BarH + " barH0=" + barH0 + " len0=" + len0);
            Rect wa = SystemParameters.WorkArea;
            // v1.2：不许拖出屏幕（DIP 坐标，跟系统缩放自动对齐）
            double maxRight = wa.Right - 2;
            double maxBottom = wa.Bottom - 2;
            double minLeft = wa.Left;
            double minTop = wa.Top;

            if (hit == 1 || hit == 5)
            {
                double maxLen = Math.Max(MIN_LEN, maxRight - wx0);
                D.Length = Math.Min(Math.Max(MIN_LEN, len0 + mdx), maxLen);
            }

            if (hit == 2)
            {
                double nl = Math.Max(MIN_LEN, len0 - mdx);
                double dl = nl - len0;
                double left = wx0 - dl;
                if (left < minLeft) { dl = wx0 - minLeft; nl = len0 + dl; left = minLeft; }
                D.Length = nl;
                Win.Left = left;
            }

            if (hit == 3 || hit == 5)
            {
                double others = BOTTOM + dGap * (D.ZC - 1);
                for (int i = 0; i < D.ZC - 1; i++) others += ZV[i].H;
                double maxZ = Math.Max(ZV[D.ZC - 1].MinH, (maxBottom - Win.Top - DockWindow.PAD * 2 - 6) - BAR_H - others);
                ZV[D.ZC - 1].D.H = Math.Min(Math.Max(ZV[D.ZC - 1].MinH, zh0[D.ZC - 1] + mdy), maxZ);
            }

            if (hit == 4)
            {
                double nz = Math.Max(ZV[0].MinH, zh0[0] - mdy);
                double newTop = wy0 - (nz - zh0[0]);
                if (newTop < minTop)
                {
                    nz = zh0[0] - (wy0 - minTop);
                    if (nz < ZV[0].MinH) nz = ZV[0].MinH;
                    newTop = minTop;
                }
                ZV[0].D.H = nz;
                Win.Top = newTop;
            }

            if (hit >= 10 && hit <= 10 + D.ZC - 2)
            {
                // 拖内部分隔条：上区域让出多少，下区域就得多少（整条总高不变，不会带着整条一起动）
                int k = hit - 10;
                if (k < 0) k = 0;
                if (k > D.ZC - 2) k = D.ZC - 2;
                double total = zh0[k] + zh0[k + 1];
                double rowH = ZoneView.ICON + ZoneView.IGAP;
                // 只允许「整排」在上下一换：上边多一排，下边就少一排，两边加起来的总高一毫米都不变，
                // 这样拖分隔条永远不会把整条撑大、也不会连带其它区域一起变（这就是「变成整体调整」的根因）
                int rowsK = (int)Math.Round((zh0[k] + mdy - ZoneView.TITLE_H - 6) / rowH);
                int maxRows = (int)Math.Floor((total - ZoneView.TITLE_H - 6 - RowH(1) - 0.01) / rowH) + 1;
                if (rowsK < 1) rowsK = 1;
                if (maxRows < 1) maxRows = 1;
                if (rowsK > maxRows) rowsK = maxRows;
                double nz = RowH(rowsK);
                double nz2 = total - nz;
                if (nz2 < ZoneView.TITLE_H + 34) { nz2 = ZoneView.TITLE_H + 34; nz = total - nz2; }
                ZV[k].D.H = nz;
                ZV[k + 1].D.H = nz2;
            }

            if (hit >= 20 && hit < 20 + D.ZC)
            {
                // 方框形态：拖某个区域的下沿，只改这一个区域的高度
                int i = hit - 20;
                ZV[i].D.H = SnapRows(i, zh0[i] + mdy);
            }

            if (hit == 13)
            {
                // v2.1：收起高度不再卡 96，能一直拉到屏幕底边（想要「一张竖幅壁纸」就拖到底）
                double maxH = Math.Max(BAR_H, maxBottom - Win.Top - DockWindow.PAD * 2);
                double nh = Math.Min(maxH, Math.Max(32, barH0 + mdy));
                if (Math.Abs(nh - D.BarH) > 0.4)
                {
                    D.BarH = nh;
                    HeadRow.Height = new GridLength(Math.Min(BAR_H, BAR_H0));
                    H.Snap(BAR_H);
                    Shell.Height = BAR_H;
                    Shell.Width = D.Length;
                    Layout();
                    Win.Relayout();
                    ApplyPan();      // 高度一变，背景重新按新长宽铺满
                }
                return;
            }

            if (hit == 14)
            {
                // 收起状态拖顶边：底边钉住不动，整条往上/往下长（上限到屏幕顶边）
                double bottomFix = wy0 + (barH0 + DockWindow.PAD * 2);
                double maxH2 = Math.Max(BAR_H, bottomFix - minTop - DockWindow.PAD * 2);
                double nh = Math.Min(maxH2, Math.Max(32, barH0 - mdy));
                if (Math.Abs(nh - D.BarH) > 0.4)
                {
                    double bottomY = wy0 + (barH0 + DockWindow.PAD * 2);
                    D.BarH = nh;
                    HeadRow.Height = new GridLength(Math.Min(BAR_H, BAR_H0));
                    H.Snap(BAR_H);
                    Shell.Height = BAR_H;
                    Shell.Width = D.Length;
                    Layout();
                    Win.Relayout();
                    double newTop = bottomY - (BAR_H + DockWindow.PAD * 2);
                    if (newTop < minTop) newTop = minTop;
                    Win.Top = newTop;
                    ApplyPan();
                }
                return;
            }

            // 兜底：整条既不许出右边界，也不许出下边界（高度靠 FitHeights 自动压进屏幕）
            if (Win.Left + D.Length > maxRight) D.Length = Math.Max(MIN_LEN, maxRight - Win.Left);
            if (Win.Left < minLeft) Win.Left = minLeft;
            if (Win.Top < minTop) Win.Top = minTop;

            H.Snap(BAR_H + ContentH);
            Shell.Height = H.V;
            Layout();
            Win.Relayout();
        }

        // 高度按整排取整，拖动时一格一格走，不会出现「拖了半天没反应」
        double SnapRows(int i, double want)
        {
            double rowH = ZoneView.ICON + ZoneView.IGAP;
            double minH = MinDisp(i);
            if (want < minH) want = minH;
            int fit = (int)Math.Round((want - ZoneView.TITLE_H - 6) / rowH);
            if (fit < 1) fit = 1;
            return ZoneView.TITLE_H + fit * rowH + 6;
        }

        public void TestBegin(int hit)
        {
            dpi = 1;
            len0 = D.Length;
            wx0 = Win.Left;
            wy0 = Win.Top;
            for (int i = 0; i < D.ZC; i++) zh0[i] = ZV[i].H;
            if (hit == 3 || hit == 5) { if (ZV[D.ZC - 1].D.H <= 10) ZV[D.ZC - 1].D.H = zh0[D.ZC - 1]; }
            else if (hit == 13) { barH0 = BAR_H; }
            else if (hit == 4) { if (ZV[0].D.H <= 10) ZV[0].D.H = zh0[0]; }
            else if (hit >= 10 && hit <= 10 + D.ZC - 2)
            {
                int k = hit - 10;
                if (ZV[k].D.H <= 10) ZV[k].D.H = zh0[k];
                if (ZV[k + 1].D.H <= 10) ZV[k + 1].D.H = zh0[k + 1];
            }
        }

        void OnUp(object s, MouseButtonEventArgs e)
        {
            if (moving)
            {
                moving = false;
                if (Shell.IsMouseCaptured) Shell.ReleaseMouseCapture();
                Win.SnapToOthers();
                Store.WriteWin(Store.PKey("winx"), ((int)Win.Left).ToString());
                Store.WriteWin(Store.PKey("winy"), ((int)Win.Top).ToString());
                if (pendingToggle) Toggle();
                pendingToggle = false;
                return;
            }
            if (dragging)
            {
                dragging = false;
                if (Shell.IsMouseCaptured) Shell.ReleaseMouseCapture();
                Store.WriteWin(Store.PKey("winx"), ((int)Win.Left).ToString());
                Store.WriteWin(Store.PKey("winy"), ((int)Win.Top).ToString());
                Store.Save(D);
                return;
            }
            if (panning)
            {
                panning = false;
                if (Shell.IsMouseCaptured) Shell.ReleaseMouseCapture();
                if (pendingToggle) { pendingToggle = false; Toggle(); return; }
                ClampAnchor();
                ApplyPan();
                SavePan();
                return;
            }
            if (pendingToggle)
            {
                pendingToggle = false;
                Toggle();
            }
        }


        public void Toggle()
        {
            Expanded = !Expanded;
            H.Set(TargetH);
            Op.Snap(Expanded ? 1 : 0);
            ItemsClip.IsHitTestVisible = Expanded;
            RotateTransform rt = Chev.RenderTransform as RotateTransform;
            if (rt != null) rt.Angle = Expanded ? 90 : 0;
            if (!AnimCache)
            {
                BitmapCache bc = new BitmapCache();
                bc.RenderAtScale = 1;
                bc.EnableClearType = false;
                Inner.CacheMode = bc;
                AnimCache = true;
                
            }
            Win.Relayout();
            Win.EnsureRender();
        }

        public void ItemsClipSet()
        {
            ItemsClip.Opacity = Op.V;
            ItemsClip.IsHitTestVisible = Expanded;
        }

        public bool Step(double dt)
        {
            bool busy = false;
            if (H.Step(dt)) busy = true;
            if (Op.Step(dt)) busy = true;
            if (H.V < 0) { H.V = 0; H.Vel = 0; }
            if (Op.V < 0) { Op.V = 0; Op.Vel = 0; }
            if (Op.V > 1) { Op.V = 1; Op.Vel = 0; }
            double hv = Math.Max(0, H.V);
            if (Math.Abs(Shell.Height - hv) > 0.15) Shell.Height = hv;
            if (Math.Abs(ItemsClip.Opacity - Op.V) > 0.01) ItemsClip.Opacity = Op.V;
            if (!busy && AnimCache)
            {
                Inner.CacheMode = null;
                AnimCache = false;
                for (int i = 0; i < D.ZC; i++) ZV[i].ApplyLook();
            }
            return busy;
        }

        public static void Open(ContextMenu cm, UIElement target)
        {
            try
            {
                ContextMenuService.SetPlacement(target, PlacementMode.Mouse);
                cm.PlacementTarget = target;
                cm.Placement = PlacementMode.Mouse;
                cm.IsOpen = true;
            }
            catch (Exception ex) { Log.E(ex); }
        }

        void OnRight(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            try { Open(BuildContextMenu(), Shell); }
            catch (Exception ex)
            {
                Log.E(ex);
                WinForms.MessageBox.Show("菜单打开失败：" + ex.Message, "自由收纳");
            }
        }

        public ContextMenu BuildContextMenu()
        {
            ContextMenu cm = new ContextMenu();
            Theme.Apply(cm);

            int total = 0;
            for (int i = 0; i < D.ZC; i++) total += D.Z[i].Items.Count;
            cm.Items.Add(Theme.Disabled(D.Name + "  ·  " + total + " 项  ·  " + D.ZC + " 个区域"));
            cm.Items.Add(new Separator());

            cm.Items.Add(Theme.Item(D.Locked ? "位置：锁定" : "位置：打开", delegate
            {
                D.Locked = !D.Locked;
                Store.Save(D);
            }));
            cm.Items.Add(Theme.Tip("锁定后拖标题 = 挪背景取景；滚轮上下挪，Ctrl+滚轮缩放"));

            cm.Items.Add(Theme.Item("重命名", delegate { Win.RenameBar(this); }));

            MenuItem txt = Theme.Item("文字颜色", null);
            txt.Items.Add(Theme.Item("自动", delegate
            {
                D.TextMode = 0;
                ApplyLook(); for (int i = 0; i < D.ZC; i++) ZV[i].ApplyLook(); Store.Save(D);
            }));
            txt.Items.Add(Theme.Item("浅色字", delegate
            {
                D.TextMode = 1;
                ApplyLook(); for (int i = 0; i < D.ZC; i++) ZV[i].ApplyLook(); Store.Save(D);
            }));
            txt.Items.Add(Theme.Item("深色字", delegate
            {
                D.TextMode = 2;
                ApplyLook(); for (int i = 0; i < D.ZC; i++) ZV[i].ApplyLook(); Store.Save(D);
            }));
            cm.Items.Add(txt);

            cm.Items.Add(Theme.Item("换背景图", delegate { PickBg(); }));
            MenuItem bgop = Theme.Item("背景浓淡", null);
            int[] ops = new int[] { 20, 35, 55, 80 };
            foreach (int op in ops)
            {
                int o = op;
                bgop.Items.Add(Theme.Item(o + "%", delegate { D.BgOp = o; ApplyBg(); Store.Save(D); }));
            }
            cm.Items.Add(bgop);
            cm.Items.Add(Theme.Item("去掉背景图", delegate { ClearBg(); }));
            cm.Items.Add(Theme.Item("换背景视频", delegate { PickVideo(); }));
            cm.Items.Add(Theme.Item("去掉背景视频", delegate { ClearVideo(); }));
            cm.Items.Add(Theme.Item("背景：原图大小", delegate { ResetPan(); }));
            cm.Items.Add(Theme.Item("锁定取景：" + (frameLock ? "开" : "关"), delegate
            {
                SetFrameLock(!frameLock);
            }));

            // v1.6 新增：背景自适应、窗口吸附、多开
            cm.Items.Add(Theme.Item("背景适配：" + (Store.FitBg ? "开" : "关"), delegate
            {
                Store.FitBg = !Store.FitBg;
                WinForms.MessageBox.Show(Store.FitBg
                    ? "开了：选背景后，先把收纳大小调成素材的宽高比，画面刚好填满不拉伸。"
                    : "关了：选背景后，收纳大小保持你手动调的尺寸。",
                    "自由收纳", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            }));

            cm.Items.Add(Theme.Item("窗口吸附：" + (Store.SnapOn ? "开" : "关"), delegate { Store.SnapOn = !Store.SnapOn; }));

            cm.Items.Add(Theme.Item("多开收纳 " + Program.RunningCount() + "/7", delegate
            {
                if (Program.RunningCount() >= 7)
                {
                    WinForms.MessageBox.Show("已经开到 7 个了，这是上限。\n\n先关掉一两个再开，别把机器拖垮。",
                        "自由收纳  ·  多开上限", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                    return;
                }
                WinForms.DialogResult dr = WinForms.MessageBox.Show(
                    "额外开启自由收纳将额外占用运行，开启越多占用越高，低配置用户不建议，量力而为。\n\n确定要再开一个吗？",
                    "自由收纳  ·  多开提醒", WinForms.MessageBoxButtons.OKCancel, WinForms.MessageBoxIcon.Warning);
                if (dr != WinForms.DialogResult.OK) return;
                Program.SpawnExtra();
            }));

            cm.Items.Add(Theme.Item("换软件图标", delegate { Win.PickIcon(); }));

            cm.Items.Add(new Separator());
            cm.Items.Add(Theme.Item("新建区域", delegate { Win.NewZone(); }));
            cm.Items.Add(Theme.Item("图标放回桌面", delegate { Win.ReleaseAll(); }));

            // v1.3：一次把八个区域的不透明度统一调好，不用一个一个点
            MenuItem allOp = Theme.Item("区域透明度", null);
            int[] aops = new int[] { 30, 50, 70, 90, 100 };
            foreach (int o in aops)
            {
                int oo = o;
                allOp.Items.Add(Theme.Item(oo + "%", delegate { Win.SetAllOpacity(oo); }));
            }
            cm.Items.Add(allOp);

            cm.Items.Add(Theme.Item(Store.RenderMode == "cpu"
                ? "渲染：核显"
                : "渲染：独显", delegate
            {
                bool toCpu = Store.RenderMode != "cpu";
                Store.SetRenderMode(toCpu ? "cpu" : "gpu");
                Store.ApplyRenderMode();
                try { Win.RebuildView(); } catch (Exception ex) { Log.E(ex); }
                WinForms.MessageBox.Show(toCpu
                        ? "已切到 A 核显（CPU 软件渲染）。\n\n★ 需要重启「自由收纳」才彻底生效。\n现在窗口还在用切换前的模式在画，关掉重开就行。"
                        : "已切到 G 显卡（GPU 硬件渲染）。\n\n★ 需要重启「自由收纳」才彻底生效。\n现在窗口还在用切换前的模式在画，关掉重开就行。",
                    "自由收纳  ·  需重启", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            }));

            cm.Items.Add(Theme.Item("窗口置顶：" + (Win.Topmost ? "开" : "关"), delegate
            {
                Win.Topmost = !Win.Topmost;
                Store.WriteWin("ontop", Win.Topmost ? "1" : "0");
            }));

            // v2.0：形态切换已搬到标题栏那个小图形上（四叶草 / 三横），菜单里不再放

            cm.Items.Add(new Separator());
            cm.Items.Add(Theme.Item("恢复高度", delegate
            {
                for (int i = 0; i < D.ZC; i++) D.Z[i].H = 0;
                Refresh();
                Store.Save(D);
            }));
            cm.Items.Add(Theme.Item("恢复宽度", delegate
            {
                D.Length = 430;
                Refresh();
                Store.Save(D);
            }));

            cm.Items.Add(new Separator());
            cm.Items.Add(Theme.Item("关于", delegate
            {
                WinForms.MessageBox.Show(
                    "自由收纳  ·  " + Sig.Name + " 专属定制版  ·  版本 v3.0（最终版）\n" +
                    "渲染：" + (Store.RenderMode == "cpu" ? "A 核显（CPU 软件渲染）" : "G 显卡（GPU 硬件渲染）")
                    + "（切换后需重启程序）\n\n" +
                    "【怎么用】\n" +
                    "· 点一下标题：收起 / 展开\n" +
                    "· 按住标题拖：整体挪位置（锁定后不能挪）\n" +
                    "· 锁定后、收起时按住标题拖：拖的是背景取景框，滚轮上下挪，Ctrl+滚轮缩放，松手就定住\n" +
                    "· 取景是钉在图上某个点的：展开再收起、改高改宽，画面都不会跳回默认\n" +
                    "· 右键「背景恢复原图大小」：缩放归 1、取景回正中\n" +
                    "· 右键「锁定取景」：把当前画面钉死，拖不动也滚不动\n" +
                    "· 按住左键拖四条边：改整条的宽、高（判定区加宽到 12 像素，横条 / 方框、展开 / 收起都能拖）\n" +
                    "· 横条形态：拖区域之间的分隔条，上面的让多少下面的就得多少\n" +
                    "· 方框形态：拖某个区域的下沿，只改这一个区域的高度\n" +
                    "· 拖区域标题（左边竖条那块）：跟另一个区域换位置\n" +
                    "· 图标：双击打开（单击不会打开，防误触）\n" +
                    "· 图标：按住左键拖到任意位置，松手就插到那一格；拖到别的区域就搬过去\n" +
                    "· 区域里滚一下滚轮：翻一排\n" +
                    "· 桌面的文件直接拖进区域：收进来（文件夹也能收，会整个搬走）\n\n" +
                    "【右键】\n" +
                    "· 空白处：改名字、文字颜色、背景图 / 视频、背景自动适配、窗口吸附、多开、新建区域、区域透明度、置顶、渲染模式、全部放回桌面\n" +
                    "· 区域上：改名、颜色、透明度、加文件、自动收桌面图标、打开这个区域的文件夹、清空\n" +
                    "· 图标上：打开、搬到别的区域、移出到桌面\n\n" +
                    "【渲染模式】\n" +
                    "· G 显卡：默认，动画最顺，用显卡硬件加速\n" +
                    "· A 核显：改成软件渲染，不吃显卡，远程桌面 / 老机器更稳\n" +
                    "· 切换后必须重启「自由收纳」才彻底生效\n\n" +
                    "【小提示】\n" +
                    "· 「图标全部放回桌面」万一有文件找不到，会留在收纳里等你处理，不会丢\n" +
                    "· 收纳目录按区域名字建，打开就能看到是哪个区的：\n  " + Store.StorageDir + "\n\n" +
                    "配置：" + Store.Dir, "自由收纳");
            }));
            cm.Items.Add(Theme.Item("退出", delegate { Win.Close(); }));
            return cm;
        }
    }

    // ---------- 所有者印记（混淆存储，配置文件里看不到明文） ----------
    static class Sig
    {
        public const string Name = "良辰";
        const string Owner = "良辰|FREEDOCK-2026";
        static readonly byte[] Key = Encoding.UTF8.GetBytes("LC#FreeDock#2026#Personal#Key");

        public static string Enc(string plain)
        {
            byte[] pb = Encoding.UTF8.GetBytes(plain);
            for (int i = 0; i < pb.Length; i++)
                pb[i] = (byte)(pb[i] ^ Key[i % Key.Length] ^ (byte)((i * 31 + 7) & 0xFF));
            return Convert.ToBase64String(pb);
        }

        public static string Dec(string code)
        {
            try
            {
                byte[] pb = Convert.FromBase64String(code);
                for (int i = 0; i < pb.Length; i++)
                    pb[i] = (byte)(pb[i] ^ Key[i % Key.Length] ^ (byte)((i * 31 + 7) & 0xFF));
                return Encoding.UTF8.GetString(pb);
            }
            catch { return ""; }
        }

        public static bool Verify(BarData b)
        {
            string s = (b == null || b.Sig == null) ? "" : Dec(b.Sig);
            return s == Owner;
        }

        public static void Stamp(BarData b) { if (b != null) b.Sig = Enc(Owner); }
    }

    // ---------- 主窗口 ----------
    class DockWindow : Window
    {
        public BarData D;
        BarView view;
        Canvas root;
        bool rendering;
        Stopwatch watch = new Stopwatch();
        double lastMs;
        WinForms.NotifyIcon tray;

        static bool Transparent = Array.IndexOf(Environment.GetCommandLineArgs(), "--transparent") >= 0;
        public static double PAD { get { return Transparent ? 24 : 4; } }
        public static bool Silent;              // 自测模式：不弹任何对话框

        public DockWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = Transparent;
            Background = Transparent ? Brushes.Transparent : (Brush)new SolidColorBrush(Color.FromRgb(20, 22, 29));
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Title = "自由收纳";
            Topmost = Store.ReadWin("ontop", "0") == "1";
            UseLayoutRounding = false;
            SnapsToDevicePixels = false;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            D = Store.Load();

            root = new Canvas();
            Content = root;
            view = new BarView(this, D);
            root.Children.Add(view.Shell);
            Canvas.SetLeft(view.Shell, PAD);
            Canvas.SetTop(view.Shell, PAD);

            double lx = 90, ly = 90, t;
            bool hasPos = double.TryParse(Store.ReadWin(Store.PKey("winx"), ""), out t);
            if (hasPos) lx = t;
            else if (Store.Inst > 1) { lx = 90 + 46 * (Store.Inst - 1); ly = 90 + 40 * (Store.Inst - 1); }
            if (double.TryParse(Store.ReadWin(Store.PKey("winy"), ""), out t)) ly = t;
            Rect wa = SystemParameters.WorkArea;
            if (D.Length > wa.Width - 12) D.Length = Math.Max(BarView.MIN_LEN, wa.Width - 12 - PAD * 2);
            if (lx > wa.Right - 120) lx = Math.Max(wa.Left, wa.Right - 320);
            if (ly > wa.Bottom - 80) ly = Math.Max(wa.Top, wa.Bottom - 200);
            if (lx < wa.Left) lx = wa.Left;
            if (ly < wa.Top) ly = wa.Top;
            if (lx + D.Length + PAD * 2 > wa.Right) lx = Math.Max(wa.Left, wa.Right - D.Length - PAD * 2);
            Left = lx;
            Top = ly;
            WindowStartupLocation = WindowStartupLocation.Manual;

            Loaded += delegate
            {
                Width = D.Length + PAD * 2;
                Height = view.H.T + PAD * 2;
                view.Layout();
                SetupTray();
                watch.Start();
                lastMs = watch.Elapsed.TotalMilliseconds;
            };
        }

        // ---------- v1.7：软件图标可自定义 ----------
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        public static string IconPath { get { return Store.ReadWin("icon", ""); } }

        public void PickIcon()
        {
            WinForms.OpenFileDialog ofd = new WinForms.OpenFileDialog();
            ofd.Title = "选一张图当软件图标（方图最好，png/ico 都行）";
            ofd.Filter = "图标 / 图片|*.ico;*.png;*.jpg;*.jpeg;*.bmp|所有文件|*.*";
            if (ofd.ShowDialog() != WinForms.DialogResult.OK) return;
            try
            {
                Store.EnsureDirs();
                // v1.8：不管选的是 png 还是 ico，一律转成真正的 .ico。
                // Windows 的快捷方式只认 .ico，直接把 png 写进 IconLocation 会显示成白纸图标
                string dst = Path.Combine(Store.Dir, "软件图标.ico");
                MakeIco(ofd.FileName, dst);
                Store.WriteWin("icon", dst);
                ApplyIcon();
                WinForms.MessageBox.Show("图标已换好。\n\n托盘、窗口左上角、桌面快捷方式都跟着变；想换回来再点一次这个菜单选别的图。",
                    "自由收纳  ·  换图标", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log.E(ex);
                WinForms.MessageBox.Show("换图标失败：" + ex.Message, "自由收纳", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
            }
        }

        public void ApplyIcon()
        {
            string p = IconPath;
            // v1.8：老配置里存的是 png，Windows 快捷方式只认 ico —— 发现是图片就顺手转一份
            if (p != null && p.Length > 0 && File.Exists(p) && !p.ToLower().EndsWith(".ico"))
            {
                try
                {
                    string ico = Path.Combine(Store.Dir, "软件图标.ico");
                    MakeIco(p, ico);
                    Store.WriteWin("icon", ico);
                    p = ico;
                }
                catch (Exception ex) { Log.W("icon convert: " + ex.Message); }
            }
            if (p != null && p.Length > 0 && File.Exists(p))
            {
                try { Icon = BitmapFrame.Create(new Uri(p), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); }
                catch (Exception ex) { Log.W("icon frame: " + ex.Message); }
                if (tray != null)
                {
                    try { tray.Icon = IconFromFile(p); } catch (Exception ex) { Log.W("icon tray: " + ex.Message); }
                }
            }
            // 桌面快捷方式的图标一并改掉（exe 自身图标改不了，快捷方式可以）
            try
            {
                string lnk = Path.Combine(Store.Desktop, "自由收纳.lnk");
                if (File.Exists(lnk) && p != null && p.Length > 0 && File.Exists(p))
                {
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    object sh = Activator.CreateInstance(t);
                    object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                    sc.GetType().InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { p + ",0" });
                    sc.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                }
                else if (File.Exists(lnk))
                {
                    // v1.8：没有自定义图标时把 IconLocation 清空，让快捷方式直接用 exe 里的狗狗图标
                    Type t2 = Type.GetTypeFromProgID("WScript.Shell");
                    object sh2 = Activator.CreateInstance(t2);
                    object sc2 = t2.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh2, new object[] { lnk });
                    sc2.GetType().InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc2, new object[] { ",0" });
                    sc2.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc2, null);
                }
            }
            catch (Exception ex) { Log.W("shortcut icon: " + ex.Message); }
        }

        static Drawing.Icon IconFromFile(string p)
        {
            if (p.ToLower().EndsWith(".ico")) return new Drawing.Icon(p);
            using (Drawing.Bitmap bmp = new Drawing.Bitmap(p))
            using (Drawing.Bitmap small = new Drawing.Bitmap(bmp, new Drawing.Size(32, 32)))
            {
                IntPtr h = small.GetHicon();
                try { return (Drawing.Icon)Drawing.Icon.FromHandle(h).Clone(); }
                finally { DestroyIcon(h); }
            }
        }

        // v1.8：把任意图片打包成多尺寸 .ico（16/24/32/48/64/128/256），透明底保留
        static void MakeIco(string src, string icoPath)
        {
            int[] sizes = new int[] { 16, 24, 32, 48, 64, 128, 256 };
            byte[][] blobs = new byte[sizes.Length][];
            using (Drawing.Image img = Drawing.Image.FromFile(src))
            {
                for (int i = 0; i < sizes.Length; i++)
                {
                    int s = sizes[i];
                    using (Drawing.Bitmap bmp = new Drawing.Bitmap(s, s, Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
                        {
                            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.HighQuality;
                            g.Clear(Drawing.Color.Transparent);
                            g.DrawImage(img, 0, 0, s, s);
                        }
                        using (MemoryStream ms = new MemoryStream())
                        {
                            bmp.Save(ms, Drawing.Imaging.ImageFormat.Png);
                            blobs[i] = ms.ToArray();
                        }
                    }
                }
            }
            using (FileStream fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((ushort)1); bw.Write((ushort)32);
                    bw.Write((uint)blobs[i].Length);
                    bw.Write((uint)offset);
                    offset += blobs[i].Length;
                }
                for (int i = 0; i < sizes.Length; i++) bw.Write(blobs[i]);
            }
        }

        public void SetupTray()
        {
            try
            {
                tray = new WinForms.NotifyIcon();
                tray.Icon = Drawing.SystemIcons.Application;
                try
                {
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    Drawing.Icon appIcon = Drawing.Icon.ExtractAssociatedIcon(exe);
                    if (appIcon != null) tray.Icon = appIcon;
                }
                catch { }
                tray.Text = "自由收纳";
                tray.Visible = true;
                ApplyIcon();
                WinForms.ContextMenuStrip m = new WinForms.ContextMenuStrip();
                m.Items.Add("显示 / 隐藏", null, delegate
                {
                    if (Visibility == Visibility.Visible) Hide(); else { Show(); Activate(); }
                });
                m.Items.Add("展开 / 收起", null, delegate { view.Toggle(); });
                m.Items.Add("置顶开关", null, delegate
                {
                    Topmost = !Topmost;
                    Store.WriteWin("ontop", Topmost ? "1" : "0");
                });
                m.Items.Add("退出", null, delegate { Close(); });
                tray.ContextMenuStrip = m;
                tray.DoubleClick += delegate
                {
                    if (Visibility == Visibility.Visible) Hide(); else { Show(); Activate(); }
                };
            }
            catch (Exception ex) { Log.E(ex); }
        }

        protected override void OnClosed(EventArgs e)
        {
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            base.OnClosed(e);
            if (System.Windows.Application.Current != null) System.Windows.Application.Current.Shutdown();
        }

        public void Relayout()
        {
            double w = D.Length + PAD * 2;
            double hv = Math.Max(view.H.V, view.H.T);
            double h = hv + PAD * 2;
            Rect wa3 = SystemParameters.WorkArea;
            if (Left + w > wa3.Right) w = Math.Max(120, wa3.Right - Left);
            if (Top + h > wa3.Bottom) h = Math.Max(80, wa3.Bottom - Top);
            if (double.IsNaN(Width) || Math.Abs(Width - w) > 0.5) Width = w;
            if (double.IsNaN(Height) || Math.Abs(Height - h) > 0.5) Height = h;
            EnsureRender();
        }

        // v1.6：按背景素材的宽高比把整条收纳调成一样的比例，画面刚好填满不拉伸
        public void FitToAspect(double aw, double ah)
        {
            if (!Store.FitBg || aw < 2 || ah < 2) return;
            try
            {
                double h = (D == null || D.BarH < 20 ? 40 : D.BarH) + view.FitHeights() + PAD * 2;
                Rect wa = SystemParameters.WorkArea;
                double want = Math.Round(h * aw / ah);
                double maxLen = Math.Max(BarView.MIN_LEN, wa.Width * 0.94);
                if (want < BarView.MIN_LEN) want = BarView.MIN_LEN;
                if (want > maxLen) want = maxLen;
                D.Length = want;
                double w = D.Length + PAD * 2;
                if (Left + w > wa.Right) Left = Math.Max(wa.Left, wa.Right - w);
                if (Top + h > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - h);
                view.Layout();
                Relayout();
                Store.Save(D);
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // v1.6：多开时两条边靠近就自动贴上去并排拼起来（右键可关）
        public void SnapToOthers()
        {
            if (!Store.SnapOn) return;
            try
            {
                IntPtr self = new WindowInteropHelper(this).Handle;
                double sx = 1, sy = 1;
                PresentationSource src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    Matrix m = src.CompositionTarget.TransformFromDevice;
                    sx = m.M11; sy = m.M22;
                }
                List<Rect> others = Program.OtherRects(self, sx, sy);
                if (others.Count == 0) return;
                Rect me = new Rect(Left, Top, ActualWidth, ActualHeight);
                const double TOL = 26;
                double dx = 0, dy = 0;
                bool hasX = false, hasY = false;
                foreach (Rect o in others)
                {
                    if (!hasX)
                    {
                        if (Math.Abs(me.Left - o.Right) <= TOL) { dx = o.Right - me.Left; hasX = true; }
                        else if (Math.Abs(me.Right - o.Left) <= TOL) { dx = o.Left - me.Right; hasX = true; }
                        else if (Math.Abs(me.Left - o.Left) <= TOL) { dx = o.Left - me.Left; hasX = true; }
                    }
                    if (!hasY)
                    {
                        if (Math.Abs(me.Top - o.Top) <= TOL) { dy = o.Top - me.Top; hasY = true; }
                        else if (Math.Abs(me.Top - o.Bottom) <= TOL) { dy = o.Bottom - me.Top; hasY = true; }
                        else if (Math.Abs(me.Bottom - o.Top) <= TOL) { dy = o.Top - me.Bottom; hasY = true; }
                    }
                    if (hasX && hasY) break;
                }
                if (hasX) Left = me.Left + dx;
                if (hasY) Top = me.Top + dy;
            }
            catch (Exception ex) { Log.E(ex); }
        }

        public void EnsureRender()
        {
            if (rendering) return;
            rendering = true;
            CompositionTarget.Rendering += Tick;
        }

        void Tick(object s, EventArgs e)
        {
            double now = watch.Elapsed.TotalMilliseconds;
            double dt = (now - lastMs) / 1000.0;
            lastMs = now;
            if (dt <= 0.0001) return;
            if (dt > 0.05) dt = 0.05;

            if (dt > 0.1) Log.W("tick gap " + (dt * 1000).ToString("0") + "ms");
            bool busy = false;
            try { busy = view.Step(dt); }
            catch (Exception ex)
            {
                Log.E(ex);
                CompositionTarget.Rendering -= Tick;
                rendering = false;
                return;
            }

            // 窗口高度跟随动画：不透明模式逐帧贴合内容，避免整窗大面积重绘
            double need = Math.Max(view.H.V, view.H.T) + PAD * 2;
            Rect wa2 = SystemParameters.WorkArea;
            if (Top + need > wa2.Bottom) need = Math.Max(80, wa2.Bottom - Top);   // 不许长到屏幕外
            if (Math.Abs(Height - need) > 0.5) Height = need;

            if (!busy)
            {
                CompositionTarget.Rendering -= Tick;
                rendering = false;
            }
        }

        // ---------- v1.2：整体体检 + 压力测试 ----------
        public string Audit()
        {
            StringBuilder sb = new StringBuilder();
            Rect wa = SystemParameters.WorkArea;
            sb.AppendLine("== 环境 ==");
            sb.AppendLine("屏幕工作区(DIP)=" + wa.Width.ToString("0") + "x" + wa.Height.ToString("0")
                + "  缩放=" + (100 * DpiScale()).ToString("0") + "%");
            sb.AppendLine("渲染模式=" + (Store.RenderMode == "cpu" ? "A 核显 CPU" : "G 显卡 GPU"));
            sb.AppendLine("程序=" + Process.GetCurrentProcess().MainModule.FileName);
            sb.AppendLine("数据目录=" + Store.Dir);
            sb.AppendLine();
            sb.AppendLine("== 配置 ==");
            sb.AppendLine("横条=" + D.Name + " id=" + D.Id + " 宽=" + D.Length.ToString("0") + " 形态=" + (D.Shape == 1 ? "方框" : "横条")
                + " 区域数=" + D.ZC + " Topmost=" + Topmost);
            int total = 0, missing = 0, dup = 0;
            Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < D.ZC; i++)
            {
                if (D.Z[i] == null) { sb.AppendLine("  !! zone" + i + " 为空"); continue; }
                int ok = 0, bad = 0;
                foreach (ItemData it in D.Z[i].Items)
                {
                    total++;
                    if (File.Exists(it.Path) || Directory.Exists(it.Path)) ok++; else bad++;
                    if (seen.ContainsKey(it.Path)) dup++; else seen[it.Path] = 1;
                }
                missing += bad;
                sb.AppendLine("  区" + i + " " + D.Z[i].Name + " 项=" + D.Z[i].Items.Count + " 正常=" + ok + " 失效=" + bad
                    + " 高=" + D.Z[i].H.ToString("0"));
            }
            sb.AppendLine("图标合计=" + total + " 失效=" + missing + " 重复=" + dup);
            sb.AppendLine();
            sb.AppendLine("== 几何 ==");
            sb.AppendLine("窗口=" + Width.ToString("0") + "x" + Height.ToString("0") + " @ " + Left.ToString("0") + "," + Top.ToString("0")
                + "  右边界=" + (Left + Width).ToString("0") + "/" + wa.Right.ToString("0")
                + "  下边界=" + (Top + Height).ToString("0") + "/" + wa.Bottom.ToString("0"));
            for (int i = 0; i < D.ZC; i++)
            {
                ZoneView z = view.ZV[i];
                if (z == null) continue;
                int zcnt = D.Z[i].Items.Count;
                int expect = Math.Min(Math.Max(0, zcnt - z.StartIndex()), z.VisibleRowsX() * z.PerRow);
                int noIcon = 0;
                foreach (UIElement ch in z.ItemsHost.Children)
                {
                    Border bd = ch as Border;
                    if (bd == null) continue;
                    Grid gg = bd.Child as Grid;
                    if (gg == null || gg.Children.Count == 0) continue;
                    Image im = gg.Children[0] as Image;
                    if (im != null && im.Source == null) noIcon++;
                }
                sb.AppendLine("  区" + i + " " + D.Z[i].Name + " 高=" + z.Shell.Height.ToString("0") + " 可视行=" + z.VisibleRowsX()
                    + " 每行=" + z.PerRow + " 实际绘制=" + z.ItemsHost.Children.Count + " 应绘=" + expect
                    + " 无图标=" + noIcon);
            }
            // 展开态实测：算出来多高、窗口实际多高、有没有出屏幕
            try
            {
                if (!view.Expanded)
                {
                    view.Expanded = true;
                    view.Op.Snap(1);
                    view.ItemsClipSet();
                    view.H.Snap(view.TargetH);
                    view.Shell.Height = view.H.V;
                    view.Layout();
                    UpdateLayout();
                }
                sb.AppendLine();
                sb.AppendLine("== 展开态 ==");
                sb.AppendLine("  可用高=" + view.Room.ToString("0") + "  内容高=" + view.ContentH.ToString("0")
                    + "  窗口高=" + view.TargetH.ToString("0") + "  间距=" + view.dGap.ToString("0")
                    + "  上=" + Top.ToString("0")
                    + "  下=" + (Top + Height).ToString("0") + "/" + wa.Bottom.ToString("0"));
                for (int i = 0; i < D.ZC; i++)
                {
                    ZoneView z = view.ZV[i];
                    if (z == null) continue;
                    sb.AppendLine("  区" + i + " " + D.Z[i].Name + " 显示高=" + z.Shell.Height.ToString("0")
                        + " 可视行=" + z.VisibleRowsX() + " 画了=" + z.ItemsHost.Children.Count);
                }
            }
            catch (Exception ex) { sb.AppendLine("  展开态测量失败：" + ex.Message); }
            return sb.ToString();
        }

        double DpiScale()
        {
            try
            {
                PresentationSource ps = PresentationSource.FromVisual(this);
                if (ps != null && ps.CompositionTarget != null) return ps.CompositionTarget.TransformToDevice.M11;
            }
            catch { }
            return 1;
        }

        public void RunStress(int seconds, string logPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("自由收纳 v1.4 · 压力测试");
            sb.AppendLine("开始=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("时长=" + seconds + " 秒");
            sb.AppendLine();
            sb.Append(Audit());
            sb.AppendLine();
            try { File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8); sb.Length = 0; } catch (Exception ex) { Log.E(ex); }

            int ticks = 0, errors = 0, boundsBad = 0, visBad = 0, saveBad = 0, swapBad = 0;
            long memMax = 0; int handleMax = 0;
            Random rnd = new Random(20261210);
            Stopwatch sw = Stopwatch.StartNew();
            int nextReport = 30;
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(100);

            t.Tick += delegate
            {
                ticks++;
                try
                {
                    Rect wa = SystemParameters.WorkArea;
                    int op = ticks % 12;
                    if (op == 0) view.Toggle();
                    else if (op == 1) { D.Shape = D.Shape == 1 ? 0 : 1; view.Refresh(); }
                    else if (op == 2)
                    {
                        int hit = new int[] { 1, 3, 5, 10 }[rnd.Next(4)];
                        view.TestBegin(hit);
                        view.ApplyResize(hit, rnd.Next(-260, 260), rnd.Next(-200, 200));
                    }
                    else if (op == 3)
                    {
                        int zi = rnd.Next(Math.Max(1, D.ZC));
                        ZoneView z = view.ZV[zi];
                        if (z != null) z.ScrollTest(rnd.Next(0, 2) == 0 ? -1 : 1);
                    }
                    else if (op == 4)
                    {
                        if (D.ZC >= 2) { SwapZones(0, 1); swapBad++; }
                    }
                    else if (op == 5)
                    {
                        // 拿第一个区域的头一个图标搬到第二个区域，再搬回来
                        if (D.ZC >= 2 && D.Z[0].Items.Count > 0)
                        {
                            ItemData it = D.Z[0].Items[0];
                            MoveItemToZone(D, D.Z[0], D.Z[1], it, 0);
                            if (D.Z[1].Items.Contains(it)) MoveItemToZone(D, D.Z[1], D.Z[0], it, 0);
                        }
                    }
                    else if (op == 6)
                    {
                        Store.Save(D);
                        BarData re = Store.Load();
                        int a = 0, b2 = 0;
                        for (int i = 0; i < D.ZC; i++) a += D.Z[i].Items.Count;
                        for (int i = 0; i < re.ZC; i++) if (re.Z[i] != null) b2 += re.Z[i].Items.Count;
                        if (a != b2) { saveBad++; sb.AppendLine("  [保存校验失败] 内存=" + a + " 读回=" + b2); }
                    }
                    else if (op == 7)
                    {
                        Store.WriteWin(Store.PKey("winx"), ((int)Left).ToString());
                        Store.WriteWin(Store.PKey("winy"), ((int)Top).ToString());
                    }

                    // 边界检查
                    if (Left < wa.Left - 1 || Top < wa.Top - 1
                        || Left + Width > wa.Right + 1 || Top + Height > wa.Bottom + 1)
                    {
                        boundsBad++;
                        if (boundsBad <= 5) sb.AppendLine("  [越界] win=" + Left.ToString("0") + "," + Top.ToString("0")
                            + " " + Width.ToString("0") + "x" + Height.ToString("0"));
                    }

                    // 可见性检查：有图标就必须要画出来
                    for (int i = 0; i < D.ZC; i++)
                    {
                        ZoneView z = view.ZV[i];
                        if (z == null) continue;
                        int cnt = D.Z[i].Items.Count;
                        int want = Math.Min(Math.Max(0, cnt - z.StartIndex()), z.VisibleRowsX() * z.PerRow);
                        if (want > 0 && z.ItemsHost.Children.Count < want)
                        {
                            visBad++;
                            if (visBad <= 5) sb.AppendLine("  [图标没画全] 区" + i + " " + D.Z[i].Name
                                + " 应绘=" + want + " 实际=" + z.ItemsHost.Children.Count);
                        }
                    }

                    long mem = GC.GetTotalMemory(false) / (1024 * 1024);
                    if (mem > memMax) memMax = mem;
                    int hd = Process.GetCurrentProcess().HandleCount;
                    if (hd > handleMax) handleMax = hd;
                }
                catch (Exception ex)
                {
                    errors++;
                    sb.AppendLine("  [异常] " + ex.GetType().Name + ": " + ex.Message);
                    Log.E(ex);
                }

                double el = sw.Elapsed.TotalSeconds;
                if (el >= nextReport)
                {
                    sb.AppendLine("[" + ((int)el) + "s] 状态 " + (view.Expanded ? "展开" : "收起")
                        + " 形态=" + (D.Shape == 1 ? "方框" : "横条") + " 区域=" + D.ZC
                        + " 图标=" + CountItems() + " 内存=" + (GC.GetTotalMemory(false) / (1024 * 1024)) + "MB"
                        + " 句柄=" + Process.GetCurrentProcess().HandleCount
                        + " 异常=" + errors + " 越界=" + boundsBad + " 漏绘=" + visBad);
                    nextReport += 30;
                    try { FlushLog(logPath, sb.ToString()); sb.Length = 0; sb.AppendLine("（续）"); } catch { }
                }

                if (el >= seconds)
                {
                    t.Stop();
                    try
                    {
                        StringBuilder tail = new StringBuilder();
                        tail.Append(sb.ToString());
                        tail.AppendLine();
                        tail.AppendLine("== 结果 ==");
                        tail.AppendLine("采样次数=" + ticks + " 异常=" + errors + " 越界=" + boundsBad
                            + " 漏绘=" + visBad + " 保存校验失败=" + saveBad + " 区域换位次数=" + swapBad);
                        tail.AppendLine("内存峰值=" + memMax + "MB 句柄峰值=" + handleMax);
                        tail.AppendLine("结束=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                        tail.AppendLine("用时=" + sw.Elapsed.TotalSeconds.ToString("0") + " 秒");
                        tail.AppendLine(errors == 0 && boundsBad == 0 && visBad == 0 && saveBad == 0 ? "结论：通过 ✅" : "结论：有问题，见日志 ❌");
                        FlushLog(logPath, tail.ToString());
                    }
                    catch (Exception ex) { Log.E(ex); }
                    Environment.Exit(0);
                }
            };
            t.Start();
            EnsureRender();
        }

        int wageMin(int a, int b) { return Math.Min(a, b); }

        int CountItems()
        {
            int n = 0;
            for (int i = 0; i < D.ZC; i++) if (D.Z[i] != null) n += D.Z[i].Items.Count;
            return n;
        }

        static void FlushLog(string path, string text)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(path, text, Encoding.UTF8);
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // ---------- v1.3：收纳 / 释放循环稳定性测试（在沙箱桌面上跑，不动真桌面） ----------
        public void RunCollectTest(int rounds, string logPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("自由收纳 v1.4 · 收纳 / 释放循环测试");
            sb.AppendLine("时间=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("测试桌面(沙箱)=" + Store.Desktop);
            sb.AppendLine("数据目录=" + Store.Dir);
            sb.AppendLine("轮数=" + rounds);
            sb.AppendLine();
            string desk = Store.Desktop;
            Directory.CreateDirectory(desk);
            foreach (string f in Directory.GetFiles(desk)) { try { File.Delete(f); } catch { } }
            foreach (string d in Directory.GetDirectories(desk)) { try { Directory.Delete(d, true); } catch { } }

            string[] files = new string[] { "a1.txt", "a2.txt", "b1.png", "b2.jpg", "c1.mp4", "c2.mp3",
                                            "d1.exe", "d2.lnk", "e1.zip", "e2.rar", "f1.pdf", "f2.docx" };
            foreach (string f in files) File.WriteAllText(Path.Combine(desk, f), "sample-" + f);
            for (int i = 1; i <= 3; i++)
            {
                string d = Path.Combine(desk, "试文件夹" + i);
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "inner.txt"), "inner");
            }
            int total = files.Length + 3;
            string[] names = new string[total];
            Array.Copy(files, names, files.Length);
            for (int i = 0; i < 3; i++) names[files.Length + i] = "试文件夹" + (i + 1);

            int bad = 0, lostAll = 0, dupAll = 0;
            string firstErr = "";
            string badPath = "";
            // v1.4：测试只针对本轮的 15 个样本，绝不碰用户真实收纳里的图标（以前 ReleaseAll 会把真实图标也放回桌面，
            // 导致第二轮开始桌面越堆越多、计数全部对不上）
            int baseN = CountItems();
            Stopwatch sw = Stopwatch.StartNew();
            for (int r = 1; r <= rounds; r++)
            {
                int nCol = AutoCollectDesktop();
                int left = Directory.GetFiles(desk).Length + Directory.GetDirectories(desk).Length;
                int cfgN = CountItems();
                int lost = 0, dup = 0;
                Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < D.ZC; i++)
                {
                    if (D.Z[i] == null) continue;
                    foreach (ItemData it in D.Z[i].Items)
                    {
                        string key = Path.GetFileName(it.Path);
                        // 只对本轮样本判定成败：公共桌面那批「没权限搬」的图标和用户原有图标不算进本次账
                        if (Array.IndexOf(names, key) < 0) continue;
                        if (!File.Exists(it.Path) && !Directory.Exists(it.Path)) { lost++; if (badPath.Length < 300) badPath += it.Path + " | "; }
                        if (seen.ContainsKey(key)) dup++; else seen[key] = 1;
                    }
                }
                int nRel = ReleaseSamples(names);
                int back = Directory.GetFiles(desk).Length + Directory.GetDirectories(desk).Length;
                int cfgN2 = CountItems();
                lostAll += lost; dupAll += dup;
                bool ok = (left == 0) && (cfgN == baseN + total) && (lost == 0) && (dup == 0) && (back == total) && (cfgN2 == baseN);
                if (!ok)
                {
                    bad++;
                    string msg = "第" + r + "轮 桌面剩=" + left + " 收进=" + cfgN + "/" + total + " 失效=" + lost
                                 + " 重复=" + dup + " 放回=" + nRel + " 桌面=" + back + "/" + total + " 记录余=" + cfgN2;
                    if (firstErr.Length == 0) firstErr = msg;
                    sb.AppendLine("  [失败] " + msg);
                }
                else
                {
                    sb.AppendLine("第" + r + "轮 OK  收进=" + nCol + " → 桌面 0，放回 " + nRel + " → 桌面 " + back + "，记录归零");
                }
                if (r % 10 == 0) { FlushLog(logPath, sb.ToString()); sb.Length = 0; sb.AppendLine("（续）"); }
            }
            sb.AppendLine();
            sb.AppendLine("== 结果 ==");
            sb.AppendLine("轮数=" + rounds + "  每轮样本=" + total + " 个（12 文件 + 3 文件夹）");
            sb.AppendLine("失败轮数=" + bad + "  失效累计=" + lostAll + "  重复累计=" + dupAll);
            sb.AppendLine("用时=" + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
            if (bad == 0) sb.AppendLine("结论：50 轮收纳 / 释放全部正常，桌面与收纳目录没有重复、没有丢文件 ✅");
            else sb.AppendLine("结论：有问题，第一条：" + firstErr + " ❌");
            sb.AppendLine("失效样例路径：" + badPath);
            FlushLog(logPath, sb.ToString());
        }

        public void ExpandAll()
        {
            if (!view.Expanded) view.Toggle();
        }

        public void ForceBox()
        {
            view.Refresh();
        }

        public void Probe()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("render=" + (System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly ? "cpu(核显/软件)" : "gpu(显卡/硬件)") + " 设置值=" + Store.RenderMode);
            sb.AppendLine("win " + ActualWidth.ToString("0.0") + "x" + ActualHeight.ToString("0.0") + " barH=" + view.H.V.ToString("0.0") + " shape=" + D.Shape);
            sb.AppendLine("bg pan=" + view.PanX.ToString("0.0") + "," + view.PanY.ToString("0.0")
                + " max=" + view.PanMaxX.ToString("0.0") + "," + view.PanMaxY.ToString("0.0")
                + " src=" + view.BgSrcW.ToString("0") + "x" + view.BgSrcH.ToString("0")
                + " locked=" + (D.Locked ? "1" : "0"));
            sb.AppendLine("bgbox=" + view.BgBoxDebug);
            for (int i = 0; i < D.ZC; i++)
            {
                ZoneView z = view.ZV[i];
                if (z == null) continue;
                sb.AppendLine("zone" + i + " " + z.D.Name + " D.H=" + z.D.H.ToString("0.0") + " shellH=" + z.Shell.ActualHeight.ToString("0.0")
                    + " shellW=" + z.Shell.ActualWidth.ToString("0.0") + " scrollH=" + z.ScrollHost.ActualHeight.ToString("0.0")
                    + " itemsH=" + z.ItemsHost.ActualHeight.ToString("0.0") + " itemsW=" + z.ItemsHost.ActualWidth.ToString("0.0")
                    + " per=" + z.PerRow + " kids=" + z.ItemsHost.Children.Count);
                if (z.ItemsHost.Children.Count > 0)
                {
                    FrameworkElement fe = z.ItemsHost.Children[0] as FrameworkElement;
                    if (fe != null)
                    {
                        Point p = fe.TranslatePoint(new Point(0, 0), z.Shell);
                        sb.AppendLine("  first tile at " + p.X.ToString("0.0") + "," + p.Y.ToString("0.0") + " size " + fe.ActualWidth.ToString("0.0") + "x" + fe.ActualHeight.ToString("0.0"));
                    }
                }
            }
            File.WriteAllText(ZoneView.ProbePath, sb.ToString());
        }

        public void SettleNow()
        {
            view.H.Snap(view.H.T);
            view.Op.Snap(view.Op.T);
            view.Shell.Height = view.H.V;
            view.ItemsClipSet();
            Width = D.Length + PAD * 2;
            Height = view.H.T + PAD * 2;
            view.Layout();
            UpdateLayout();
        }

        // v1.2：把图标挪到指定区域、指定位置（-1 = 放最后）；同区域内就是排序
        public void MoveItemToZone(BarData b, ZoneData from, ZoneData to, ItemData it, int index)
        {
            try
            {
                if (b == null || from == null || to == null || it == null) return;
                bool same = ReferenceEquals(from, to);
                int ti = -1;
                for (int i = 0; i < b.ZC; i++) if (ReferenceEquals(b.Z[i], to)) { ti = i; break; }
                if (ti < 0) return;
                int oldIdx = from.Items.IndexOf(it);
                if (oldIdx < 0) return;
                from.Items.Remove(it);
                if (!same) it.Path = MoveStage(b, ti, it.Path);
                int ins = index;
                if (ins < 0) ins = to.Items.Count;
                if (same && oldIdx >= 0 && ins > oldIdx) ins--;
                if (ins < 0) ins = 0;
                if (ins > to.Items.Count) ins = to.Items.Count;
                to.Items.Insert(ins, it);
                if (view != null)
                {
                    for (int i = 0; i < b.ZC; i++) if (view.ZV[i] != null) view.ZV[i].RebuildItems();
                    view.Refresh();
                }
                Store.Save(b);
            }
            catch (Exception ex) { Log.E(ex); }
        }

        public void MoveItemToZone(BarData b, ZoneData from, ZoneData to, ItemData it)
        {
            MoveItemToZone(b, from, to, it, -1);
        }

        // v1.2：两个区域互换位置（标题拖着换）
        public void SwapZones(int a, int z2)
        {
            try
            {
                if (D == null || a == z2) return;
                if (a < 0 || z2 < 0 || a >= D.ZC || z2 >= D.ZC) return;
                ZoneData t = D.Z[a];
                D.Z[a] = D.Z[z2];
                D.Z[z2] = t;
                Store.NormalizeZoneDirs(D);
                Store.Save(D);
                RebuildView();
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // v1.1：新建一个自定义区域
        public void NewZone()
        {
            InputBox box = new InputBox("新建区域（自己起个名字）", "新区域");
            box.Owner = this;
            if (box.ShowDialog() != true) return;
            string nm = box.Value == null ? "" : box.Value.Trim();
            if (nm.Length == 0) return;
            for (int i = 0; i < D.ZC; i++)
            {
                if (D.Z[i] != null && D.Z[i].Name == nm)
                {
                    WinForms.MessageBox.Show("已经有一个叫「" + nm + "」的区域了，换个名字。", "自由收纳",
                        WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
                    return;
                }
            }
            int[] cols = new int[] { 15, 0, 3, 2, 13, 6, 12, 9, 4, 1, 5, 8, 10, 11, 14 };
            D.AddZone(nm, cols[D.ZC % cols.Length]);
            Store.Save(D);
            RebuildView();
            if (!view.Expanded) view.Toggle();
        }

        // 区域数量变了：整条重建（导航栏 / 分隔条 / 区域全部重排一次）
        public void RebuildView()
        {
            try
            {
                bool wasExp = view != null && view.Expanded;
                if (view != null) root.Children.Remove(view.Shell);
                view = new BarView(this, D);
                root.Children.Add(view.Shell);
                Canvas.SetLeft(view.Shell, PAD);
                Canvas.SetTop(view.Shell, PAD);
                if (wasExp)
                {
                    view.Expanded = true;
                    view.Op.Snap(1);
                    view.ItemsClipSet();
                    view.H.Snap(view.TargetH);
                    view.Shell.Height = view.H.V;
                    view.Layout();
                }
                Relayout();
            }
            catch (Exception ex) { Log.E(ex); }
        }

        // v1.3：一次调所有区域的不透明度
        public void SetAllOpacity(int v)
        {
            if (v < 0) v = 0;
            if (v > 100) v = 100;
            for (int i = 0; i < D.ZC; i++)
            {
                if (D.Z[i] == null) continue;
                D.Z[i].Opacity = v;
                if (view != null && view.ZV[i] != null) view.ZV[i].ApplyLook();
            }
            Store.Save(D);
        }

        public void RenameBar(BarView v)
        {
            InputBox box = new InputBox("重命名横条", D.Name);
            box.Owner = this;
            if (box.ShowDialog() == true && box.Value != null && box.Value.Trim().Length > 0)
            {
                D.Name = box.Value.Trim();
                v.ApplyLook();
                Store.Save(D);
            }
        }

        // 把某个区域的图标放回桌面。返回没放回去的个数（文件找不到就留在收纳里，绝不静默丢掉）
        public int ReleaseItems(BarData b, int zi)
        {
            if (b == null || zi < 0 || zi >= b.ZC || b.Z[zi] == null) return 0;
            ZoneData z = b.Z[zi];
            int fail = 0;
            foreach (ItemData it in z.Items.ToArray())
            {
                string src = it.Path;
                // 桌面上的文件夹：本来就在桌面，去掉这条记录就行，不用搬
                if (!string.IsNullOrEmpty(src) && Directory.Exists(src)
                    && !src.StartsWith(Store.StorageDir, StringComparison.OrdinalIgnoreCase))
                {
                    z.Items.Remove(it);
                    continue;
                }
                // 路径可能过期（目录改名 / 手工搬过），先按文件名把文件找回来
                if (!File.Exists(src) && !Directory.Exists(src)) src = Store.Locate(b.Id, zi, z.Name, Path.GetFileName(it.Path));
                if (!File.Exists(src) && !Directory.Exists(src)) { fail++; continue; }
                if (Directory.Exists(src))
                {
                    // 收纳目录里的文件夹，整个搬回桌面
                    try
                    {
                        string ddir = Store.Desktop;
                        Directory.CreateDirectory(ddir);
                        string dt = Path.Combine(ddir, Path.GetFileName(src));
                        if (!string.Equals(src, dt, StringComparison.OrdinalIgnoreCase))
                        {
                            if (Directory.Exists(dt))
                            {
                                // 桌面上已经有一份同名文件夹：收纳里这份就是多余的，直接去掉记录
                                z.Items.Remove(it);
                                continue;
                            }
                            if (!Store.MoveFolder(src, dt)) { fail++; continue; }
                        }
                        z.Items.Remove(it);
                    }
                    catch (Exception ex) { Log.E(ex); fail++; }
                    continue;
                }
                try
                {
                    string dir = Store.Desktop;
                    Directory.CreateDirectory(dir);
                    string target = Path.Combine(dir, Path.GetFileName(src));
                    if (!string.Equals(src, target, StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(target))
                        {
                            // 同名文件已在桌面：大小一样就当成同一份，只删收纳里的那份，避免出现「副本(2)」
                            FileInfo a = new FileInfo(src), b1 = new FileInfo(target);
                            if (a.Length == b1.Length)
                            {
                                try { File.Delete(src); } catch { }
                                z.Items.Remove(it);
                                continue;
                            }
                            string b0 = Path.GetFileNameWithoutExtension(src);
                            string e0 = Path.GetExtension(src);
                            int k = 2;
                            do { target = Path.Combine(dir, b0 + " (" + k + ")" + e0); k++; }
                            while (File.Exists(target));
                        }
                        if (!Store.MoveFileSafe(src, target)) { fail++; continue; }
                    }
                    z.Items.Remove(it);
                }
                catch (Exception ex) { Log.E(ex); fail++; }
            }
            Store.RefreshDesktop();
            return fail;
        }

        // v6.5：一键释放所有图标（两次确认）
        // 测试专用：只把「样本文件」放回桌面，用户真实收纳的图标一个都不动
        int ReleaseSamples(string[] names)
        {
            int done = 0;
            for (int i = 0; i < D.ZC; i++)
            {
                if (D.Z[i] == null) continue;
                ZoneData z = D.Z[i];
                List<ItemData> hit = new List<ItemData>();
                foreach (ItemData it in z.Items)
                {
                    string fn = Path.GetFileName(it.Path);
                    if (Array.IndexOf(names, fn) >= 0 || Array.IndexOf(names, it.Name) >= 0) hit.Add(it);
                }
                foreach (ItemData it in hit)
                {
                    try
                    {
                        string src = it.Path;
                        string dt = Path.Combine(Store.Desktop, Path.GetFileName(src));
                        if (Directory.Exists(src))
                        {
                            if (!Directory.Exists(dt)) Store.MoveFolder(src, dt);
                        }
                        else if (File.Exists(src))
                        {
                            if (File.Exists(dt)) File.Delete(src);
                            else Store.MoveFileSafe(src, dt);
                        }
                        z.Items.Remove(it);
                        done++;
                    }
                    catch (Exception ex) { Log.E(ex); }
                }
                // 顺带清掉同名残留（同名同类型被当成重复时只记一条）
                for (int k = z.Items.Count - 1; k >= 0; k--)
                {
                    string fn = Path.GetFileName(z.Items[k].Path);
                    if (Array.IndexOf(names, fn) >= 0)
                    {
                        string dt = Path.Combine(Store.Desktop, fn);
                        if (File.Exists(dt) || Directory.Exists(dt)) z.Items.RemoveAt(k);
                    }
                }
            }
            Store.Save(D);
            Store.RefreshDesktop();
            return done;
        }

        public int ReleaseAll()
        {
            int n = 0;
            for (int i = 0; i < D.ZC; i++) if (D.Z[i] != null) n += D.Z[i].Items.Count;
            if (n == 0)
            {
                if (!Silent)
                    WinForms.MessageBox.Show("现在没有收纳中的图标。", "自由收纳",
                        WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
                return 0;
            }
            if (!Silent)
            {
                if (WinForms.MessageBox.Show("要把所有区域里共 " + n + " 个图标全部放回桌面吗？",
                        "一键释放全部图标", WinForms.MessageBoxButtons.OKCancel,
                        WinForms.MessageBoxIcon.Question) != WinForms.DialogResult.OK) return 0;
                if (WinForms.MessageBox.Show("最后确认：确定全部释放？\n共 " + n + " 个，先把误放的文件收回来再点也行。",
                        "请再确认一次", WinForms.MessageBoxButtons.OKCancel,
                        WinForms.MessageBoxIcon.Warning) != WinForms.DialogResult.OK) return 0;
            }

            int done = 0, bad = 0;
            for (int i = 0; i < D.ZC; i++)
            {
                if (D.Z[i] == null) continue;
                int before = D.Z[i].Items.Count;
                int f = ReleaseItems(D, i);
                bad += f;
                done += before - f;
            }
            if (view != null) view.RebuildAll();
            Store.Save(D);
            Store.RefreshDesktop();
            if (!Silent)
            {
                if (bad > 0)
                    WinForms.MessageBox.Show("已放回桌面 " + done + " 个，另有 " + bad + " 个没找到原文件，已留在收纳里（不会丢）。\n"
                        + "可以右键该区域的「打开收纳目录」看看文件在不在。", "自由收纳",
                        WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                else
                    WinForms.MessageBox.Show("已放回桌面 " + done + " 个图标。", "自由收纳",
                        WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            }
            return done;
        }

        public string MoveStage(BarData b, int zoneIdx, string path)
        {
            try
            {
                string cur = Path.Combine(Store.StorageDir, b.Id);
                if (!path.StartsWith(cur, StringComparison.OrdinalIgnoreCase)) return path;
                string dst = Store.ZoneDir(b.Id, zoneIdx, b.Z[zoneIdx] != null ? b.Z[zoneIdx].Name : "");
                Directory.CreateDirectory(dst);
                string target = Store.UniquePath(dst, Path.GetFileName(path));
                if (!string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
                {
                    if (Store.MoveFileSafe(path, target)) return target;
                }
                return target;
            }
            catch (Exception ex) { Log.E(ex); return path; }
        }

        public bool AddItem(BarData b, int zoneIdx, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                if (b == null || zoneIdx < 0 || zoneIdx >= b.ZC || b.Z[zoneIdx] == null) return false;
                bool isDir = Directory.Exists(path);
                if (!File.Exists(path) && !isDir) return false;
                string fn = Path.GetFileName(path);
                if (string.IsNullOrEmpty(fn)) return false;
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
                // 已经在某个区域里了，就不再重复塞一份
                for (int i = 0; i < b.ZC; i++)
                {
                    if (b.Z[i] == null) continue;
                    foreach (ItemData e in b.Z[i].Items)
                    {
                        if (string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)) return false;
                        // v1.3：同名同大小的也算同一个，防止桌面 / 收纳各存一份
                        if (string.Equals(Path.GetFileName(e.Path), fn, StringComparison.OrdinalIgnoreCase))
                        {
                            bool eDir = Directory.Exists(e.Path), eFile = File.Exists(e.Path);
                            if ((eDir && isDir) || (eFile && !isDir)) return false;
                        }
                    }
                }
                string dest = path;
                string desk = Store.Desktop.TrimEnd('\\');
                bool onDesk = path.Length > desk.Length + 1
                              && path.StartsWith(desk + "\\", StringComparison.OrdinalIgnoreCase);
                bool inStore = path.StartsWith(Store.StorageDir, StringComparison.OrdinalIgnoreCase);
                if (onDesk && !inStore)
                {
                    string dir = Store.ZoneDir(b.Id, zoneIdx, b.Z[zoneIdx] != null ? b.Z[zoneIdx].Name : "");
                    Directory.CreateDirectory(dir);
                    string target = Path.Combine(dir, fn);
                    if (!string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(target) || Directory.Exists(target))
                            target = Path.Combine(dir, Guid.NewGuid().ToString("N").Substring(0, 4) + "_" + fn);
                        // v1.3：文件夹以前根本没搬走（只记了个路径），所以桌面上还在 → 现在真搬
                        // v1.4：桌面 E: 搬到收纳 C: 属于跨盘，Directory.Move 会报错 → 走跨盘安全搬移
                        bool moved = isDir ? Store.MoveFolder(path, target) : Store.MoveFileSafe(path, target);
                        if (!moved)
                        {
                            Log.W("收纳失败（文件没搬走）：" + path);
                            return false;
                        }
                    }
                    dest = target;
                    if (!File.Exists(dest) && !Directory.Exists(dest))
                    {
                        Log.W("收纳失败（文件没搬走）：" + path);
                        return false;
                    }
                }
                ItemData it = new ItemData();
                it.Path = dest;
                it.Name = Path.GetFileNameWithoutExtension(dest);
                if (string.IsNullOrEmpty(it.Name)) it.Name = Path.GetFileName(dest);
                b.Z[zoneIdx].Items.Add(it);
                return true;
            }
            catch (Exception ex) { Log.E(ex); return false; }
        }

        static string R(double v) { return v.ToString("0.0"); }

        // ---------- 一键收纳桌面图标：按类型自动分到对应区域，认不出的原样留在桌面 ----------
        static readonly string[] EXT_IMG = new string[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".svg", ".raw", ".cr2", ".nef" };
        static readonly string[] EXT_AV = new string[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".rmvb", ".ts",
                                                          ".mp3", ".flac", ".wav", ".aac", ".m4a", ".ape", ".wma", ".ogg", ".opus" };
        static readonly string[] EXT_DOC = new string[] { ".txt", ".md", ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
                                                          ".rtf", ".csv", ".epub", ".wps", ".et", ".dps", ".log", ".json", ".xml", ".ini" };
        static readonly string[] EXT_APP = new string[] { ".exe", ".lnk", ".url", ".bat", ".cmd", ".msi", ".ps1", ".vbs", ".jar" };
        static readonly string[] EXT_PACK = new string[] { ".zip", ".rar", ".7z", ".iso", ".tar", ".gz", ".cab", ".apk" };

        static bool HasExt(string path, string[] list)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 0; i < list.Length; i++) if (list[i] == e) return true;
            return false;
        }

        // 优先按区域名字找（用户可能改过名字/顺序），找不到就用默认序号
        int ZoneByName(string key, int fallback)
        {
            for (int i = 0; i < D.ZC; i++)
                if (D.Z[i] != null && D.Z[i].Name != null && D.Z[i].Name.IndexOf(key, StringComparison.Ordinal) >= 0) return i;
            return fallback < D.ZC ? fallback : 0;
        }

        public int AutoCollectDesktop()
        {
            int nImg = 0, nAv = 0, nDoc = 0, nApp = 0, nPack = 0, nSkip = 0, nFail = 0;
            int nPublic = 0;
            try
            {
                int zImg = ZoneByName("图片", 5);
                int zAv = ZoneByName("音视频", 6);
                int zDoc = ZoneByName("文本", 4);
                int zApp = ZoneByName("工具", 1);
                int zPack = ZoneByName("常用", 0);

                List<string> all = new List<string>();
                foreach (string f in Directory.GetFiles(Store.Desktop)) all.Add(f);
                foreach (string d in Directory.GetDirectories(Store.Desktop)) all.Add(d);
                try
                {
                    // 公共桌面的图标点了会「从所有人的桌面消失」，只统计不搬
                    if (!string.Equals(Store.PublicDesktop, Store.Desktop, StringComparison.OrdinalIgnoreCase))
                        nPublic = Directory.GetFiles(Store.PublicDesktop).Length;
                }
                catch { }

                foreach (string p in all)
                {
                    string ext = Path.GetExtension(p).ToLowerInvariant();
                    if (Path.GetFileName(p).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) { nSkip++; continue; }
                    if (ext == ".lnk" && Path.GetFileName(p).IndexOf("自由收纳", StringComparison.Ordinal) >= 0) { nSkip++; continue; }
                    int z = -1;
                    if (Directory.Exists(p)) { z = zPack; }
                    else if (HasExt(p, EXT_IMG)) { z = zImg; }
                    else if (HasExt(p, EXT_AV)) { z = zAv; }
                    else if (HasExt(p, EXT_DOC)) { z = zDoc; }
                    else if (HasExt(p, EXT_APP)) { z = zApp; }
                    else if (HasExt(p, EXT_PACK)) { z = zPack; }
                    else { nSkip++; continue; }          // 认不出类型：留在桌面，不动
                    if (!AddItem(D, z, p)) { nSkip++; continue; }
                    if (z == zImg) nImg++; else if (z == zAv) nAv++; else if (z == zDoc) nDoc++;
                    else if (z == zApp) nApp++; else nPack++;
                }
                for (int i = 0; i < D.ZC; i++) if (view != null && view.ZV[i] != null) view.ZV[i].RebuildItems();
                if (view != null) view.Refresh();
                Store.Save(D);
                Store.RefreshDesktop();
                // 搬完还留在桌面的（被占用 / 没权限）算失败，提示一下
                try
                {
                    foreach (string p in all)
                        if ((File.Exists(p) || Directory.Exists(p)) && !p.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))
                        {
                            string ext2 = Path.GetExtension(p).ToLowerInvariant();
                            bool known = Directory.Exists(p) || HasExt(p, EXT_IMG) || HasExt(p, EXT_AV)
                                         || HasExt(p, EXT_DOC) || HasExt(p, EXT_APP) || HasExt(p, EXT_PACK);
                            if (known && !(ext2 == ".lnk" && Path.GetFileName(p).IndexOf("自由收纳", StringComparison.Ordinal) >= 0))
                                nFail++;
                        }
                }
                catch { }
            }
            catch (Exception ex) { Log.E(ex); }
            int done = nImg + nAv + nDoc + nApp + nPack;
            if (!Silent)
                WinForms.MessageBox.Show(
                    "自动分类完成：\n\n  图片 " + nImg + " 个\n  音视频 " + nAv + " 个\n  文本 " + nDoc + " 个\n  工具/快捷方式 " + nApp +
                    " 个\n  常用（文件夹与压缩包）" + nPack + " 个\n\n一共收进 " + done + " 个。\n"
                    + (nFail > 0 ? "有 " + nFail + " 个没搬动（可能被占用或没权限），还留在桌面。\n" : "")
                    + "认不出类型、留在桌面没动的：" + nSkip + " 个"
                    + (nPublic > 0 ? "\n公共桌面上的 " + nPublic + " 个图标是所有用户共用的，没动它。" : ""),
                    "自由收纳");
            return done;
        }

        public void RunResizeTest()
        {
            try
            {
                if (!view.Expanded) view.Toggle();
                view.H.Snap(view.H.T);
                view.Op.Snap(1);
                view.Shell.Height = view.H.V;
                view.ItemsClipSet();
                Relayout();
                UpdateLayout();
                Log.W("resize start len=" + R(D.Length) + " z=" + Zs() +
                      " win=" + R(Left) + "," + R(Top) + " " + R(Width) + "x" + R(Height));
                Step("right+120", 1, 120, 0);
                Step("left+120", 2, 120, 0);
                Step("left-120", 2, -120, 0);
                Step("bottom+40", 3, 0, 40);
                Step("top-30", 4, 0, -30);
                Step("split01-30", 10, 0, -30);
                Step("split01+30", 10, 0, 30);
                Step("split01+400(clamp)", 10, 0, 400);
                Step("split12+40", 11, 0, 40);
                Step("split23+20", 12, 0, 20);
                Step("corner+60/+20", 5, 60, 20);
                Log.W("resize check widthOk=" + (Math.Abs(Width - (D.Length + PAD * 2)) < 0.6) +
                      " heightOk=" + (Math.Abs(Height - (view.Shell.Height + PAD * 2)) < 0.6) +
                      " zoneSum=" + R(view.SumZones()));
            }
            catch (Exception ex) { Log.E(ex); }
            Close();
            System.Windows.Application.Current.Shutdown();
        }

        string Zs()
        {
            string s = "";
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) s += "/";
                s += R(view.ZV[i].H);
            }
            return s;
        }

        void Step(string name, int hit, double dx, double dy)
        {
            view.TestBegin(hit);
            view.ApplyResize(hit, dx, dy);
            Log.W("resize " + name + " -> len=" + R(D.Length) + " z=" + Zs() +
                  " win=" + R(Left) + "," + R(Top) + " " + R(Width) + "x" + R(Height) + " shell=" + R(view.Shell.Height));
        }
        object SepItem()
        {
            Separator sp = new Separator();
            sp.Style = Theme.SepStyle();
            return sp;
        }

        public void MenuShot(string path)
        {
            Window w = new Window();
            w.WindowStyle = WindowStyle.None;
            w.AllowsTransparency = true;
            w.Background = new SolidColorBrush(Color.FromRgb(52, 58, 72));
            w.Width = 400;
            w.Height = 512;
            w.Left = 100;
            w.Top = 100;
            w.ShowInTaskbar = false;

            Grid root = new Grid();
            root.Margin = new Thickness(18);

            ContextMenu cm = new ContextMenu();
            Theme.Apply(cm);

            StackPanel host = new StackPanel();
            object[] menuItems = new object[]
            {
                Theme.Item("换背景图…", null),
                Theme.Item("背景图浓淡", null),
                Theme.Item("去掉背景图", null),
                Theme.Item("换背景视频…", null),
                Theme.Item("去掉背景视频", null),
                SepItem(),
                Theme.Item("新建一个区域…", null),
                Theme.Item("图标全部放回桌面", null),
                Theme.Item("渲染：独显", null),
                Theme.Item("窗口置顶：开着（点一下关）", null),
                Theme.Item("形态：横条（点一下变方框）", null),
                SepItem(),
                Theme.Item("恢复高度", null),
                Theme.Item("恢复宽度", null),
                SepItem(),
                Theme.Item("关于", null),
                Theme.Item("退出", null)
            };
            Border card = new Border();
            card.CornerRadius = new CornerRadius(12);
            card.Background = Theme.Bg;
            card.BorderBrush = Theme.Line;
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(6);
            card.HorizontalAlignment = HorizontalAlignment.Left;
            card.VerticalAlignment = VerticalAlignment.Top;
            foreach (object o in menuItems)
            {
                FrameworkElement fe = o as FrameworkElement;
                if (fe != null && fe.Style == null) fe.Style = null;
                host.Children.Add(fe);
            }
            card.Child = host;
            root.Children.Add(card);



            w.Content = root;
            w.Show();
            w.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                new Action(delegate { }), System.Windows.Threading.DispatcherPriority.Loaded);
            w.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap((int)(w.Width * 96 / 96), (int)(w.Height * 96 / 96), 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (System.IO.FileStream fs = new System.IO.FileStream(path, System.IO.FileMode.Create))
                enc.Save(fs);

            w.Close();
        }
        public ContextMenu MenuUnderTest;

        public void RunMenuTest()
        {
            MenuUnderTest = view.BuildContextMenu();
            MenuUnderTest.PlacementTarget = view.Shell;
            MenuUnderTest.Placement = PlacementMode.Center;
            MenuUnderTest.IsOpen = true;

            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(700);
            t.Tick += delegate
            {
                t.Stop();
                bool open = MenuUnderTest.IsOpen;
                bool vis = MenuUnderTest.IsVisible;
                bool load = MenuUnderTest.IsLoaded;
                PresentationSource ps = PresentationSource.FromVisual(MenuUnderTest);
                double aw = MenuUnderTest.ActualWidth, ah = MenuUnderTest.ActualHeight;
                Log.W("menutest open=" + open + " visible=" + vis + " loaded=" + load +
                      " source=" + (ps != null) + " size=" + aw.ToString("0") + "x" + ah.ToString("0") +
                      " items=" + MenuUnderTest.Items.Count);
                MenuUnderTest.IsOpen = false;
                Close();
                System.Windows.Application.Current.Shutdown();
            };
            t.Start();
        }

        public void RunBench2()
        {
            Process p = Process.GetCurrentProcess();
            p.Refresh();
            TimeSpan cpu0 = p.TotalProcessorTime;
            double t0 = watch.Elapsed.TotalMilliseconds;
            int frames = 0;
            EventHandler onR = delegate { frames++; };
            CompositionTarget.Rendering += onR;

            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(240);
            int n = 0;
            t.Tick += delegate
            {
                n++;
                view.Toggle();
                if (n >= 40)
                {
                    t.Stop();
                    CompositionTarget.Rendering -= onR;
                    p.Refresh();
                    double wall = watch.Elapsed.TotalMilliseconds - t0;
                    double cpu = (p.TotalProcessorTime - cpu0).TotalMilliseconds;
                    Log.W("bench2 wall=" + wall.ToString("0") + "ms frames=" + frames +
                          " cpu=" + cpu.ToString("0") + "ms cpuPerSec=" + (cpu / (wall / 1000.0)).ToString("0") + "%" +
                          " frameGap=" + (wall / frames).ToString("0.0") + "ms mode=" + (Transparent ? "transparent" : "opaque") +
                          " tier=" + System.Windows.Media.RenderCapability.Tier + " px=" + Width.ToString("0") + "x" + Height.ToString("0"));
                    Close();
                    System.Windows.Application.Current.Shutdown();
                }
            };
            t.Start();
        }

        public void RunTimerTest()
        {
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(700);
            int n = 0;
            t.Tick += delegate
            {
                n++;
                Log.W("timer n=" + n + " t=" + watch.Elapsed.TotalMilliseconds.ToString("0"));
                if (n >= 12) { t.Stop(); Close(); System.Windows.Application.Current.Shutdown(); }
            };
            t.Start();
        }

        public void RunBench()
        {
            List<double> gaps = new List<double>();
            double prev = 0, t0 = 0;
            bool first = true;
            EventHandler onR = null;
            onR = delegate
            {
                double t = watch.Elapsed.TotalMilliseconds;
                if (first) { t0 = t; first = false; prev = t; return; }
                gaps.Add(t - prev);
                prev = t;
            };
            CompositionTarget.Rendering += onR;

            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(700);
            int n = 0;
            timer.Tick += delegate
            {
                n++;
                double b0 = watch.Elapsed.TotalMilliseconds;
                view.Toggle();
                double b1 = watch.Elapsed.TotalMilliseconds;
                Log.W("bench tick n=" + n + " t=" + b0.ToString("0") + " toggleCost=" + (b1 - b0).ToString("0.0") + "ms");
                if (n >= 12)
                {
                    timer.Stop();
                    CompositionTarget.Rendering -= onR;
                    double tEnd = watch.Elapsed.TotalMilliseconds;
                    gaps.Sort();
                    double sum = 0;
                    foreach (double g in gaps) sum += g;
                    double avg = gaps.Count > 0 ? sum / gaps.Count : 0;
                    double p50 = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;
                    double p95 = gaps.Count > 0 ? gaps[(int)Math.Min(gaps.Count - 1, gaps.Count * 0.95)] : 0;
                    double mx = gaps.Count > 0 ? gaps[gaps.Count - 1] : 0;
                    int slow = 0;
                    foreach (double g in gaps) if (g > 25) slow++;
                    double span = tEnd - t0;
                    Log.W("bench frames=" + gaps.Count + " span=" + span.ToString("0") + "ms fps=" +
                          (gaps.Count * 1000.0 / span).ToString("0.0") + " avg=" + avg.ToString("0.00") +
                          "ms p50=" + p50.ToString("0.00") + " p95=" + p95.ToString("0.0") +
                          " max=" + mx.ToString("0.0") + " slow25=" + slow);
                    Close();
                    System.Windows.Application.Current.Shutdown();
                }
            };
            timer.Start();
        }
    }

    // ---------- 输入框 ----------
    class InputBox : Window
    {
        TextBox tb;

        public string Value;

        public InputBox(string title, string init)
        {
            Title = title;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            Border shell = new Border();
            shell.CornerRadius = new CornerRadius(12);
            shell.Background = new SolidColorBrush(Color.FromRgb(32, 34, 40));
            shell.BorderBrush = new SolidColorBrush(Color.FromRgb(70, 74, 86));
            shell.BorderThickness = new Thickness(1);
            shell.Padding = new Thickness(16);
            shell.Width = 300;
            Content = shell;

            StackPanel sp = new StackPanel();
            shell.Child = sp;

            TextBlock lab = new TextBlock();
            lab.Text = title;
            lab.Foreground = new SolidColorBrush(Color.FromRgb(236, 240, 246));
            lab.FontFamily = new FontFamily("Microsoft YaHei UI");
            lab.FontSize = 13;
            lab.Margin = new Thickness(2, 0, 0, 10);
            sp.Children.Add(lab);

            tb = new TextBox();
            tb.Text = init;
            tb.FontFamily = new FontFamily("Microsoft YaHei UI");
            tb.FontSize = 13;
            tb.Padding = new Thickness(8, 6, 8, 6);
            tb.Background = new SolidColorBrush(Color.FromRgb(46, 49, 58));
            tb.Foreground = new SolidColorBrush(Color.FromRgb(240, 244, 250));
            tb.BorderBrush = new SolidColorBrush(Color.FromRgb(90, 96, 110));
            tb.CaretBrush = Brushes.White;
            sp.Children.Add(tb);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(btns);

            Button ok = Flat("确定");
            ok.Click += delegate { Value = tb.Text; DialogResult = true; };
            btns.Children.Add(ok);

            Button cancel = Flat("取消");
            cancel.Margin = new Thickness(8, 0, 0, 0);
            cancel.Click += delegate { DialogResult = false; };
            btns.Children.Add(cancel);

            Loaded += delegate { tb.Focus(); tb.SelectAll(); };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { Value = tb.Text; DialogResult = true; }
                if (e.Key == Key.Escape) DialogResult = false;
            };
        }

        Button Flat(string text)
        {
            Button b = new Button();
            b.Content = text;
            b.Width = 76;
            b.Height = 30;
            b.FontFamily = new FontFamily("Microsoft YaHei UI");
            b.FontSize = 12.5;
            b.Foreground = new SolidColorBrush(Color.FromRgb(240, 244, 250));
            b.Background = new SolidColorBrush(Color.FromRgb(58, 62, 74));
            b.BorderThickness = new Thickness(0);
            b.Cursor = Cursors.Hand;
            return b;
        }
    }

    // ---------- 自渲染预览 ----------
    static class Shot
    {
        public static void Save(Window w, string path)
        {
            if (string.IsNullOrEmpty(path)) path = Path.Combine(Store.Dir, "preview.png");
            int wd = (int)Math.Ceiling(w.ActualWidth);
            int ht = (int)Math.Ceiling(w.ActualHeight);
            if (wd < 10 || ht < 10) return;

            RenderTargetBitmap ui = new RenderTargetBitmap(wd, ht, 96, 96, PixelFormats.Pbgra32);
            ui.Render(w);

            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                LinearGradientBrush bg = new LinearGradientBrush();
                bg.StartPoint = new Point(0, 0);
                bg.EndPoint = new Point(1, 1);
                bg.GradientStops.Add(new GradientStop(Color.FromRgb(42, 56, 74), 0));
                bg.GradientStops.Add(new GradientStop(Color.FromRgb(26, 32, 44), 0.5));
                bg.GradientStops.Add(new GradientStop(Color.FromRgb(62, 48, 54), 1));
                dc.DrawRectangle(bg, null, new Rect(0, 0, wd, ht));
                dc.DrawImage(ui, new Rect(0, 0, wd, ht));
            }

            RenderTargetBitmap final = new RenderTargetBitmap(wd, ht, 96, 96, PixelFormats.Pbgra32);
            final.Render(dv);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(final));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                enc.Save(fs);
        }
    }
}







