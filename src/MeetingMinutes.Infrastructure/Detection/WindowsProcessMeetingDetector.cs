using System.Diagnostics;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Detection;

namespace MeetingMinutes.Infrastructure.Detection;

public sealed class WindowsProcessMeetingDetector : IMeetingDetector
{
    public MeetingDetectionSnapshot Detect(IReadOnlyList<MeetingAppRule> rules)
    {
        var windows = new List<MeetingWindowInfo>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                string processName;
                string title;
                try
                {
                    processName = process.ProcessName;
                    title = process.MainWindowTitle ?? "";
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(processName))
                {
                    continue;
                }

                foreach (var rule in rules)
                {
                    if (!MatchesProcess(rule, processName))
                    {
                        continue;
                    }

                    if (rule.WindowTitleKeywords.Count == 0 || MatchesTitle(rule, title))
                    {
                        windows.Add(new MeetingWindowInfo(processName, title));
                        return new MeetingDetectionSnapshot(DateTimeOffset.Now, true, rule.Name, windows);
                    }
                }
            }
        }

        return new MeetingDetectionSnapshot(DateTimeOffset.Now, false, null, windows);
    }

    private static bool MatchesProcess(MeetingAppRule rule, string processName) =>
        rule.ProcessNames.Any(candidate =>
            string.Equals(candidate, processName, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesTitle(MeetingAppRule rule, string title) =>
        rule.WindowTitleKeywords.Any(keyword =>
            title.Contains(keyword, StringComparison.OrdinalIgnoreCase));
}

