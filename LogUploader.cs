using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace DashboardKiosk;

/// <summary>
/// 日志上报：定时把本地日志的新增内容 POST 到局域网 NAS 日志服务。
/// 设计原则：
/// - 只发增量（记录上次上报的字节偏移），不重复、不占带宽
/// - 全部静默：上报失败只写本地日志，绝不影响大屏运行
/// - 只依赖日志服务地址（config.json 可配），默认指向局域网 NAS
/// </summary>
public static class LogUploader
{
    private static System.Threading.Timer? _timer;
    private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
    private static string _url = "";
    private static string _device = "unknown";
    private static string _version = "0.0.0";
    private static long _sentBytes;
    private static string _sentDate = "";

    /// <summary>上报进度存档：记录"日期 + 已上报字节数"，避免重启后重复上报。</summary>
    private static string OffsetFile => Path.Combine(AppPaths.DataDir, "log_upload_offset.json");

    public static void Start(AppConfig cfg)
    {
        if (!cfg.LogReportEnabled || string.IsNullOrWhiteSpace(cfg.LogReportUrl))
        {
            Logger.Log("日志上报：已关闭");
            return;
        }
        _url = cfg.LogReportUrl.TrimEnd('/');
        _device = Environment.MachineName;
        _version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.0.0";
        LoadOffset();
        _timer = new System.Threading.Timer(_ => _ = UploadOnceAsync(), null,
            TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60)); // 启动 15 秒后首次，之后每分钟
        Logger.Log($"日志上报：已启动 → {_url}（设备 {_device}，每 60 秒增量上报）");
    }

    private static void LoadOffset()
    {
        try
        {
            if (!File.Exists(OffsetFile)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(OffsetFile));
            _sentDate = doc.RootElement.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
            _sentBytes = doc.RootElement.TryGetProperty("bytes", out var b) ? b.GetInt64() : 0;
        }
        catch { _sentDate = ""; _sentBytes = 0; }
    }

    private static void SaveOffset()
    {
        try
        {
            File.WriteAllText(OffsetFile,
                JsonSerializer.Serialize(new { date = _sentDate, bytes = _sentBytes }));
        }
        catch { }
    }

    private static async Task UploadOnceAsync()
    {
        try
        {
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            var logFile = Path.Combine(AppPaths.DataDir, "logs", today + ".log");
            if (!File.Exists(logFile)) return;

            using var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (today != _sentDate) { _sentBytes = 0; _sentDate = today; } // 跨天从头开始
            if (fs.Length <= _sentBytes) return; // 没有新内容

            fs.Seek(_sentBytes, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, false, 8192, leaveOpen: true);
            var content = await reader.ReadToEndAsync();
            if (string.IsNullOrEmpty(content)) return;

            var payload = JsonSerializer.Serialize(new
            {
                device = _device,
                version = _version,
                date = today,
                content = content
            });
            using var resp = await _http.PostAsync(_url,
                new StringContent(payload, Encoding.UTF8, "application/json"));
            if (resp.IsSuccessStatusCode)
            {
                _sentBytes = fs.Length; // 上报成功才推进偏移
                SaveOffset();
            }
            else
            {
                Logger.Log($"日志上报失败：HTTP {(int)resp.StatusCode}");
            }
        }
        catch (Exception ex)
        {
            // 上报失败绝不影响大屏，只记本地日志（且本条也会被下次上报带走）
            Logger.Log("日志上报异常（不影响运行）: " + ex.Message);
        }
    }
}
