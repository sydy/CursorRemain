using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using CursorTokenCore;

namespace CursorRemain;

/// <summary>
/// 通过豆包官方桌面客户端内置浏览器打开「免费用豆包工作」活动页完成每日签到。
/// 不直接调用服务端签到接口：网页 Cookie 直调已被风控阻断，且可能让当天手动签到也领不到额度。
/// 这里只操作客户端自己的活动页（UIA 点击按钮），已签到时不点任何东西，安全幂等。
/// </summary>
static class DoubaoCheckinService
{
    public const string ActivityUrl = "https://www.doubao.com/pc/agent-explore";

    public sealed record Result(string Status, string Message);

    enum PageState { NoCard, Signed, Unsigned }

    public static Task<Result> RunAsync(CancellationToken ct = default) => Task.Run(() => Run(ct), ct);

    static Result Run(CancellationToken ct)
    {
        AutomationElement? window = null;
        var openedByUs = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            window = FindActivityWindow(TimeSpan.FromSeconds(1), ct);
            if (window is null)
            {
                if (!TryLaunchActivity(ct, out var launchError))
                    return new("failed", launchError);
                openedByUs = true;
                window = FindActivityWindow(TimeSpan.FromSeconds(45), ct);
                if (window is null)
                    return new("failed", "未能打开豆包签到页，请确认已安装并登录豆包客户端");
            }

            var state = ReadState(window);
            if (state == PageState.NoCard)
                return new("failed", "签到活动页未找到每日签到入口（活动可能已下线或客户端未登录）");
            if (state == PageState.Signed)
            {
                // 页面刚加载时按钮可能比文字晚半拍出现，再确认一次避免误判「已签到」。
                Thread.Sleep(1200);
                ct.ThrowIfCancellationRequested();
                window = FindActivityWindow(TimeSpan.FromMilliseconds(300), ct) ?? window;
                state = ReadState(window);
            }
            if (state == PageState.Signed)
                return new("already", "今日已签到");
            if (state == PageState.NoCard)
                return new("failed", "签到活动页未加载完成，请稍后重试");

            var signButton = FindSignButton(window);
            if (signButton is null)
                return new("failed", "未找到每日签到按钮，请稍后重试");

            var beforeNames = SnapshotButtonNames(window);
            if (!Invoke(signButton))
                return new("failed", "无法点击每日签到按钮");

            // 点击后通常弹出领取确认（「立即领取」等）；如果有就点掉，没有弹窗则直接进入复核。
            var confirmUntil = DateTime.UtcNow + TimeSpan.FromSeconds(4);
            while (DateTime.UtcNow < confirmUntil)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(350);
                var confirm = FindConfirmButton(window, beforeNames);
                if (confirm is null) continue;
                Invoke(confirm);
                break;
            }
            Thread.Sleep(1800);
            ct.ThrowIfCancellationRequested();

            // 重新加载活动页，以页面真实状态复核签到结果。
            window = FindActivityWindow(TimeSpan.FromMilliseconds(300), ct) ?? window;
            if (!Reload(window))
            {
                Thread.Sleep(1200);
                window = FindActivityWindow(TimeSpan.FromSeconds(3), ct) ?? window;
            }

