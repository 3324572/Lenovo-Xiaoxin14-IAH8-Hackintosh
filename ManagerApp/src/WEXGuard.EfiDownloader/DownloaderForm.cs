using System.Diagnostics;
using WEXGuard.Core;
using WEXGuard.Manager.Windows;

namespace WEXGuard.EfiDownloader;

public sealed class DownloaderForm : Form
{
    private const int TotalSteps = 5;

    private readonly Label _lblTitle = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Microsoft YaHei UI", 11.5F, FontStyle.Bold), ForeColor = Color.FromArgb(35, 96, 210), Padding = new Padding(8, 0, 0, 0) };
    private readonly Panel _host = new() { Dock = DockStyle.Fill };
    private readonly Panel[] _page = new Panel[TotalSteps + 1];

    // 第1步
    private readonly Label _lblGate = new() { AutoSize = false, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), Text = "正在读取主板与机型信息…" };
    private readonly Button _btnRefresh = new() { Text = "重新自检硬件" };
    private readonly TextBox _txtHw = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9F), BackColor = Color.FromArgb(246, 248, 252) };

    // 第2步
    private readonly TextBox _txtUrl = new();
    private readonly Button _btnPickLocal = new() { Text = "选择本地 EFI zip…" };
    private readonly Button _btnDownload = new() { Text = "下载并校验（只保存，不写盘）", BackColor = Color.FromArgb(35, 96, 210), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold) };
    private readonly Label _lblDl = new() { AutoSize = false, Text = "还没下载。", ForeColor = Color.DimGray };

    // 第3步
    private readonly RadioButton _rbKeep = new() { Text = "不去掉（保持原样：菜单里的 OpenCore 版本号照旧显示）", Checked = true };
    private readonly RadioButton _rbStrip = new() { Text = "去掉（Misc/Security/ExposeSensitiveData 清除 0x04 位，6 → 2，菜单底部不再显示版本号）" };

    // 第4步
    private readonly Button _btnScan = new() { Text = "扫描 EFI 分区" };
    private readonly CheckBox _chkUnmount = new() { Text = "装完自动卸载盘符", Checked = true };
    private readonly ListBox _lstParts = new() { Font = new Font("Microsoft YaHei UI", 9.5F) };
    private readonly Label _lblPart = new() { AutoSize = false, ForeColor = Color.DimGray, Text = "先扫描，再在上面列表里选一个分区；程序不会替你挑。" };
    private readonly Button _btnInstall = new() { Text = "写入所选 EFI 分区（会先弹确认）", BackColor = Color.FromArgb(196, 62, 45), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold), Enabled = false };
    private readonly TextBox _txtVerify = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9F), BackColor = Color.FromArgb(250, 250, 252) };
    private readonly Button _btnForceAux = new() { Text = "我已人工确认装好了，仍要收起那几项", Visible = false };

    // 第5步
    private readonly TextBox _txtSummary = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Microsoft YaHei UI", 9.5F), BackColor = Color.FromArgb(246, 248, 252) };
    private readonly Button _btnOpenBk = new() { Text = "打开备份目录" };
    private readonly Button _btnOpenCache = new() { Text = "打开下载缓存目录" };

    // 公共
    private readonly TextBox _txtLog = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 9F), BackColor = Color.FromArgb(22, 24, 30), ForeColor = Color.FromArgb(230, 234, 242) };
    private readonly Button _btnBack = new() { Text = "◀ 上一步" };
    private readonly Button _btnNext = new() { Text = "下一步 ▶" };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Bottom, Height = 5, Style = ProgressBarStyle.Continuous };

    private HardwareProfile _profile = new();
    private GateResult? _gate;
    private int _step = 1;
    private bool _busy;

    private string? _verifiedZip;
    private string _verifiedSha = "";
    private long _verifiedSize;
    private string _srcDesc = "";

    private bool _hideVersion;
    private bool _installed;
    private string? _espRoot;
    private string _backupDir = "";
    private List<string> _auxChanges = new();
    private bool _auxHidden;
    private MacOsProbeResult? _macProbe;
    private List<EspHelper.EspPartitionInfo> _parts = new();

    private readonly string _cacheRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WEXGuardManager", "efi-cache", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
    private static readonly string SavedUrlFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WEXGuardManager", "efi_downloader_url.txt");

    public DownloaderForm()
    {
        Text = "小新14 IAH8 EFI 部署向导 — 仅限 83BF / LNVNB161216 / i5-12450H / 8086:46A3";
        Width = 1020; Height = 920; MinimumSize = new Size(940, 820);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Icon; } catch { }

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 168));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

        for (int i = 1; i <= TotalSteps; i++) _page[i] = new Panel { Dock = DockStyle.Fill, Visible = false };

        BuildPage1();
        BuildPage2();
        BuildPage3();
        BuildPage4();
        BuildPage5();
        for (int i = 1; i <= TotalSteps; i++) _host.Controls.Add(_page[i]);

        var logGroup = new GroupBox { Text = "运行日志", Dock = DockStyle.Fill, Padding = new Padding(6) };
        logGroup.Controls.Add(_txtLog);

        var nav = new Panel { Dock = DockStyle.Fill };
        _btnBack.SetBounds(8, 8, 110, 34);
        _btnNext.SetBounds(128, 8, 130, 34);
        _btnNext.BackColor = Color.FromArgb(35, 96, 210);
        _btnNext.ForeColor = Color.White;
        _btnNext.FlatStyle = FlatStyle.Flat;
        _btnNext.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        nav.Controls.Add(_btnBack);
        nav.Controls.Add(_btnNext);
        nav.Controls.Add(_progress);
        _btnBack.Click += (s, e) => ShowStep(_step - 1);
        _btnNext.Click += (s, e) => OnNext();

        root.Controls.Add(_lblTitle, 0, 0);
        root.Controls.Add(_host, 0, 1);
        root.Controls.Add(logGroup, 0, 2);
        root.Controls.Add(nav, 0, 3);
        Controls.Add(root);

        Load += (s, e) => { ShowStep(1); RefreshHardware(); };
    }

    private void BuildPage1()
    {
        var p = _page[1];
        _lblGate.SetBounds(8, 8, 940, 44);
        _lblGate.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _btnRefresh.SetBounds(8, 56, 150, 30);
        _btnRefresh.Click += (s, e) => RefreshHardware();
        _txtHw.SetBounds(8, 94, 940, 350);
        _txtHw.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        p.Controls.Add(_lblGate);
        p.Controls.Add(_btnRefresh);
        p.Controls.Add(_txtHw);
    }

    private void BuildPage2()
    {
        var p = _page[2];
        var hint = new Label
        {
            AutoSize = false,
            ForeColor = Color.DimGray,
            Text = "粘贴 GitHub Release 地址（…/releases/tag/v1.0.0）或 releases/download 目录或 EFI zip 直链。\n" +
                   "这一步只把 zip 下到本机缓存并跟 SHA256SUMS.txt 核对哈希——不碰任何分区、不写 EFI。"
        };
        hint.SetBounds(8, 6, 940, 46);
        hint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _txtUrl.SetBounds(8, 56, 940, 28);
        _txtUrl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _btnPickLocal.SetBounds(8, 94, 170, 30);
        _btnDownload.SetBounds(190, 94, 270, 30);
        _lblDl.SetBounds(8, 134, 940, 210);
        _lblDl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _btnPickLocal.Click += BtnPickLocal_Click;
        _btnDownload.Click += BtnDownload_Click;
        p.Controls.Add(hint);
        p.Controls.Add(_txtUrl);
        p.Controls.Add(_btnPickLocal);
        p.Controls.Add(_btnDownload);
        p.Controls.Add(_lblDl);

        try { if (File.Exists(SavedUrlFile)) _txtUrl.Text = File.ReadAllText(SavedUrlFile).Trim(); } catch { }
    }

    private void BuildPage3()
    {
        var p = _page[3];
        var note = new Label
        {
            AutoSize = false,
            ForeColor = Color.FromArgb(60, 64, 72),
            Text = "第 3 步：要不要去掉菜单里那个 OpenCore 版本号？\n\n" +
                   "它由 config.plist 的 Misc/Security/ExposeSensitiveData 的第 0x04 位控制：你现在是 6，含这一位，所以菜单里会显示版本号。\n" +
                   "选“去掉”就是清掉这一位（6 → 2），其它位保持原样。这一步只决定将要写入的配置内容，选完也还没写盘。"
        };
        note.SetBounds(8, 6, 940, 130);
        note.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _rbKeep.SetBounds(8, 150, 930, 26);
        _rbStrip.SetBounds(8, 184, 930, 26);
        _rbKeep.CheckedChanged += (s, e) => { if (_rbKeep.Checked) _hideVersion = false; };
        _rbStrip.CheckedChanged += (s, e) => { if (_rbStrip.Checked) _hideVersion = true; };
        p.Controls.Add(note);
        p.Controls.Add(_rbKeep);
        p.Controls.Add(_rbStrip);
    }

    private void BuildPage4()
    {
        var p = _page[4];
        _btnScan.SetBounds(8, 6, 150, 30);
        _chkUnmount.SetBounds(172, 6, 240, 30);
        _lstParts.SetBounds(8, 44, 520, 116);
        _lblPart.SetBounds(538, 44, 410, 116);
        _btnInstall.SetBounds(8, 168, 300, 38);
        _btnForceAux.SetBounds(8, 212, 320, 30);
        _txtVerify.SetBounds(8, 250, 940, 180);
        _txtVerify.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _btnScan.Click += (s, e) => ScanParts();
        _btnInstall.Click += BtnInstall_Click;
        _btnForceAux.Click += BtnForceAux_Click;
        _lstParts.SelectedIndexChanged += LstParts_Selected;
        p.Controls.Add(_btnScan);
        p.Controls.Add(_chkUnmount);
        p.Controls.Add(_lstParts);
        p.Controls.Add(_lblPart);
        p.Controls.Add(_btnInstall);
        p.Controls.Add(_btnForceAux);
        p.Controls.Add(_txtVerify);
    }

    private void BuildPage5()
    {
        var p = _page[5];
        _txtSummary.SetBounds(8, 6, 940, 330);
        _txtSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _btnOpenBk.SetBounds(8, 344, 150, 30);
        _btnOpenCache.SetBounds(170, 344, 170, 30);
        _btnOpenBk.Click += (s, e) => OpenFolder(_backupDir);
        _btnOpenCache.Click += (s, e) => OpenFolder(_cacheRoot);
        p.Controls.Add(_txtSummary);
        p.Controls.Add(_btnOpenBk);
        p.Controls.Add(_btnOpenCache);
    }

    // ---------------- 步骤控制 ----------------

    private static string StepTitle(int s)
    {
        switch (s)
        {
            case 1: return "第 1 步 / 共 5 步：主板与机型强校验（不是这台机器就到此为止）";
            case 2: return "第 2 步 / 共 5 步：从 GitHub 下载 EFI 并校验哈希（只下载，不安装）";
            case 3: return "第 3 步 / 共 5 步：要不要去掉菜单里的 OpenCore 版本号？";
            case 4: return "第 4 步 / 共 5 步：选分区 → 确认写入 → 校验安装 → 判断黑苹果是否已装好";
            default: return "第 5 步 / 共 5 步：完成";
        }
    }

    private bool CanProceed(int s)
    {
        switch (s)
        {
            case 1: return _gate != null && _gate.Allowed;
            case 2: return _verifiedZip != null;
            case 4: return _installed;
            default: return true;
        }
    }

    private void ShowStep(int s)
    {
        if (s < 1 || s > TotalSteps) return;
        _step = s;
        for (int i = 1; i <= TotalSteps; i++) _page[i].Visible = (i == s);
        _lblTitle.Text = StepTitle(s);
        _btnBack.Enabled = !_busy && s > 1;
        _btnNext.Text = s == TotalSteps ? "完成" : "下一步 ▶";
        _btnNext.Enabled = !_busy && CanProceed(s);
        _btnInstall.Enabled = !_busy && _verifiedZip != null && _lstParts.SelectedIndex >= 0;
        if (s == 5) BuildSummary();
    }

    private void OnNext()
    {
        if (_busy) return;
        if (!CanProceed(_step))
        {
            string why;
            if (_step == 1) why = "硬件强校验没通过，不能继续（这不是本程序支持的那台机器）。";
            else if (_step == 2) why = "还没有校验通过的 EFI 包。先在第 2 步下载并校验，或选本地 zip。";
            else if (_step == 4) why = "还没完成写入。先在第 4 步扫描、选中分区并确认写入。";
            else why = "当前步骤条件还没满足。";
            MessageBox.Show(this, why, "还不能进入下一步", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_step == 3)
        {
            _hideVersion = _rbStrip.Checked;
            Log(_hideVersion ? "第 3 步回答：去掉菜单版本号（ExposeSensitiveData 清 0x04 位）。" : "第 3 步回答：保留版本号，不做改动。");
        }
        if (_step == TotalSteps) { Close(); return; }
        ShowStep(_step + 1);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        _progress.MarqueeAnimationSpeed = busy ? 30 : 0;
        _btnBack.Enabled = !busy && _step > 1;
        _btnNext.Enabled = !busy && CanProceed(_step);
        _btnDownload.Enabled = !busy;
        _btnPickLocal.Enabled = !busy;
        _btnScan.Enabled = !busy;
        _btnRefresh.Enabled = !busy;
        _btnInstall.Enabled = !busy && _verifiedZip != null && _lstParts.SelectedIndex >= 0;
        Application.DoEvents();
    }

    private void Log(string msg)
    {
        _txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + (msg ?? "").Replace("\r\n", "\n") + Environment.NewLine);
        _txtLog.SelectionStart = _txtLog.TextLength;
        _txtLog.ScrollToCaret();
    }

    private static void OpenFolder(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
        }
        catch { }
    }

    // ---------------- 第1步 ----------------

    private void RefreshHardware()
    {
        try
        {
            _profile = WindowsHardwareProbe.Read();
            _gate = HardwareGate.EvaluateWindows(_profile);
            _lblGate.Text = _gate.Allowed
                ? "✔ 硬件强校验通过：这就是本程序支持的那台机器（83BF / LNVNB161216 / i5-12450H / 8086:46A3）"
                : "✘ 硬件强校验未通过，本程序拒绝为这台机器下载或部署（只有原机型、原主板可用）";
            _lblGate.ForeColor = _gate.Allowed ? Color.FromArgb(22, 130, 70) : Color.FromArgb(196, 62, 45);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("制造商 : " + _profile.Manufacturer);
            sb.AppendLine("机型型号: " + _profile.Model + "    SystemProductName: " + _profile.SystemProductName);
            sb.AppendLine("主板型号: " + _profile.BoardProduct + "    主板厂商: " + _profile.BoardManufacturer);
            sb.AppendLine("CPU     : " + _profile.CpuName);
            sb.AppendLine("显卡 ID : " + string.Join(", ", _profile.GpuPciIds ?? new List<string>()));
            sb.AppendLine();
            sb.AppendLine("—— 校验明细 ——");
            foreach (var x in _gate.Passed) sb.AppendLine("  [通过]   " + x);
            foreach (var x in _gate.Failures) sb.AppendLine("  [未通过] " + x);
            sb.AppendLine();
            sb.AppendLine("说明：锁的是“主板型号指纹”（LENOVO + 83BF + LNVNB161216 + i5-12450H + 8086:46A3），");
            sb.AppendLine("      故意不锁主板唯一出厂序列号——锁了以后你换主板，自己也用不了。");
            _txtHw.Text = sb.ToString();
            Log(_gate.Allowed ? "硬件校验通过。" : "硬件校验未通过：" + string.Join("；", _gate.Failures));
            ShowStep(_step);
        }
        catch (Exception ex)
        {
            _lblGate.Text = "读取硬件信息失败：" + ex.Message;
            _lblGate.ForeColor = Color.FromArgb(196, 62, 45);
            _btnNext.Enabled = false;
        }
    }

    // ---------------- 第2步 ----------------

    private void BtnPickLocal_Click(object? s, EventArgs e)
    {
        using var ofd = new OpenFileDialog { Filter = "EFI 压缩包 (*.zip)|*.zip", Title = "选择已经下好的 EFI zip" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        _verifiedZip = ofd.FileName;
        _verifiedSha = "";
        _verifiedSize = new FileInfo(ofd.FileName).Length;
        _srcDesc = "本地 zip（没有 SHA256SUMS 可比对，只做了结构校验）";
        _lblDl.ForeColor = Color.FromArgb(160, 110, 20);
        _lblDl.Text = "已选本地包：" + ofd.FileName + "\n大小 " + (_verifiedSize / 1024.0 / 1024.0).ToString("F1") + " MB\n\n" +
                      "注意：本地包没法跟官方哈希比对。安装时仍会校验 OpenCore.efi 是否有效、WhateverXe 是否合规、内部文件清单是否完整，但无法证明这个 zip 没被改过。";
        Log("已选本地 EFI zip: " + ofd.FileName);
        ShowStep(_step);
    }

    private async void BtnDownload_Click(object? s, EventArgs e)
    {
        if (_busy) return;
        string input = _txtUrl.Text.Trim();
        if (input.Length == 0) { MessageBox.Show(this, "先在地址栏填 GitHub 地址（或点“选择本地 EFI zip”）。", "缺少地址"); return; }
        if (_gate == null || !_gate.Allowed) { MessageBox.Show(this, "硬件校验没通过，拒绝下载。", "拒绝"); return; }

        SetBusy(true);
        try
        {
            Log("开始下载（只下载，不写盘）：" + input);
            var prog = new Progress<string>(m => Log(m));
            var res = await GitHubEfiDeployService.DownloadVerifyOnlyAsync(_profile, input, _cacheRoot, prog);
            _verifiedZip = res.ZipPath;
            _verifiedSha = res.ZipSha256;
            _verifiedSize = res.Bytes;
            _srcDesc = "GitHub Release（已与 SHA256SUMS.txt 核对哈希）";
            _lblDl.ForeColor = Color.FromArgb(22, 130, 70);
            _lblDl.Text = "✔ 下载并校验通过（还没有安装）\n\n保存位置：" + res.ZipPath +
                          "\n大小：" + (res.Bytes / 1024.0 / 1024.0).ToString("F1") + " MB" +
                          "\nSHA-256：" + res.ZipSha256;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SavedUrlFile)!);
                File.WriteAllText(SavedUrlFile, input);
            }
            catch { }
        }
        catch (Exception ex)
        {
            _verifiedZip = null;
            _lblDl.ForeColor = Color.FromArgb(196, 62, 45);
            _lblDl.Text = "✘ 下载或校验失败：\n" + ex.Message + "\n\n（什么都没写入你的电脑，可以改地址重试，或改用本地 zip）";
            Log("下载失败: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
            ShowStep(_step);
        }
    }

    // ---------------- 第4步 ----------------

    private void ScanParts()
    {
        _parts = EspHelper.ListEspPartitions();
        _lstParts.Items.Clear();
        foreach (var x in _parts) _lstParts.Items.Add("磁盘 " + x.DiskNumber + " · 分区 " + x.PartitionNumber + " · " + x.SizeText + " · " + x.TypeText);
        _lblPart.Text = _parts.Count == 0
            ? "没扫到 EFI 系统分区。可以在“磁盘管理”里确认一下，或自己给 EFI 分区挂个盘符再来。"
            : "共扫到 " + _parts.Count + " 个 EFI 系统分区。请你自己选一个——程序不会替你挑。\n选错分区可能覆盖错误的引导，选完还会再确认一次。";
        Log("扫描 EFI 分区：找到 " + _parts.Count + " 个。");
        _btnInstall.Enabled = !_busy && _verifiedZip != null && _lstParts.SelectedIndex >= 0;
    }

    private void LstParts_Selected(object? s, EventArgs e)
    {
        _btnInstall.Enabled = !_busy && _verifiedZip != null && _lstParts.SelectedIndex >= 0;
    }

    private async void BtnInstall_Click(object? s, EventArgs e)
    {
        if (_busy) return;
        if (_verifiedZip == null) { MessageBox.Show(this, "还没有校验通过的 EFI 包。", "缺少安装包"); return; }
        if (_lstParts.SelectedIndex < 0) { MessageBox.Show(this, "先在列表里选一个 EFI 分区。", "还没选分区"); return; }

        var info = _parts[_lstParts.SelectedIndex];
        var ans = MessageBox.Show(this,
            "要把 EFI 写入下面这个 Windows EFI 分区吗？\n\n" +
            "磁盘 " + info.DiskNumber + " · 分区 " + info.PartitionNumber + " · " + info.SizeText + "\n\n" +
            "写入时会：\n" +
            "1) 先把该分区现有 EFI/OC 整包备份（失败可原子回滚）；\n" +
            "2) 再写入新 EFI/OC；EFI/BOOT/BOOTx64.efi 不动（本版不改固件默认引导）；\n" +
            "3) 写完逐文件复核哈希。\n\n" +
            "写错可能让电脑进不了系统，但有备份可回滚。确定要写吗？",
            "请确认：是否写入 Windows EFI 分区", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (ans != DialogResult.Yes) { Log("你点了“否”，没有写入任何分区。"); return; }

        SetBusy(true);
        _btnForceAux.Visible = false;
        try
        {
            Log("开始写入：磁盘 " + info.DiskNumber + " 分区 " + info.PartitionNumber);
            var mount = await Task.Run(() => EspHelper.MountEspByChoice(info.DiskNumber, info.PartitionNumber));
            Log(mount.Message);
            if (!mount.Ok) { MessageBox.Show(this, mount.Message, "挂载失败", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            _espRoot = mount.RootPath;

            var opts = new GitHubEfiDeployService.PostDeployOptions { HideVersionText = _hideVersion, UpdateBootx64 = false };
            string? expectSha = string.IsNullOrWhiteSpace(_verifiedSha) ? null : _verifiedSha;
            string zip = _verifiedZip;
            var outcome = await Task.Run(() => GitHubEfiDeployService.InstallFromEfiZip(_profile, zip, _espRoot!, _backupDir, expectSha, opts));
            _backupDir = outcome.BackupDir;
            Log(outcome.Message);

            _txtVerify.Clear();
            _txtVerify.AppendText("—— 部署校验 ——" + Environment.NewLine);
            _txtVerify.AppendText("写入目标：" + _espRoot + Environment.NewLine);
            _txtVerify.AppendText("备份目录：" + outcome.BackupDir + Environment.NewLine);
            _txtVerify.AppendText("影响文件：" + outcome.AffectedFiles + " 个" + Environment.NewLine);
            _txtVerify.AppendText(outcome.Message + Environment.NewLine + Environment.NewLine);
            _txtVerify.AppendText("—— 黑苹果到底装好没有（只读检测，不改任何东西） ——" + Environment.NewLine);

            var probe = await Task.Run(() => MacOsProbe.Check(_espRoot));
            _macProbe = probe;
            foreach (var d in probe.Details) _txtVerify.AppendText("• " + d + Environment.NewLine);

            _installed = true;

            if (probe.FullyInstalled)
            {
                var ask = MessageBox.Show(this,
                    "校验结果：黑苹果已经装好了（检测到 macOS 卷，且 EFI/OC 就位）。\n\n" +
                    "要不要顺手收起那几项（Recovery / Reset NVRAM / 安装器等辅助启动项）？\n" +
                    "选“是”会把 HideAuxiliary 改为 true（启动时按空格仍能临时展开）；选“否”就完全不动配置。",
                    "第 4 步：要不要收起那几项？", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (ask == DialogResult.Yes) await ApplyAuxAsync();
                else Log("你选择了不收起辅助项，config.plist 保持原样。");
            }
            else
            {
                _txtVerify.AppendText(Environment.NewLine +
                    "→ 还没通过“黑苹果已装好”校验，所以没有问你要不要收起辅助项。等你把 macOS 装完再跑一次，或点下面的按钮人工确认。" + Environment.NewLine);
                _btnForceAux.Visible = true;
                Log("未通过“黑苹果已装好”校验：没有自动询问收起辅助项。");
            }
        }
        catch (Exception ex)
        {
            Log("写入失败: " + ex.Message);
            MessageBox.Show(this, "写入失败：\n" + ex.Message + "\n\n如果写了一半，程序会自动回滚；请查看日志与备份目录。", "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (_espRoot != null && _chkUnmount.Checked)
            {
                var un = EspHelper.UnmountLetter(_espRoot);
                Log("卸载盘符: " + un.Message);
            }
            SetBusy(false);
            ShowStep(_step);
        }
    }

    private async void BtnForceAux_Click(object? s, EventArgs e)
    {
        if (_espRoot == null) { MessageBox.Show(this, "先完成一次写入，才知道要改哪个分区的 config.plist。", "还没有目标分区"); return; }
        var ans = MessageBox.Show(this,
            "自动校验没通过“黑苹果已装好”，你仍要收起那几项吗？\n\n" +
            "只改一个键：Misc/Boot/HideAuxiliary → true。改前会把 config.plist 备份一份。",
            "人工确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (ans != DialogResult.Yes) return;

        if (!Directory.Exists(_espRoot))
        {
            MessageBox.Show(this, "分区已经卸载了。请重新扫描并写入一次，或先手动挂载该 EFI 分区再点。", "需要挂载");
            return;
        }

        SetBusy(true);
        try { await ApplyAuxAsync(); }
        catch (Exception ex)
        {
            Log("收起辅助项失败: " + ex.Message);
            MessageBox.Show(this, ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
            ShowStep(_step);
        }
    }

    private async Task ApplyAuxAsync()
    {
        string root = _espRoot!;
        var changes = await Task.Run(() => GitHubEfiDeployService.ApplyHideAuxiliaryInPlace(root));
        _auxHidden = true;
        _auxChanges = changes;
        foreach (var c in changes)
        {
            Log("菜单: " + c);
            _txtVerify.AppendText("菜单: " + c + Environment.NewLine);
        }
    }

    // ---------------- 第5步 ----------------

    private void BuildSummary()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("全部完成。下面是这次实际做了什么：");
        sb.AppendLine();
        sb.AppendLine("【机器】" + _profile.Manufacturer + " " + _profile.Model + "  主板 " + _profile.BoardProduct + "  " + _profile.CpuName);
        sb.AppendLine("【包来源】" + (string.IsNullOrEmpty(_srcDesc) ? "无" : _srcDesc));
        if (_verifiedZip != null) sb.AppendLine("【包路径】" + _verifiedZip);
        if (!string.IsNullOrEmpty(_verifiedSha)) sb.AppendLine("【包哈希】" + _verifiedSha);
        sb.AppendLine();
        sb.AppendLine("【是否写入 EFI 分区】" + (_installed ? "是（" + _espRoot + "）" : "没有写入"));
        sb.AppendLine("【备份目录】" + (string.IsNullOrEmpty(_backupDir) ? "无" : _backupDir));
        sb.AppendLine();
        sb.AppendLine("【第 3 步：版本号】" + (_hideVersion ? "已去掉（ExposeSensitiveData 清 0x04 位）" : "保留，未改动"));
        sb.AppendLine("【收起辅助项】" + (_auxHidden ? "已收起（HideAuxiliary = true）" : "未收起，未改动"));
        foreach (var c in _auxChanges) sb.AppendLine("    · " + c);
        sb.AppendLine();
        if (_macProbe != null)
        {
            sb.AppendLine("【黑苹果装好没有】" + (_macProbe.FullyInstalled ? "已装好（macOS 卷 + EFI/OC 都检测到）" : "未通过自动校验"));
            foreach (var d in _macProbe.Details) sb.AppendLine("    · " + d);
            sb.AppendLine();
        }
        sb.AppendLine("【回滚方法】把备份目录里的 OC 目录换回 EFI/OC 即可；若改动过 BOOTx64.efi，用同目录的 BOOTx64.efi.before 还原。");
        sb.AppendLine("【免责】界面尚未在真机点击实测；写入与回滚逻辑由自动化测试覆盖。第一次用之前，请先确认备份目录里确实有东西。");
        _txtSummary.Text = sb.ToString();
    }
}
