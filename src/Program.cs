using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KeyboardGuard
{
    static class NativeMethods
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegisterWindowMessage(string message);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [DllImport("kernel32.dll")]
        public static extern uint GetOEMCP();

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }

    static class Program
    {
        public static readonly int WM_SHOWME = NativeMethods.RegisterWindowMessage("KeyboardGuard_ShowMainWindow");

        [STAThread]
        static void Main(string[] args)
        {
            bool trayOnly = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--tray", StringComparison.OrdinalIgnoreCase)) trayOnly = true;
                if (string.Equals(args[i], "--dump", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    Dump(args[i + 1]);
                    return;
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\KeyboardGuard_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    // 已经在运行：叫醒已有的窗口
                    if (!trayOnly) NativeMethods.PostMessage((IntPtr)0xffff, WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    AppConfig.Log("程序错误：" + e.Exception.Message);
                    MessageBox.Show(e.Exception.ToString(), "KeyboardGuard 出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };

                MainForm form = new MainForm();
                form.Initialize();
                if (!trayOnly) form.ShowMain();
                Application.Run(new ApplicationContext());
                GC.KeepAlive(form);
                GC.KeepAlive(mutex);
            }
        }

        // 诊断用：KeyboardGuard.exe --dump out.txt
        static void Dump(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Windows build: " + KeyboardManager.WindowsBuild());
            foreach (KbDevice d in KeyboardManager.GetKeyboards())
            {
                sb.AppendLine(string.Format("{0} | err={1} | savedDisabled={2} (known={3}) | pending={4} | looksInternal={5} | looksExternal={6} | {7}",
                    d.Name, d.ErrorCode, d.ConfigDisabled, d.ConfigKnown, d.IsPending, KeyboardManager.LooksInternal(d), KeyboardManager.LooksExternal(d), d.Id));
            }
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }
    }

    static class Proc
    {
        public static int Run(string file, string arguments, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, arguments);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            try
            {
                Encoding enc = Encoding.GetEncoding((int)NativeMethods.GetOEMCP());
                psi.StandardOutputEncoding = enc;
                psi.StandardErrorEncoding = enc;
            }
            catch { }

            using (Process p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                output = (o + errTask.Result).Trim();
                return p.ExitCode;
            }
        }

        public static string Quote(string s)
        {
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }
    }

    static class IconFactory
    {
        public static Icon Make(Color body, bool slash, int size)
        {
            using (Bitmap bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float s = size / 32f;
                    RectangleF r = new RectangleF(1 * s, 7 * s, 30 * s, 19 * s);
                    using (GraphicsPath path = RoundRect(r, 4 * s))
                    using (SolidBrush br = new SolidBrush(body))
                    {
                        g.FillPath(br, path);
                    }
                    for (int row = 0; row < 2; row++)
                        for (int col = 0; col < 7; col++)
                            g.FillRectangle(Brushes.White, (4 + col * 3.6f) * s, (10.5f + row * 4.2f) * s, 2.6f * s, 2.8f * s);
                    g.FillRectangle(Brushes.White, 9 * s, 19.4f * s, 14 * s, 2.8f * s);

                    if (slash)
                    {
                        using (Pen white = new Pen(Color.White, 6 * s))
                        using (Pen red = new Pen(Color.FromArgb(220, 38, 38), 3.5f * s))
                        {
                            white.StartCap = red.StartCap = LineCap.Round;
                            white.EndCap = red.EndCap = LineCap.Round;
                            g.DrawLine(white, 5 * s, 3 * s, 27 * s, 29 * s);
                            g.DrawLine(red, 5 * s, 3 * s, 27 * s, 29 * s);
                        }
                    }
                }
                IntPtr h = bmp.GetHicon();
                Icon tmp = Icon.FromHandle(h);
                Icon icon = (Icon)tmp.Clone();
                tmp.Dispose();
                NativeMethods.DestroyIcon(h);
                return icon;
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
