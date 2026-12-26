// HTTPS 域名选路助手 - 卸载程序（需管理员权限；支持 /S 静默卸载）
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CCGuardSetup
{
    static class Common
    {
        public const string TaskName = "CCSwitchIpGuard";
        public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunVal = "CCSwitchIpGuard";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CCSwitchIpGuard";
        public const string BlockStart = "# >>> cc-switch-ip-guard >>>";
        public const string BlockEnd = "# <<< cc-switch-ip-guard <<<";

        public static void RunHidden(string file, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception) { }
        }
        public static int RunWait(string file, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi)) { p.WaitForExit(20000); return p.ExitCode; }
            }
            catch (Exception) { return -1; }
        }
        public static void KillGuards()
        {
            string[] names = new string[] { "CCSwitchIpGuardUi", "CCSwitchIpGuard" };
            foreach (string n in names)
            {
                try { foreach (Process p in Process.GetProcessesByName(n)) { try { p.Kill(); } catch (Exception) { } } }
                catch (Exception) { }
            }
            System.Threading.Thread.Sleep(900);
        }
        public static void DeleteTask() { RunWait("schtasks.exe", "/Delete /TN " + TaskName + " /F"); }
        public static void DeleteRegistryAutostart()
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(RunVal, false); } catch (Exception) { }
            try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(RunVal, false); } catch (Exception) { }
        }
        public static string StripBlocks(string original)
        {
            if (original.StartsWith("\u00ef\u00bb\u00bf", StringComparison.Ordinal))
                return original.Substring(0,3) + StripBlocks(original.Substring(3));
            StringBuilder output = new StringBuilder();
            bool inside = false;
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(original, @"[^\n]*\n|[^\n]+$"))
            {
                string t = match.Value.Trim();
                if (t == BlockStart) { if (inside) return original; inside = true; }
                else if (t == BlockEnd) { if (!inside) return original; inside = false; }
                else if (!inside) output.Append(match.Value);
            }
            return inside ? original : output.ToString();
        }
        public static void RemoveHostsBlock()
        {
            try
            {
                string hostsPath = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
                if (!File.Exists(hostsPath)) return;
                Encoding raw = Encoding.GetEncoding(28591);
                string original = raw.GetString(File.ReadAllBytes(hostsPath));
                string clean = StripBlocks(original);
                if (clean == original) return;
                File.WriteAllBytes(hostsPath, raw.GetBytes(clean));
                RunHidden("ipconfig.exe", "/flushdns");
            }
            catch (Exception) { }
        }
        public static bool HasArg(string[] args, string a)
        {
            foreach (string s in args) if (string.Equals(s, a, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        public static void DeleteShortcuts()
        {
            foreach (string title in new[] { "HTTPS 域名选路助手", "CC Switch IP Guard" })
            {
                foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
                                              Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
                {
                    try
                    {
                        string root = Environment.GetFolderPath(folder);
                        if (String.IsNullOrEmpty(root)) continue;
                        bool menu = folder == Environment.SpecialFolder.Programs || folder == Environment.SpecialFolder.CommonPrograms;
                        string dir = menu ? Path.Combine(root, title) : root;
                        if (!Directory.Exists(dir)) continue;
                        File.Delete(Path.Combine(dir, title + ".lnk"));
                        if (menu)
                        {
                            File.Delete(Path.Combine(dir, "卸载 " + title + ".lnk"));
                            if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
                        }
                    }
                    catch (Exception) { }
                }
            }
        }
    }

    class UninstallForm : Form
    {
        readonly string dir;
        readonly bool silent;
        Label status;
        Button btnGo, btnCancel;

        public UninstallForm(string dir, bool silent)
        {
            this.dir = dir; this.silent = silent;
            Text = "卸载 HTTPS 域名选路助手";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(500, 236);
            BackColor = Color.FromArgb(0xF6, 0xF5, 0xF2);
            Font = new Font("Microsoft YaHei UI", 9f);

            Label t = new Label();
            t.Text = "卸载 HTTPS 域名选路助手";
            t.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            t.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E);
            t.AutoSize = true; t.Location = new Point(22, 18);
            Controls.Add(t);

            Label d = new Label();
            d.Text = "将会：停止后台守护、删除开机自启（计划任务 / 注册表 Run）、清理 hosts 中的自动区块，\r\n并移除程序文件与快捷方式。用户自定义域名等配置随安装目录一起删除。";
            d.ForeColor = Color.FromArgb(0x78, 0x73, 0x69);
            d.Location = new Point(24, 58); d.Size = new Size(456, 46);
            Controls.Add(d);

            status = new Label();
            status.Text = "安装目录：" + dir;
            status.ForeColor = Color.FromArgb(0xA6, 0xA1, 0x97);
            status.Location = new Point(24, 112); status.Size = new Size(456, 40);
            Controls.Add(status);

            btnGo = new Button();
            btnGo.Text = "卸载"; btnGo.Size = new Size(100, 34); btnGo.Location = new Point(378, 184);
            btnGo.BackColor = Color.FromArgb(0x2B, 0x2A, 0x26); btnGo.ForeColor = Color.White;
            btnGo.FlatStyle = FlatStyle.Flat; btnGo.FlatAppearance.BorderSize = 0;
            btnGo.Click += delegate { DoUninstall(); };
            Controls.Add(btnGo);

            btnCancel = new Button();
            btnCancel.Text = "取消"; btnCancel.Size = new Size(88, 34); btnCancel.Location = new Point(282, 184);
            btnCancel.BackColor = Color.White; btnCancel.ForeColor = Color.FromArgb(0x24, 0x22, 0x1E);
            btnCancel.FlatStyle = FlatStyle.Flat; btnCancel.FlatAppearance.BorderColor = Color.FromArgb(0xD3, 0xCE, 0xC4);
            btnCancel.Click += delegate { Close(); };
            Controls.Add(btnCancel);
        }

        void DoUninstall()
        {
            btnGo.Enabled = false; btnCancel.Enabled = false;
            status.Text = "正在停止后台守护…"; Application.DoEvents();
            Common.KillGuards();
            status.Text = "正在删除开机自启…"; Application.DoEvents();
            Common.DeleteTask();
            Common.DeleteRegistryAutostart();
            try { Registry.LocalMachine.DeleteSubKeyTree(Common.UninstallKey, false); } catch (Exception) { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Common.UninstallKey, false); } catch (Exception) { }
            status.Text = "正在清理 hosts 与快捷方式…"; Application.DoEvents();
            Common.RemoveHostsBlock();
            Common.DeleteShortcuts();
            string finalDir = dir.TrimEnd('\\');
            if (!silent)
            {
                status.Text = "卸载完成。";
                MessageBox.Show(this, "HTTPS 域名选路助手 已卸载。\n\n程序文件将在窗口关闭后自动删除。", "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            // 延迟删除安装目录（当前 exe 正从该目录运行，需等本进程退出）
            string tmp = Path.GetTempPath();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + finalDir + "\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = tmp;
                Process.Start(psi);
            }
            catch (Exception) { }
            Environment.Exit(0);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool silent = Common.HasArg(args, "/S");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (silent)
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                Common.KillGuards();
                Common.DeleteTask();
                Common.DeleteRegistryAutostart();
                try { Registry.LocalMachine.DeleteSubKeyTree(Common.UninstallKey, false); } catch (Exception) { }
                try { Registry.CurrentUser.DeleteSubKeyTree(Common.UninstallKey, false); } catch (Exception) { }
                Common.RemoveHostsBlock();
                Common.DeleteShortcuts();
                string finalDir = dir.TrimEnd('\\');
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + finalDir + "\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.WindowStyle = ProcessWindowStyle.Hidden;
                    psi.WorkingDirectory = Path.GetTempPath();
                    Process.Start(psi);
                }
                catch (Exception) { }
                return;
            }
            Application.Run(new UninstallForm(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), false));
        }
    }
}