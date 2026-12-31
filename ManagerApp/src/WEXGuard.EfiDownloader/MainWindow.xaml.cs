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
    private bool _autoDownloadTried;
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
            TxtUrl.Text = GitHubEfiDeployService.DefaultGithubInput;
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
        BtnNext.Content = s == TotalSteps ? "完成" : "下一步";
        BtnNext.IsEnabled = !_busy && CanProceed(s);
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
        StepCaption.Text = s switch
        {
            1 => "确认这台电脑符合条件后才能继续",
            2 => "这一步只下载文件，不会写入硬盘",
            3 => "默认保留版本号，可按需要选择",
            4 => _installed ? "文件已写入，可以进入下一步" : "选择分区并确认后才会写入",
            _ => "现在可以关闭这个窗口了"
        };
        if (s == 5) BuildSummary();
            if (s == 2 && !_busy && _verifiedZip == null && !_autoDownloadTried)
        {
            _autoDownloadTried = true;
            Dispatcher.BeginInvoke(new Action(() => { if (!_busy && _verifiedZip == null) BtnDownload_Click(this, new RoutedEventArgs()); }));
        }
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
                ? "这台电脑符合要求，可以安装"
                : "这台电脑型号不符，不能使用这个 EFI";
            LblGate.Foreground = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0x15, 0x80, 0x3D) : Color.FromRgb(0xB9, 0x1C, 0x1C));
            GateBanner.Background = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0xEC, 0xFD, 0xF3) : Color.FromRgb(0xFE, 0xF2, 0xF2));
            GateBanner.BorderBrush = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0xBB, 0xF7, 0xD0) : Color.FromRgb(0xFE, 0xCA, 0xCA));
            GateDot.Fill = new SolidColorBrush(_gate.Allowed ? Color.FromRgb(0x16, 0xA3, 0x4A) : Color.FromRgb(0xDC, 0x26, 0x26));

            VMaker.Text = _profile.Manufacturer;
            VModel.Text = _profile.Model + "（小新 14 IAH8）";
            VBoard.Text = _profile.BoardProduct;
            VCpu.Text = _profile.CpuName;
            var gpuList = _profile.GpuPciIds ?? new List<string>();
            var matchGpu = gpuList.FirstOrDefault(g => g.Replace(" ", "").ToUpperInvariant().Contains("DEV_46A3")) ?? gpuList.FirstOrDefault() ?? "";
            VGpu.Text = matchGpu.Length > 0 ? "Intel UHD 核显（8086:46A3）" : "未识别";

            var sb = new System.Text.StringBuilder();
            if (_gate.Allowed)
            {
                sb.AppendLine("✓  品牌：联想 LENOVO");
                sb.AppendLine("✓  型号：83BF，小新 14 IAH8");
                sb.AppendLine("✓  处理器：i5-12450H");
                sb.AppendLine("✓  核显：Intel UHD，8086:46A3");
                sb.AppendLine("✓  主板型号：LNVNB161216");
            }
            else
            {
                foreach (var x in _gate.Failures) sb.AppendLine("✘  " + x);
            }
            TxtHw.Text = sb.ToString().TrimEnd();
            Log(_gate.Allowed ? "这台电脑检查通过，符合安装条件。" : "这台电脑不符合条件：" + string.Join("；", _gate.Failures));
            ShowStep(_step);
        }
        catch (Exception ex)
        {
            LblGate.Text = "读取电脑信息失败：" + ex.Message;
            BtnNext.IsEnabled = false;
        }
    }

    // ---------- 第 2 步 ----------
    private void BtnPickLocal_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "EFI 压缩包 (*.zip)|*.zip", Title = "选择 EFI 压缩包" };
        if (ofd.ShowDialog(this) != true) return;
        _verifiedZip = ofd.FileName;
        _verifiedSha = "";
        _verifiedSize = new FileInfo(ofd.FileName).Length;
        _srcDesc = "本地文件（未与官方哈希比对）";
        LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0x62, 0x07));
        LblDl.Text = "已选择本地文件，尚未写入硬盘：\n" + ofd.FileName + "\n\n大小：" + (_verifiedSize / 1024.0 / 1024.0).ToString("F1") + " MB\n\n" +
                     "本地文件无法比对官方哈希。写入前会检查压缩包里是否包含完整的 OpenCore 文件和配置。";
        Log("已选择本地 EFI 压缩包：" + ofd.FileName);
        ShowStep(_step);
    }

    private async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        string input = TxtUrl.Text.Trim();
        if (input.Length == 0) { MessageBox.Show(this, "请先输入下载地址，或者点击下面的按钮选择本地 zip 文件。", "未输入地址", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_gate == null || !_gate.Allowed) { MessageBox.Show(this, "这台电脑的型号不在支持范围内，无法下载。", "型号不符", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        SetBusy(true);
        try
        {
            Log("开始下载文件，仅保存到电脑：" + input);
            var prog = new Progress<string>(m => Log(m));
            var res = await GitHubEfiDeployService.DownloadVerifyOnlyAsync(_profile, input, _cacheRoot, prog);
            _verifiedZip = res.ZipPath;
            _verifiedSha = res.ZipSha256;
            _verifiedSize = res.Bytes;
            _srcDesc = "GitHub Release，已通过官方哈希校验";
            LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
            LblDl.Text = "文件已下载并通过完整性校验，目前只保存在电脑里，尚未写入硬盘。点击下一步继续。\n\n" +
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
            LblDl.Text = "下载或校验失败，未写入任何硬盘分区：\n\n" + ex.Message;
            Log("下载失败：" + ex.Message);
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
            ? "没有找到 EFI 系统分区。请在 Windows 磁盘管理里确认后重新扫描。"
            : "找到 " + _parts.Count + " 个 EFI 分区，请选择一个后再点写入。";
        Log("扫描完成，共找到 " + _parts.Count + " 个 EFI 分区。");
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private void LstParts_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_verifiedZip == null) { MessageBox.Show(this, "还没有可用的 EFI 安装包，请先回到第 2 步下载或选择本地文件。", "缺少安装包", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (LstParts.SelectedItems.Count == 0) { MessageBox.Show(this, "请先在左侧列表中选中一个 EFI 分区。", "未选择分区", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        int selIdx = LstParts.SelectedIndex;
        if (selIdx < 0 || selIdx >= _parts.Count) return;
        var info = _parts[selIdx];
        var ans = MessageBox.Show(this,
            "确定要把 EFI 文件写入下面的 Windows EFI 分区吗？\n\n" +
            "位置：磁盘 " + info.DiskNumber + "，分区 " + info.PartitionNumber + "，容量 " + info.SizeText + "\n\n" +
            "写入前会自动备份原有的 EFI 文件夹，写完后逐一核对文件，不会修改 EFI/BOOT/BOOTx64.efi。\n\n" +
            "如果写错可能导致电脑无法正常启动，出现问题时可以用备份恢复。确定要写吗？",
            "确认写入 EFI 分区", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) { Log("已取消，没有写入任何分区。"); return; }

        SetBusy(true);
        BtnForceAux.Visibility = Visibility.Collapsed;
        try
        {
            Log("开始写入磁盘 " + info.DiskNumber + " 分区 " + info.PartitionNumber);
            var mount = await Task.Run(() => EspHelper.MountEspByChoice(info.DiskNumber, info.PartitionNumber));
            Log(mount.Message);
            if (!mount.Ok) { MessageBox.Show(this, mount.Message, "无法访问 EFI 分区", MessageBoxButton.OK, MessageBoxImage.Error); return; }
            _espRoot = mount.RootPath;

            var opts = new GitHubEfiDeployService.PostDeployOptions { HideVersionText = _hideVersion, UpdateBootx64 = false };
            string? expectSha = string.IsNullOrWhiteSpace(_verifiedSha) ? null : _verifiedSha;
            string zip = _verifiedZip;
            var outcome = await Task.Run(() => GitHubEfiDeployService.InstallFromEfiZip(_profile, zip, _espRoot!, _backupDir, expectSha, opts));
            _backupDir = outcome.BackupDir;
            Log(outcome.Message);

            TxtVerify.Clear();
            TxtVerify.AppendText("写入核对结果\n");
            TxtVerify.AppendText("写入位置：" + _espRoot + "\n");
            TxtVerify.AppendText("备份位置：" + outcome.BackupDir + "\n");
            TxtVerify.AppendText("已核对 " + outcome.AffectedFiles + " 个文件\n\n");
            TxtVerify.AppendText("系统安装情况检查\n");

            var probe = await Task.Run(() => MacOsProbe.Check(_espRoot));
            _macProbe = probe;
            foreach (var d in probe.Details) TxtVerify.AppendText("• " + d + "\n");

            _installed = true;

            if (probe.FullyInstalled)
            {
                var ask = MessageBox.Show(this,
                    "检测到 macOS 系统分区和引导文件都已就位，黑苹果系统已经安装完成。\n\n" +
                    "要不要在启动菜单里隐藏 Recovery、重置 NVRAM 和安装器这几项？\n" +
                    "隐藏后菜单更简洁；需要用时，在开机菜单界面按空格键即可显示。选择“否”则保持现状。",
                    "要不要隐藏这几项？", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (ask == MessageBoxResult.Yes) await ApplyAuxAsync();
                else Log("你选择不隐藏这几项，菜单配置未做修改。");
            }
            else
            {
                TxtVerify.AppendText("\n目前还没有确认 macOS 系统完整安装，因此暂不询问是否隐藏其他启动项。\n");
                BtnForceAux.Visibility = Visibility.Visible;
                Log("系统尚未确认完整安装，未弹出隐藏启动项的询问。");
            }
        }
        catch (Exception ex)
        {
            Log("写入失败: " + ex.Message);
            MessageBox.Show(this, "写入失败：" + ex.Message + "\n\n如果写入中途出错，程序会自动还原备份。你可以打开备份位置查看原有文件。", "写入失败", MessageBoxButton.OK, MessageBoxImage.Error);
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
        if (_espRoot == null) { MessageBox.Show(this, "请先完成一次 EFI 写入，之后才能修改该分区的菜单设置。", "尚未写入分区", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var ans = MessageBox.Show(this,
            "目前还没确认 macOS 系统完整安装。你确定要隐藏这几个启动项吗？\n\n程序只会修改 config.plist 中的菜单隐藏设置，修改前会先备份原配置。",
            "确认隐藏启动项", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) return;

        if (!Directory.Exists(_espRoot))
        {
            MessageBox.Show(this, "该 EFI 分区的盘符已移除。请重新挂载后再试。", "无法访问分区", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true);
        try { await ApplyAuxAsync(); }
        catch (Exception ex)
        {
            Log("隐藏启动项失败：" + ex.Message);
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
            Log("菜单设置：" + c);
            TxtVerify.AppendText("菜单设置：" + c + "\n");
        }
    }

    // ---------- 第 5 步 ----------
    private void BuildSummary()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("电脑型号：" + _profile.Manufacturer + " " + _profile.Model + "，主板 " + _profile.BoardProduct + "，处理器 " + _profile.CpuName);
        sb.AppendLine("文件来源：" + (string.IsNullOrEmpty(_srcDesc) ? "未选择" : _srcDesc));
        if (_verifiedZip != null) sb.AppendLine("压缩包位置：" + _verifiedZip);
        if (!string.IsNullOrEmpty(_verifiedSha)) sb.AppendLine("SHA-256：" + _verifiedSha);
        sb.AppendLine();
        sb.AppendLine("是否写入 EFI 分区：" + (_installed ? "已写入，位置 " + _espRoot : "未写入"));
        sb.AppendLine("原文件备份位置：" + (string.IsNullOrEmpty(_backupDir) ? "无（本次未写入）" : _backupDir));
        sb.AppendLine("菜单版本号：" + (_hideVersion ? "已隐藏" : "保持显示"));
        sb.AppendLine("Recovery 等菜单项：" + (_auxHidden ? "已隐藏，按空格键可显示" : "保持显示"));
        foreach (var c in _auxChanges) sb.AppendLine("    · " + c);
        if (_macProbe != null)
        {
            sb.AppendLine("macOS 安装检测：" + (_macProbe.FullyInstalled ? "已安装完成" : "尚未确认完整安装"));
        }
        sb.AppendLine();
        sb.AppendLine("如何恢复原样：把备份文件夹里的 OC 文件夹复制回 EFI 分区覆盖即可。如果修改过 BOOTx64.efi，可用备份的 BOOTx64.efi.before 还原。");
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
            Log(_hideVersion ? "已选择隐藏菜单版本号。" : "已选择保留菜单版本号。");
        }
        if (_step == TotalSteps) { Close(); return; }
        ShowStep(_step + 1);
    }

    private void BtnOpenBk_Click(object sender, RoutedEventArgs e) => OpenFolder(_backupDir);
    private void BtnOpenCache_Click(object sender, RoutedEventArgs e) => OpenFolder(_cacheRoot);
}
