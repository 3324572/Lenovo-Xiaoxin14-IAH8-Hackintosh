using System.Diagnostics;
using System.Drawing.Drawing2D;
using WEXGuard.Core;
using WEXGuard.Manager.Windows;

namespace WEXGuard.EfiDownloader;

public sealed class DownloaderForm : Form
{
    private const int TotalSteps = 5;

    // 配色
    static readonly Color BgPage = Color.FromArgb(240, 244, 250);
    static readonly Color Navy = Color.FromArgb(22, 36, 61);
    static readonly Color Blue = Color.FromArgb(37, 99, 235);
    static readonly Color BlueHover = Color.FromArgb(29, 78, 216);
    static readonly Color TextMain = Color.FromArgb(30, 41, 59);
    static readonly Color TextMuted = Color.FromArgb(100, 116, 139);
    static readonly Color BorderGray = Color.FromArgb(218, 226, 236);
    static readonly Color SoftBg = Color.FromArgb(248, 250, 252);
    static readonly Color Green = Color.FromArgb(22, 163, 74);
    static readonly Color Red = Color.FromArgb(220, 38, 38);

    private readonly Panel _stepBar = new() { Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = BgPage, Padding = new Padding(16, 10, 16, 8) };
    private readonly Panel[] _page = new Panel[TotalSteps + 1];
    private readonly Label _stepCaption = new() { Text = "", AutoSize = true, ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 9F) };

    // 第1步
    private readonly Panel _p1Banner = new() { BackColor = SoftBg };
    private readonly Label _lblGate = new() { Text = "正在读取主板与机型信息…", BackColor = Color.Transparent };
    private readonly Button _btnRefresh = new() { Text = "重新自检硬件" };
    private readonly Label _vMaker = new(), _vModel = new(), _vBoard = new(), _vCpu = new(), _vGpu = new();
    private readonly TextBox _txtHw = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, BackColor = SoftBg, ForeColor = TextMain, Font = new Font("Consolas", 9F), ScrollBars = ScrollBars.Vertical };

    // 第2步
    private readonly TextBox _txtUrl = new() { BorderStyle = BorderStyle.None, Font = new Font("Microsoft YaHei UI", 10F) };
    private readonly Button _btnPickLocal = new() { Text = "选择本地 EFI zip…" };
    private readonly Button _btnDownload = new() { Text = "下载并校验（只保存，不写盘）" };
    private readonly Panel _p2Card = new() { BackColor = SoftBg };
    private readonly Label _lblDl = new() { Text = "尚未下载任何文件。", BackColor = Color.Transparent };

    // 第3步
    private readonly Panel _optKeep = new() { Cursor = Cursors.Hand, BackColor = Color.White };
    private readonly Panel _optStrip = new() { Cursor = Cursors.Hand, BackColor = Color.White };
    private readonly Label _optKeepMark = new() { Text = "○", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold) };
    private readonly Label _optStripMark = new() { Text = "○", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold) };

    // 第4步
    private readonly Button _btnScan = new() { Text = "扫描分区" };
    private readonly CheckBox _chkUnmount = new() { Text = "装完自动卸载盘符", Checked = true, AutoSize = true, ForeColor = TextMuted };
    private readonly ListView _lstParts = new() { View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, GridLines = false, MultiSelect = false, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Microsoft YaHei UI", 9.5F), BackColor = SoftBg };
    private readonly Label _lblPart = new() { Text = "先点“扫描分区”，再自行选择目标分区。", ForeColor = TextMuted };
    private readonly Button _btnInstall = new() { Text = "写入所选 EFI 分区（会先弹确认）", Enabled = false };
    private readonly TextBox _txtVerify = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9F), BackColor = SoftBg, ForeColor = TextMain };
    private readonly Button _btnForceAux = new() { Text = "我已人工确认装好了，仍要收起那几项", Visible = false };

    // 第5步
    private readonly TextBox _txtSummary = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.Vertical, Font = new Font("Microsoft YaHei UI", 9.5F), BackColor = SoftBg, ForeColor = TextMain };
    private readonly Button _btnOpenBk = new() { Text = "打开备份目录" };
    private readonly Button _btnOpenCache = new() { Text = "打开下载缓存目录" };

    // 公共
    private readonly TextBox _txtLog = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 8.5F), BackColor = Color.FromArgb(15, 23, 42), ForeColor = Color.FromArgb(203, 213, 225) };
    private readonly Button _btnBack = new() { Text = "← 上一步" };
    private readonly Button _btnNext = new() { Text = "下一步 →" };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Bottom, Height = 3, Style = ProgressBarStyle.Continuous };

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
        Text = "小新 14 IAH8 EFI 部署助手";
        ClientSize = new Size(1040, 690);
        MinimumSize = new Size(980, 660);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgPage;
        ForeColor = TextMain;
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? Icon; } catch { }

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty, Padding = Padding.Empty };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));   // 顶栏
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));   // 步骤条
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // 内容
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112F));  // 日志
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));   // 底部按钮

        // ---- 顶栏 ----
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Navy };
        var title = new Label { Text = "小新 14 IAH8  ·  EFI 部署助手", ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold), AutoSize = true, Location = new Point(24, 12) };
        var sub = new Label { Text = "仅限 83BF   |   主板 LNVNB161216   |   i5-12450H   |   UHD 8086:46A3   |   MITNC-1.1", ForeColor = Color.FromArgb(165, 183, 214), Font = new Font("Microsoft YaHei UI", 8.5F), AutoSize = true, Location = new Point(26, 48) };
        var pill = new Label { Text = "仅支持本机专用", TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.FromArgb(42, 68, 118), ForeColor = Color.FromArgb(219, 234, 254), Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold), Size = new Size(156, 30), Anchor = AnchorStyles.Top | AnchorStyles.Right, Location = new Point(850, 22) };
        header.Controls.Add(title); header.Controls.Add(sub); header.Controls.Add(pill);
        header.Paint += (s, e) => { using var b = new SolidBrush(Color.FromArgb(59, 130, 246)); e.Graphics.FillRectangle(b, 0, header.Height - 3, header.Width, 3); };
        header.Resize += (s, e) => pill.Left = header.Width - pill.Width - 24;

        // ---- 步骤条 ----
        _stepBar.Paint += DrawStepBar;
        _stepBar.Resize += (s, e) => _stepBar.Invalidate();

        // ---- 5 个页面卡片 ----
        for (int i = 1; i <= TotalSteps; i++)
        {
            _page[i] = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false, Padding = new Padding(22, 16, 22, 12) };
            _page[i].Paint += (s, e) => { var r = ((Panel)s!).ClientRectangle; if (r.Width < 6 || r.Height < 6) return; using var p = new Pen(BorderGray); e.Graphics.DrawRectangle(p, 0, 0, r.Width - 1, r.Height - 1); };
            _host.Controls.Add(_page[i]);
        }
        BuildPage1(); BuildPage2(); BuildPage3(); BuildPage4(); BuildPage5();

        // ---- 日志 ----
        var logOuter = new Panel { Dock = DockStyle.Fill, BackColor = BgPage, Padding = new Padding(16, 4, 16, 6) };
        var logInner = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(15, 23, 42), Padding = new Padding(8, 6, 8, 6) };
        var logCap = new Label { Text = "运行日志", Dock = DockStyle.Top, Height = 20, ForeColor = Color.FromArgb(148, 163, 184), Font = new Font("Microsoft YaHei UI", 8.5F) };
        logInner.Controls.Add(_txtLog);
        logInner.Controls.Add(logCap);
        logOuter.Controls.Add(logInner);

        // ---- 底部导航 ----
        var nav = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        _btnBack.SetBounds(18, 8, 110, 34);
        StyleSecondary(_btnBack);
        _btnNext.SetBounds(890, 8, 132, 34);
        StylePrimary(_btnNext, Blue, BlueHover, new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold));
        _btnNext.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnNext.Location = new Point(nav.Width - _btnNext.Width - 18, 8);
        _stepCaption.Location = new Point(142, 16);
        nav.Resize += (s, e) => _btnNext.Location = new Point(nav.Width - _btnNext.Width - 18, 8);
        _btnBack.Click += (s, e) => ShowStep(_step - 1);
        _btnNext.Click += (s, e) => OnNext();
        nav.Controls.Add(_btnBack); nav.Controls.Add(_btnNext); nav.Controls.Add(_stepCaption); nav.Controls.Add(_progress);
        nav.Paint += (s, e) => { using var p = new Pen(BorderGray); e.Graphics.DrawLine(p, 0, 0, nav.Width, 0); };

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(_stepBar, 0, 1);
        root.Controls.Add(_host, 0, 2);
        root.Controls.Add(logOuter, 0, 3);
        root.Controls.Add(nav, 0, 4);
        Controls.Add(root);

        Load += (s, e) => { ShowStep(1); RefreshHardware(); };
    }

    // ---------------- 样式小部件 ----------------

    private static void StylePrimary(Button b, Color bg, Color hover, Font? font = null)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = bg; b.ForeColor = Color.White; b.Cursor = Cursors.Hand;
        b.Font = font ?? new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        b.FlatAppearance.MouseOverBackColor = hover;
        b.FlatAppearance.MouseDownBackColor = hover;
    }

    private static void StyleSecondary(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.BorderColor = BorderGray;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 245, 249);
        b.BackColor = Color.White; b.ForeColor = TextMain; b.Cursor = Cursors.Hand;
        b.Font = new Font("Microsoft YaHei UI", 9F);
    }

    private static Label Cap(string text, int x, int y, int w = 300)
        => new() { Text = text, Location = new Point(x, y), Size = new Size(w, 22), Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), ForeColor = TextMain };

    private static Label Hint(string text, int x, int y, int w, int h)
        => new() { Text = text, Location = new Point(x, y), Size = new Size(w, h), Font = new Font("Microsoft YaHei UI", 9F), ForeColor = TextMuted };

    private static Panel AccentCard(Color bg, Color accent, out Panel bar)
    {
        var p = new Panel { BackColor = bg, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        bar = new Panel { BackColor = accent, Dock = DockStyle.Left, Width = 5 };
        p.Controls.Add(bar);
        return p;
    }

    private void DrawStepBar(object? sender, PaintEventArgs e)
    {
        int W = _stepBar.ClientSize.Width, H = _stepBar.ClientSize.Height;
        if (W < 200 || H < 50) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(BorderGray)) g.DrawLine(pen, 0, H - 1, W, H - 1);

        string[] names = { "硬件校验", "下载校验", "版本号选择", "写入与检测", "完成" };
        int n = names.Length;
        float seg = W / (float)n;
        using var fCircle = new Font("Segoe UI", 10F, FontStyle.Bold);
        using var fCur = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        using var fNorm = new Font("Microsoft YaHei UI", 9F);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int i = 0; i < n; i++)
        {
            int stepNum = i + 1;
            float cx = seg * (i + 0.5f);
            if (i > 0)
            {
                using var lp = new Pen(stepNum <= _step ? Blue : BorderGray, 2);
                g.DrawLine(lp, cx - seg + 22, 24, cx - 22, 24);
            }
            Color fill = stepNum < _step ? Green : (stepNum == _step ? Blue : Color.FromArgb(226, 232, 240));
            using var brush = new SolidBrush(fill);
            g.FillEllipse(brush, cx - 14, 10, 28, 28);
            Color fg = stepNum <= _step ? Color.White : TextMuted;
            using var tb = new SolidBrush(fg);
            string txt = stepNum < _step ? "✓" : stepNum.ToString();
            g.DrawString(txt, fCircle, tb, cx, 24, sf);

            using var lf = stepNum == _step ? fCur : fNorm;
            using var lb = new SolidBrush(stepNum == _step ? Blue : (stepNum < _step ? TextMain : TextMuted));
            g.DrawString(names[i], lf, lb, new RectangleF(cx - seg / 2, 40, seg, 24), sf);
        }
    }

    // ---------------- 五个页面 ----------------

    private void BuildPage1()
    {
        var p = _page[1];
        _p1Banner.SetBounds(0, 0, 960, 52);
        _p1Banner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        var bar = new Panel { BackColor = Green, Dock = DockStyle.Left, Width = 5 };
        _p1Banner.Controls.Add(bar);
        _p1Banner.Controls.Add(_lblGate);
        _lblGate.SetBounds(20, 8, 920, 36);
        _lblGate.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
        _lblGate.TextAlign = ContentAlignment.MiddleLeft;
        _lblGate.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _p1Banner.Resize += (s, e) => _lblGate.Width = Math.Max(100, _p1Banner.Width - 32);

        var info = new Panel { BackColor = SoftBg, Location = new Point(0, 62), Size = new Size(960, 138), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        void AddRow(int y, string key, Label val, string? key2, Label? val2, bool wide)
        {
            val.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold); val.ForeColor = TextMain;
            var l1 = new Label { Text = key, Location = new Point(16, y), Size = new Size(108, 22), ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 9F), AutoSize = false };
            val.Location = new Point(130, y); val.Size = new Size(wide ? 780 : 316, 22); val.AutoEllipsis = true;
            info.Controls.Add(l1); info.Controls.Add(val);
            if (!wide && key2 != null && val2 != null)
            {
                var l2 = new Label { Text = key2, Location = new Point(470, y), Size = new Size(84, 22), ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 9F) };
                val2.Location = new Point(558, y); val2.Size = new Size(380, 22); val2.Font = new Font("Microsoft YaHei UI", 9F); val2.ForeColor = TextMain; val2.AutoEllipsis = true;
                val2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                info.Controls.Add(l2); info.Controls.Add(val2);
            }
        }
        AddRow(10, "制造商", _vMaker, "机型代号", _vModel, false);
        AddRow(38, "主板料号", _vBoard, "CPU 型号", _vCpu, false);
        AddRow(66, "核显 PCI ID", _vGpu, null, null, true);
        var lfp = new Label { Text = "锁定指纹", Location = new Point(16, 96), Size = new Size(108, 22), ForeColor = TextMuted, Font = new Font("Microsoft YaHei UI", 9F) };
        var vfp = new Label { Text = "LENOVO + 83BF + LNVNB161216 + i5-12450H + 8086:46A3", Location = new Point(130, 96), Size = new Size(780, 22), Font = new Font("Consolas", 9.5F), ForeColor = TextMain };
        var lnote = new Label { Text = "锁主板型号指纹，不锁唯一出厂序列号（换主板后自己依然可用）", Location = new Point(130, 114), Size = new Size(780, 20), Font = new Font("Microsoft YaHei UI", 8F), ForeColor = TextMuted };
        info.Controls.Add(lfp); info.Controls.Add(vfp); info.Controls.Add(lnote);
        info.Resize += (s, e) => { _vGpu.Width = Math.Max(100, info.Width - 146); };

        _btnRefresh.SetBounds(0, 210, 140, 30);
        StyleSecondary(_btnRefresh);
        _btnRefresh.Click += (s, e) => RefreshHardware();
        var btnNote = Hint("校验结果如下（非本机直接拒绝后续操作）：", 152, 214, 600, 22);

        _txtHw.SetBounds(0, 248, 960, 96);
        _txtHw.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        p.Controls.Add(info); p.Controls.Add(_btnRefresh); p.Controls.Add(btnNote); p.Controls.Add(_txtHw); p.Controls.Add(_p1Banner);
        p.Resize += (s, e) => { _txtHw.Height = Math.Max(56, p.ClientSize.Height - _txtHw.Top - 14); };
    }

    private void BuildPage2()
    {
        var p = _page[2];
        p.Controls.Add(Cap("GitHub 仓库 Release 地址", 0, 4, 400));
        p.Controls.Add(Hint("支持粘贴 Release 页面（…/releases/tag/v1.0.0）、download 目录或 zip 直链。只下载到本机缓存并核对 SHA256，绝不自动写盘。", 0, 28, 960, 24));

        var urlHost = new Panel { Location = new Point(0, 58), Size = new Size(960, 40), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        _txtUrl.Location = new Point(12, 8);
        _txtUrl.Width = urlHost.Width - 28;
        _txtUrl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        urlHost.Controls.Add(_txtUrl);
        p.Controls.Add(urlHost);

        _btnDownload.SetBounds(0, 110, 276, 40);
        StylePrimary(_btnDownload, Blue, BlueHover);
        _btnPickLocal.SetBounds(290, 110, 190, 40);
        StyleSecondary(_btnPickLocal);
        var offlineHint = Hint("没有 GitHub 地址或网络差时，可离线选已下载的 zip", 496, 120, 460, 24);
        _btnDownload.Click += BtnDownload_Click;
        _btnPickLocal.Click += BtnPickLocal_Click;

        Panel bar;
        p.Controls.Add(_p2Card);
        _p2Card.SetBounds(0, 164, 960, 186);
        _p2Card.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _p2Card.BackColor = SoftBg;
        _p2Card.Controls.Add(bar = new Panel { Dock = DockStyle.Left, Width = 5, BackColor = Blue });
        _p2Card.Controls.Add(_lblDl);
        _lblDl.SetBounds(22, 14, 900, 156);
        _lblDl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _lblDl.Font = new Font("Microsoft YaHei UI", 9.5F);
        _lblDl.ForeColor = TextMain;
        _p2Card.Resize += (s, e) => _lblDl.Size = new Size(_p2Card.Width - 36, _p2Card.Height - 24);

        p.Controls.Add(_btnDownload); p.Controls.Add(_btnPickLocal); p.Controls.Add(offlineHint);
        p.Resize += (s, e) => { urlHost.Width = Math.Max(300, p.ClientSize.Width - 44); _p2Card.Width = urlHost.Width; };

        try { if (File.Exists(SavedUrlFile)) _txtUrl.Text = File.ReadAllText(SavedUrlFile).Trim(); } catch { }
    }

    private void BuildPage3()
    {
        var p = _page[3];
        p.Controls.Add(Hint("第 3 步：要不要去掉启动菜单底部的 OpenCore 版本号？\n控制键是 Misc/Security/ExposeSensitiveData 的第 0x04 位。这里只做选择，还没写入任何分区。", 0, 4, 960, 44));

        void BuildOpt(Panel card, Label mark, string title, string desc, string tag, bool selected)
        {
            card.SetBounds(0, 0, 960, 100);
            var t = new Label { Text = title, Location = new Point(72, 16), Size = new Size(600, 26), Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold), ForeColor = TextMain, BackColor = Color.Transparent };
            var d = new Label { Text = desc, Location = new Point(72, 46), Size = new Size(760, 44), Font = new Font("Microsoft YaHei UI", 9F), ForeColor = TextMuted, BackColor = Color.Transparent };
            var tg = new Label { Text = tag, TextAlign = ContentAlignment.MiddleCenter, BackColor = selected ? Blue : Color.FromArgb(226, 232, 240), ForeColor = selected ? Color.White : TextMuted, Size = new Size(84, 24), Location = new Point(850, 16), Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold) };
            mark.Location = new Point(22, 32); mark.Size = new Size(34, 34);
            mark.ForeColor = selected ? Blue : BorderGray;
            card.Controls.Add(mark); card.Controls.Add(t); card.Controls.Add(d); card.Controls.Add(tg);
            tg.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            d.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            void Click(object? s, EventArgs e) { _hideVersion = ReferenceEquals(card, _optStrip); UpdateOptVisual(); }
            card.Click += Click; t.Click += Click; d.Click += Click; mark.Click += Click; tg.Click += Click;
            card.Tag = tg;
        }
        BuildOpt(_optKeep, _optKeepMark, "保留版本号", "不改 Misc/Security/ExposeSensitiveData，启动菜单底部照旧显示 OpenCore 版本号。", "默认推荐", true);
        BuildOpt(_optStrip, _optStripMark, "去掉版本号", "把 ExposeSensitiveData 的 0x04 位清掉（例如 6 → 2），其它位保持原样，菜单底部不再显示版本号。", "不显示版本", false);

        _optKeep.Location = new Point(0, 58); _optKeep.Size = new Size(960, 104); _optKeep.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _optStrip.Location = new Point(0, 176); _optStrip.Size = new Size(960, 104); _optStrip.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        p.Controls.Add(_optKeep); p.Controls.Add(_optStrip);
        UpdateOptVisual();
    }

    private void UpdateOptVisual()
    {
        foreach (var (card, mark, sel) in new[] { (_optKeep, _optKeepMark, !_hideVersion), (_optStrip, _optStripMark, _hideVersion) })
        {
            card.BackColor = sel ? Color.FromArgb(239, 246, 255) : Color.White;
            mark.Text = sel ? "●" : "○";
            mark.ForeColor = sel ? Blue : Color.FromArgb(203, 213, 225);
            card.Paint -= OptBorderPaint!;
            card.Tag = sel;
            card.Paint += OptBorderPaint!;
        }
        _optKeep.Invalidate(); _optStrip.Invalidate();
    }

    private void OptBorderPaint(object? s, PaintEventArgs e)
    {
        if (s is not Panel card || card.Width < 6 || card.Height < 6) return;
        bool sel = card.Tag is bool b && b;
        using var pen = new Pen(sel ? Blue : BorderGray, sel ? 2 : 1);
        e.Graphics.DrawRectangle(pen, 1, 1, card.Width - 3, card.Height - 3);
        if (card.Tag is bool _) { }
    }

    private void BuildPage4()
    {
        var p = _page[4];

        // 左列：分区选择与写入
        var left = new Panel { Location = new Point(0, 0), Size = new Size(470, 356), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom };
        left.Controls.Add(Cap("① 选择要写入的 EFI 分区", 0, 4, 290));
        _btnScan.SetBounds(340, 0, 124, 30);
        StyleSecondary(_btnScan);
        _btnScan.Click += (s, e) => ScanParts();
        left.Controls.Add(_btnScan);

        _lstParts.SetBounds(0, 36, 464, 128);
        _lstParts.Columns.Clear();
        _lstParts.Columns.Add("磁盘", 56);
        _lstParts.Columns.Add("分区", 56);
        _lstParts.Columns.Add("大小", 86);
        _lstParts.Columns.Add("类型", 230);
        left.Controls.Add(_lstParts);

        _lblPart.SetBounds(0, 170, 464, 40);
        _lblPart.Font = new Font("Microsoft YaHei UI", 8.5F);
        left.Controls.Add(_lblPart);

        _btnInstall.SetBounds(0, 214, 464, 40);
        StylePrimary(_btnInstall, Red, Color.FromArgb(185, 28, 28));
        _btnInstall.Click += BtnInstall_Click;
        left.Controls.Add(_btnInstall);

        left.Controls.Add(Hint("写入前必弹确认 · 自动整包备份 · 默认只写 EFI/OC，不改 BOOTx64.efi 固件引导", 0, 260, 464, 40));

        _btnForceAux.SetBounds(0, 304, 300, 30);
        StyleSecondary(_btnForceAux);
        _btnForceAux.Font = new Font("Microsoft YaHei UI", 8.5F);
        _btnForceAux.Click += BtnForceAux_Click;
        left.Controls.Add(_btnForceAux);

        // 右列：校验与结果
        var right = new Panel { Location = new Point(486, 0), Size = new Size(474, 356), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
        right.Controls.Add(Cap("② 写入校验与黑苹果装好检测", 0, 4, 300));
        _chkUnmount.AutoSize = false;
        _chkUnmount.SetBounds(right.Width - 160, 4, 160, 22);
        _chkUnmount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        right.Controls.Add(_chkUnmount);

        _txtVerify.SetBounds(0, 36, 474, 314);
        _txtVerify.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        right.Controls.Add(_txtVerify);

        p.Controls.Add(left); p.Controls.Add(right);
        // 布局自适应宽度
        void LayoutP4()
        {
            int w = p.ClientSize.Width - 48;
            int lw = (int)(w * 0.48);
            int rw = w - lw - 16;
            if (lw < 360 || rw < 300) return;
            left.Width = lw;
            _lstParts.Width = lw - 6; _lblPart.Width = lw - 6; _btnInstall.Width = lw - 6;
            _btnScan.Left = lw - 6 - _btnScan.Width - 2;
            _lblPart.Width = lw - 6;
            foreach (Control c in left.Controls) if (c is Label lbl && lbl != _lblPart && lbl.Top == 260) lbl.Width = lw - 6;
            right.Left = lw + 16; right.Width = rw; right.Height = p.ClientSize.Height - 28;
            _txtVerify.Width = rw; _txtVerify.Height = Math.Max(120, right.Height - 44);
            _chkUnmount.Left = rw - _chkUnmount.Width - 2;
        }
        p.Resize += (s, e) => LayoutP4();
        p.VisibleChanged += (s, e) => { if (p.Visible) LayoutP4(); };
        left.Resize += (s, e) => { _lstParts.Width = left.Width - 6; _lblPart.Width = left.Width - 6; _btnInstall.Width = left.Width - 6; _btnScan.Left = left.Width - 6 - _btnScan.Width; };

        _lstParts.SelectedIndexChanged += (s, e) => _btnInstall.Enabled = !_busy && _verifiedZip != null && _lstParts.SelectedItems.Count > 0;
    }

    private void BuildPage5()
    {
        var p = _page[5];
        Panel bar;
        var banner = AccentCard(Color.FromArgb(236, 253, 245), Green, out bar);
        banner.Location = new Point(0, 2); banner.Size = new Size(960, 44);
        var ok = new Label { Text = "✔  流程完成 — 下面是本次实际做了什么（未勾选的项目一律保持原样）", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(14, 0, 0, 0), Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold), ForeColor = Color.FromArgb(21, 128, 61), BackColor = Color.Transparent };
        banner.Controls.Add(ok);
        p.Controls.Add(banner);

        _txtSummary.SetBounds(0, 56, 960, 256);
        _txtSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        p.Controls.Add(_txtSummary);

        _btnOpenBk.SetBounds(0, 322, 150, 32);
        StyleSecondary(_btnOpenBk);
        _btnOpenCache.SetBounds(164, 322, 170, 32);
        StyleSecondary(_btnOpenCache);
        _btnOpenBk.Click += (s, e) => OpenFolder(_backupDir);
        _btnOpenCache.Click += (s, e) => OpenFolder(_cacheRoot);
        p.Controls.Add(_btnOpenBk); p.Controls.Add(_btnOpenCache);
    }

    // ---------------- 步骤控制 ----------------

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
        _stepBar.Invalidate();
        _btnBack.Enabled = !_busy && s > 1;
        _btnNext.Text = s == TotalSteps ? "完成 ✓" : "下一步 →";
        _btnNext.Enabled = !_busy && CanProceed(s);
        _btnInstall.Enabled = !_busy && _verifiedZip != null && _lstParts.SelectedItems.Count > 0;
        _stepCaption.Text = s switch
        {
            1 => "通过硬件校验后才能继续",
            2 => "这一步只把文件下载到电脑里，不写硬盘",
            3 => "不选“去掉”就保持原样",
            4 => _installed ? "已完成写入，可进入下一步" : "先扫描分区，选定后确认写入",
            _ => "可以安全关闭窗口"
        };
        if (s == 5) BuildSummary();
    }

    private void OnNext()
    {
        if (_busy) return;
        if (!CanProceed(_step))
        {
            string why = _step switch
            {
                1 => "硬件强校验没通过，不能继续（这不是本程序支持的那台机器）。",
                2 => "还没有校验通过的 EFI 包。先在第 2 步下载并校验，或选本地 zip。",
                4 => "还没完成写入。先在第 4 步扫描、选中分区并确认写入。",
                _ => "当前步骤条件还没满足。"
            };
            MessageBox.Show(this, why, "还不能进入下一步", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_step == 3)
        {
            _hideVersion = _optStrip.Tag is bool b && b;
            Log(_hideVersion ? "第 3 步选择：去掉菜单版本号（ExposeSensitiveData 清 0x04 位）。" : "第 3 步选择：保留版本号，不做改动。");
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
        _btnInstall.Enabled = !busy && _verifiedZip != null && _lstParts.SelectedItems.Count > 0;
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

    // ---------------- 第1步逻辑 ----------------

    private void RefreshHardware()
    {
        try
        {
            _profile = WindowsHardwareProbe.Read();
            _gate = HardwareGate.EvaluateWindows(_profile);
            _lblGate.Text = _gate.Allowed
                ? "✔  硬件强校验通过：这就是本程序支持的那台机器"
                : "✘  硬件强校验未通过，拒绝为这台机器下载或部署";
            _lblGate.ForeColor = _gate.Allowed ? Color.FromArgb(21, 128, 61) : Color.FromArgb(185, 28, 28);
            _p1Banner.BackColor = _gate.Allowed ? Color.FromArgb(236, 253, 245) : Color.FromArgb(254, 242, 242);
            foreach (Control c in _p1Banner.Controls) if (c is Panel bar) bar.BackColor = _gate.Allowed ? Green : Red;

            _vMaker.Text = _profile.Manufacturer;
            _vModel.Text = _profile.Model + "（SystemProductName: " + _profile.SystemProductName + "）";
            _vBoard.Text = _profile.BoardProduct;
            _vCpu.Text = _profile.CpuName;
            var gpuList = _profile.GpuPciIds ?? new List<string>();
            var matchGpu = gpuList.FirstOrDefault(g => g.Replace(" ", "").ToUpperInvariant().Contains("DEV_46A3")) ?? gpuList.FirstOrDefault() ?? "";
            _vGpu.Text = matchGpu.Length > 0 ? "Intel UHD Graphics  8086:46A3" : "未识别";

            var sb = new System.Text.StringBuilder();
            foreach (var x in _gate.Passed) sb.AppendLine("  [通过]   " + x);
            foreach (var x in _gate.Failures) sb.AppendLine("  [未通过] " + x);
            _txtHw.Text = sb.ToString();
            Log(_gate.Allowed ? "硬件校验通过。" : "硬件校验未通过：" + string.Join("；", _gate.Failures));
            ShowStep(_step);
        }
        catch (Exception ex)
        {
            _lblGate.Text = "读取硬件信息失败：" + ex.Message;
            _btnNext.Enabled = false;
        }
    }

    // ---------------- 第2步逻辑 ----------------

    private void BtnPickLocal_Click(object? s, EventArgs e)
    {
        using var ofd = new OpenFileDialog { Filter = "EFI 压缩包 (*.zip)|*.zip", Title = "选择已经下好的 EFI zip" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        _verifiedZip = ofd.FileName;
        _verifiedSha = "";
        _verifiedSize = new FileInfo(ofd.FileName).Length;
        _srcDesc = "本地 zip（未比对官方哈希）";
        _lblDl.ForeColor = Color.FromArgb(161, 98, 7);
        _lblDl.Text = "已选本地包（尚未安装）：\n" + ofd.FileName + "\n\n大小：" + (_verifiedSize / 1024.0 / 1024.0).ToString("F1") + " MB\n\n" +
                      "提示：本地包无法与官方 SHA256SUMS 比对，写入时仍会检查 OpenCore.efi、驱动合规与文件清单。";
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
            _lblDl.ForeColor = Color.FromArgb(21, 128, 61);
            _lblDl.Text = "✔  下载并校验通过 —— 还没有安装，点“下一步”继续\n\n" +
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
            _lblDl.ForeColor = Color.FromArgb(185, 28, 28);
            _lblDl.Text = "✘  下载或校验失败（没有写入任何分区）：\n\n" + ex.Message;
            Log("下载失败: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
            ShowStep(_step);
        }
    }

    // ---------------- 第4步逻辑 ----------------

    private void ScanParts()
    {
        _parts = EspHelper.ListEspPartitions();
        _lstParts.Items.Clear();
        foreach (var x in _parts)
        {
            var item = new ListViewItem(x.DiskNumber.ToString());
            item.SubItems.Add(x.PartitionNumber.ToString());
            item.SubItems.Add(x.SizeText);
            item.SubItems.Add(x.TypeText);
            _lstParts.Items.Add(item);
        }
        _lblPart.Text = _parts.Count == 0
            ? "没扫到 EFI 系统分区，可在“磁盘管理”里确认后再试。"
            : "共 " + _parts.Count + " 个 EFI 分区。请你自己选一个，程序不会替你挑。";
        Log("扫描 EFI 分区：找到 " + _parts.Count + " 个。");
        _btnInstall.Enabled = !_busy && _verifiedZip != null && _lstParts.SelectedItems.Count > 0;
    }

    private async void BtnInstall_Click(object? s, EventArgs e)
    {
        if (_busy) return;
        if (_verifiedZip == null) { MessageBox.Show(this, "还没有校验通过的 EFI 包。", "缺少安装包"); return; }
        if (_lstParts.SelectedItems.Count == 0) { MessageBox.Show(this, "先在列表里选一个 EFI 分区。", "还没选分区"); return; }

        var info = _parts[_lstParts.SelectedItems[0].Index];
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
            _txtVerify.AppendText("影响文件：" + outcome.AffectedFiles + " 个" + Environment.NewLine + Environment.NewLine);
            _txtVerify.AppendText("—— 黑苹果到底装好没有（只读检测） ——" + Environment.NewLine);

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
                    "要不要收起那几项？", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (ask == DialogResult.Yes) await ApplyAuxAsync();
                else Log("你选择了不收起辅助项，config.plist 保持原样。");
            }
            else
            {
                _txtVerify.AppendText(Environment.NewLine + "→ 还没通过“黑苹果已装好”校验，所以没有问你要不要收起辅助项。" + Environment.NewLine);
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
            _txtVerify.AppendText("菜单: " + c + Environment.NewLine);
        }
    }

    // ---------------- 第5步逻辑 ----------------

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
        _txtSummary.Text = sb.ToString();
    }
}
