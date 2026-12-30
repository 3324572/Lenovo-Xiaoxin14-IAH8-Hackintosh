using System.Diagnostics;
using WEXGuard.Core;

namespace WEXGuard.Manager.Windows;

public sealed class MainForm : Form
{
    private readonly TextBox _txtOcPath = new();
    private readonly TextBox _txtBackupRoot = new();
    private readonly TextBox _txtHardware = new();
    private readonly TextBox _txtLog = new();
    private readonly ListBox _lstBackups = new();
    private readonly ListBox _lstCandidates = new();
    private readonly RadioButton _rbLaptop = new() { Text = "安装本机已验证驱动（自动匹配列表中选中的二进制，优先推荐 ★ 真机已验证版）", Checked = true, AutoSize = true };
    private readonly RadioButton _rbBuiltin = new() { Text = "安装内置补丁版（云电脑交叉编译 2c2c65cd…，已通过模拟验证，本二进制哈希待真机复测）", AutoSize = true };
    private readonly RadioButton _rbOfficial = new() { Text = "回退官方原版 0.9.0（3f5af800…，离线内置）", AutoSize = true };
    private readonly RadioButton _rbCustom = new() { Text = "使用自选 kext 目录或裸二进制文件：", AutoSize = true };
    private readonly TextBox _txtCustom = new() { Width = 480, ReadOnly = true };
    private readonly Button _btnPickCustom = new() { Text = "浏览文件 / 目录…", Width = 150 };
    private readonly Button _btnRun = new() { Text = "执行所选操作（写前自动完整备份 OC）", Width = 320, Height = 38, BackColor = Color.FromArgb(45, 100, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold) };
    private readonly Button _btnRestore = new() { Text = "恢复选中的备份", Width = 180, Height = 32 };
    private readonly Button _btnSerial = new() { Text = "本地生成新序列号（仅改本机）", Width = 230, Height = 32 };
    private readonly Button _btnRefresh = new() { Text = "刷新硬件/候选/备份", Width = 180, Height = 30 };
    private readonly Button _btnMountEsp = new() { Text = "自动查找/挂载 EFI 分区", Width = 185, Height = 30 };
    private readonly Button _btnUnmount = new() { Text = "卸载 EFI 盘符", Width = 130, Height = 30 };
    private readonly Button _btnOpenBk = new() { Text = "打开备份目录", Width = 130, Height = 30 };
    private readonly Label _lblGateBadge = new() { AutoSize = true, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), Text = "硬件自检中…" };

    private HardwareProfile _profile = new();
    private GateResult? _gate;
    private bool _busy = false;

    public MainForm()
    {
        Text = "WEXGuard 集成管理器 v1.0 — 仅支持联想小新14 IAH8 (83BF / i5-12450H / UHD 8086:46A3)";
        Width = 1080; Height = 900;
        MinimumSize = new Size(980, 820);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(10), AutoSize = false };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 128)); // hardware
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));  // target
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 195)); // source
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));  // main action
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150)); // backups
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // log

        // Hardware group
        var gbHw = new GroupBox { Text = "1. 硬件强校验（仅支持联想小新14 IAH8 83BF + i5-12450H + 8086:46A3，任一不符全部写操作拒绝）", Dock = DockStyle.Fill };
        _txtHardware.Dock = DockStyle.Fill;
        _txtHardware.Multiline = true; _txtHardware.ReadOnly = true; _txtHardware.ScrollBars = ScrollBars.Vertical;
        _txtHardware.Font = new Font("Consolas", 9F);
        _lblGateBadge.Dock = DockStyle.Top;
        var hwPanel = new Panel { Dock = DockStyle.Fill };
        var topHwRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, FlowDirection = FlowDirection.LeftToRight };
        topHwRow.Controls.AddRange(new Control[] { _lblGateBadge, _btnRefresh });
        _btnRefresh.Click += (s, e) => RefreshHardwareAndLists();
        hwPanel.Controls.Add(_txtHardware);
        hwPanel.Controls.Add(topHwRow);
        gbHw.Controls.Add(hwPanel);
        root.Controls.Add(gbHw, 0, 0);

        // Target group
        var gbTarget = new GroupBox { Text = "2. 目标 OpenCore 位置（可填 EFI 分区挂载点根目录，如 S:\\ 或 S:\\EFI\\OC）", Dock = DockStyle.Fill };
        var tgPanel = new Panel { Dock = DockStyle.Fill };
        _txtOcPath.SetBounds(10, 23, 430, 26);
        _btnMountEsp.SetBounds(450, 22, _btnMountEsp.Width, 28);
        _btnUnmount.SetBounds(642, 22, _btnUnmount.Width, 28);
        _btnMountEsp.Click += (s, e) => DoMountEsp();
        _btnUnmount.Click += (s, e) => DoUnmountEsp();
        tgPanel.Controls.AddRange(new Control[] { _txtOcPath, _btnMountEsp, _btnUnmount });
        gbTarget.Controls.Add(tgPanel);
        root.Controls.Add(gbTarget, 0, 1);

        // Source group
        var gbSrc = new GroupBox { Text = "3. 驱动来源与候选二进制（自动识别本机硬盘上的真机验证二进制）", Dock = DockStyle.Fill };
        var sp = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        sp.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        sp.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        sp.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        sp.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        sp.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sp.Controls.Add(_rbLaptop, 0, 0);
        sp.Controls.Add(_rbBuiltin, 0, 1);
        sp.Controls.Add(_rbOfficial, 0, 2);
        var customRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
        customRow.Controls.AddRange(new Control[] { _rbCustom, _txtCustom, _btnPickCustom });
        sp.Controls.Add(customRow, 0, 3);
        _btnPickCustom.Click += (s, e) => PickCustomSource();
        _lstCandidates.Dock = DockStyle.Fill; _lstCandidates.Font = new Font("Consolas", 8.5F);
        _lstCandidates.SelectedIndexChanged += (s, e) =>
        {
            if (_lstCandidates.SelectedItem is CandidateItem ci && !string.IsNullOrEmpty(ci.FullPath))
            {
                _txtCustom.Text = ci.FullPath;
            }
        };
        _lstCandidates.DoubleClick += (s, e) =>
        {
            if (_lstCandidates.SelectedItem is CandidateItem ci && !string.IsNullOrEmpty(ci.FullPath))
            {
                _txtCustom.Text = ci.FullPath;
                _rbCustom.Checked = true;
                Log("已选择候选驱动: " + ci.FullPath);
            }
        };
        sp.Controls.Add(_lstCandidates, 0, 4);
        gbSrc.Controls.Add(sp);
        root.Controls.Add(gbSrc, 0, 2);

        // Action buttons
        var flowMain = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 6, 0, 4) };
        _btnRun.Click += (s, e) => RunSelectedAction();
        _btnSerial.Click += (s, e) => RunSerialGeneration();
        _btnOpenBk.Click += (s, e) => OpenBackupFolder();
        flowMain.Controls.AddRange(new Control[] { _btnRun, _btnSerial, _btnOpenBk });
        root.Controls.Add(flowMain, 0, 3);

        // Backups group
        var gbBk = new GroupBox { Text = "4. 本地备份与回退（每次写操作前自动备份完整 OC 目录并生成 SHA-256 清单）", Dock = DockStyle.Fill };
        var bkPanel = new Panel { Dock = DockStyle.Fill };
        _txtBackupRoot.SetBounds(10, 22, 500, 26);
        _btnRestore.SetBounds(520, 20, _btnRestore.Width, 30);
        _btnRestore.Click += (s, e) => RunRestoreSelectedBackup();
        _lstBackups.SetBounds(10, 54, 990, 86);
        _lstBackups.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _lstBackups.HorizontalScrollbar = true;
        bkPanel.Controls.AddRange(new Control[] { _txtBackupRoot, _btnRestore, _lstBackups });
        _txtBackupRoot.TextChanged += (s, e) => RefreshBackups();
        gbBk.Controls.Add(bkPanel);
        root.Controls.Add(gbBk, 0, 4);

        // Log
        var gbLog = new GroupBox { Text = "运行日志（所有操作仅在本机执行，绝不联网上传任何序列号或硬件信息）", Dock = DockStyle.Fill };
        _txtLog.Dock = DockStyle.Fill; _txtLog.Multiline = true; _txtLog.ReadOnly = true;
        _txtLog.ScrollBars = ScrollBars.Both; _txtLog.Font = new Font("Consolas", 9F);
        _txtLog.BackColor = Color.FromArgb(24, 26, 32); _txtLog.ForeColor = Color.FromArgb(230, 232, 238);
        gbLog.Controls.Add(_txtLog);
        root.Controls.Add(gbLog, 0, 5);

        Controls.Add(root);

        _txtOcPath.Text = FindDefaultOcPath();
        _txtBackupRoot.Text = OcPaths.DefaultBackupRoot();
        Shown += async (s, e) =>
        {
            Log("WEXGuard 集成管理器启动。安全规则：业务层硬锁硬件身份；默认只替换 WhateverXe.kext，不动本机 config/ACPI/序列号。");
            await Task.Run(() => { });
            RefreshHardwareAndLists();
            Log("内置官方回退驱动：SHA-256 = 3f5af800b8dab5b435e56da0bfdce9f4dcf39cc117ddb330107904f715948989（3f5af800…）");
            Log("内置补丁驱动：SHA-256 = " + InstallService.BuiltinPatchedSha256 + "（云电脑交叉编译，本二进制哈希待真机复测）");
        };
    }

    private sealed class CandidateItem
    {
        public string FullPath { get; set; } = "";
        public string Display { get; set; } = "";
        public override string ToString() => Display;
    }

    private static string FindDefaultOcPath()
    {
        try
        {
            var roots = EspHelper.FindMountedEspRoots();
            foreach (var r in roots)
                if (File.Exists(Path.Combine(r, "EFI", "OC", "OpenCore.efi"))) return Path.Combine(r, "EFI", "OC");
        }
        catch { }
        return @"S:\EFI\OC";
    }

    private static List<string> LaptopCandidatePaths()
    {
        var list = new List<string>
        {
            @"C:\Users\jszha\wexbuild\out_kext\WhateverXe_official_fmt",
            @"C:\Users\jszha\ai-admin\wex_guard\WhateverXe_official_fmt",
            @"C:\Users\jszha\wexbuild\efi_export\EFI\OC\Kexts\WhateverXe.kext\Contents\MacOS\WhateverXe",
        };
        foreach (var drv in DriveInfo.GetDrives())
        {
            try
            {
                string r = drv.RootDirectory.FullName;
                list.Add(Path.Combine(r, "EFI", "OC", "Kexts", "WhateverXe.kext", "Contents", "MacOS", "WhateverXe"));
            }
            catch { }
        }
        return list;
    }

    private void RefreshHardwareAndLists()
    {
        Log("正在读取 WMI 硬件信息…");
        Task.Run(() =>
        {
            HardwareProfile p = WindowsHardwareProbe.Read();
            GateResult g = HardwareGate.EvaluateWindows(p);
            var cands = InstallService.ProbeCandidateDrivers(LaptopCandidatePaths());
            this.BeginInvoke(() =>
            {
                _profile = p; _gate = g;
                _lblGateBadge.Text = g.Allowed ? "✔ 硬件门禁通过（允许写操作）" : "✖ 非本机型：硬件门禁拦截所有写操作";
                _lblGateBadge.ForeColor = g.Allowed ? Color.FromArgb(0, 128, 40) : Color.Red;
                _txtHardware.Text =
                    $"Manufacturer={p.Manufacturer} | Model={p.Model} | BaseBoard={p.BoardProduct}\r\n" +
                    $"SystemProductName={p.SystemProductName} | Family={p.SystemFamily} | SKU={p.SystemSku}\r\n" +
                    $"CPU: {p.CpuName}\r\n" +
                    $"GPU PCI: {string.Join("; ", p.GpuPciIds.Where(x => x.Contains("8086&", StringComparison.OrdinalIgnoreCase)).Take(5))}\r\n" +
                    (g.Allowed ? "全部硬件条件通过。" : "未通过原因: " + string.Join("；", g.Failures));
                _lstCandidates.Items.Clear();
                foreach (var c in cands)
                {
                    string star = c.Sha256 == InstallService.VerifiedLaptopSha256 ? "★ " : "  ";
                    string shortSha = c.Sha256.Substring(0, 12) + "…";
                    _lstCandidates.Items.Add(new CandidateItem { FullPath = c.Path, Display = $"{star}{c.Label} [{shortSha}] {c.Path}" });
                }
                if (_lstCandidates.Items.Count > 0) _lstCandidates.SelectedIndex = 0;
                RefreshBackups();
            });
        });
    }

    private void RefreshBackups()
    {
        string root = _txtBackupRoot.Text.Trim();
        _lstBackups.Items.Clear();
        if (!Directory.Exists(root)) return;
        var dirs = Directory.GetDirectories(root, "OC-*").OrderByDescending(d => d).ToArray();
        foreach (var d in dirs)
            _lstBackups.Items.Add(d);
        if (_lstBackups.Items.Count > 0) _lstBackups.SelectedIndex = 0;
    }

    private void PickCustomSource()
    {
        var choice = MessageBox.Show("选择导入来源类型：\n\n【是】选择裸二进制文件（如 WhateverXe_official_fmt，自动封装成标准 kext）\n【否】选择整个 WhateverXe.kext 文件夹", "选择驱动来源类型", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (choice == DialogResult.Yes)
        {
            using var ofd = new OpenFileDialog { Title = "选择 WhateverXe 二进制文件", Filter = "驱动二进制文件|*;WhateverXe*;*.*|所有文件|*.*" };
            if (ofd.ShowDialog(this) == DialogResult.OK)
            {
                _txtCustom.Text = ofd.FileName;
                _rbCustom.Checked = true;
            }
        }
        else if (choice == DialogResult.No)
        {
            using var fbd = new FolderBrowserDialog { Description = "选择 WhateverXe.kext 文件夹（macOS 下右键显示包内容同级的整个 .kext 目录）" };
            if (fbd.ShowDialog(this) == DialogResult.OK)
            {
                _txtCustom.Text = fbd.SelectedPath;
                _rbCustom.Checked = true;
            }
        }
    }

    private bool ConfirmWrite(string title, string detail)
    {
        if (_gate == null || !_gate.Allowed)
        {
            MessageBox.Show("硬件强校验未通过，禁止写盘！\n\n" + (_gate != null ? string.Join("\n", _gate.Failures) : "尚未读取硬件信息"), "非本机型已拦截", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        return MessageBox.Show($"{detail}\n\n目标 OC：{_txtOcPath.Text.Trim()}\n写前自动备份到：{_txtBackupRoot.Text.Trim()}\n\n确认继续执行？", title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _btnRun.Enabled = !busy; _btnRestore.Enabled = !busy; _btnSerial.Enabled = !busy;
        _btnMountEsp.Enabled = !busy; _btnUnmount.Enabled = !busy; _btnPickCustom.Enabled = !busy; _btnRefresh.Enabled = !busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
    }

    private void RunSelectedAction()
    {
        if (_busy) return;
        string ocPath = _txtOcPath.Text.Trim();
        string bkRoot = _txtBackupRoot.Text.Trim();
        string? custom = _txtCustom.Text.Trim();
        string? candidateSelected = (_lstCandidates.SelectedItem as CandidateItem)?.FullPath;

        string actionDesc;
        if (_rbLaptop.Checked)
        {
            // Prefer explicit selected candidate if present; prefer verified laptop binary overall
            actionDesc = "安装选中的候选驱动二进制（如列表含 ★ 真机验证版请优先选中它）";
        }
        else if (_rbBuiltin.Checked) actionDesc = "安装应用内置补丁驱动（云电脑交叉编译版 2c2c65cd…）";
        else if (_rbOfficial.Checked) actionDesc = "一键回退到官方原版 WhateverXe 0.9.0（3f5af800…）";
        else
        {
            if (string.IsNullOrWhiteSpace(custom)) { MessageBox.Show("请先浏览选择自定义 kext 目录或裸二进制文件"); return; }
            actionDesc = "导入自定义驱动：" + custom;
        }

        if (!ConfirmWrite("确认执行驱动操作", actionDesc)) return;
        SetBusy(true);
        Log("-------------------------------------------");
        Log("开始操作：" + actionDesc);
        Task.Run(() =>
        {
            try
            {
                InstallOutcome res;
                if (_rbOfficial.Checked)
                    res = InstallService.InstallOfficialRollback(_profile, ocPath, bkRoot);
                else if (_rbBuiltin.Checked)
                    res = InstallService.InstallBuiltinPatched(_profile, ocPath, bkRoot);
                else if (_rbCustom.Checked)
                {
                    if (Directory.Exists(custom)) res = InstallService.InstallCustomKextFolder(_profile, ocPath, custom!, bkRoot);
                    else res = InstallService.InstallCustomBinaryAsKext(_profile, ocPath, custom!, bkRoot);
                }
                else
                {
                    // rbLaptop: use selected candidate if user clicked one; otherwise auto pick verified or first candidate
                    string? targetBin = candidateSelected;
                    if (string.IsNullOrWhiteSpace(targetBin) || !File.Exists(targetBin))
                    {
                        var list = InstallService.ProbeCandidateDrivers(LaptopCandidatePaths());
                        targetBin = list.FirstOrDefault().Path;
                    }
                    if (string.IsNullOrWhiteSpace(targetBin) || !File.Exists(targetBin))
                        throw new FileNotFoundException("未在本机找到可自动导入的驱动二进制（检查路径 C:\\Users\\jszha\\wexbuild\\out_kext 或使用自选来源按钮）");
                    Log("选定候选驱动: " + targetBin);
                    res = InstallService.InstallCustomBinaryAsKext(_profile, ocPath, targetBin, bkRoot);
                }
                this.BeginInvoke(() =>
                {
                    Log(res.Message);
                    MessageBox.Show(res.Message, "操作成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            }
            catch (Exception ex)
            {
                this.BeginInvoke(() =>
                {
                    Log("操作失败（已保留原状态或已执行自动回滚）：" + ex.Message);
                    MessageBox.Show("操作未执行或已安全中止：\n\n" + ex.Message, "失败/拦截", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
            }
            finally { this.BeginInvoke(() => { SetBusy(false); RefreshBackups(); }); }
        });
    }

    private void RunRestoreSelectedBackup()
    {
        if (_busy) return;
        string? bk = _lstBackups.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(bk)) { MessageBox.Show("请先在列表中选择一个备份目录"); return; }
        string ocPath = _txtOcPath.Text.Trim();
        if (!ConfirmWrite("确认从备份恢复整个 OC 目录", "将从备份完整恢复整个 OC 目录（先校验备份 manifest 全部 SHA-256，恢复后再全量复核）")) return;
        SetBusy(true);
        Log("开始从备份恢复：" + bk);
        Task.Run(() =>
        {
            try
            {
                var res = InstallService.RollbackToBackup(_profile, ocPath, bk);
                this.BeginInvoke(() => { Log(res.Message); MessageBox.Show(res.Message, "恢复成功", MessageBoxButtons.OK, MessageBoxIcon.Information); });
            }
            catch (Exception ex)
            {
                this.BeginInvoke(() => { Log("恢复失败：" + ex.Message); MessageBox.Show(ex.Message, "恢复失败", MessageBoxButtons.OK, MessageBoxIcon.Error); });
            }
            finally { this.BeginInvoke(() => { SetBusy(false); RefreshBackups(); }); }
        });
    }

    private void RunSerialGeneration()
    {
        if (_busy) return;
        string ocPath = _txtOcPath.Text.Trim();
        string bkRoot = _txtBackupRoot.Text.Trim();
        if (!ConfirmWrite("确认本地生成并写入序列号", "将在本机随机生成 MLB/SN/UUID/ROM 并只写入目标 config.plist 的 PlatformInfo/Generic。\n绝不上传任何网络！建议先在 GenSMBIOS 核对唯一性。写前自动备份整个 OC。")) return;
        SetBusy(true);
        Task.Run(() =>
        {
            try
            {
                var res = InstallService.ApplyGeneratedSerialsLocally(_profile, ocPath, bkRoot);
                this.BeginInvoke(() => { Log(res.Message); MessageBox.Show(res.Message, "已写入本机 config.plist", MessageBoxButtons.OK, MessageBoxIcon.Information); });
            }
            catch (Exception ex)
            {
                this.BeginInvoke(() => { Log("写入序列号失败：" + ex.Message); MessageBox.Show(ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error); });
            }
            finally { this.BeginInvoke(() => { SetBusy(false); RefreshBackups(); }); }
        });
    }

    private void DoMountEsp()
    {
        SetBusy(true);
        Log("正在查找已挂载 EFI 或挂载 GPT EFI 系统分区…");
        Task.Run(() =>
        {
            var r = EspHelper.MountEspTemporarily();
            this.BeginInvoke(() =>
            {
                Log(r.Message);
                if (r.Ok)
                {
                    string oc = Path.Combine(r.RootPath, "EFI", "OC");
                    if (Directory.Exists(oc)) _txtOcPath.Text = oc; else _txtOcPath.Text = r.RootPath;
                }
                SetBusy(false);
            });
        });
    }

    private void DoUnmountEsp()
    {
        string target = _txtOcPath.Text.Trim();
        if (MessageBox.Show($"确认卸载目标盘符挂载点（绝不触碰 C: 盘）？\n目标路径: {target}", "卸载盘符确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        var r = EspHelper.UnmountLetter(target);
        Log(r.Message);
        MessageBox.Show(r.Message, r.Ok ? "成功" : "提示", MessageBoxButtons.OK, r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void OpenBackupFolder()
    {
        string bk = _txtBackupRoot.Text.Trim();
        try { Directory.CreateDirectory(bk); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + bk + "\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log("打开目录失败: " + ex.Message); }
    }

    private void Log(string msg)
    {
        if (InvokeRequired) { BeginInvoke(() => Log(msg)); return; }
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\r\n");
    }
}
