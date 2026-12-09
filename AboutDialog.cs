namespace DashboardKiosk;

/// <summary>
/// “关于本程序”弹窗：程序名 / 版本 / 功能说明 / 快捷操作 / 完整说明入口。
/// </summary>
public class AboutDialog : Form
{
    public const string AppName = "贵渝意尔康体育数据大屏";
    /// <summary>联系邮箱不入库，构建发布时在本地填写；为空时"关于"页隐藏联系作者行。</summary>
    public const string ContactEmail = "";

    // 版本检查更新（手动点击触发）：读仓库里的 update.json 版本清单（发版时同步更新）。
    // 多通道回退：GitHub raw 直连 → 公共加速镜像（国内客户机访问不了 GitHub 也能检查/下载更新）
    public const string RepoOwner = "RunWang925";
    public const string RepoName = "gyyearconsports-dashboard";
    public static string UpdateListUrl => $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/main/update.json";

    /// <summary>检查更新通道（按顺序尝试，镜像只代理 raw 与 release 下载，前缀拼接即可）。
    /// 注意：镜像服务时常失效，上线前用 curl 实测可用性后再增删。</summary>
    public static readonly string[] UpdateSourcePrefixes =
    {
        "",                          // GitHub 直连
        "https://gh-proxy.com/",     // 加速镜像 1（2026-12 实测可用）
        "https://ghfast.top/"        // 加速镜像 2（2026-12 实测可用）
    };

    /// <summary>安装包下载专用通道顺序：实测完整文件直连约 156KB/s、gh-fast 约 1.7MB/s，
    /// 因此下载优先 ghfast.top，直连次之，gh-proxy 兜底；与版本清单探测通道相互独立。</summary>
    public static readonly string[] DownloadSourcePrefixes =
    {
        "https://ghfast.top/",
        "",
        "https://gh-proxy.com/"
    };

    public AboutDialog()
    {
        Text = "关于本程序";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(540, 456);
        // 高 DPI：布局按 96 DPI 设计，构造末尾用 Dpi.ScaleForm 等比放大（字体不重复缩放，防重叠）
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(237, 241, 247);
        ShowInTaskbar = false;

        var version = "v" + (System.Reflection.Assembly.GetEntryAssembly()?
            .GetName().Version?.ToString(3) ?? "2.0.0");

        // 头部：图标 + 名称/版本
        var iconPanel = new Panel { Location = new Point(24, 20), Size = new Size(56, 56), BackColor = Color.Transparent };
        iconPanel.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int S(int v) => Dpi.S(iconPanel, v);
            using (var b = new SolidBrush(Color.FromArgb(238, 247, 253)))
                g.FillRectangle(b, 0, 0, S(55), S(55));
            using (var p = new Pen(Color.FromArgb(214, 222, 232), Dpi.SF(iconPanel, 1f)))
                g.DrawRectangle(p, 0, 0, S(55), S(55));
            using (var b1 = new SolidBrush(Color.FromArgb(58, 120, 210))) g.FillRectangle(b1, S(12), S(36), S(8), S(12));
            using (var b2 = new SolidBrush(Color.FromArgb(91, 147, 224))) g.FillRectangle(b2, S(23), S(30), S(8), S(18));
            using (var b3 = new SolidBrush(Color.FromArgb(127, 177, 236))) g.FillRectangle(b3, S(34), S(24), S(8), S(24));
        };

        var lblName = new Label
        {
            Text = AppName,
            ForeColor = Color.FromArgb(51, 63, 82),
            Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
            Location = new Point(94, 24),
            AutoSize = true
        };
        var lblVersion = new Label
        {
            Text = "版本 " + version,
            ForeColor = Color.FromArgb(106, 120, 142),
            Font = new Font("Microsoft YaHei UI", 9f),
            Location = new Point(94, 52),
            AutoSize = true
        };

