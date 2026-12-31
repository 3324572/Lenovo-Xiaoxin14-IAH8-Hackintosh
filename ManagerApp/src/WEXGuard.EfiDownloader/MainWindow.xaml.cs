using Ellipse = System.Windows.Shapes.Ellipse;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WEXGuard.Core;
using WEXGuard.Manager.Windows;

namespace WEXGuard.EfiDownloader;

public partial class MainWindow : Window
{
    private const int TotalSteps = 5;
    static readonly SolidColorBrush Blue = new(Color.FromRgb(0x00, 0x67, 0xC0));
    static readonly SolidColorBrush BlueBg = new(Color.FromRgb(0xEF, 0xF6, 0xFF));
    static readonly SolidColorBrush BorderGray = new(Color.FromRgb(0xD5, 0xDC, 0xE6));
    static readonly SolidColorBrush GrayBg = new(Color.FromRgb(0xE2, 0xE8, 0xF0));
    static readonly SolidColorBrush GrayTxt = new(Color.FromRgb(0x64, 0x74, 0x8B));
    static readonly SolidColorBrush WhiteBrush = Brushes.White;
    static readonly SolidColorBrush Green = new(Color.FromRgb(0x10, 0x7C, 0x10));

    private int _step = 1;
    private bool _busy;

    private HardwareProfile _profile = new();
    private GateResult? _gate;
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

