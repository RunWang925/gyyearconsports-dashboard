using System.Diagnostics;
using System.Management;
using System.Net.Http;
using System.Text;

namespace DashboardKiosk;

/// <summary>
/// 程序内自动更新：多通道下载安装包（带进度/校验）→ 退出程序与看门狗 → 静默安装 → 自动重启。
/// 设计要点：安装包落盘在 %LOCALAPPDATA%\YuErKangDashboard\Updates，不碰安装目录；
/// 安装前必须由独立 cmd 脚本等主进程真正退出（否则运行中的 exe 文件被占用，安装失败）。
/// </summary>
public static class UpdateInstaller
{
    public static string UpdatesDir => Path.Combine(AppPaths.DataDir, "Updates");

    /// <summary>
    /// 下载安装包：优先使用探测版本清单时成功的通道，失败则依次回退其他通道。
    /// 校验文件大小(>10MB)与 PE 头(MZ)，防止把错误页/HTML 当成安装包保存。
    /// </summary>
    public static async System.Threading.Tasks.Task<string> DownloadAsync(
        string downloadUrl, string[] prefixes, string? preferredPrefix, IProgress<int> progress)
    {
        Directory.CreateDirectory(UpdatesDir);
        var fileName = Path.GetFileName(new Uri(downloadUrl).AbsolutePath);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "DashboardKiosk-Setup.exe";
        var finalPath = Path.Combine(UpdatesDir, fileName);
        // 每个通道用独立临时文件：避免杀毒软件扫描锁定 .part 时，后续通道写入同一文件被占用
        var tmpPath = Path.Combine(UpdatesDir, $"{fileName}.{Guid.NewGuid():N}.part");

        // 探测清单成功的通道排第一，其余按原顺序兜底
        var ordered = new List<string>();
        if (preferredPrefix != null) ordered.Add(preferredPrefix);
        foreach (var p in prefixes)
            if (!ordered.Contains(p)) ordered.Add(p);

        string lastError = "";
        foreach (var prefix in ordered)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("DashboardKiosk-UpdateCheck");
                var url = prefix + downloadUrl;
                Logger.Log("下载更新包: " + url);
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? 0;
                long received = 0;
                // 下载流必须在重命名前释放，否则文件被本进程占用，File.Move 会失败
                using (var src = await resp.Content.ReadAsStreamAsync())
                using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write,
                    FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    int n;
                    var sw = Stopwatch.StartNew();
                    bool speedChecked = false;
                    while ((n = await src.ReadAsync(buffer)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, n));
                        received += n;
                        if (total > 0) progress.Report((int)(received * 100 / total));
                        // 30 秒仍不足 8MB（约 <270KB/s）判定通道过慢，换下一个镜像
                        if (!speedChecked && sw.Elapsed.TotalSeconds > 30)
                        {
                            speedChecked = true;
                            if (total > 20L * 1024 * 1024 && received < 8L * 1024 * 1024)
                                throw new Exception("通道速度过慢，切换下一个通道");
                        }
                    }
                    await dst.FlushAsync();
                }

                if (received < 10L * 1024 * 1024)
                    throw new Exception("下载内容异常（文件过小）");
                using (var fs = File.OpenRead(tmpPath))
                {
                    var magic = new byte[2];
                    if (fs.Read(magic, 0, 2) != 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
                        throw new Exception("下载内容不是可执行安装包");
                }

                // 杀毒软件可能短暂锁定刚写完的文件，重命名/删除做有限重试
                RetryIo(() => { if (File.Exists(finalPath)) File.Delete(finalPath); });
                RetryIo(() => File.Move(tmpPath, finalPath));
                Logger.Log($"更新包下载完成: {finalPath} ({received / 1024 / 1024}MB)");
                return finalPath;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                Logger.Log($"下载通道 {prefix} 失败: " + ex.Message);
                try { File.Delete(tmpPath); } catch { }
                progress.Report(0);
            }
        }
        throw new Exception("所有下载通道均失败：" + (lastError.Length > 160 ? lastError[..160] : lastError));
    }

    /// <summary>文件被杀毒扫描短暂占用时重试（5 次 × 400ms），仍失败才抛出异常。</summary>
    private static void RetryIo(Action action)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch when (i < 4) { System.Threading.Thread.Sleep(400); }
        }
    }

    /// <summary>
    /// 启动安装并退出当前程序：写一次性 cmd 脚本，等主进程退出 → 清看门狗 → 静默安装 → 重启新版本。
    /// 用脚本而不是在进程内直接启动安装器，是为避开“运行中的 exe 无法覆盖”导致安装失败。
    /// 两条硬性约束（v2.2.7 起）：
    /// 1) 脚本必须用 cmd /c 隐藏启动，不能用 start —— start 会新开一个可见控制台窗口；
    /// 2) 脚本内绝不自删（del "%~f0"）—— 批处理读到自己被删除后会落到交互模式，留下黑窗口。
    /// </summary>
    public static void StartInstallAndExit(string installerPath)
    {
        var pid = Environment.ProcessId;
        var currentExe = Environment.ProcessPath ?? "";
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var installedExe = Path.Combine(programFiles, "YuErKangDashboard", "DashboardKiosk.exe");
        var restartExe = File.Exists(installedExe) ? installedExe : currentExe;

        Directory.CreateDirectory(UpdatesDir);
        // 安装过程日志固定放 Updates 目录，脚本里用相对文件名引用（避免中文用户名等非 ASCII 路径被批处理读错）
        var installLog = Path.Combine(UpdatesDir, "update_install.log");
        var script = Path.Combine(UpdatesDir, $"DashboardKiosk-Update-{pid}.cmd");
        var installerName = Path.GetFileName(installerPath);

        // 纯 ASCII 写脚本 + 全部用相对路径：任何系统代码页下都不会把命令写坏
        using (var sw = new StreamWriter(script, false, Encoding.ASCII))
        {
            sw.WriteLine("@echo off");
            sw.WriteLine($"echo [%date% %time%] wait for main process pid={pid} >> update_install.log");
            sw.WriteLine(":wait");
            sw.WriteLine($"tasklist /FI \"PID eq {pid}\" /NH 2>nul | findstr /I \"DashboardKiosk.exe\" >nul");
            sw.WriteLine("if not errorlevel 1 (ping -n 2 127.0.0.1 >nul & goto wait)");
            sw.WriteLine("echo [%date% %time%] main process exited >> update_install.log");
            // 主程序正常退出会通知看门狗，但轮询间隔 2 秒，兜底清掉残留进程
            sw.WriteLine("taskkill /F /IM DashboardKiosk.exe >> update_install.log 2>&1");
            sw.WriteLine("ping -n 2 127.0.0.1 >nul");
            sw.WriteLine("echo [%date% %time%] run installer (silent) >> update_install.log");
            sw.WriteLine($"\"{installerName}\" /VERYSILENT /NORESTART /CLOSEAPPLICATIONS /SUPPRESSMSGBOXES");
            sw.WriteLine("set \"RC=%ERRORLEVEL%\"");
            sw.WriteLine("echo [%date% %time%] installer exit=%RC% >> update_install.log");
            // 安装成功才删下载包，失败则保留供重试/手动安装
            sw.WriteLine($"if \"%RC%\"==\"0\" del \"{installerName}\" >nul 2>&1");
            sw.WriteLine($"if exist \"{restartExe}\" start \"\" \"{restartExe}\"");
            sw.WriteLine("echo [%date% %time%] new version launched >> update_install.log");
        }

        try
        {
            // /c ""<脚本>"" —— 隐藏执行，不开新窗口；脚本结束后 cmd 自动退出，不残留
            // WorkingDirectory=UpdatesDir 是相对路径生效的前提
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"\"{script}\"\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = UpdatesDir
            });
            Logger.Log("已启动更新安装脚本（隐藏执行），程序即将退出: " + script + " 安装日志: " + installLog);
        }
        catch (Exception ex)
        {
            Logger.Log("启动安装脚本失败: " + ex.Message);
            try { File.Delete(script); } catch { }
            throw;
        }

        Watchdog.SignalStop();
        Application.Exit();
    }

    /// <summary>
    /// 清理上一次升级可能留下的残留：v2.2.6 及更早版本用 start 拉起批处理、批处理末尾自删，
    /// 某些时序下 cmd 会退到交互模式，在桌面上留一个黑窗口。这里按命令行特征精准结束它，
    /// 并删除过期的脚本/安装包（只匹配本程序专用的文件名前缀，不会误杀用户的命令行窗口）。
    /// </summary>
    public static void CleanupLeftovers()
    {
        try
        {
            if (Directory.Exists(UpdatesDir))
            {
                using var searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'cmd.exe'");
                foreach (ManagementBaseObject mo in searcher.Get())
                {
                    var cmdline = mo["CommandLine"] as string ?? "";
                    if (cmdline.IndexOf("DashboardKiosk-Update-", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    try
                    {
                        var id = Convert.ToInt32(mo["ProcessId"]);
                        if (id == Environment.ProcessId) continue;
                        using var p = Process.GetProcessById(id);
                        p.Kill();
                        Logger.Log("已清理残留的更新脚本窗口 pid=" + id);
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log("清理残留更新脚本失败（不影响运行）: " + ex.Message);
        }

        try
        {
            // 临时目录里旧版本留下的脚本（本版本已改到 UpdatesDir，不再写 Temp）
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), "DashboardKiosk-Update-*.cmd"))
                DeleteIfOld(f, TimeSpan.FromMinutes(10));
            foreach (var f in Directory.GetFiles(UpdatesDir, "DashboardKiosk-Update-*.cmd"))
                DeleteIfOld(f, TimeSpan.FromMinutes(10));
            // 过期安装包（保留 7 天，便于安装失败时手动重试）
            foreach (var f in Directory.GetFiles(UpdatesDir, "*.exe"))
                DeleteIfOld(f, TimeSpan.FromDays(7));
        }
        catch { }
    }

    private static void DeleteIfOld(string path, TimeSpan maxAge)
    {
        try
        {
            if (DateTime.Now - File.GetLastWriteTime(path) > maxAge) File.Delete(path);
        }
        catch { }
    }
}