        // GitHub 仓库入口：Octocat 图标（GitHub 官方 mark），点击浏览器打开项目主页
        var btnRepo = new Panel
        {
            Size = new Size(34, 34),
            Location = new Point(ClientSize.Width - 58, 26),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand
        };
        bool repoHover = false;
        btnRepo.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int S(int v) => Dpi.S(btnRepo, v);
            // 底色圆角方块（悬停高亮）
            var back = repoHover ? Color.FromArgb(232, 240, 250) : Color.FromArgb(240, 243, 248);
            using (var b = new SolidBrush(back))
                g.FillPath(b, RoundedRect(new Rectangle(0, 0, S(34), S(34)), S(8)));
            // Octocat（GitHub mark，16x16 viewBox 官方 path，贝塞尔逐段映射）
            var catPath = new System.Drawing.Drawing2D.GraphicsPath();
            float k = S(34) / 16f * 0.625f; // 图标占 62.5%
            float ox = (S(34) - 16 * k) / 2f, oy = ox;
            float px = ox + 8 * k, py = oy + 0 * k; // path 起点 M8 0
            catPath.StartFigure();
            for (int i = 0; i < GithubMarkBeziers.Length; i += 6)
                catPath.AddBezier(
                    px, py,
                    ox + GithubMarkBeziers[i] * k, oy + GithubMarkBeziers[i + 1] * k,
                    ox + GithubMarkBeziers[i + 2] * k, oy + GithubMarkBeziers[i + 3] * k,
                    px = ox + GithubMarkBeziers[i + 4] * k, py = oy + GithubMarkBeziers[i + 5] * k);
            catPath.CloseFigure();
            using (var b = new SolidBrush(repoHover ? Color.FromArgb(28, 32, 40) : Color.FromArgb(88, 96, 110)))
                g.FillPath(b, catPath);
        };
        btnRepo.MouseEnter += (_, _) => { repoHover = true; btnRepo.Invalidate(); };
        btnRepo.MouseLeave += (_, _) => { repoHover = false; btnRepo.Invalidate(); };
        btnRepo.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = $"https://github.com/{RepoOwner}/{RepoName}",
                    UseShellExecute = true
                });
            }
            catch { }
        };

        // 联系作者（ContactEmail 为空时隐藏该行）
        var lblContact = new Label
        {
            Text = "联系作者：",
            ForeColor = Color.FromArgb(106, 120, 142),
            Font = new Font("Microsoft YaHei UI", 9f),
            Location = new Point(94, 74),
            AutoSize = true,
            Visible = !string.IsNullOrWhiteSpace(ContactEmail)
        };
        var linkMail = new LinkLabel
        {
            Text = ContactEmail,
            LinkColor = Color.FromArgb(43, 163, 232),
            ActiveLinkColor = Color.FromArgb(23, 130, 195),
            Font = new Font("Microsoft YaHei UI", 9f),
            Location = new Point(170, 74),
            AutoSize = true,
            Visible = !string.IsNullOrWhiteSpace(ContactEmail)
        };
        linkMail.LinkBehavior = LinkBehavior.HoverUnderline;
        linkMail.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "mailto:" + ContactEmail,
                UseShellExecute = true
            }); }
            catch { }
        };

        // 功能说明（文字放进区块面板内部，避免被面板遮挡）
        var box1 = MakeSection("功能说明", new Rectangle(24, 100, 492, 146));
        var lblFeature = new Label
        {
            Text = "一个程序同时支持驾驶舱大屏和天气大屏：安装后在设置里选择本机显示哪一个，" +
                   "两个大屏地址均可随时修改。\n\n" +
                   "打开程序 → 登录帆软账号（勾选“记住账号密码”）→ 自动全屏显示大屏。" +
                   "断网自动重连，程序异常自动重启；关于弹窗可检查更新并在程序内自动下载安装。" +
                   "账号无权限时程序停留在窗口显示错误信息，" +
                   "可在设置中切换大屏或切换账号。",
            ForeColor = Color.FromArgb(90, 104, 128),
            Font = new Font("Microsoft YaHei UI", 9f),
            Location = new Point(16, 26),
            Size = new Size(460, 112),
            BackColor = Color.Transparent
        };
        box1.Controls.Add(lblFeature);

        // 快捷操作
        var box2 = MakeSection("快捷操作", new Rectangle(24, 254, 492, 118));
        var lblKeys = new Label
        {
            Text = "Esc 键　　　　　　　退出全屏\n" +
                   "双击屏幕　　　　　　退出全屏 / 恢复全屏\n" +
                   "鼠标移到屏幕顶部停 3 秒　弹出控制条\n" +
                   "登录页左上角　　　　「大屏设置」入口",
            ForeColor = Color.FromArgb(90, 104, 128),
            Font = new Font("Microsoft YaHei UI", 9f),
            Location = new Point(16, 26),
            Size = new Size(460, 86),
            BackColor = Color.Transparent
        };
        box2.Controls.Add(lblKeys);

        // 按钮
        var btnHelp = new KioskButton("查看完整说明") { Location = new Point(24, 400), Size = new Size(130, 34) };
        btnHelp.Click += (_, _) => { using var f = new HelpForm(); f.ShowDialog(this); };

        // 检查更新：手动点击才发起网络请求
        var btnUpdate = new KioskButton("检查更新") { Location = new Point(170, 400), Size = new Size(110, 34) };
        var lblUpdate = new Label
        {
            Text = "",
            ForeColor = Color.FromArgb(106, 120, 142),
            Font = new Font("Microsoft YaHei UI", 8.5f),
            Location = new Point(296, 408),
            AutoSize = true
        };
        btnUpdate.Click += (_, _) => _ = CheckForUpdateAsync(btnUpdate, lblUpdate);

        var btnClose = new KioskButton("关闭", accent: true) { Size = new Size(96, 34), Location = new Point(ClientSize.Width - 120, 400) };
        btnClose.Click += (_, _) => Close();

        Controls.AddRange(new Control[]
        {
            iconPanel, lblName, lblVersion, btnRepo, lblContact, linkMail,
            box1, box2,
            btnHelp, btnUpdate, lblUpdate, btnClose
        });

        Dpi.ScaleForm(this);
    }

    /// <summary>GitHub Octocat mark（官方 16x16 viewBox path，逐段三次贝塞尔绝对坐标：c1x,c1y,c2x,c2y,endx,endy）。</summary>
    private static readonly float[] GithubMarkBeziers =
    {
        3.58f,0f,      0f,3.58f,     0f,8f,
        0f,11.54f,     2.29f,14.53f, 5.47f,15.59f,
        5.87f,15.66f,  6.02f,15.42f, 6.02f,15.21f,
        6.02f,15.02f,  6.01f,14.39f, 6.01f,13.72f,
        4.00f,14.09f,  3.48f,13.23f, 3.32f,12.78f,
        3.23f,12.55f,  2.84f,11.84f, 2.50f,11.65f,
        2.22f,11.50f,  1.82f,11.13f, 2.49f,11.12f,
        3.12f,11.11f,  3.57f,11.70f, 3.72f,11.94f,
        4.44f,13.15f,  5.59f,12.81f, 6.05f,12.60f,
        6.12f,12.08f,  6.33f,11.73f, 6.56f,11.53f,
        4.78f,11.33f,  2.92f,10.64f, 2.92f,7.58f,
        2.92f,6.71f,   3.23f,5.99f,  3.74f,5.43f,
        3.66f,5.23f,   3.38f,4.41f,  3.82f,3.31f,
        3.82f,3.31f,   4.49f,3.10f,  6.02f,4.13f,
        6.66f,3.95f,   7.34f,3.86f,  8.02f,3.86f,
        8.70f,3.86f,   9.38f,3.95f,  10.02f,4.13f,
        11.55f,3.09f,  12.22f,3.31f, 12.22f,3.31f,
        12.66f,4.41f,  12.38f,5.23f, 12.30f,5.43f,
        12.81f,5.99f,  13.12f,6.71f, 13.12f,7.58f,
        13.12f,10.65f, 11.25f,11.33f, 9.47f,11.53f,
        9.76f,11.78f,  10.01f,12.26f, 10.01f,13.01f,
        10.01f,14.08f, 10.00f,14.94f, 10.00f,15.21f,
        10.00f,15.42f, 10.15f,15.67f, 10.55f,15.59f,
        13.81f,14.50f, 16.00f,11.44f, 16.00f,8f,
        16.00f,3.58f,  12.42f,0f,    8f,0f,
    };

    private static System.Drawing.Drawing2D.GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// 手动检查更新：按通道顺序读 update.json 版本清单（直连 → 镜像回退）→ 对比版本号。
    /// 发现新版本时：若本次检查走了镜像（说明直连 GitHub 不通），下载链接自动加同一镜像前缀，
    /// 客户机在国内网络也能直接下载安装包。任何异常都只提示，不影响其他功能。
    /// </summary>
    private async System.Threading.Tasks.Task CheckForUpdateAsync(KioskButton btn, Label lbl)
    {
        var current = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(2, 0, 0);
        btn.Enabled = false;
        btn.Text = "检查中…";
        lbl.Text = "正在检查最新版本…";
        lbl.ForeColor = Color.FromArgb(106, 120, 142);
        try
        {
            string? latestTag = null, downloadUrl = null, usedPrefix = null, error = "";

            // 并发查所有通道，取“版本号最高”的那份清单。
            // 不能像以前那样“第一个成功就用”：GitHub raw 有 CDN 缓存，发版后一段时间仍会返回旧清单，
            // 会把刚发布的新版盖掉（表现为“检查更新没反应”）。加速镜像多为实时回源，能带回最新版本。
            var hits = new System.Collections.Concurrent.ConcurrentBag<(string Prefix, string Tag, string Url)>();
            await System.Threading.Tasks.Task.Run(() =>
            {
                var tasks = new System.Collections.Generic.List<System.Threading.Tasks.Task>();
                foreach (var prefix in UpdateSourcePrefixes)
                {
                    tasks.Add(System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                            http.DefaultRequestHeaders.UserAgent.ParseAdd("DashboardKiosk-UpdateCheck");
                            http.DefaultRequestHeaders.CacheControl =
                                new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                            var sep = UpdateListUrl.Contains('?') ? '&' : '?';
                            var url = prefix + UpdateListUrl + sep + "t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                            var body = http.GetStringAsync(url).GetAwaiter().GetResult();
                            using var doc = System.Text.Json.JsonDocument.Parse(body);
                            var tag = doc.RootElement.GetProperty("latest").GetString();
                            var dl = doc.RootElement.GetProperty("downloadUrl").GetString();
                            if (!string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(dl))
                                hits.Add((prefix, tag, dl));
                        }
                        catch (Exception ex)
                        {
                            error = ex.Message; // 记录最后一个错误用于日志
                        }
                    }));
                }
                System.Threading.Tasks.Task.WaitAll(tasks.ToArray());
            });

            if (hits.Count > 0)
            {
                var best = hits
                    .Select(h => new
                    {
                        h.Prefix,
                        h.Tag,
                        h.Url,
                        Ver = TryParseVersion(h.Tag, out var v) ? v : new Version(0, 0, 0)
                    })
                    .OrderByDescending(h => h.Ver)
                    .First();
                latestTag = best.Tag;
                downloadUrl = best.Url;
                usedPrefix = best.Prefix;
                if (hits.Count > 1)
                    Logger.Log("检查更新：各通道返回版本 " +
                        string.Join(" / ", hits.Select(h => (string.IsNullOrEmpty(h.Prefix) ? "直连" : h.Prefix) + "=" + h.Tag)));
            }

            if (string.IsNullOrEmpty(latestTag))
            {
                lbl.Text = "检查失败：网络原因或暂无发布版本";
                lbl.ForeColor = Color.FromArgb(196, 108, 60);
                Logger.Log("检查更新失败（所有通道）: " + (error.Length > 200 ? error[..200] : error));
                return;
            }
            Logger.Log($"检查更新: 经{(string.IsNullOrEmpty(usedPrefix) ? "GitHub直连" : "镜像 " + usedPrefix)}获取到最新版本 {latestTag}");

            if (TryParseVersion(latestTag, out var latest) && latest > current)
            {
                lbl.Text = $"发现新版本 {latest}（当前 v{current.ToString(3)}）";
                lbl.ForeColor = Color.FromArgb(43, 163, 232);
                var viaText = string.IsNullOrEmpty(usedPrefix) ? "" : "\n（已自动选择加速通道，国内网络可直接下载）";
                var go = MessageBox.Show(
                    $"发现新版本 {latest}\n当前版本：v{current.ToString(3)}{viaText}\n\n是否在程序内下载并自动更新？\n（下载完成后程序会短暂关闭，安装完成后自动重启）",
                    "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (go != DialogResult.Yes || string.IsNullOrEmpty(downloadUrl)) return;

                // 程序内下载：探测清单成功的通道排第一，失败自动回退其他镜像；进度直接更新标签
                try
                {
                    var progress = new System.Progress<int>(pct => lbl.Text = $"正在下载更新包 {pct}%…");
                    var packagePath = await UpdateInstaller.DownloadAsync(
                        downloadUrl, DownloadSourcePrefixes, null, progress);
                    lbl.Text = "下载完成，准备安装…";
                    var install = MessageBox.Show(
                        $"新版本 {latest} 已下载完成。\n\n现在安装吗？程序会短暂关闭，安装完成后自动重启。",
                        "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (install == DialogResult.Yes)
                        UpdateInstaller.StartInstallAndExit(packagePath); // 关程序+看门狗 → 静默安装 → 重启
                    else
                        lbl.Text = $"安装包已保存：{packagePath}";
                }
                catch (Exception ex)
                {
                    Logger.Log("自动更新失败: " + ex.Message);
                    lbl.Text = "下载失败，可手动打开网页下载";
                    lbl.ForeColor = Color.FromArgb(196, 108, 60);
                    var open = MessageBox.Show(
                        "自动下载失败：" + ex.Message + "\n\n是否打开浏览器手动下载？",
                        "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (open == DialogResult.Yes)
                    {
                        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = downloadUrl, UseShellExecute = true
                        }); }
                        catch { }
                    }
                }
            }
            else
            {
                lbl.Text = "已是最新版本";
                lbl.ForeColor = Color.FromArgb(64, 152, 106);
            }
        }
        finally
        {
            btn.Enabled = true;
            btn.Text = "检查更新";
        }
    }

    /// <summary>解析 "v2.2.0" / "2.2.0" 形式版本号，失败返回 false。</summary>
    private static bool TryParseVersion(string text, out Version version)
    {
        version = new Version(0, 0, 0);
        var s = (text ?? "").Trim().TrimStart('v', 'V');
        return Version.TryParse(s, out version!);
    }

    private static Panel MakeSection(string title, Rectangle rect)
    {
        var panel = new Panel
        {
            Location = rect.Location,
            Size = rect.Size,
            BackColor = Color.White
        };
        var lbl = new Label
        {
            Text = title,
            ForeColor = Color.FromArgb(106, 120, 142),
            Font = new Font("Microsoft YaHei UI", 9f),
            Location = new Point(16, 10),
            AutoSize = true,
            BackColor = Color.Transparent
        };
        panel.Controls.Add(lbl);
        panel.Paint += (_, e) =>
        {
            using var p = new Pen(Color.FromArgb(214, 222, 232), 1f);
            e.Graphics.DrawRectangle(p, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }
}

/// <summary>完整使用说明（可滚动，分节彩色排版）。</summary>
public class HelpForm : Form
{
    public HelpForm()
    {
        Text = "使用说明 - " + AboutDialog.AppName;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 560);
        // 高 DPI：布局按 96 DPI 设计，末尾 Dpi.ScaleForm 等比放大（字体不重复缩放）
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.White;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var rtb = new RichTextBox
        {
            ReadOnly = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(51, 63, 82),
            BorderStyle = BorderStyle.None,
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };
        rtb.AppendText(AboutDialog.AppName + "　使用说明\n");
        AppendStyled(rtb, "版本 " + VersionText + "\n",
            Color.FromArgb(120, 140, 165), 9f, false);
        AppendStyled(rtb, "GitHub 仓库：github.com/" + AboutDialog.RepoOwner + "/" + AboutDialog.RepoName + "\n\n",
            Color.FromArgb(120, 140, 165), 9f, false);

        foreach (var (title, body) in Sections)
        {
            AppendStyled(rtb, "▎ " + title + "\n", Color.FromArgb(43, 163, 232), 10.5f, true);
            AppendStyled(rtb, body.Trim() + "\n\n", Color.FromArgb(70, 84, 106), 9.5f, false);
        }
        if (!string.IsNullOrWhiteSpace(AboutDialog.ContactEmail))
        {
            AppendStyled(rtb, "▎ 联系作者\n", Color.FromArgb(43, 163, 232), 10.5f, true);
            AppendStyled(rtb, AboutDialog.ContactEmail + "\n",
                Color.FromArgb(70, 84, 106), 9.5f, false);
        }

        rtb.Select(0, 0);
        Controls.Add(rtb);
        Dpi.ScaleForm(this);
    }

    public static string VersionText => "v" + (System.Reflection.Assembly.GetEntryAssembly()?
        .GetName().Version?.ToString(3) ?? "2.0.0");

    private static void AppendStyled(RichTextBox rtb, string text, Color color, float size, bool bold)
    {
        rtb.SelectionStart = rtb.TextLength;
        rtb.SelectionColor = color;
        rtb.SelectionFont = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
        rtb.AppendText(text);
    }

    private static readonly (string Title, string Body)[] Sections =
    {
        ("程序简介",
         "贵渝意尔康体育数据大屏外壳程序。一个程序同时支持驾驶舱大屏（BI 数据）和天气大屏，\n" +
         "安装后在设置里选择本机显示哪一个，两个大屏地址均可随时修改，无需重新安装。"),
        ("首次使用",
         "1. 双击程序，出现登录窗口（帆软 BI 系统登录页）\n" +
         "2. 输入账号密码，勾选“记住账号密码”和“自动登录（开机进大屏）”后登录\n" +
         "3. 登录成功后程序自动进入全屏，只显示大屏内容\n" +
         "4. 如果账号没有当前大屏的权限，程序会停留在窗口显示错误信息，\n" +
         "　　此时可在设置中切换到有权限的大屏，或用控制条的“切换账号”换号登录"),
        ("快捷操作",
         "- Esc 键：退出全屏 / 恢复全屏\n" +
         "- 双击屏幕任意位置：退出全屏 / 恢复全屏\n" +
         "- 鼠标移到屏幕最顶部停 3 秒：弹出控制条\n" +
         "　　控制条按钮：进入/退出全屏、刷新页面、切换账号（窗口模式且已登录时显示）、退出程序\n" +
         "- 登录页左上角：「大屏设置」入口（旁边会显示当前大屏模式）"),
        ("大屏设置",
         "- 本机显示：选择驾驶舱大屏或天气大屏，保存后立即生效\n" +
         "- 大屏地址：两个大屏的地址分别维护，后期数据接口变化时直接粘贴新地址\n" +
         "- 代理地址：留空 = 直连局域网地址；在外网时可填写公网代理地址（如内网穿透/服务器映射的网址），大屏走该地址\n" +
         "- 记住的账号：显示本机保存的账号，可一键删除\n" +
         "（「记住账号密码」「自动登录」两个开关在登录窗口上，设置里不再重复）"),
        ("其他说明",
         "- 断网时页面自动倒计时重试，恢复网络后自动重新加载\n" +
         "- 程序意外退出会被自动重新拉起（看门狗机制）\n" +
         "- 关于弹窗「检查更新」可程序内自动下载安装包；下载完成后程序短暂关闭并静默安装，完成后自动重启\n" +
         "- 页面的自动刷新、轮播翻页等行为由帆软页面自身控制，程序不影响\n" +
         "- 画面出现花屏/闪烁时，可在 config.json 中将 disableGpu 设为 true")
    };
}
