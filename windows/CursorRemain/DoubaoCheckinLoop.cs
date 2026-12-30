using System.Globalization;
using CursorTokenCore;

namespace CursorRemain;

sealed partial class TrayContext
{
    int _doubaoCheckinRunning;

    /// <summary>
    /// 每 30 秒看一眼是否到点。按本地自然日只成功记录一次；失败后按策略隔 15 分钟重试，最多 3 次。
    /// 应用启动/电脑唤醒晚于设定时间时会在下一拍补签。
    /// </summary>
    async Task DoubaoCheckinLoopAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(15), ct); }
        catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (Volatile.Read(ref _doubaoCheckinRunning) == 0
                    && DoubaoCheckinPolicy.IsDue(_config, DateTimeOffset.Now))
                {
                    await RunDoubaoCheckinAsync(manual: false);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { CrashLog.Write(ex); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    async Task<string> RunDoubaoCheckinAsync(bool manual)
    {
        if (Interlocked.CompareExchange(ref _doubaoCheckinRunning, 1, 0) != 0)
            return "正在签到，请稍候…";
        try
        {
            var result = await DoubaoCheckinService.RunAsync(_cts.Token);
            var finished = DateTimeOffset.Now;
            OnUi(() =>
            {
                var today = finished.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!string.Equals(_config.DoubaoCheckinLastAttemptDate, today, StringComparison.Ordinal))
                    _config.DoubaoCheckinAttempts = 0;
                _config.DoubaoCheckinLastAttemptDate = today;
                _config.DoubaoCheckinAttempts = Math.Min(99, _config.DoubaoCheckinAttempts + 1);
                _config.DoubaoCheckinLastResult = result.Status;
                _config.DoubaoCheckinLastMessage = result.Message ?? "";
                _config.DoubaoCheckinLastAt = finished.ToString("o", CultureInfo.InvariantCulture);
                try { ConfigStore.Save(_config); }
                catch (Exception ex) { CrashLog.Write(ex); }
                _settings?.SetDoubaoCheckinStatus(DoubaoCheckinPolicy.FormatStatus(_config));
                if (result.Status is "success" or "already")
                    RequestRefresh();
                if (manual || result.Status == "success")
                {
                    var title = result.Status switch
                    {
                        "success" => "豆包签到成功",
                        "already" => "豆包今日已签到",
                        _ => "豆包签到失败",
                    };
                    try
                    {
                        _icon.ShowBalloonTip(3500, title, result.Message ?? "",
                            result.Status == "failed" ? ToolTipIcon.Warning : ToolTipIcon.Info);
                    }
                    catch { }
                }
            });
            return result.Message ?? "";
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return "签到失败：" + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _doubaoCheckinRunning, 0);
        }
    }
}