using System;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace KeyboardGuard
{
    /// <summary>
    /// 开机自启：用"任务计划程序"在登录时以最高权限启动，
    /// 这样开机不会弹 UAC（注册表 Run 键无法自启需要管理员的程序）。
    /// </summary>
    static class AutoStart
    {
        public const string TaskName = "KeyboardGuard";

        static string Schtasks { get { return Path.Combine(Environment.SystemDirectory, "schtasks.exe"); } }

        public static bool IsEnabled()
        {
            string o;
            try { return Proc.Run(Schtasks, "/Query /TN " + Proc.Quote(TaskName), out o) == 0; }
            catch { return false; }
        }

        public static bool PointsToCurrentExe()
        {
            string o;
            try
            {
                if (Proc.Run(Schtasks, "/Query /TN " + Proc.Quote(TaskName) + " /XML", out o) != 0) return false;
                return o.IndexOf(SecurityElement.Escape(Application.ExecutablePath), StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        public static bool Enable(out string error)
        {
            error = "";
            string user = WindowsIdentity.GetCurrent().Name;
            string exe = Application.ExecutablePath;
            string xml = Template
                .Replace("%USER%", SecurityElement.Escape(user))
                .Replace("%EXE%", SecurityElement.Escape(exe));
            string tmp = Path.Combine(Path.GetTempPath(), "KeyboardGuard_task.xml");
            try
            {
                File.WriteAllText(tmp, xml, Encoding.Unicode);
                string o;
                int code = Proc.Run(Schtasks, "/Create /TN " + Proc.Quote(TaskName) + " /XML " + Proc.Quote(tmp) + " /F", out o);
                if (code != 0) { error = o; return false; }
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public static bool Disable(out string error)
        {
            error = "";
            try
            {
                string o;
                int code = Proc.Run(Schtasks, "/Delete /TN " + Proc.Quote(TaskName) + " /F", out o);
                if (code != 0 && IsEnabled()) { error = o; return false; }
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        // 注意：笔记本用电池时也要能启动，所以关掉了"仅交流电源时启动"
        const string Template =
@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>KeyboardGuard 内置键盘开关 - 登录时在托盘启动</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>%USER%</UserId>
      <Delay>PT5S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>%USER%</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>%EXE%</Command>
      <Arguments>--tray</Arguments>
    </Exec>
  </Actions>
</Task>";
    }
}
