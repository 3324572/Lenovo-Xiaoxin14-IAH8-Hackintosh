using System.Diagnostics;
using WEXGuard.Core;
using WEXGuard.Manager.Windows;

namespace WEXGuard.EfiDownloader;

public sealed class DownloaderForm : Form
{
    private readonly TextBox _txtHardware = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9F), BackColor = Color.FromArgb(246, 248, 252) };
    private readonly Label _lblGate = new() { AutoSize = true, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), Text = "正在读取主板与机型信息…" };
    private readonly Button _btnRefresh = new() { Text = "重新自检硬件", AutoSize = true };
    private readonly TextBox _txtUrl = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtOcPath = new() { Width = 360 };
    private readonly TextBox _txtBackup = new() { Width = 430 };
    private readonly Button _btnMount = new() { Text = "自动查找/挂载 EFI 分区", Width = 185, Height = 28 };
    private readonly Button _btnUnmount = new() { Text = "卸载 EFI 盘符", Width = 115, Height = 28 };
    private readonly Button _btnGh = new() { Text = "从 GitHub 下载 EFI 并部署到本机", Width = 330, Height = 42, BackColor = Color.FromArgb(35, 96, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold) };
    private readonly Button _btnLocal = new() { Text = "选择本地 EFI zip 离线部署（不联网）", Width = 280, Height = 42 };
    private readonly Button _btnOpenBk = new() { Text = "打开备份目录", Width = 120, Height = 28 };
    private readonly TextBox _txtLog = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 9F), BackColor = Color.FromArgb(22, 24, 30), ForeColor = Color.FromArgb(230, 234, 242) };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Bottom, Height = 6, Style = ProgressBarStyle.Continuous };

    private HardwareProfile _profile = new();
    private GateResult? _gate;
    private bool _busy;
    private static readonly string SavedUrlFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WEXGuardManager", "efi_downloader_url.txt");

    public DownloaderForm()
    {
        Text = "小新14 IAH8 EFI 自动下载部署器 — 仅限主板 LNVNB161216 / 机型 83BF / i5-12450H";
        Width = 980; Height = 860; MinimumSize = new Size(900, 780);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Icon;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 152));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // 1. Hardware
        var gbHw = new GroupBox { Text = "1. 主板与机型强校验（主板型号指纹锁：LENOVO + 83BF + 主板 LNVNB161216 + i5-12450H + 核显 8086:46A3；不锁唯一出厂序列号）", Dock = DockStyle.Fill };
        var hwPanel = new Panel { Dock = DockStyle.Fill };
        var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, FlowDirection = FlowDirection.LeftToRight };
        topBar.Controls.AddRange(new Control[] { _lblGate, _btnRefresh });
        _btnRefresh.Click += (s, e) => RefreshHardware();
        hwPanel.Controls.Add(_txtHardware);
        hwPanel.Controls.Add(topBar);
        gbHw.Controls.Add(hwPanel);
        root.Controls.Add(gbHw, 0, 0);

        // 2. GitHub URL
        var gbUrl = new GroupBox { Text = "2. GitHub 仓库 Release 地址（自动下载 EFI zip 与 SHA256SUMS.txt 并核对哈希，防止下载包被掉包）", Dock = DockStyle.Fill };
        var urlPanel = new Panel { Dock = DockStyle.Fill };
        _txtUrl.SetBounds(10, 24, 900, 28);
        _txtUrl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        var hint = new Label { Text = "支持粘贴 Release 页面地址（…/releases/tag/v1.0.0）、releases/download 目录地址或 EFI zip 直链。注意：需先把 Release 发到 GitHub。", AutoSize = true, ForeColor = Color.DimGray };
        hint.SetBounds(10, 54, 900, 22);
        urlPanel.Controls.Add(_txtUrl);
        urlPanel.Controls.Add(hint);
        gbUrl.Controls.Add(urlPanel);
        root.Controls.Add(gbUrl, 0, 1);

        // 3. Target
        var gbTarget = new GroupBox { Text = "3. 目标 EFI 分区（可填盘符根目录如 S:\\ 或 OC 目录；默认写部署前已有 OpenCore 的分区）", Dock = DockStyle.Fill };
        var tp = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(6, 20, 0, 0) };
        _txtOcPath.Width = 440;
        _btnMount.Click += (s, e) => DoMount();
        _btnUnmount.Click += (s, e) => DoUnmount();
        tp.Controls.AddRange(new Control[] { _txtOcPath, _btnMount, _btnUnmount });
        gbTarget.Controls.Add(tp);
        root.Controls.Add(gbTarget, 0, 2);

        // 4. Backup
        var gbBk = new GroupBox { Text = "4. 自动备份目录（部署前完整备份现有 OC 和 BOOTx64.efi，出错自动回滚）", Dock = DockStyle.Fill };
        var bp = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(6, 20, 0, 0) };
        _btnOpenBk.Click += (s, e) => { try { Directory.CreateDirectory(_txtBackup.Text); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _txtBackup.Text + "\"") { UseShellExecute = true }); } catch (Exception ex) { Log(ex.Message); } };
        bp.Controls.AddRange(new Control[] { _txtBackup, _btnOpenBk });
        gbBk.Controls.Add(bp);
        root.Controls.Add(gbBk, 0, 3);

        // 5. Actions
        var act = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(4, 8, 0, 0) };
        _btnGh.Click += (s, e) => RunDownloadDeploy();
        _btnLocal.Click += (s, e) => RunLocalZipDeploy();
        act.Controls.AddRange(new Control[] { _btnGh, _btnLocal });
        root.Controls.Add(act, 0, 4);

        // 6. Log + progress
        var gbLog = new GroupBox { Text = "运行日志（除从 GitHub 下载 EFI 安装包外，序列号/硬件信息绝不上传）", Dock = DockStyle.Fill };
        var lp = new Panel { Dock = DockStyle.Fill };
        lp.Controls.Add(_txtLog);
        lp.Controls.Add(_progress);
        gbLog.Controls.Add(lp);
        root.Controls.Add(gbLog, 0, 5);

        Controls.Add(root);

        _txtUrl.Text = LoadSavedUrl();
        _txtBackup.Text = OcPaths.DefaultBackupRoot();
        _txtOcPath.Text = DefaultOcPath();

        Shown += (s, e) =>
        {
            Log("EFI 自动下载部署器启动。锁定主板型号 LNVNB161216（非主板唯一出厂序列号），其它机型/主板一律拒绝写盘。");
            Log("提醒：程序会从所填 GitHub Release 下载 " + GitHubEfiDeployService.EfiZipAssetName + " 与 " + GitHubEfiDeployService.SumsAssetName + "，核对 SHA-256 后才写盘。");
            RefreshHardware();
        };
        FormClosing += (s, e) => SaveUrl(_txtUrl.Text);
    }

    private static string LoadSavedUrl()
    {
        try { if (File.Exists(SavedUrlFile)) { string t = File.ReadAllText(SavedUrlFile).Trim(); if (t.Length > 0) return t; } } catch { }
        return GitHubEfiDeployService.DefaultGithubInput;
    }
    private static void SaveUrl(string url)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(SavedUrlFile)!); File.WriteAllText(SavedUrlFile, url.Trim()); } catch { }
    }
    private static string DefaultOcPath()
    {
        try
        {
            foreach (var r in EspHelper.FindMountedEspRoots())
                if (File.Exists(Path.Combine(r, "EFI", "OC", "OpenCore.efi"))) return Path.Combine(r, "EFI", "OC");
        }
        catch { }
        return @"S:\EFI\OC";
    }

    private void RefreshHardware()
    {
        Task.Run(() =>
        {
            var p = WindowsHardwareProbe.Read();
            var g = HardwareGate.EvaluateWindows(p);
            BeginInvoke(() =>
            {
                _profile = p; _gate = g;
                _lblGate.Text = g.Allowed ? "✔ 主板与机型全部匹配（允许部署）" : "✖ 非本机型/主板：已锁死，拒绝部署";
                _lblGate.ForeColor = g.Allowed ? Color.FromArgb(0, 130, 50) : Color.Red;
                _txtHardware.Text =
                    $"Manufacturer = {p.Manufacturer}\r\n" +
                    $"Model / SystemProductName = {p.Model} / {p.SystemProductName}\r\n" +
                    $"主板料号 BoardProduct = {p.BoardProduct}\r\n" +
                    $"CPU = {p.CpuName}\r\n" +
                    (g.Allowed ? "5 项主板与硬件指纹全部一致（不锁主板出厂序列号，换同型号主板仍可正常使用）。" : "拦截原因：\r\n" + string.Join("\r\n", g.Failures.Select(x => "  • " + x)));
            });
        });
    }

    private bool ConfirmDeploy(string sourceDesc)
    {
        if (_gate == null || !_gate.Allowed)
        {
            MessageBox.Show("主板/机型指纹不匹配，拒绝部署！\n\n" + (_gate != null ? string.Join("\n", _gate.Failures) : "尚未完成硬件读取"), "已拦截非目标主板/机型", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        return MessageBox.Show(
            $"即将部署整套 EFI（含 OC 与 BOOT）：\n{sourceDesc}\n\n目标 OC：{_txtOcPath.Text.Trim()}\n备份目录：{_txtBackup.Text.Trim()}\n\n安全保护：\n• 写前自动完整备份原 OC 与 BOOTx64.efi\n• 保留你本机原有序列号（占位才本地生成新的）\n• 写入后逐文件 SHA-256 复核，失败自动回滚\n\n确认继续？（建议首次操作先插 U 盘或备好回退办法）",
            "确认部署整套 EFI", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _btnGh.Enabled = !busy; _btnLocal.Enabled = !busy; _btnMount.Enabled = !busy; _btnUnmount.Enabled = !busy; _btnRefresh.Enabled = !busy;
        _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    private void RunDownloadDeploy()
    {
        if (_busy) return;
        string url = _txtUrl.Text.Trim();
        string oc = _txtOcPath.Text.Trim();
        string bk = _txtBackup.Text.Trim();
        if (!ConfirmDeploy("GitHub 自动下载：" + url)) return;
        SaveUrl(url);
        SetBusy(true);
        var prog = new Progress<string>(msg => Log(msg));
        Task.Run(async () =>
        {
            try
            {
                var res = await GitHubEfiDeployService.DownloadAndInstallFromGitHubAsync(_profile, url, oc, bk, prog);
                BeginInvoke(() => { Log(res.Message); MessageBox.Show(res.Message, "部署成功", MessageBoxButtons.OK, MessageBoxIcon.Information); });
            }
            catch (Exception ex)
            {
                BeginInvoke(() => { Log("失败/中止：" + ex.Message); MessageBox.Show(ex.Message, "未能完成部署", MessageBoxButtons.OK, MessageBoxIcon.Error); });
            }
            finally { BeginInvoke(() => SetBusy(false)); }
        });
    }

    private void RunLocalZipDeploy()
    {
        if (_busy) return;
        using var ofd = new OpenFileDialog { Title = "选择 EFI zip 压缩包", Filter = "EFI 压缩包 (*.zip)|*.zip" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        string zip = ofd.FileName;
        string oc = _txtOcPath.Text.Trim();
        string bk = _txtBackup.Text.Trim();
        if (!ConfirmDeploy("本地 zip 文件（不联网）：" + zip)) return;
        SetBusy(true);
        Task.Run(() =>
        {
            try
            {
                var res = GitHubEfiDeployService.InstallFromEfiZip(_profile, zip, oc, bk);
                BeginInvoke(() => { Log(res.Message); MessageBox.Show(res.Message, "部署成功", MessageBoxButtons.OK, MessageBoxIcon.Information); });
            }
            catch (Exception ex)
            {
                BeginInvoke(() => { Log("失败/中止：" + ex.Message); MessageBox.Show(ex.Message, "未能完成部署", MessageBoxButtons.OK, MessageBoxIcon.Error); });
            }
            finally { BeginInvoke(() => SetBusy(false)); }
        });
    }

    private void DoMount()
    {
        SetBusy(true);
        Task.Run(() =>
        {
            var r = EspHelper.MountEspTemporarily();
            BeginInvoke(() =>
            {
                Log(r.Message);
                if (r.Ok)
                {
                    string oc = Path.Combine(r.RootPath, "EFI", "OC");
                    _txtOcPath.Text = Directory.Exists(oc) ? oc : r.RootPath;
                }
                SetBusy(false);
            });
        });
    }

    private void DoUnmount()
    {
        var r = EspHelper.UnmountLetter(_txtOcPath.Text.Trim());
        Log(r.Message);
        MessageBox.Show(r.Message, r.Ok ? "已卸载" : "提示", MessageBoxButtons.OK, r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void Log(string msg)
    {
        if (InvokeRequired) { BeginInvoke(() => Log(msg)); return; }
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\r\n");
    }
}
