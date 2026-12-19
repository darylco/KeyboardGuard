using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KeyboardGuard
{
    class MainForm : Form
    {
        const int WM_DEVICECHANGE = 0x0219;

        readonly AppConfig cfg;
        List<KbDevice> devices = new List<KbDevice>();

        NotifyIcon tray;
        ToolStripMenuItem miTrayDisable, miTrayEnable, miTraySmart;

        Label lblName, lblId, lblState, lblHint, lblExternal;
        Button btnDisable, btnEnable, btnRefresh;
        ListView lvDevices;
        ToolStripMenuItem miSetInternal, miIgnore, miUnignore;
        CheckBox chkAutoStart, chkSmart;
        TextBox txtLog;
        Timer debounce;

        Icon icoEnabled, icoDisabled, icoPending, icoUnknown;
        bool busy, exiting, trayHintShown, loadingOptions;
        bool? lastExternal;

        public MainForm()
        {
            cfg = AppConfig.Load();
            BuildUi();
            BuildTray();
            debounce = new Timer();
            debounce.Interval = 1500;
            debounce.Tick += delegate { debounce.Stop(); OnDevicesChanged(); };
            IntPtr forceHandle = Handle;   // 即使不显示窗口，也要能收到设备插拔消息
        }

        // ================= 界面 =================

        void BuildUi()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F);
            Text = "KeyboardGuard · 笔记本内置键盘开关";
            ClientSize = new Size(560, 610);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // --- 内置键盘 ---
            GroupBox grpInternal = new GroupBox();
            grpInternal.Text = "内置键盘";
            grpInternal.SetBounds(12, 10, 536, 162);
            Controls.Add(grpInternal);

            lblName = MkLabel(grpInternal, 14, 24, 508, 20);
            lblId = MkLabel(grpInternal, 14, 45, 508, 18);
            lblId.ForeColor = Color.Gray;
            lblId.Font = new Font(Font.FontFamily, 8F);
            lblState = MkLabel(grpInternal, 14, 66, 508, 28);
            lblState.Font = new Font(Font.FontFamily, 13F, FontStyle.Bold);
            lblHint = MkLabel(grpInternal, 14, 96, 508, 20);
            lblHint.ForeColor = Color.DarkOrange;

            btnDisable = MkButton(grpInternal, "禁用内置键盘", 14, 120, 150, 32);
            btnEnable = MkButton(grpInternal, "恢复内置键盘", 174, 120, 150, 32);
            btnRefresh = MkButton(grpInternal, "刷新", 334, 120, 90, 32);
            btnDisable.Click += async delegate { await ApplyAsync(true, false); };
            btnEnable.Click += async delegate { await ApplyAsync(false, false); };
            btnRefresh.Click += delegate { RefreshAll(); };

            // --- 设备列表 ---
            GroupBox grpDevices = new GroupBox();
            grpDevices.Text = "键盘设备（右键某一行可以设置）";
            grpDevices.SetBounds(12, 180, 536, 206);
            Controls.Add(grpDevices);

            lblExternal = MkLabel(grpDevices, 14, 22, 508, 20);

            lvDevices = new ListView();
            lvDevices.View = View.Details;
            lvDevices.FullRowSelect = true;
            lvDevices.MultiSelect = false;
            lvDevices.HideSelection = false;
            lvDevices.SetBounds(14, 46, 508, 148);
            lvDevices.Columns.Add("名称", 190);
            lvDevices.Columns.Add("角色", 80);
            lvDevices.Columns.Add("状态", 66);
            lvDevices.Columns.Add("设备 ID", 400);
            grpDevices.Controls.Add(lvDevices);

            ContextMenuStrip lvMenu = new ContextMenuStrip();
            miSetInternal = new ToolStripMenuItem("设为内置键盘");
            miIgnore = new ToolStripMenuItem("忽略（不算外接键盘）");
            miUnignore = new ToolStripMenuItem("取消忽略");
            miSetInternal.Click += delegate { SetAsInternal(SelectedDevice()); };
            miIgnore.Click += delegate { SetIgnored(SelectedDevice(), true); };
            miUnignore.Click += delegate { SetIgnored(SelectedDevice(), false); };
            lvMenu.Items.AddRange(new ToolStripItem[] { miSetInternal, new ToolStripSeparator(), miIgnore, miUnignore });
            lvMenu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                KbDevice d = SelectedDevice();
                if (d == null) { e.Cancel = true; return; }
                bool isInternal = IsInternal(d);
                bool ignored = cfg.IsIgnored(d.Id);
                miSetInternal.Enabled = !isInternal;
                miIgnore.Visible = !ignored;
                miIgnore.Enabled = !isInternal;
                miUnignore.Visible = ignored;
            };
            lvDevices.ContextMenuStrip = lvMenu;

            // --- 选项 ---
            GroupBox grpOptions = new GroupBox();
            grpOptions.Text = "选项";
            grpOptions.SetBounds(12, 394, 536, 84);
            Controls.Add(grpOptions);

            chkAutoStart = new CheckBox();
            chkAutoStart.Text = "开机自动启动（在托盘后台运行，不弹管理员确认）";
            chkAutoStart.SetBounds(14, 24, 508, 22);
            grpOptions.Controls.Add(chkAutoStart);
            chkAutoStart.CheckedChanged += delegate { OnAutoStartChanged(); };

            chkSmart = new CheckBox();
            chkSmart.Text = "智能模式：插上外接键盘自动禁用内置键盘，拔掉后自动恢复";
            chkSmart.SetBounds(14, 50, 508, 22);
            grpOptions.Controls.Add(chkSmart);
            chkSmart.CheckedChanged += delegate { OnSmartChanged(); };

            // --- 记录 ---
            Label lblLog = new Label();
            lblLog.Text = "操作记录";
            lblLog.SetBounds(12, 486, 200, 18);
            Controls.Add(lblLog);

            txtLog = new TextBox();
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = SystemColors.Window;
            txtLog.Font = new Font(Font.FontFamily, 8.5F);
            txtLog.SetBounds(12, 506, 536, 94);
            Controls.Add(txtLog);

            ResumeLayout(false);
        }

        Label MkLabel(Control parent, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.AutoSize = false;
            l.AutoEllipsis = true;
            l.SetBounds(x, y, w, h);
            parent.Controls.Add(l);
            return l;
        }

        Button MkButton(Control parent, string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            parent.Controls.Add(b);
            return b;
        }

        void BuildTray()
        {
            int sz = Math.Max(16, SystemInformation.SmallIconSize.Width);
            icoEnabled = IconFactory.Make(Color.FromArgb(46, 158, 91), false, sz);
            icoDisabled = IconFactory.Make(Color.FromArgb(120, 120, 120), true, sz);
            icoPending = IconFactory.Make(Color.FromArgb(224, 138, 0), false, sz);
            icoUnknown = IconFactory.Make(Color.FromArgb(47, 111, 222), false, sz);

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miOpen = new ToolStripMenuItem("打开主界面");
            miOpen.Font = new Font(miOpen.Font, FontStyle.Bold);
            miTrayDisable = new ToolStripMenuItem("禁用内置键盘");
            miTrayEnable = new ToolStripMenuItem("恢复内置键盘");
            miTraySmart = new ToolStripMenuItem("智能模式");
            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");

            miOpen.Click += delegate { ShowMain(); };
            miTrayDisable.Click += async delegate { await ApplyAsync(true, false); };
            miTrayEnable.Click += async delegate { await ApplyAsync(false, false); };
            miTraySmart.Click += delegate { chkSmart.Checked = !chkSmart.Checked; };
            miExit.Click += delegate { ExitApp(); };

            menu.Items.AddRange(new ToolStripItem[] {
                miOpen, new ToolStripSeparator(), miTrayDisable, miTrayEnable,
                new ToolStripSeparator(), miTraySmart, new ToolStripSeparator(), miExit });

            tray = new NotifyIcon();
            tray.Icon = icoUnknown;
            tray.Text = "KeyboardGuard";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowMain(); };
            tray.Visible = true;
        }

        // ================= 生命周期 =================

        public void Initialize()
        {
            devices = KeyboardManager.GetKeyboards();
            AutoPickInternal();
            RefreshAll();
            LoadOptions();
            lastExternal = null;
            EvaluateSmart(true);
        }

        public void ShowMain()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            RefreshAll();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!trayHintShown)
                {
                    trayHintShown = true;
                    Notify("KeyboardGuard 还在托盘里运行。右键托盘图标可以退出。");
                }
                return;
            }
            base.OnFormClosing(e);
        }

        void ExitApp()
        {
            exiting = true;
            debounce.Stop();
            tray.Visible = false;
            tray.Dispose();
            Close();
            Application.Exit();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DEVICECHANGE)
            {
                debounce.Stop();
                debounce.Start();
            }
            else if (m.Msg == Program.WM_SHOWME && Program.WM_SHOWME != 0)
            {
                ShowMain();
            }
            base.WndProc(ref m);
        }

        void OnDevicesChanged()
        {
            RefreshAll();
            EvaluateSmart(false);
        }

        // ================= 状态 =================

        KbDevice InternalDevice() { return KeyboardManager.Find(devices, cfg.InternalId); }

        bool IsInternal(KbDevice d)
        {
            return d != null && string.Equals(d.Id, cfg.InternalId, StringComparison.OrdinalIgnoreCase);
        }

        bool IsExternal(KbDevice d)
        {
            return !IsInternal(d) && !cfg.IsIgnored(d.Id) && d.IsOk && KeyboardManager.LooksExternal(d);
        }

        bool HasExternal() { return devices.Any(IsExternal); }

        bool EffectiveDisabled(KbDevice dev)
        {
            return dev != null && dev.TargetDisabled;
        }

        KbDevice SelectedDevice()
        {
            if (lvDevices.SelectedItems.Count == 0) return null;
            return lvDevices.SelectedItems[0].Tag as KbDevice;
        }

        void AutoPickInternal()
        {
            if (!string.IsNullOrEmpty(cfg.InternalId)) return;
            List<KbDevice> c = devices.Where(KeyboardManager.LooksInternal).ToList();
            if (c.Count == 1)
            {
                cfg.InternalId = c[0].Id;
                cfg.InternalName = c[0].Name;
                cfg.Save();
                AppConfig.Log("自动识别内置键盘：" + c[0].Name);
            }
        }

        void RefreshAll()
        {
            devices = KeyboardManager.GetKeyboards();
            KbDevice dev = InternalDevice();

            // 上次提交的"等待重启"已经有结果了：清掉记忆
            if (dev != null && cfg.PendingAction.Length > 0 && !dev.IsPending)
            {
                bool wanted = cfg.PendingAction == "Disable";
                if (dev.TargetDisabled == wanted)
                    AppConfig.Log((wanted ? "禁用" : "恢复") + "已在重启后生效");
                else
                    AppConfig.Log("上次的" + (wanted ? "禁用" : "恢复") + "没有保存进系统（旧版本的问题），请重新操作一次");
                cfg.PendingAction = "";
                cfg.PendingAt = "";
                cfg.Save();
            }

            UpdateInternalPanel(dev);
            UpdateDeviceList();
            UpdateTray(dev);
            UpdateLog();
        }

        void SetState(string text, Color color)
        {
            lblState.Text = text;
            lblState.ForeColor = color;
        }

        void UpdateInternalPanel(KbDevice dev)
        {
            lblHint.Text = "";
            if (string.IsNullOrEmpty(cfg.InternalId))
            {
                lblName.Text = "设备：（还没选）";
                lblId.Text = "在下面列表里右键笔记本内置键盘（一般带 PS/2，ID 以 ACPI\\ 开头）→「设为内置键盘」";
                SetState("● 未选择内置键盘", Color.DimGray);
                return;
            }
            lblName.Text = "设备：" + cfg.InternalName;
            lblId.Text = cfg.InternalId;

            if (dev == null)
            {
                SetState("● 找不到这个设备", Color.Firebrick);
                lblHint.Text = "可能重装驱动后 ID 变了，请在下面重新「设为内置键盘」。";
            }
            else if (dev.PendingDisable)
            {
                SetState("● 已保存禁用，等待重启生效", Color.DarkOrange);
                lblHint.Text = PendingHint();
            }
            else if (dev.PendingEnable)
            {
                SetState("● 已保存恢复，等待重启生效", Color.DarkOrange);
                lblHint.Text = PendingHint();
            }
            else if (dev.IsOk) SetState("● 启用中", Color.SeaGreen);
            else if (dev.IsDisabled) SetState("● 已禁用（内置键盘已屏蔽）", Color.Firebrick);
            else SetState("● 异常（错误码 " + dev.ErrorCode + "）", Color.Firebrick);
        }

        string PendingHint()
        {
            DateTime at;
            DateTime boot = DateTime.Now - TimeSpan.FromMilliseconds(NativeMethods.GetTickCount64());
            if (DateTime.TryParse(cfg.PendingAt, out at) && boot > at)
                return "设置已保存在系统里，但重启后仍未生效，请把操作记录发给开发者。";
            return "设置已写入系统" + (cfg.PendingAt.Length > 0 ? "（" + cfg.PendingAt + "）" : "") + "，重启电脑后生效。";
        }

        void UpdateDeviceList()
        {
            lvDevices.BeginUpdate();
            lvDevices.Items.Clear();
            foreach (KbDevice d in devices)
            {
                string role;
                if (IsInternal(d)) role = "内置键盘";
                else if (cfg.IsIgnored(d.Id)) role = "已忽略";
                else if (KeyboardManager.LooksExternal(d)) role = "外接键盘";
                else if (KeyboardManager.LooksInternal(d)) role = "可能是内置";
                else role = "其他";

                ListViewItem it = new ListViewItem(d.Name);
                it.SubItems.Add(role);
                string st = d.IsOk ? "正常" : d.IsDisabled ? "已禁用" : "错误 " + d.ErrorCode;
                if (d.PendingDisable) st += "→重启后禁用";
                else if (d.PendingEnable) st += "→重启后恢复";
                it.SubItems.Add(st);
                it.SubItems.Add(d.Id);
                it.Tag = d;
                if (role == "内置键盘") it.Font = new Font(lvDevices.Font, FontStyle.Bold);
                else if (role == "外接键盘" && d.IsOk) it.ForeColor = Color.SeaGreen;
                else if (role == "已忽略") it.ForeColor = Color.Gray;
                lvDevices.Items.Add(it);
            }
            lvDevices.EndUpdate();

            int n = devices.Count(IsExternal);
            if (n > 0)
            {
                lblExternal.Text = "外接键盘：已连接（" + n + " 个键盘接口）";
                lblExternal.ForeColor = Color.SeaGreen;
            }
            else
            {
                lblExternal.Text = "外接键盘：未检测到";
                lblExternal.ForeColor = Color.DimGray;
            }
        }

        void UpdateTray(KbDevice dev)
        {
            string state;
            if (dev == null) { tray.Icon = icoUnknown; state = string.IsNullOrEmpty(cfg.InternalId) ? "未选择" : "找不到设备"; }
            else if (dev.IsPending) { tray.Icon = icoPending; state = "等待重启"; }
            else if (dev.IsDisabled) { tray.Icon = icoDisabled; state = "已禁用"; }
            else if (dev.IsOk) { tray.Icon = icoEnabled; state = "启用中"; }
            else { tray.Icon = icoUnknown; state = "异常"; }

            string text = "KeyboardGuard - 内置键盘：" + state + (cfg.SmartMode ? "（智能）" : "");
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;

            bool hasDevice = dev != null;
            bool eff = EffectiveDisabled(dev);
            miTrayDisable.Enabled = hasDevice && !busy && !eff;
            miTrayEnable.Enabled = hasDevice && !busy && eff;
            btnDisable.Enabled = hasDevice && !busy;
            btnEnable.Enabled = hasDevice && !busy;
            btnRefresh.Enabled = !busy;
        }

        void UpdateLog()
        {
            txtLog.Text = string.Join(Environment.NewLine, AppConfig.RecentLog(50));
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        void Notify(string text)
        {
            try { tray.ShowBalloonTip(4000, "KeyboardGuard", text, ToolTipIcon.Info); } catch { }
        }

        IWin32Window Owner2 { get { return Visible ? this : null; } }

        // ================= 操作 =================

        async Task ApplyAsync(bool disable, bool auto)
        {
            if (busy) return;
            KbDevice dev = InternalDevice();
            if (dev == null)
            {
                if (!auto) MessageBox.Show(Owner2, "还没有选好内置键盘。请在设备列表里右键 →「设为内置键盘」。", "KeyboardGuard", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (disable && !auto && !HasExternal())
            {
                DialogResult ok = MessageBox.Show(Owner2,
                    "现在没检测到外接键盘！\r\n\r\n禁用后没有外接键盘的话，只能用登录界面右下角「辅助功能 → 屏幕键盘」打字。\r\n\r\n仍然要禁用吗？",
                    "KeyboardGuard", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ok != DialogResult.Yes) return;
            }

            busy = true;
            UpdateTray(dev);
            Cursor = Cursors.WaitCursor;
            string id = dev.Id;
            ChangeResult r = await Task.Run(() => KeyboardManager.SetEnabled(id, !disable));
            Cursor = Cursors.Default;
            busy = false;

            string label = disable ? "禁用" : "恢复";
            string src = auto ? "[智能模式] " : "";

            if (!r.Success)
            {
                AppConfig.Log(src + label + "失败（" + r.Method + "）：" + OneLine(r.Output));
                RefreshAll();
                if (auto) Notify(label + "内置键盘失败，打开主界面查看记录。");
                else MessageBox.Show(Owner2, label + "失败：\r\n\r\n" + r.Output, "KeyboardGuard", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (r.RebootRequired)
            {
                cfg.PendingAction = disable ? "Disable" : "Enable";
                cfg.PendingAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                cfg.Save();
                AppConfig.Log(src + label + "已写入系统（" + r.Method + "），重启后生效");
                RefreshAll();
                if (auto)
                {
                    Notify((disable ? "检测到外接键盘，" : "外接键盘已拔掉，") + "已提交" + label + "内置键盘，重启电脑后生效。");
                }
                else
                {
                    DialogResult rb = MessageBox.Show(Owner2, "已提交" + label + "，需要重启电脑才能生效。\r\n\r\n现在重启吗？",
                        "KeyboardGuard", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (rb == DialogResult.Yes)
                    {
                        AppConfig.Log("用户选择立即重启");
                        Process.Start("shutdown.exe", "/r /t 0");
                    }
                }
            }
            else
            {
                cfg.PendingAction = "";
                cfg.PendingAt = "";
                cfg.Save();
                AppConfig.Log(src + label + "内置键盘成功，立即生效（" + r.Method + "）");
                RefreshAll();
                if (auto) Notify((disable ? "检测到外接键盘，已禁用内置键盘。" : "外接键盘已拔掉，已恢复内置键盘。"));
            }
        }

        static string OneLine(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 200 ? s.Substring(0, 200) + "…" : s;
        }

        void EvaluateSmart(bool force)
        {
            if (busy) { debounce.Stop(); debounce.Start(); return; }
            bool ext = HasExternal();
            bool changed = !lastExternal.HasValue || lastExternal.Value != ext;
            lastExternal = ext;
            if (!cfg.SmartMode || !(force || changed)) return;

            KbDevice dev = InternalDevice();
            if (dev == null) return;
            bool eff = EffectiveDisabled(dev);
            if (ext && !eff) { Task t = ApplyAsync(true, true); }
            else if (!ext && eff) { Task t = ApplyAsync(false, true); }
        }

        void SetAsInternal(KbDevice d)
        {
            if (d == null || IsInternal(d)) return;
            KbDevice old = InternalDevice();
            if (old != null && (old.IsDisabled || old.TargetDisabled))
            {
                MessageBox.Show(Owner2, "原来选的「" + old.Name + "」现在是禁用状态（或等待重启），请先恢复它再更换。",
                    "KeyboardGuard", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult ok = MessageBox.Show(Owner2, "把「" + d.Name + "」设为笔记本内置键盘？\r\n\r\n" + d.Id,
                "KeyboardGuard", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ok != DialogResult.Yes) return;

            cfg.InternalId = d.Id;
            cfg.InternalName = d.Name;
            cfg.PendingAction = "";
            cfg.PendingAt = "";
            cfg.Ignored.RemoveAll(x => string.Equals(x, d.Id, StringComparison.OrdinalIgnoreCase));
            cfg.Save();
            AppConfig.Log("设为内置键盘：" + d.Name);
            lastExternal = null;
            RefreshAll();
        }

        void SetIgnored(KbDevice d, bool ignore)
        {
            if (d == null) return;
            cfg.Ignored.RemoveAll(x => string.Equals(x, d.Id, StringComparison.OrdinalIgnoreCase));
            if (ignore) cfg.Ignored.Add(d.Id);
            cfg.Save();
            AppConfig.Log((ignore ? "忽略设备：" : "取消忽略：") + d.Name);
            RefreshAll();
            EvaluateSmart(false);
        }

        void LoadOptions()
        {
            loadingOptions = true;
            bool auto = AutoStart.IsEnabled();
            if (auto && !AutoStart.PointsToCurrentExe())
            {
                string err;
                if (AutoStart.Enable(out err)) AppConfig.Log("程序位置变了，已更新开机自启路径");
            }
            chkAutoStart.Checked = auto;
            chkSmart.Checked = cfg.SmartMode;
            miTraySmart.Checked = cfg.SmartMode;
            loadingOptions = false;
            UpdateLog();
        }

        void OnAutoStartChanged()
        {
            if (loadingOptions) return;
            string err;
            bool want = chkAutoStart.Checked;
            bool ok = want ? AutoStart.Enable(out err) : AutoStart.Disable(out err);
            if (!ok)
            {
                MessageBox.Show(Owner2, "设置开机自启失败：\r\n\r\n" + err, "KeyboardGuard", MessageBoxButtons.OK, MessageBoxIcon.Error);
                loadingOptions = true;
                chkAutoStart.Checked = !want;
                loadingOptions = false;
                return;
            }
            AppConfig.Log(want ? "开启开机自启" : "关闭开机自启");
            UpdateLog();
        }

        void OnSmartChanged()
        {
            if (loadingOptions) return;
            cfg.SmartMode = chkSmart.Checked;
            cfg.Save();
            miTraySmart.Checked = cfg.SmartMode;
            AppConfig.Log(cfg.SmartMode ? "开启智能模式" : "关闭智能模式");
            RefreshAll();
            if (cfg.SmartMode)
            {
                if (!chkAutoStart.Checked)
                    Notify("提示：智能模式需要程序在后台运行，建议同时勾选「开机自动启动」。");
                EvaluateSmart(true);
            }
        }
    }
}
