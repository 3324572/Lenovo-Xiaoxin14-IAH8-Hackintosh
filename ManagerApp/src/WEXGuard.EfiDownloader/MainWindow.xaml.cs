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
            1 => "这台电脑检查通过后才能继续",
            2 => "这一步只把文件下载到电脑里，不写硬盘",
            3 => "不选“去掉版本号”就保持原样",
            4 => _installed ? "已经写好了，可以点下一步" : "选好分区并确认后才会写入",
            _ => "没问题就可以关掉窗口了"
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
                ? "✔ 这台电脑符合要求，可以用"
                : "✘ 这台电脑不符合要求，不能用这个 EFI 包";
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
            VGpu.Text = matchGpu.Length > 0 ? "Intel UHD 核显（8086:46A3）" : "没认出来";

            var sb = new System.Text.StringBuilder();
            if (_gate.Allowed)
            {
                sb.AppendLine("✓  品牌是联想（LENOVO）");
                sb.AppendLine("✓  型号是 83BF（小新 14 IAH8）");
                sb.AppendLine("✓  处理器是 i5-12450H");
                sb.AppendLine("✓  核显是 Intel UHD（8086:46A3）");
                sb.AppendLine("✓  主板型号是 LNVNB161216");
            }
            else
            {
                foreach (var x in _gate.Failures) sb.AppendLine("✘  " + x);
            }
            TxtHw.Text = sb.ToString().TrimEnd();
            Log(_gate.Allowed ? "这台电脑检查通过。" : "这台电脑检查没通过：" + string.Join("；", _gate.Failures));
            ShowStep(_step);
        }
        catch (Exception ex)
        {
            LblGate.Text = "没读到硬件信息：" + ex.Message;
            BtnNext.IsEnabled = false;
        }
    }

    // ---------- 第 2 步 ----------
    private void BtnPickLocal_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "EFI 压缩包 (*.zip)|*.zip", Title = "选一个已经下好的 EFI zip" };
        if (ofd.ShowDialog(this) != true) return;
        _verifiedZip = ofd.FileName;
        _verifiedSha = "";
        _verifiedSize = new FileInfo(ofd.FileName).Length;
        _srcDesc = "电脑里的本地 zip（没法比对官方哈希）";
        LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0x62, 0x07));
        LblDl.Text = "选了你电脑里的 zip（还没写入）：\n" + ofd.FileName + "\n\n大小：" + (_verifiedSize / 1024.0 / 1024.0).ToString("F1") + " MB\n\n" +
                     "本地文件没法跟官方哈希比对；真写入前，程序还是会检查里面有没有 OpenCore.efi 和完整的配置清单。";
        Log("已选本地 EFI zip: " + ofd.FileName);
        ShowStep(_step);
    }

    private async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        string input = TxtUrl.Text.Trim();
        if (input.Length == 0) { MessageBox.Show(this, "先填一下下载地址，或者点下面按钮选本地 zip。", "还没填地址", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (_gate == null || !_gate.Allowed) { MessageBox.Show(this, "这台电脑型号对不上，不能下载。", "机型不符", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        SetBusy(true);
        try
        {
            Log("开始下载（只下载，不写硬盘）：" + input);
            var prog = new Progress<string>(m => Log(m));
            var res = await GitHubEfiDeployService.DownloadVerifyOnlyAsync(_profile, input, _cacheRoot, prog);
            _verifiedZip = res.ZipPath;
            _verifiedSha = res.ZipSha256;
            _verifiedSize = res.Bytes;
            _srcDesc = "GitHub Release（已核对官方 SHA256）";
            LblDl.Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
            LblDl.Text = "下好了，文件哈希核对无误。还没有往硬盘里装，点“下一步”继续。\n\n" +
                         "保存位置：" + res.ZipPath + "\n" +
                         "大小：" + (res.Bytes / 1024.0 / 1024.0).ToString("F1") + " MB\n" +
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
            LblDl.Text = "下载没成功，硬盘也没动过：\n\n" + ex.Message;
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
            ? "没找到 EFI 分区。可以去系统的“磁盘管理”里看看，再回来重新扫描。"
            : "找到 " + _parts.Count + " 个 EFI 分区，你自己选一个。";
        Log("扫描 EFI 分区，找到 " + _parts.Count + " 个。");
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private void LstParts_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        BtnInstall.IsEnabled = !_busy && _verifiedZip != null && LstParts.SelectedItems.Count > 0;
    }

    private async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_verifiedZip == null) { MessageBox.Show(this, "还没下好并通过核对的 EFI 包，先回第 2 步下载或选本地包。", "缺安装包", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (LstParts.SelectedItems.Count == 0) { MessageBox.Show(this, "先在列表里选一个 EFI 分区。", "还没选分区", MessageBoxButton.OK, MessageBoxImage.Information); return; }

        int selIdx = LstParts.SelectedIndex;
        if (selIdx < 0 || selIdx >= _parts.Count) return;
        var info = _parts[selIdx];
        var ans = MessageBox.Show(this,
            "要把 EFI 写进下面这个 Windows EFI 分区吗？\n\n" +
            "磁盘 " + info.DiskNumber + "，分区 " + info.PartitionNumber + "（" + info.SizeText + "）\n\n" +
            "点“是”之后会：\n" +
            "1. 先把里面原来的 EFI/OC 整个备份一份，出问题能还原；\n" +
            "2. 写入新的 EFI/OC，不动 EFI/BOOT/BOOTx64.efi；\n" +
            "3. 写完挨个文件核对一遍。\n\n" +
            "写错可能让电脑开不了机（有备份可以换回来）。确定要写吗？",
            "确认写入 EFI 分区", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) { Log("你点了否，没有写任何分区。"); return; }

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
            TxtVerify.AppendText("—— 写入文件核对 ——\n");
            TxtVerify.AppendText("写入位置：" + _espRoot + "\n");
            TxtVerify.AppendText("备份在：" + outcome.BackupDir + "\n");
            TxtVerify.AppendText("核对文件数：" + outcome.AffectedFiles + " 个\n\n");
            TxtVerify.AppendText("—— 黑苹果装没装好（只读检查） ——\n");

            var probe = await Task.Run(() => MacOsProbe.Check(_espRoot));
            _macProbe = probe;
            foreach (var d in probe.Details) TxtVerify.AppendText("• " + d + "\n");

            _installed = true;

            if (probe.FullyInstalled)
            {
                var ask = MessageBox.Show(this,
                    "已经查到黑苹果装好了（找到了 macOS 分区，EFI/OC 也都在）。\n\n" +
                    "要不要把 Recovery、Reset NVRAM、安装器这几个不常用的启动项收起来？\n" +
                    "收起来以后菜单里只留常用的，开机按空格键还能临时让它们显示出来。选“否”就完全不动。",
                    "要不要收起那几项？", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (ask == MessageBoxResult.Yes) await ApplyAuxAsync();
                else Log("你选择不收起那几项，config.plist 没动。");
            }
            else
            {
                TxtVerify.AppendText("\n→ 还没确认黑苹果装好，所以这次没问你要不要收起那几项。\n");
                BtnForceAux.Visibility = Visibility.Visible;
                Log("还没确认黑苹果装好，跳过收起辅助项的询问。");
            }
        }
        catch (Exception ex)
        {
            Log("写入失败: " + ex.Message);
            MessageBox.Show(this, "写入失败了：\n" + ex.Message + "\n\n如果写了一半，程序会自动还原，你可以看看下面的日志和备份文件夹。", "写入失败", MessageBoxButton.OK, MessageBoxImage.Error);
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
        if (_espRoot == null) { MessageBox.Show(this, "得先写入一次，程序才知道要改哪个分区里的 config.plist。", "还没有目标分区", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var ans = MessageBox.Show(this,
            "还没检测到黑苹果完全装好，你确定要收起那几项吗？\n\n只会改 config.plist 里的 HideAuxiliary 这一项，改之前会先备份。",
            "人工确认", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) return;

        if (!Directory.Exists(_espRoot))
        {
            MessageBox.Show(this, "这个分区的盘符已经卸载了。请先重新挂载这个 EFI 分区，或者重新扫描再操作。", "盘符未挂载", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        sb.AppendLine("电脑：" + _profile.Manufacturer + " " + _profile.Model + "，主板 " + _profile.BoardProduct + "，" + _profile.CpuName);
        sb.AppendLine("安装包来源：" + (string.IsNullOrEmpty(_srcDesc) ? "无" : _srcDesc));
        if (_verifiedZip != null) sb.AppendLine("安装包位置：" + _verifiedZip);
        if (!string.IsNullOrEmpty(_verifiedSha)) sb.AppendLine("SHA-256：" + _verifiedSha);
        sb.AppendLine();
        sb.AppendLine("有没有写入 EFI 分区：" + (_installed ? "写了（" + _espRoot + "）" : "没写"));
        sb.AppendLine("备份位置：" + (string.IsNullOrEmpty(_backupDir) ? "无" : _backupDir));
        sb.AppendLine("菜单版本号：" + (_hideVersion ? "去掉了" : "留着没动"));
        sb.AppendLine("不常用的启动项：" + (_auxHidden ? "收起来了（按空格键可临时展开）" : "没动"));
        foreach (var c in _auxChanges) sb.AppendLine("    · " + c);
        if (_macProbe != null)
        {
            sb.AppendLine("黑苹果检查：" + (_macProbe.FullyInstalled ? "装好了（找到 macOS 分区和 EFI/OC）" : "还没检测到完整安装"));
        }
        sb.AppendLine();
        sb.AppendLine("想恢复原样：把备份文件夹里的 OC 目录换回 EFI/OC 就行；要是动过 BOOTx64.efi，就用 BOOTx64.efi.before 换回来。");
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
            Log(_hideVersion ? "第 3 步选了：去掉菜单版本号。" : "第 3 步选了：留着版本号，不改。");
        }
        if (_step == TotalSteps) { Close(); return; }
        ShowStep(_step + 1);
    }

    private void BtnOpenBk_Click(object sender, RoutedEventArgs e) => OpenFolder(_backupDir);
    private void BtnOpenCache_Click(object sender, RoutedEventArgs e) => OpenFolder(_cacheRoot);
}
