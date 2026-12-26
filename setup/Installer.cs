// CC Switch IP Guard - 安装程序（需管理员权限；支持 /S 静默安装、/DIR=<路径>、/NOUI）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CCGuardSetup
{
    static class InstallerCore
    {
        public const string Version = "1.8.1";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CCSwitchIpGuard";

        public static string DefaultDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CCSwitchIpGuard");
        }

        public static void Extract(string resName, string dest)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new Exception("安装包缺少组件：" + resName);
                using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[1 << 20];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
            }
        }

        public static void WriteRunHiddenVbs(string dir)
        {
            string exe = Path.Combine(dir, "CCSwitchIpGuard.exe");
            string vbs = "Set ws = CreateObject(\"WScript.Shell\")\r\nws.Run \"\"\"" + exe + "\"\" --silent\", 0, False\r\n";
            File.WriteAllText(Path.Combine(dir, "run-hidden.vbs"), vbs, Encoding.Default);
        }

        public static void CreateAutostartTask(string dir)
        {
            string vbs = Path.Combine(dir, "run-hidden.vbs");
            string tr = "\"\\\"wscript.exe\\\" //nologo \\\"" + vbs + "\\\"\"";
            string args = "/Create /TN " + Common.TaskName + " /TR " + tr + " /SC ONLOGON /RL HIGHEST /F";
            int code = Common.RunWait("schtasks.exe", args);
            if (code != 0) throw new Exception("注册开机自启计划任务失败（schtasks 退出码 " + code + "）");
        }

        static void CreateShortcut(string lnkPath, string target, string workDir, string desc)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t);
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
            Type sct = sc.GetType();
            sct.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            sct.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir ?? "" });
            sct.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc ?? "" });
            sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            Marshal.FinalReleaseComObject(sc);
            Marshal.FinalReleaseComObject(sh);
        }

        public static void CreateShortcuts(string dir)
        {
            string ui = Path.Combine(dir, "CCSwitchIpGuardUi.exe");
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            CreateShortcut(Path.Combine(desk, "CC Switch IP Guard.lnk"), ui, dir, "CC Switch IP Guard");
            string sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "CC Switch IP Guard");
            Directory.CreateDirectory(sm);
            CreateShortcut(Path.Combine(sm, "CC Switch IP Guard.lnk"), ui, dir, "CC Switch IP Guard");
            string un = Path.Combine(dir, "Uninstall.exe");
            if (File.Exists(un)) CreateShortcut(Path.Combine(sm, "卸载 CC Switch IP Guard.lnk"), un, dir, "卸载 CC Switch IP Guard");
        }

        public static void WriteUninstallRegistry(string dir)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "CC Switch IP Guard");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "CC Switch IP Guard");
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", Path.Combine(dir, "CCSwitchIpGuardUi.exe"));
                k.SetValue("UninstallString", "\"" + Path.Combine(dir, "Uninstall.exe") + "\"");
                k.SetValue("QuietUninstallString", "\"" + Path.Combine(dir, "Uninstall.exe") + "\" /S");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                long size = 0;
                try { foreach (string f in Directory.GetFiles(dir)) size += new FileInfo(f).Length; } catch (Exception) { }
                k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, size / 1024), RegistryValueKind.DWord);
            }
        }

        public static void Install(string dir, bool autoStart, bool desktop, bool launch, Action<string> progress)
        {
            dir = dir.TrimEnd('\\');
            if (progress != null) progress("正在停止旧版本…");
            Directory.CreateDirectory(dir);
            Common.KillGuards();

            if (progress != null) progress("正在复制程序文件…");
            Extract("payload.guard.exe", Path.Combine(dir, "CCSwitchIpGuard.exe"));
            Extract("payload.ui.exe", Path.Combine(dir, "CCSwitchIpGuardUi.exe"));
            Extract("payload.Uninstall.exe", Path.Combine(dir, "Uninstall.exe"));
            Extract("payload.dashboard.html", Path.Combine(dir, "dashboard.html"));
            Extract("payload.README.md", Path.Combine(dir, "README.md"));
            Extract("payload.LICENSE.txt", Path.Combine(dir, "LICENSE.txt"));
            Extract("payload.LICENSE-Node.txt", Path.Combine(dir, "LICENSE-Node.txt"));
            string cfg = Path.Combine(dir, "config.json");
            if (!File.Exists(cfg)) Extract("payload.config.json", cfg);

            if (progress != null) progress("正在配置开机自启与快捷方式…");
            Common.DeleteTask();
            Common.DeleteRegistryAutostart();
            WriteRunHiddenVbs(dir);
            if (autoStart) CreateAutostartTask(dir);
            if (desktop) CreateShortcuts(dir);
            WriteUninstallRegistry(dir);

            if (progress != null) progress("正在启动后台守护…");
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(dir, "CCSwitchIpGuard.exe"), "--silent");
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception) { }

            if (progress != null) progress("安装完成");
            System.Threading.Thread.Sleep(1200);
            if (launch)
            {
                try
                {
                    // 通过 explorer 启动，避免子进程继承管理员令牌
                    Process.Start("explorer.exe", "\"" + Path.Combine(dir, "CCSwitchIpGuardUi.exe") + "\"");
                }
                catch (Exception) { }
            }
        }
    }

    class InstallerForm : Form
    {
        readonly bool silent;
        readonly string silentDir;
        TextBox txtDir;
        CheckBox cbAuto, cbDesktop, cbLaunch;
        Label lblStatus;
        Button btnInstall, btnCancel;

        public InstallerForm(bool silent, string silentDir)
        {
            this.silent = silent; this.silentDir = silentDir;
            Text = "安装 CC Switch IP Guard";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(600, 412);
            BackColor = Color.FromArgb(0xF6, 0xF5, 0xF2);
            Font = new Font("Microsoft YaHei UI", 9f);

            Label t = new Label();
            t.Text = "安装 CC Switch IP Guard";
            t.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
            t.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E);
            t.AutoSize = true; t.Location = new Point(26, 20);
            Controls.Add(t);

            Label sub = new Label();
            sub.Text = "v" + InstallerCore.Version + " · 本地 hosts 智能选路工具：实时监测并自动把最稳的 IP 写入 hosts，换网自动恢复";
            sub.ForeColor = Color.FromArgb(0x78, 0x73, 0x69);
            sub.AutoSize = true; sub.Location = new Point(28, 60);
            Controls.Add(sub);

            Label lDir = new Label();
            lDir.Text = "安装位置";
            lDir.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E);
            lDir.AutoSize = true; lDir.Location = new Point(28, 100);
            Controls.Add(lDir);

            txtDir = new TextBox();
            txtDir.Text = InstallerCore.DefaultDir();
            txtDir.Location = new Point(28, 124); txtDir.Size = new Size(452, 26);
            txtDir.BorderStyle = BorderStyle.FixedSingle; txtDir.BackColor = Color.White;
            Controls.Add(txtDir);

            Button btnBrowse = new Button();
            btnBrowse.Text = "浏览…"; btnBrowse.Size = new Size(84, 28); btnBrowse.Location = new Point(490, 123);
            btnBrowse.BackColor = Color.White; btnBrowse.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E);
            btnBrowse.FlatStyle = FlatStyle.Flat; btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(0xD3, 0xCE, 0xC4);
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fb = new FolderBrowserDialog())
                {
                    fb.Description = "选择安装目录";
                    string cur = txtDir.Text.Trim();
                    try { if (Directory.Exists(cur)) fb.SelectedPath = cur; else if (Directory.Exists(Path.GetDirectoryName(cur))) fb.SelectedPath = Path.GetDirectoryName(cur); } catch (Exception) { }
                    if (fb.ShowDialog(this) == DialogResult.OK)
                    {
                        string sel = fb.SelectedPath;
                        if (!sel.EndsWith("CCSwitchIpGuard", StringComparison.OrdinalIgnoreCase)) sel = Path.Combine(sel, "CCSwitchIpGuard");
                        txtDir.Text = sel;
                    }
                }
            };
            Controls.Add(btnBrowse);

            cbAuto = new CheckBox();
            cbAuto.Text = "开机自启（计划任务，推荐）：登录 Windows 后后台静默运行，不弹 UAC";
            cbAuto.AutoSize = true; cbAuto.Checked = true;
            cbAuto.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E); cbAuto.BackColor = Color.FromArgb(0xF6, 0xF5, 0xF2);
            cbAuto.Location = new Point(28, 172);
            Controls.Add(cbAuto);

            cbDesktop = new CheckBox();
            cbDesktop.Text = "创建桌面快捷方式（开始菜单快捷方式始终创建）";
            cbDesktop.AutoSize = true; cbDesktop.Checked = true;
            cbDesktop.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E); cbDesktop.BackColor = Color.FromArgb(0xF6, 0xF5, 0xF2);
            cbDesktop.Location = new Point(28, 204);
            Controls.Add(cbDesktop);

            cbLaunch = new CheckBox();
            cbLaunch.Text = "安装完成后启动 CC Switch IP Guard";
            cbLaunch.AutoSize = true; cbLaunch.Checked = true;
            cbLaunch.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E); cbLaunch.BackColor = Color.FromArgb(0xF6, 0xF5, 0xF2);
            cbLaunch.Location = new Point(28, 236);
            Controls.Add(cbLaunch);

            Label note = new Label();
            note.Text = "仅限非商业使用，禁止商用。许可条款见安装目录中的 LICENSE.txt。\r\n安装需要管理员权限。已有 config.json 和 domains.json 会保留。";
            note.ForeColor = Color.FromArgb(0x55, 0x50, 0x48);
            note.Font = new Font("Microsoft YaHei UI", 8.5f);
            note.Location = new Point(28, 274); note.Size = new Size(548, 42);
            Controls.Add(note);

            lblStatus = new Label();
            lblStatus.Text = "准备就绪";
            lblStatus.ForeColor = Color.FromArgb(0x78, 0x73, 0x69);
            lblStatus.Location = new Point(28, 330); lblStatus.Size = new Size(548, 22);
            Controls.Add(lblStatus);

            btnInstall = new Button();
            btnInstall.Text = "安装"; btnInstall.Size = new Size(112, 38); btnInstall.Location = new Point(378, 358);
            btnInstall.BackColor = Color.FromArgb(0x2B, 0x2A, 0x26); btnInstall.ForeColor = Color.White;
            btnInstall.FlatStyle = FlatStyle.Flat; btnInstall.FlatAppearance.BorderSize = 0;
            btnInstall.Click += delegate { StartInstall(); };
            Controls.Add(btnInstall);

            btnCancel = new Button();
            btnCancel.Text = "取消"; btnCancel.Size = new Size(88, 38); btnCancel.Location = new Point(496, 358);
            btnCancel.BackColor = Color.White; btnCancel.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E);
            btnCancel.FlatStyle = FlatStyle.Flat; btnCancel.FlatAppearance.BorderColor = Color.FromArgb(0xD3, 0xCE, 0xC4);
            btnCancel.Click += delegate { Close(); };
            Controls.Add(btnCancel);

            AcceptButton = btnInstall; CancelButton = btnCancel;
        }

        void StartInstall()
        {
            string dir = txtDir.Text.Trim();
            if (dir.Length == 0) { MessageBox.Show(this, "请填写安装位置。", "CC Switch IP Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            try { dir = Path.GetFullPath(dir); } catch (Exception) { MessageBox.Show(this, "安装位置无效。", "CC Switch IP Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            btnInstall.Enabled = false; btnCancel.Enabled = false; txtDir.Enabled = false;
            try
            {
                InstallerCore.Install(dir, cbAuto.Checked, cbDesktop.Checked, cbLaunch.Checked, delegate (string s) { lblStatus.Text = s; Application.DoEvents(); });
                MessageBox.Show(this, "CC Switch IP Guard 已成功安装到：\n" + dir + "\n\n后台守护已启动，桌面快捷方式可直接打开界面；右上角“设置”可管理开机自启与检测周期。", "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                lblStatus.Text = "安装失败：" + ex.Message;
                btnInstall.Enabled = true; btnCancel.Enabled = true; txtDir.Enabled = true;
                MessageBox.Show(this, "安装失败：\n" + ex.Message, "CC Switch IP Guard", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    static class SetupProgram
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool silent = Common.HasArg(args, "/S");
            string dir = null;
            foreach (string a in args)
                if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase)) dir = a.Substring(5).Trim('"');
            if (dir == null || dir.Length == 0) dir = InstallerCore.DefaultDir();
            if (silent)
            {
                try
                {
                    InstallerCore.Install(dir, true, true, false, null);
                    File.AppendAllText(Path.Combine(dir, "setup.log"), DateTime.Now.ToString("s") + " silent install ok -> " + dir + "\r\n", Encoding.UTF8);
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "ccguard_setup_error.log"), ex.ToString() + "\r\n"); } catch (Exception) { }
                    Environment.Exit(1);
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm(false, dir));
        }
    }
}