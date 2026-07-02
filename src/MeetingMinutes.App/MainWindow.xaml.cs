using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Detection;
using MeetingMinutes.Core.Meetings;
using MeetingMinutes.Infrastructure.AI;
using MeetingMinutes.Infrastructure.Detection;
using MeetingMinutes.Infrastructure.Recording;
using MeetingMinutes.Infrastructure.Storage;

namespace MeetingMinutes.App;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly IMeetingDetector _detector;
    private readonly MeetingStateMachine _stateMachine;
    private readonly IMeetingSessionStore _sessionStore;
    private readonly IRecorderAdapter _recorder;
    private readonly DispatcherTimer _timer;
    private MeetingSession? _currentSession;
    private MeetingLifecycleState _lastLifecycleState = MeetingLifecycleState.Idle;

    public MainWindow()
    {
        InitializeComponent();

        _settings = LoadSettings();
        _detector = new WindowsProcessMeetingDetector();
        _stateMachine = new MeetingStateMachine(TimeSpan.FromSeconds(_settings.Detection.EndGracePeriodSeconds));
        _sessionStore = new FileMeetingSessionStore(_settings.Recording.OutputRoot);
        _recorder = new RecorderAdapter(new WasapiAudioRecorder(
            _settings.Recording.RecordSystemAudio,
            _settings.Recording.RecordMicrophone));

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(1, _settings.Detection.PollIntervalSeconds))
        };
        _timer.Tick += Timer_Tick;
        _timer.Start();

        AppendLog("应用已启动。");
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        var snapshot = _detector.Detect(_settings.Detection.Apps);
        var transition = _stateMachine.Apply(snapshot);

        MeetingStatusText.Text = snapshot.IsMeetingActive
            ? $"状态：检测到会议 - {snapshot.MatchedAppName}"
            : $"状态：{FormatLifecycleState(transition.State)}";
        CandidateText.Text = BuildCandidateText(snapshot);

        if (transition.Started)
        {
            AppendLog($"检测到会议开始：{snapshot.MatchedAppName}");
        }
        else if (transition.Recovered)
        {
            AppendLog("会议活动恢复，继续视为同一场会议。");
        }

        if (transition.State == MeetingLifecycleState.EndingGracePeriod &&
            _lastLifecycleState != MeetingLifecycleState.EndingGracePeriod)
        {
            AppendLog("会议活动消失，进入疑似结束确认期。");
        }

        if (transition.Ended)
        {
            AppendLog("检测到会议结束。首版不会自动停止手动录音，请按需点击停止。");
        }

        _lastLifecycleState = transition.State;
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _currentSession = _sessionStore.CreateSession("项目会议", DateTimeOffset.Now);
            await _recorder.StartAsync(_currentSession);
            _sessionStore.SaveMetadata(_currentSession);

            RecordingStatusText.Text = "录音：进行中";
            SessionPathText.Text = $"会议目录：{_currentSession.DirectoryPath}";
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            AppendLog($"已开始录音：{_currentSession.Id}");
        }
        catch (Exception ex)
        {
            AppendLog($"开始录音失败：{ex.Message}");
            System.Windows.MessageBox.Show(ex.Message, "开始录音失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSession is null)
        {
            return;
        }

        try
        {
            await _recorder.StopAsync();
            _currentSession.EndedAt = DateTimeOffset.Now;
            _sessionStore.SaveMetadata(_currentSession);

            var asr = new PlaceholderAsrProvider();
            var transcript = await asr.TranscribeAsync(_currentSession.AudioFiles);
            var generator = new NewEnergyMinutesGenerator();
            var minutes = await generator.GenerateAsync(_currentSession, transcript);
            var minutesPath = _sessionStore.SaveMinutes(_currentSession, minutes);

            RecordingStatusText.Text = "录音：已停止";
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            AppendLog($"已停止录音，纪要已生成：{minutesPath}");
        }
        catch (Exception ex)
        {
            AppendLog($"停止录音失败：{ex.Message}");
            System.Windows.MessageBox.Show(ex.Message, "停止录音失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override async void OnClosed(EventArgs e)
    {
        _timer.Stop();
        await _recorder.DisposeAsync();
        base.OnClosed(e);
    }

    private void AppendLog(string message)
    {
        LogTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogTextBox.ScrollToEnd();
    }

    private static string BuildCandidateText(MeetingDetectionSnapshot snapshot)
    {
        if (snapshot.Windows.Count == 0)
        {
            return "候选进程：-";
        }

        var items = snapshot.Windows
            .Take(8)
            .Select(item =>
            {
                var title = string.IsNullOrWhiteSpace(item.WindowTitle) ? "无窗口标题" : item.WindowTitle;
                return $"{item.ProcessName}({item.ProcessId})：{title}";
            });

        var prefix = snapshot.IsMeetingActive
            ? "会议进程："
            : "候选进程（未达到会议激活条件）：";

        return prefix + string.Join("；", items);
    }

    private static string FormatLifecycleState(MeetingLifecycleState state) =>
        state switch
        {
            MeetingLifecycleState.Active => "会议进行中",
            MeetingLifecycleState.EndingGracePeriod => "疑似会议结束，等待确认",
            _ => "未检测到会议"
        };

    private static AppSettings LoadSettings()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path))
        {
            path = Path.Combine(Directory.GetCurrentDirectory(), "src", "MeetingMinutes.App", "appsettings.json");
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new AppSettings();
    }

    private interface IRecorderAdapter : IAsyncDisposable
    {
        Task StartAsync(MeetingSession session);
        Task StopAsync();
    }

    private sealed class RecorderAdapter : IRecorderAdapter
    {
        private readonly MeetingMinutes.Core.Recording.IRecorder _recorder;

        public RecorderAdapter(MeetingMinutes.Core.Recording.IRecorder recorder)
        {
            _recorder = recorder;
        }

        public Task StartAsync(MeetingSession session) => _recorder.StartAsync(session);
        public Task StopAsync() => _recorder.StopAsync();
        public ValueTask DisposeAsync() => _recorder.DisposeAsync();
    }
}
