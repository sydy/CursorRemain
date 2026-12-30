using System.Globalization;

namespace CursorTokenCore;

/// <summary>
/// 豆包每日签到的纯策略：何时触发、失败重试节奏与状态文案。
/// 签到动作本身由客户端自动化完成（Windows UIA / macOS System Events），这里只做无副作用的判定。
/// </summary>
public static class DoubaoCheckinPolicy
{
    /// <summary>每个自然日最多自动尝试 3 次（失败后才重试；成功 / 已签到当天不再触发）。</summary>
    public const int MaxAttemptsPerDay = 3;

    /// <summary>失败后的第一次重试间隔；第 n 次失败后等待 n × 15 分钟。</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(15);

    /// <summary>当前是否到点需要一个自动签到。</summary>
    public static bool IsDue(AppConfig cfg, DateTimeOffset now)
    {
        if (!cfg.DoubaoCheckinEnabled) return false;

        var today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (string.Equals(cfg.DoubaoCheckinLastAttemptDate, today, StringComparison.Ordinal))
        {
            if (cfg.DoubaoCheckinLastResult == "failed"
                && cfg.DoubaoCheckinAttempts > 0
                && cfg.DoubaoCheckinAttempts < MaxAttemptsPerDay)
            {
                // 时间戳损坏时不把重试卡死：直接允许再试一次。
                if (!DateTimeOffset.TryParse(cfg.DoubaoCheckinLastAt, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var lastAt))
                    return true;
                var wait = TimeSpan.FromTicks(RetryDelay.Ticks * cfg.DoubaoCheckinAttempts);
                return now >= lastAt + wait;
            }
            return false;
        }

        if (!AppConfig.TryParseDoubaoCheckinTime(cfg.DoubaoCheckinTime, out var hour, out var minute))
        {
            hour = 9;
            minute = 0;
        }
        var scheduled = new DateTimeOffset(now.Year, now.Month, now.Day, hour, minute, 0, now.Offset);
        return now >= scheduled;
    }

    /// <summary>设置页里显示的「上次签到」摘要。</summary>
    public static string FormatStatus(AppConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.DoubaoCheckinLastAt) && string.IsNullOrEmpty(cfg.DoubaoCheckinLastResult))
            return "尚未签到";

        var label = cfg.DoubaoCheckinLastResult switch
        {
            "success" => "签到成功",
            "already" => "今日已签到",
            "failed" => "签到失败",
            _ => "",
        };
        var when = "";
        if (DateTimeOffset.TryParse(cfg.DoubaoCheckinLastAt, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var at))
            when = at.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);

        var text = (when.Length > 0 ? when + " " : "") + label;
        if (cfg.DoubaoCheckinLastResult == "failed" && !string.IsNullOrWhiteSpace(cfg.DoubaoCheckinLastMessage))
            text += "：" + Shorten(cfg.DoubaoCheckinLastMessage, 96);
        return text.Length > 0 ? text : "尚未签到";
    }

    static string Shorten(string text, int max)
    {
        var clean = string.Join(" ", text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return clean.Length <= max ? clean : clean[..(max - 1)] + "…";
    }
}