            var verifyUntil = DateTime.UtcNow + TimeSpan.FromSeconds(12);
            var sawCard = false;
            var stillUnsigned = false;
            while (DateTime.UtcNow < verifyUntil)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(450);
                window = FindActivityWindow(TimeSpan.FromMilliseconds(250), ct) ?? window;
                var st = ReadState(window);
                if (st == PageState.NoCard) continue;
                sawCard = true;
                if (st == PageState.Signed)
                {
                    stillUnsigned = false;
                    break;
                }
                if (st == PageState.Unsigned)
                {
                    stillUnsigned = true;
                    break;
                }
            }
            if (sawCard && !stillUnsigned)
                return new("success", "签到成功，已领取今日额度");
            return new("failed", stillUnsigned
                ? "点击签到后状态未更新，请稍后在豆包客户端确认"
                : "刷新活动页超时，请稍后在豆包客户端确认");
        }
        catch (OperationCanceledException)
        {
            return new("failed", "签到已取消");
        }
        catch (ElementNotAvailableException)
        {
            return new("failed", "豆包窗口已关闭，签到未完成");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return new("failed", "签到失败：" + ex.Message);
        }
        finally
        {
            if (openedByUs && window is not null)
                TryCloseWindow(window);
        }
    }

    static bool TryLaunchActivity(CancellationToken ct, out string error)
    {
        error = "";
        try
        {
            var launcher = FindLauncher();
            if (launcher is null)
            {
                error = "未找到豆包客户端，请先安装并登录豆包桌面客户端";
                return false;
            }
            var psi = new ProcessStartInfo
            {
                FileName = launcher,
                Arguments = "\"" + ActivityUrl + "\"",
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(launcher) ?? "",
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            error = "启动豆包客户端失败：" + ex.Message;
            return false;
        }
    }

    static string? FindLauncher()
    {
        var candidates = new List<string>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                if (!p.ProcessName.Contains("Doubao", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var path = p.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) candidates.Add(path);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Doubao", "Application", "Doubao.exe"));
        candidates.Add(Path.Combine(local, "Programs", "Doubao", "Doubao.exe"));
        // 运行中的进程可能是内层 app\Doubao.exe；优先外层启动器（它负责单实例转发 URL）。
        var outer = candidates.FirstOrDefault(p => p.EndsWith("Application\\Doubao.exe", StringComparison.OrdinalIgnoreCase));
        if (outer is not null && File.Exists(outer)) return outer;
        return candidates.FirstOrDefault(File.Exists);
    }

    static HashSet<int> DoubaoProcessIds()
    {
        var ids = new HashSet<int>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName.Contains("Doubao", StringComparison.OrdinalIgnoreCase)) ids.Add(p.Id);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return ids;
    }

    /// <summary>在豆包进程的顶层窗口里找已经加载出活动页（出现「每日签到」字样）的窗口。</summary>
    static AutomationElement? FindActivityWindow(TimeSpan timeout, CancellationToken ct)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var pids = DoubaoProcessIds();
            if (pids.Count > 0)
            {
                AutomationElementCollection? windows = null;
                try { windows = AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition); }
                catch { }
                if (windows is not null)
                {
                    foreach (AutomationElement w in windows)
                    {
                        try
                        {
                            if (!pids.Contains(w.Current.ProcessId)) continue;
                            var name = w.Current.Name ?? "";
                            if (!IsBrowserWindowName(name)) continue;
                            if (FindDescendantByName(w, "每日签到") is not null) return w;
                        }
                        catch { }
                    }
                }
            }
            if (DateTime.UtcNow >= until) return null;
            Thread.Sleep(350);
        }
    }

    static bool IsBrowserWindowName(string name) =>
        name.Contains("豆包浏览器", StringComparison.Ordinal)
        || name.Contains("免费用豆包", StringComparison.Ordinal)
        || name.Contains("签到", StringComparison.Ordinal);

    static AutomationElement? FindDescendantByName(AutomationElement root, string name)
    {
        try
        {
            var cond = new PropertyCondition(AutomationElement.NameProperty, name);
            return root.FindFirst(TreeScope.Descendants, cond);
        }
        catch { return null; }
    }

    static PageState ReadState(AutomationElement window)
    {
        try
        {
            if (FindDescendantByName(window, "每日签到") is null) return PageState.NoCard;
            // 活动页有多个「领取」按钮（认证奖励、工作领域奖励），只认每日签到卡片旁带「签到」字样的按钮。
            var buttonCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var buttons = window.FindAll(TreeScope.Descendants, buttonCond);
            var hasSignButton = false;
            foreach (AutomationElement b in buttons)
            {
                string n;
                try { n = b.Current.Name ?? ""; } catch { continue; }
                if (n.Contains("已签到", StringComparison.Ordinal)
                    || n.Contains("已领取", StringComparison.Ordinal))
                    return PageState.Signed;
                if (n.Contains("签到", StringComparison.Ordinal)) hasSignButton = true;
            }
            // 当前客户端已签到状态只在卡片右侧显示一个 ✓（UIA 不暴露文字），此时卡片里没有签到按钮。
            return hasSignButton ? PageState.Unsigned : PageState.Signed;
        }
        catch
        {
            return PageState.NoCard;
        }
    }

    static AutomationElement? FindSignButton(AutomationElement window)
    {
        try
        {
            var buttonCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var buttons = window.FindAll(TreeScope.Descendants, buttonCond);
            foreach (AutomationElement b in buttons)
            {
                try
                {
                    var n = b.Current.Name ?? "";
                    if (!n.Contains("签到", StringComparison.Ordinal)) continue;
                    if (n.Contains("已签到", StringComparison.Ordinal)) continue;
                    if (!b.Current.IsEnabled) continue;
                    if (!b.TryGetCurrentPattern(InvokePattern.Pattern, out _)) continue;
                    return b;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    static HashSet<string> SnapshotButtonNames(AutomationElement window)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var buttonCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            foreach (AutomationElement b in window.FindAll(TreeScope.Descendants, buttonCond))
            {
                try { names.Add(b.Current.Name ?? ""); } catch { }
            }
        }
        catch { }
        return names;
    }

    static AutomationElement? FindConfirmButton(AutomationElement window, HashSet<string> beforeNames)
    {
        try
        {
            var buttonCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var buttons = window.FindAll(TreeScope.Descendants, buttonCond);
            foreach (AutomationElement b in buttons)
            {
                try
                {
                    var n = (b.Current.Name ?? "").Trim();
                    if (n.Length == 0 || beforeNames.Contains(n)) continue;
                    var isConfirm = n.Contains("立即领取", StringComparison.Ordinal)
                        || n.Contains("领取奖励", StringComparison.Ordinal)
                        || n.Contains("收下", StringComparison.Ordinal)
                        || n == "领取"
                        || n == "确定"
                        || n == "确认"
                        || n == "好的";
                    if (!isConfirm) continue;
                    if (!b.Current.IsEnabled) continue;
                    if (!b.TryGetCurrentPattern(InvokePattern.Pattern, out _)) continue;
                    return b;
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    static bool Invoke(AutomationElement element)
    {
        try
        {
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var pat) && pat is InvokePattern invoke)
            {
                invoke.Invoke();
                return true;
            }
        }
        catch { }
        return false;
    }

    static bool Reload(AutomationElement window)
    {
        try
        {
            var cond = new PropertyCondition(AutomationElement.NameProperty, "重新加载");
            var btn = window.FindFirst(TreeScope.Descendants, cond);
            return btn is not null && Invoke(btn);
        }
        catch { return false; }
    }

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    static void TryCloseWindow(AutomationElement window)
    {
        try
        {
            if (window.TryGetCurrentPattern(WindowPattern.Pattern, out var pat) && pat is WindowPattern wp)
            {
                wp.Close();
                return;
            }
        }
        catch { }
        try
        {
            var hwnd = new IntPtr(window.Current.NativeWindowHandle);
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
    }
}