    public MainWindow()
    {
        InitializeComponent();
        Loaded += (s, e) =>
        {
            try { if (File.Exists(SavedUrlFile)) TxtUrl.Text = File.ReadAllText(SavedUrlFile).Trim(); } catch { }
            UpdateOptVisual();
            RefreshHardware();
            ShowStep(1);
        };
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
        Page1.Visibility = s == 1 ? Visibility.Visible : Visibility.Collapsed;
        Page2.Visibility = s == 2 ? Visibility.Visible : Visibility.Collapsed;
        Page3.Visibility = s == 3 ? Visibility.Visible : Visibility.Collapsed;
        Page4.Visibility = s == 4 ? Visibility.Visible : Visibility.Collapsed;
        Page5.Visibility = s == 5 ? Visibility.Visible : Visibility.Collapsed;

        Ellipse[] dots = { Dot1, Dot2, Dot3, Dot4, Dot5 };
        TextBlock[] nums = { Num1, Num2, Num3, Num4, Num5 };
        TextBlock[] caps = { Cap1, Cap2, Cap3, Cap4, Cap5 };
        for (int i = 0; i < TotalSteps; i++)
        {
            int stepNum = i + 1;
            if (stepNum < s)
            {
                dots[i].Fill = Green;
                nums[i].Text = "✓";
                nums[i].Foreground = WhiteBrush;
                caps[i].Foreground = Green;
                caps[i].FontWeight = FontWeights.SemiBold;
            }
            else if (stepNum == s)
            {
                dots[i].Fill = Blue;
                nums[i].Text = stepNum.ToString();
                nums[i].Foreground = WhiteBrush;
                caps[i].Foreground = Blue;
                caps[i].FontWeight = FontWeights.SemiBold;
            }
            else
            {
                dots[i].Fill = GrayBg;
                nums[i].Text = stepNum.ToString();
                nums[i].Foreground = GrayTxt;
                caps[i].Foreground = GrayTxt;
                caps[i].FontWeight = FontWeights.Normal;
            }
        }

        BtnBack.IsEnabled = !_busy && s > 1;
        BtnNext.Content = s == TotalSteps ? "完成 ✓" : "下一步 →";
        BtnNext.IsEnabled = !_busy && CanProceed(s);
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
        StepCaption.Text = s switch
        {
            1 => "通过硬件强校验后才能继续",
            2 => "这一步只把文件下载到电脑缓存，不写硬盘",
            3 => "不选“去掉”就保持原样，不做任何修改",
            4 => _installed ? "已完成写入，可进入下一步" : "先扫描分区，选定后确认写入",
            _ => "可以安全关闭窗口"
        };
        if (s == 5) BuildSummary();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BtnDownload.IsEnabled = !busy;
        BtnPickLocal.IsEnabled = !busy;
        BtnScan.IsEnabled = !busy;
        BtnRefresh.IsEnabled = !busy;
        BtnBack.IsEnabled = !busy && _step > 1;
        BtnNext.IsEnabled = !busy && CanProceed(_step);
        BtnInstall.IsEnabled = !busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private void Log(string msg)
    {
        Dispatcher.Invoke(() =>
        {
            TxtLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + (msg ?? "").Replace("\r\n", "\n") + "\n");
            TxtLog.ScrollToEnd();
        });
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

    // ---------- 第 1 步 ----------
    private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshHardware();

    private void RefreshHardware()
    {
        try
        {
            _profile = WindowsHardwareProbe.Read();
            _gate = HardwareGate.EvaluateWindows(_profile);
            LblGate.Text = _gate.Allowed
                ? "✔  硬件强校验通过：这就是本程序支持的那台机器"
                : "✘  硬件强校验未通过，拒绝为这台机器下载或部署";
            LblGate.Foreground = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0x15, 0x80, 0x3D) : Color.FromRgb(0xB9, 0x1C, 0x1C));
            GateBanner.Background = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0xEC, 0xFD, 0xF3) : Color.FromRgb(0xFE, 0xF2, 0xF2));
            GateBanner.BorderBrush = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0xBB, 0xF7, 0xD0) : Color.FromRgb(0xFE, 0xCA, 0xCA));
            GateDot.Fill = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0x16, 0xA3, 0x4A) : Color.FromRgb(0xDC, 0x26, 0x26));

            VMaker.Text = _profile.Manufacturer;
            VModel.Text = _profile.Model + "（SystemProductName: " + _profile.SystemProductName + "）";
            VBoard.Text = _profile.BoardProduct;
            VCpu.Text = _profile.CpuName;
            var gpuList = _profile.GpuPciIds ?? new List<string>();
            var matchGpu = gpuList.FirstOrDefault(g => g.Replace(" ", "").ToUpperInvariant().Contains("DEV_46A3")) ?? gpuList.FirstOrDefault() ?? "";
            VGpu.Text = matchGpu.Length > 0 ? "Intel UHD Graphics  8086:46A3" : "未识别";

            var sb = new System.Text.StringBuilder();
            foreach (var x in _gate.Passed) sb.AppendLine("[通过]   " + x);
            foreach (var x in _gate.Failures) sb.AppendLine("[未通过] " + x);
            TxtHw.Text = sb.ToString().TrimEnd();
            Log(_gate.Allowed ? "硬件校验通过。" : "硬件校验未通过：" + string.Join("；", _gate.Failures));
            ShowStep(_step);
        }
        catch (Exception ex)
        {
            LblGate.Text = "读取硬件信息失败：" + ex.Message;
            BtnNext.IsEnabled = false;
        }
    }

    // ---------- 第 2 步 ----------
    private void BtnPickLocal_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "EFI 压缩包 (*.zip)|*.zip", Title = "选择已经下好的 EFI zip" };
        if (ofd.ShowDialog(this) != true) return;
        _verifiedZip = ofd.FileName;
        _verifiedSha = "";
        _verifiedSize = new FileInfo(ofd.FileName).Length;
        _srcDesc = "本地 zip（未比对官方哈希）";
        LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0x62, 0x07));
        LblDl.Text = "已选本地包（尚未安装）：\n" + ofd.FileName + "\n\n大小：" + (_verifiedSize / 1024.0 / 1024.0).ToString("F1") + " MB\n\n" +
                     "提示：本地包无法与官方 SHA256SUMS 比对，写入时仍会检查 OpenCore.efi、驱动合规与文件清单。";
        Log("已选本地 EFI zip: " + ofd.FileName);
        ShowStep(_step);
    }

    private async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        string input = TxtUrl.Text.Trim();
        if (input.Length == 0) { MessageBox.Show(this, "先在地址栏填 GitHub 地址（或点“选择本地 EFI zip”）。", "缺少地址", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_gate == null || !_gate.Allowed) { MessageBox.Show(this, "硬件校验没通过，拒绝下载。", "拒绝", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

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
            LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
            LblDl.Text = "✔  下载并校验通过 —— 还没有安装，点“下一步”继续\n\n" +
                         "保存位置：" + res.ZipPath + "\n" +
                         "文件大小：" + (res.Bytes / 1024.0 / 1024.0).ToString("F1") + " MB\n" +
                         "SHA-256：" + res.ZipSha256;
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
            LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
            LblDl.Text = "✘  下载或校验失败（没有写入任何分区）：\n\n" + ex.Message;
            Log("下载失败: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
            ShowStep(_step);
        }
    }

    // ---------- 第 3 步 ----------
    private void OptKeep_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) { _hideVersion = false; UpdateOptVisual(); }
    private void OptStrip_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) { _hideVersion = true; UpdateOptVisual(); }

    private void UpdateOptVisual()
    {
        OptKeep.Background = !_hideVersion ? BlueBg : WhiteBrush;
        OptKeep.BorderBrush = !_hideVersion ? Blue : BorderGray;
        OptKeep.BorderThickness = new Thickness(!_hideVersion ? 2 : 1.5);
        InnerKeep.Visibility = !_hideVersion ? Visibility.Visible : Visibility.Collapsed;
        RingKeep.Stroke = !_hideVersion ? Blue : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
        TagKeep.Background = !_hideVersion ? Blue : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
        TagKeepTxt.Foreground = !_hideVersion ? WhiteBrush : GrayTxt;

        OptStrip.Background = _hideVersion ? BlueBg : WhiteBrush;
        OptStrip.BorderBrush = _hideVersion ? Blue : BorderGray;
        OptStrip.BorderThickness = new Thickness(_hideVersion ? 2 : 1.5);
        InnerStrip.Visibility = _hideVersion ? Visibility.Visible : Visibility.Collapsed;
        RingStrip.Stroke = _hideVersion ? Blue : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
        TagStrip.Background = _hideVersion ? Blue : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
        TagStripTxt.Foreground = _hideVersion ? WhiteBrush : GrayTxt;
    }

    // ---------- 第 4 步 ----------
    private sealed class PartRow
    {
        public string Disk { get; set; } = "";
        public string Partition { get; set; } = "";
        public string Size { get; set; } = "";
        public string Type { get; set; } = "";
    }

    private void BtnScan_Click(object sender, RoutedEventArgs e) => ScanParts();

    private void ScanParts()
    {
        _parts = EspHelper.ListEspPartitions();
        LstParts.ItemsSource = _parts.Select(x => new PartRow
        {
            Disk = x.DiskNumber.ToString(),
            Partition = x.PartitionNumber.ToString(),
            Size = x.SizeText,
            Type = x.TypeText
        }).ToList();
        LblPart.Text = _parts.Count == 0
            ? "没扫到 EFI 系统分区，可在“磁盘管理”里确认后再试。"
            : "共 " + _parts.Count + " 个 EFI 分区。请你自己选一个，程序不会替你挑。";
        Log("扫描 EFI 分区：找到 " + _parts.Count + " 个。");
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private void LstParts_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_verifiedZip == null) { MessageBox.Show(this, "还没有校验通过的 EFI 包。", "缺少安装包", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (LstParts.SelectedItems.Count == 0) { MessageBox.Show(this, "先在列表里选一个 EFI 分区。", "还没选分区", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        int selIdx = LstParts.SelectedIndex;
        if (selIdx < 0 || selIdx >= _parts.Count) return;
        var info = _parts[selIdx];
        var ans = MessageBox.Show(this,
            "要把 EFI 写入下面这个 Windows EFI 分区吗？\n\n" +
            "磁盘 " + info.DiskNumber + " · 分区 " + info.PartitionNumber + " · " + info.SizeText + "\n\n" +
            "写入时会：\n" +
            "1) 先把该分区现有 EFI/OC 整包备份（失败可原子回滚）；\n" +
            "2) 再写入新 EFI/OC；EFI/BOOT/BOOTx64.efi 不动（本版不改固件默认引导）；\n" +
            "3) 写完逐文件复核哈希。\n\n" +
            "写错可能让电脑进不了系统，但有备份可回滚。确定要写吗？",
            "请确认：是否写入 Windows EFI 分区", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) { Log("你点了“否”，没有写入任何分区。"); return; }

        SetBusy(true);
        BtnForceAux.Visibility = Visibility.Collapsed;
        try
        {
            Log("开始写入：磁盘 " + info.DiskNumber + " 分区 " + info.PartitionNumber);
            var mount = await Task.Run(() => EspHelper.MountEspByChoice(info.DiskNumber, info.PartitionNumber));
            Log(mount.Message);
            if (!mount.Ok) { MessageBox.Show(this, mount.Message, "挂载失败", MessageBoxButton.OK, MessageBoxImage.Error); return; }
            _espRoot = mount.RootPath;

            var opts = new GitHubEfiDeployService.PostDeployOptions { HideVersionText = _hideVersion, UpdateBootx64 = false };
            string? expectSha = string.IsNullOrWhiteSpace(_verifiedSha) ? null : _verifiedSha;
            string zip = _verifiedZip;
            var outcome = await Task.Run(() => GitHubEfiDeployService.InstallFromEfiZip(_profile, zip, _espRoot!, _backupDir, expectSha, opts));
            _backupDir = outcome.BackupDir;
            Log(outcome.Message);

            TxtVerify.Clear();
            TxtVerify.AppendText("—— 部署校验 ——\n");
            TxtVerify.AppendText("写入目标：" + _espRoot + "\n");
            TxtVerify.AppendText("备份目录：" + outcome.BackupDir + "\n");
            TxtVerify.AppendText("影响文件：" + outcome.AffectedFiles + " 个\n\n");
            TxtVerify.AppendText("—— 黑苹果到底装好没有（只读检测） ——\n");

            var probe = await Task.Run(() => MacOsProbe.Check(_espRoot));
            _macProbe = probe;
            foreach (var d in probe.Details) TxtVerify.AppendText("• " + d + "\n");

            _installed = true;

            if (probe.FullyInstalled)
            {
                var ask = MessageBox.Show(this,
                    "校验结果：黑苹果已经装好了（检测到 macOS 卷，且 EFI/OC 就位）。\n\n" +
                    "要不要顺手收起那几项（Recovery / Reset NVRAM / 安装器等辅助启动项）？\n" +
                    "选“是”会把 HideAuxiliary 改为 true（启动时按空格仍能临时展开）；选“否”就完全不动配置。",
                    "要不要收起那几项？", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (ask == MessageBoxResult.Yes) await ApplyAuxAsync();
                else Log("你选择了不收起辅助项，config.plist 保持原样。");
            }
            else
            {
                TxtVerify.AppendText("\n→ 还没通过“黑苹果已装好”校验，所以没有问你要不要收起辅助项。\n");
                BtnForceAux.Visibility = Visibility.Visible;
                Log("未通过“黑苹果已装好”校验：没有自动询问收起辅助项。");
            }
        }
        catch (Exception ex)
        {
            Log("写入失败: " + ex.Message);
            MessageBox.Show(this, "写入失败：\n" + ex.Message + "\n\n如果写了一半，程序会自动回滚；请查看日志与备份目录。", "失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (_espRoot != null && ChkUnmount.IsChecked == true)
            {
                var un = EspHelper.UnmountLetter(_espRoot);
                Log("卸载盘符: " + un.Message);
            }
            SetBusy(false);
            ShowStep(_step);
        }
    }

    private async void BtnForceAux_Click(object sender, RoutedEventArgs e)
    {
        if (_espRoot == null) { MessageBox.Show(this, "先完成一次写入，才知道要改哪个分区的 config.plist。", "还没有目标分区", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var ans = MessageBox.Show(this,
            "自动校验没通过“黑苹果已装好”，你仍要收起那几项吗？\n\n只改一个键：Misc/Boot/HideAuxiliary → true。改前会把 config.plist 备份一份。",
            "人工确认", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) return;

        if (!Directory.Exists(_espRoot))
        {
            MessageBox.Show(this, "分区已经卸载了。请重新扫描并写入一次，或先手动挂载该 EFI 分区再点。", "需要挂载", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true);
        try { await ApplyAuxAsync(); }
        catch (Exception ex)
        {
            Log("收起辅助项失败: " + ex.Message);
            MessageBox.Show(this, ex.Message, "失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusy(false); ShowStep(_step); }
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
            TxtVerify.AppendText("菜单: " + c + "\n");
        }
    }

    // ---------- 第 5 步 ----------
    private void BuildSummary()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("机器：" + _profile.Manufacturer + " " + _profile.Model + "  /  主板 " + _profile.BoardProduct + "  /  " + _profile.CpuName);
        sb.AppendLine("包来源：" + (string.IsNullOrEmpty(_srcDesc) ? "无" : _srcDesc));
        if (_verifiedZip != null) sb.AppendLine("包路径：" + _verifiedZip);
        if (!string.IsNullOrEmpty(_verifiedSha)) sb.AppendLine("包哈希：" + _verifiedSha);
        sb.AppendLine();
        sb.AppendLine("是否写入 EFI 分区：" + (_installed ? "是（" + _espRoot + "）" : "没有写入"));
        sb.AppendLine("备份目录：" + (string.IsNullOrEmpty(_backupDir) ? "无" : _backupDir));
        sb.AppendLine("版本号：" + (_hideVersion ? "已去掉（ExposeSensitiveData 清 0x04 位）" : "保留，未改动"));
        sb.AppendLine("收起辅助项：" + (_auxHidden ? "已收起（HideAuxiliary = true）" : "未收起，未改动"));
        foreach (var c in _auxChanges) sb.AppendLine("    · " + c);
        if (_macProbe != null)
        {
            sb.AppendLine("黑苹果装好检测：" + (_macProbe.FullyInstalled ? "已装好（macOS 卷 + EFI/OC 都检测到）" : "未通过自动校验"));
        }
        sb.AppendLine();
        sb.AppendLine("回滚方法：把备份目录里的 OC 目录换回 EFI/OC 即可；若改动过 BOOTx64.efi，用 BOOTx64.efi.before 还原。");
        TxtSummary.Text = sb.ToString();
    }

    // ---------- 底部导航 ----------
    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_step > 1) ShowStep(_step - 1);
    }

    private void BtnNext_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!CanProceed(_step)) return;
        if (_step == 3)
        {
            Log(_hideVersion ? "第 3 步选择：去掉菜单版本号（ExposeSensitiveData 清 0x04 位）。" : "第 3 步选择：保留版本号，不做改动。");
        }
        if (_step == TotalSteps) { Close(); return; }
        ShowStep(_step + 1);
    }

    private void BtnOpenBk_Click(object sender, RoutedEventArgs e) => OpenFolder(_backupDir);
    private void BtnOpenCache_Click(object sender, RoutedEventArgs e) => OpenFolder(_cacheRoot);
}
