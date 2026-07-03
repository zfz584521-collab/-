using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Detection;

namespace MeetingMinutes.Infrastructure.Detection;

public sealed class WindowsProcessMeetingDetector : IMeetingDetector
{
    public MeetingDetectionSnapshot Detect(IReadOnlyList<MeetingAppRule> rules)
    {
        var processes = GetProcessWindows();
        var allCandidates = new List<MeetingWindowInfo>();

        foreach (var rule in rules)
        {
            var candidates = processes
                .Where(process => MatchesProcess(rule, process.ProcessName) || MatchesActiveProcess(rule, process.ProcessName))
                .ToList();

            if (candidates.Count == 0)
            {
                continue;
            }

            allCandidates.AddRange(candidates);

            var isActive = candidates.Any(process =>
                MatchesActiveProcess(rule, process.ProcessName) || MatchesTitle(rule, process.WindowTitle));

            if (isActive)
            {
                return new MeetingDetectionSnapshot(DateTimeOffset.Now, true, rule.Name, candidates);
            }
        }

        return new MeetingDetectionSnapshot(
            DateTimeOffset.Now,
            false,
            null,
            allCandidates
                .GroupBy(item => item.ProcessId)
                .Select(group => group.First())
                .ToList());
    }

    private static bool MatchesProcess(MeetingAppRule rule, string processName) =>
        rule.ProcessNames.Any(candidate =>
            string.Equals(candidate, processName, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesActiveProcess(MeetingAppRule rule, string processName) =>
        rule.ActiveProcessNames.Any(candidate =>
            string.Equals(candidate, processName, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesTitle(MeetingAppRule rule, string title) =>
        !string.IsNullOrWhiteSpace(title) &&
        !IsExcludedTitle(rule, title) &&
        rule.WindowTitleKeywords.Any(keyword =>
            title.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    public static bool MatchesTitleForTest(MeetingAppRule rule, string title) =>
        MatchesTitle(rule, title);

    private static bool IsExcludedTitle(MeetingAppRule rule, string title) =>
        rule.ExcludedWindowTitles.Any(excluded =>
            string.Equals(title.Trim(), excluded, StringComparison.OrdinalIgnoreCase));

    private static List<MeetingWindowInfo> GetProcessWindows()
    {
        var windows = new List<MeetingWindowInfo>();
        var processNames = new Dictionary<int, string>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(process.ProcessName))
                    {
                        processNames[process.Id] = process.ProcessName;
                        windows.Add(new MeetingWindowInfo(
                            process.Id,
                            process.ProcessName,
                            process.MainWindowTitle ?? ""));
                    }
                }
                catch
                {
                    // Some system processes deny access while being enumerated.
                }
            }
        }

        foreach (var window in EnumerateTopLevelWindows(processNames))
        {
            windows.Add(window);
        }

        return windows
            .GroupBy(item => new
            {
                item.ProcessId,
                ProcessName = item.ProcessName.ToUpperInvariant(),
                WindowTitle = item.WindowTitle.Trim()
            })
            .Select(group => group.First())
            .ToList();
    }

    private static IEnumerable<MeetingWindowInfo> EnumerateTopLevelWindows(IReadOnlyDictionary<int, string> processNames)
    {
        var windows = new List<MeetingWindowInfo>();

        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle))
            {
                return true;
            }

            var length = GetWindowTextLength(handle);
            if (length <= 0)
            {
                return true;
            }

            GetWindowThreadProcessId(handle, out var processId);
            if (!processNames.TryGetValue((int)processId, out var processName))
            {
                return true;
            }

            var title = new StringBuilder(length + 1);
            _ = GetWindowText(handle, title, title.Capacity);
            if (!string.IsNullOrWhiteSpace(title.ToString()))
            {
                windows.Add(new MeetingWindowInfo((int)processId, processName, title.ToString()));
            }

            return true;
        }, IntPtr.Zero);

        return windows;
    }

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowTextLength(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
}
