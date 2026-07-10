using System.IO;
using System.Net.Http;
using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MeetingMinutes.Core.AI;
using MeetingMinutes.Core.Configuration;
using MeetingMinutes.Core.Delivery;
using MeetingMinutes.Core.Detection;
using MeetingMinutes.Core.Meetings;
using MeetingMinutes.Core.Recording;
using MeetingMinutes.Infrastructure.AI;
using MeetingMinutes.Infrastructure.Detection;
using MeetingMinutes.Infrastructure.Delivery;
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
    private readonly DispatcherTimer _recordingClockTimer;
    private readonly HttpClient _httpClient = new();
    private readonly string _settingsPath;
    private MeetingSession? _currentSession;
    private MeetingSession? _completedSession;
    private MinutesDocument? _completedMinutes;
    private MeetingLifecycleState _lastLifecycleState = MeetingLifecycleState.Idle;
    private string _lastCandidateLogText = "";
    private bool _isInitializingControls = true;
    private bool _isRecordingOperationInProgress;
    private int _loggedRecorderWarningCount;
    private DateTimeOffset? _recordingStartedAt;
    private DateTimeOffset? _recordingEndedAt;

    public MainWindow()
    {
        InitializeComponent();

        _settings = LoadSettings(out _settingsPath);
        _detector = new WindowsProcessMeetingDetector();
        _stateMachine = new MeetingStateMachine(TimeSpan.FromSeconds(_settings.Detection.EndGracePeriodSeconds));
        _sessionStore = new FileMeetingSessionStore(_settings.Recording.OutputRoot);
        _recorder = new RecorderAdapter(new WasapiAudioRecorder(
            _settings.Recording.RecordSystemAudio,
            _settings.Recording.RecordMicrophone,
            _settings.Recording.MicrophoneDeviceName));
        _recorder.StatusChanged += Recorder_StatusChanged;
        AutoStartCheckBox.IsChecked = _settings.Recording.AutoStartOnMeetingDetected;
        AutoStopCheckBox.IsChecked = _settings.Recording.AutoStopOnMeetingEnded;
        RequireReviewBeforeSendCheckBox.IsChecked = _settings.Delivery.RequireReviewBeforeSend;
        _isInitializingControls = false;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(1, _settings.Detection.PollIntervalSeconds))
        };
        _timer.Tick += Timer_Tick;
        _timer.Start();

        _recordingClockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _recordingClockTimer.Tick += (_, _) => UpdateRecordingTimeText();
        _recordingClockTimer.Start();

        AppendLog("应用已启动。");
        AppendLog($"配置文件：{_settingsPath}");
        AppendLog($"自动录音配置：开始={FormatEnabled(_settings.Recording.AutoStartOnMeetingDetected)}，停止={FormatEnabled(_settings.Recording.AutoStopOnMeetingEnded)}。");
        AppendLog($"纪要发送模式：{FormatSendMode(_settings.Delivery.RequireReviewBeforeSend)}。");
        LogConfigurationDiagnostics();
        LogFirstRunGuide();
        RefreshRecentSessions();
    }

    private async void Timer_Tick(object? sender, EventArgs e)
    {
        var snapshot = _detector.Detect(_settings.Detection.Apps);
        var transition = _stateMachine.Apply(snapshot);

        MeetingStatusText.Text = snapshot.IsMeetingActive
            ? $"状态：检测到会议 - {snapshot.MatchedAppName}"
            : $"状态：{FormatLifecycleState(transition.State)}";
        CandidateText.Text = BuildCandidateText(snapshot);
        LogCandidateChanges(snapshot);
        ReconcileIdleRecordingState(snapshot);

        if (transition.Started)
        {
            AppendLog($"检测到会议开始：{snapshot.MatchedAppName}");

            if (_settings.Recording.AutoStartOnMeetingDetected)
            {
                await StartRecordingAsync(snapshot.MatchedAppName ?? "自动检测会议");
            }
            else
            {
                AppendLog("自动开始录音未启用，请按需手动开始录音。");
            }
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
            AppendLog("检测到会议结束。");

            if (_settings.Recording.AutoStopOnMeetingEnded)
            {
                await StopRecordingAsync();
            }
            else
            {
                AppendLog("自动停止录音未启用，请按需手动停止录音。");
            }
        }

        _lastLifecycleState = transition.State;
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        await StartRecordingAsync("项目会议");
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e)
    {
        await StopRecordingAsync();
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        if ((_completedSession is null || _completedMinutes is null) &&
            RecentSessionsComboBox.SelectedItem is MeetingSessionSummary { HasMinutes: true })
        {
            LoadSelectedRecentSession();
        }

        await SendMinutesAsync(requireConfirmation: true);
    }

    private async void TestModelButton_Click(object sender, RoutedEventArgs e)
    {
        await TestModelConnectionAsync();
    }

    private async void TestDeliveryButton_Click(object sender, RoutedEventArgs e)
    {
        await TestDeliveryTargetsAsync();
    }

    private async void TestAsrAudioButton_Click(object sender, RoutedEventArgs e)
    {
        await TestAsrAudioAsync();
    }

    private void OpenConfigButton_Click(object sender, RoutedEventArgs e)
    {
        OpenConfigFile();
    }

    private async void ServiceConfigButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenServiceConfigWindowAsync();
    }

    private void CopyDiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        CopyRedactedDiagnostics();
    }

    private void RecordingDevicesButton_Click(object sender, RoutedEventArgs e)
    {
        LogRecordingDevices();
    }

    private void RefreshRecentButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshRecentSessions();
    }

    private void RecentSessionsComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateRecentSelectionState();
    }

    private void LoadRecentButton_Click(object sender, RoutedEventArgs e)
    {
        LoadSelectedRecentSession();
    }

    private async void RetryFailedDeliveryButton_Click(object sender, RoutedEventArgs e)
    {
        await RetrySelectedFailedDeliveryAsync();
    }

    private async void ReprocessRecentButton_Click(object sender, RoutedEventArgs e)
    {
        await ReprocessSelectedRecentSessionAsync();
    }

    private void OnlyWithMinutesCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        RefreshRecentSessions();
    }

    private void OpenRecentFolderButton_Click(object sender, RoutedEventArgs e)
    {
        OpenSelectedRecentFolder();
    }

    private void AutoRecordingCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings is null || _isInitializingControls)
        {
            return;
        }

        _settings.Recording.AutoStartOnMeetingDetected = AutoStartCheckBox.IsChecked == true;
        _settings.Recording.AutoStopOnMeetingEnded = AutoStopCheckBox.IsChecked == true;
        AppendLog($"自动录音开关已更新：开始={FormatEnabled(_settings.Recording.AutoStartOnMeetingDetected)}，停止={FormatEnabled(_settings.Recording.AutoStopOnMeetingEnded)}。");
    }

    private void SendModeCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_settings is null || _isInitializingControls)
        {
            return;
        }

        _settings.Delivery.RequireReviewBeforeSend = RequireReviewBeforeSendCheckBox.IsChecked == true;
        SaveSettings(_settingsPath, _settings);
        AppendLog($"纪要发送模式已保存：{FormatSendMode(_settings.Delivery.RequireReviewBeforeSend)}。");
    }

    private void Recorder_StatusChanged(object? sender, RecordingStatusChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            AppendLog(e.Message);
            LogRecorderWarnings();

            if (_currentSession is not null && !_isRecordingOperationInProgress && !e.IsRecording)
            {
                _currentSession.EndedAt = DateTimeOffset.Now;
                _sessionStore.SaveMetadata(_currentSession);
                _completedSession = _currentSession;
                _currentSession = null;
                _recordingEndedAt = DateTimeOffset.Now;
                SetRecordingStatus("录音：已停止", "#586070");
                SetRecordingButtons(isRecording: false);
                UpdateRecordingTimeText();
                AppendLog("录音设备已停止，界面已恢复为空闲状态。");
            }
            else if (_currentSession is not null && e.IsRecording)
            {
                SetRecordingStatus("录音：进行中", "#B42318");
                SetRecordingButtons(isRecording: true);
                UpdateRecordingTimeText();
            }
        });
    }

    private async Task StartRecordingAsync(string meetingName)
    {
        if (_currentSession is not null || _recorder.IsRecording || _isRecordingOperationInProgress)
        {
            return;
        }

        try
        {
            _isRecordingOperationInProgress = true;
            _loggedRecorderWarningCount = 0;
            _completedSession = null;
            _completedMinutes = null;
            _currentSession = _sessionStore.CreateSession(meetingName, DateTimeOffset.Now);
            _recordingStartedAt = _currentSession.StartedAt;
            _recordingEndedAt = null;
            await _recorder.StartAsync(_currentSession);
            LogRecorderWarnings();
            _sessionStore.SaveMetadata(_currentSession);

            SetRecordingStatus("录音：进行中", "#B42318");
            SessionPathText.Text = $"会议目录：{_currentSession.DirectoryPath}";
            SetRecordingButtons(isRecording: true);
            UpdateRecordingTimeText();
            SendButton.IsEnabled = false;
            AppendLog($"已开始录音：{_currentSession.Id}");
        }
        catch (Exception ex)
        {
            _currentSession = null;
            _recordingStartedAt = null;
            _recordingEndedAt = null;
            SetRecordingStatus("录音：未开始", "#586070");
            UpdateRecordingTimeText();
            SetRecordingButtons(isRecording: false);
            AppendLog($"开始录音失败：{ex.Message}");
            System.Windows.MessageBox.Show(ex.Message, "开始录音失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isRecordingOperationInProgress = false;
        }
    }

    private async Task StopRecordingAsync()
    {
        if (_currentSession is null || _isRecordingOperationInProgress)
        {
            return;
        }

        try
        {
            _isRecordingOperationInProgress = true;
            await _recorder.StopAsync();
            LogRecorderWarnings();
            _currentSession.EndedAt = DateTimeOffset.Now;
            _recordingEndedAt = _currentSession.EndedAt;
            SetRecordingStatus("转写：进行中", "#B45309");
            UpdateRecordingTimeText();
            _sessionStore.SaveMetadata(_currentSession);
            LogAudioFileHealth(_currentSession);

            var asr = CreateAsrProvider();
            var transcript = await asr.TranscribeAsync(_currentSession.AudioFiles);
            if (transcript.Segments.Count == 0)
            {
                SetRecordingStatus("转写：无有效内容", "#B42318");
                AppendLog("转写未得到有效内容：已跳过空音轨或无效音频，请检查麦克风/系统声音是否实际录入。");
            }

            SetRecordingStatus("纪要：生成中", "#B45309");
            var minutes = await GenerateMinutesAsync(_currentSession, transcript);
            var minutesPath = _sessionStore.SaveMinutes(_currentSession, minutes);

            SetRecordingButtons(isRecording: false);
            UpdateRecordingTimeText();
            AppendLog($"已停止录音，纪要已生成：{minutesPath}");
            _completedSession = _currentSession;
            _completedMinutes = minutes;
            _currentSession = null;
            RefreshRecentSessions();

            if (_settings.Delivery.RequireReviewBeforeSend)
            {
                SendButton.IsEnabled = HasEnabledDeliveryTargets();
                SetRecordingStatus(SendButton.IsEnabled ? "发送：待人工确认" : "发送：无可用目标", SendButton.IsEnabled ? "#B45309" : "#B42318");
                AppendLog(SendButton.IsEnabled
                    ? "纪要待人工确认发送，可点击“发送纪要”。"
                    : "纪要已生成，但没有启用且配置 webhook 的发送目标。");
            }
            else
            {
                await SendMinutesAsync(requireConfirmation: false);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"停止录音失败：{ex.Message}");
            System.Windows.MessageBox.Show(ex.Message, "停止录音失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isRecordingOperationInProgress = false;
        }
    }

    private void SetRecordingButtons(bool isRecording)
    {
        StartButton.IsEnabled = !isRecording;
        StopButton.IsEnabled = isRecording;
        if (isRecording)
        {
            SendButton.IsEnabled = false;
        }
    }

    private void SetRecordingStatus(string text, string color)
    {
        RecordingStatusText.Text = text;
        RecordingStatusText.Foreground = (System.Windows.Media.Brush)new BrushConverter().ConvertFromString(color)!;
    }

    private void UpdateRecordingTimeText()
    {
        if (_currentSession is not null)
        {
            _recordingStartedAt ??= _currentSession.StartedAt;
        }

        if (_recordingStartedAt is null)
        {
            RecordingTimeText.Text = "录音时间：-";
            return;
        }

        var startedAt = _recordingStartedAt.Value;
        var endedAt = _recordingEndedAt;
        var runningUntil = endedAt ?? DateTimeOffset.Now;
        var elapsed = runningUntil - startedAt;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        var endText = endedAt is null ? "-" : endedAt.Value.ToString("HH:mm:ss");
        RecordingTimeText.Text =
            $"录音时间：开始 {startedAt:HH:mm:ss}　进行 {FormatDuration(elapsed)}　结束 {endText}";
    }

    private void ReconcileIdleRecordingState(MeetingDetectionSnapshot snapshot)
    {
        if (snapshot.IsMeetingActive || _currentSession is not null || _isRecordingOperationInProgress || _recorder.IsRecording)
        {
            return;
        }

        if (!StartButton.IsEnabled || RecordingStatusText.Text.Contains("进行中", StringComparison.OrdinalIgnoreCase))
        {
            SetRecordingStatus("录音：未开始", "#586070");
            SetRecordingButtons(isRecording: false);
            _recordingStartedAt = null;
            _recordingEndedAt = null;
            UpdateRecordingTimeText();
        }
    }

    private static string FormatDuration(TimeSpan duration)
    {
        var totalHours = (int)duration.TotalHours;
        return totalHours > 0
            ? $"{totalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{duration.Minutes:00}:{duration.Seconds:00}";
    }

    private void LogAudioFileHealth(MeetingSession session)
    {
        foreach (var audioFile in session.AudioFiles)
        {
            var fullPath = Path.GetFullPath(audioFile);
            if (!File.Exists(fullPath))
            {
                AppendLog($"录音文件缺失：{audioFile}");
                continue;
            }

            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Length < 4096)
            {
                AppendLog($"录音轨道为空或太短，转写时将跳过：{audioFile}（{fileInfo.Length} 字节）");
                continue;
            }

            var wavInfo = TryReadWavInfo(fullPath);
            if (wavInfo is not null)
            {
                AppendLog(
                    $"录音文件：{Path.GetFileName(fullPath)}，时长 {FormatDuration(wavInfo.Duration)}，" +
                    $"{wavInfo.SampleRate}Hz，{wavInfo.Channels}声道，{wavInfo.BitsPerSample}bit，{fileInfo.Length / 1024 / 1024.0:F1}MB");
            }
        }
    }

    private static WavInfo? TryReadWavInfo(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: false);
            if (stream.Length < 44 ||
                Encoding.ASCII.GetString(reader.ReadBytes(4)) != "RIFF")
            {
                return null;
            }

            stream.Position = 8;
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "WAVE")
            {
                return null;
            }

            ushort channels = 0;
            uint sampleRate = 0;
            uint byteRate = 0;
            ushort bitsPerSample = 0;
            uint dataBytes = 0;

            while (stream.Position + 8 <= stream.Length)
            {
                var chunkId = Encoding.ASCII.GetString(reader.ReadBytes(4));
                var chunkSize = reader.ReadUInt32();
                var nextChunk = stream.Position + chunkSize + (chunkSize % 2);
                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    _ = reader.ReadUInt16();
                    channels = reader.ReadUInt16();
                    sampleRate = reader.ReadUInt32();
                    byteRate = reader.ReadUInt32();
                    _ = reader.ReadUInt16();
                    bitsPerSample = reader.ReadUInt16();
                }
                else if (chunkId == "data")
                {
                    dataBytes = chunkSize;
                }

                stream.Position = Math.Min(stream.Length, nextChunk);
            }

            if (channels == 0 || sampleRate == 0 || byteRate == 0 || dataBytes == 0)
            {
                return null;
            }

            return new WavInfo(
                TimeSpan.FromSeconds((double)dataBytes / byteRate),
                sampleRate,
                channels,
                bitsPerSample);
        }
        catch
        {
            return null;
        }
    }

    private void LogRecorderWarnings()
    {
        foreach (var warning in _recorder.Warnings.Skip(_loggedRecorderWarningCount))
        {
            AppendLog($"录音提示：{warning}");
        }

        _loggedRecorderWarningCount = _recorder.Warnings.Count;
    }

    private void RefreshRecentSessions()
    {
        var selectedId = (RecentSessionsComboBox.SelectedItem as MeetingSessionSummary)?.Id;
        var recentSessions = _sessionStore.ListRecentSessions(50);
        if (OnlyWithMinutesCheckBox.IsChecked == true)
        {
            recentSessions = recentSessions.Where(item => item.HasMinutes).ToList();
        }

        recentSessions = recentSessions.Take(20).ToList();
        RecentSessionsComboBox.ItemsSource = recentSessions;
        RecentSessionsComboBox.SelectedItem = recentSessions.FirstOrDefault(item => item.Id == selectedId);
        UpdateRecentSelectionState();

        AppendLog(recentSessions.Count == 0
            ? "最近会议：未找到历史会议。"
            : $"最近会议：已加载 {recentSessions.Count} 条。");
    }

    private void LoadSelectedRecentSession()
    {
        if (RecentSessionsComboBox.SelectedItem is not MeetingSessionSummary summary)
        {
            AppendLog("请先选择一个历史会议。");
            return;
        }

        var session = _sessionStore.LoadSession(summary.Id);
        if (session is null)
        {
            AppendLog($"载入历史会议失败：未找到 metadata.json（{summary.Id}）。");
            RefreshRecentSessions();
            return;
        }

        var minutes = _sessionStore.LoadMinutes(session);
        if (minutes is null)
        {
            AppendLog($"载入历史会议失败：未找到 minutes.md（{summary.Id}）。");
            RefreshRecentSessions();
            return;
        }

        _completedSession = session;
        _completedMinutes = minutes;
        SessionPathText.Text = $"会议目录：{session.DirectoryPath}";
        _recordingStartedAt = session.StartedAt;
        _recordingEndedAt = session.EndedAt;
        SetRecordingStatus("录音：已载入历史纪要", "#586070");
        UpdateRecordingTimeText();
        SendButton.IsEnabled = HasEnabledDeliveryTargets();
        AppendLog(SendButton.IsEnabled
            ? $"已载入历史纪要：{session.Title}，可点击“发送纪要”重新发送。"
            : $"已载入历史纪要：{session.Title}，但没有启用且配置 webhook 的发送目标。");
    }

    private void OpenSelectedRecentFolder()
    {
        if (RecentSessionsComboBox.SelectedItem is not MeetingSessionSummary summary)
        {
            AppendLog("请先选择一个历史会议。");
            return;
        }

        if (!Directory.Exists(summary.DirectoryPath))
        {
            AppendLog($"打开目录失败：目录不存在（{summary.DirectoryPath}）。");
            RefreshRecentSessions();
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = summary.DirectoryPath,
                UseShellExecute = true
            });
            AppendLog($"已打开会议目录：{summary.DirectoryPath}");
        }
        catch (Exception ex)
        {
            AppendLog($"打开目录失败：{ex.Message}");
        }
    }

    private async Task RetrySelectedFailedDeliveryAsync()
    {
        if (RecentSessionsComboBox.SelectedItem is not MeetingSessionSummary summary)
        {
            AppendLog("请先选择一个历史会议。");
            return;
        }

        if (summary.DeliveryStatus != MeetingDeliveryStatus.Failed)
        {
            AppendLog("当前历史会议没有失败发送记录。");
            return;
        }

        LoadSelectedRecentSession();
        if (_completedSession is null || _completedMinutes is null)
        {
            return;
        }

        var failedTargets = LoadFailedDeliveryTargetNames(_completedSession)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (failedTargets.Count == 0)
        {
            AppendLog("未从 delivery.json 中读取到失败目标名称。");
            return;
        }

        RetryFailedDeliveryButton.IsEnabled = false;
        try
        {
            AppendLog($"准备重试失败目标：{string.Join("、", failedTargets)}");
            await SendMinutesAsync(requireConfirmation: true, failedTargets);
        }
        finally
        {
            RetryFailedDeliveryButton.IsEnabled = true;
            UpdateRecentSelectionState();
        }
    }

    private async Task ReprocessSelectedRecentSessionAsync()
    {
        if (RecentSessionsComboBox.SelectedItem is not MeetingSessionSummary summary)
        {
            AppendLog("请先选择一个历史会议。");
            return;
        }

        var session = _sessionStore.LoadSession(summary.Id);
        if (session is null)
        {
            AppendLog($"重转纪要失败：未找到 metadata.json（{summary.Id}）。");
            RefreshRecentSessions();
            return;
        }

        if (session.AudioFiles.Count == 0)
        {
            AppendLog($"重转纪要失败：{session.Title} 没有可转写的音频文件。");
            return;
        }

        var result = System.Windows.MessageBox.Show(
            $"确认使用现有音频重新转写并覆盖 {session.Title} 的 minutes.md / minutes.docx？",
            "重转纪要",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        ReprocessRecentButton.IsEnabled = false;
        LoadRecentButton.IsEnabled = false;
        SendButton.IsEnabled = false;
        SetRecordingStatus("录音：历史会议重转中", "#B45309");
        try
        {
            SessionPathText.Text = $"会议目录：{session.DirectoryPath}";
            _recordingStartedAt = session.StartedAt;
            _recordingEndedAt = session.EndedAt;
            UpdateRecordingTimeText();
            LogAudioFileHealth(session);

            AppendLog($"重转纪要：开始 ASR 转写 {session.Title}。");
            var transcript = await CreateAsrProvider().TranscribeAsync(session.AudioFiles);
            AppendLog($"重转纪要：ASR 返回 {transcript.Segments.Count} 段文本，开始生成纪要。");
            var minutes = await GenerateMinutesAsync(session, transcript);
            var minutesPath = _sessionStore.SaveMinutes(session, minutes);

            _completedSession = session;
            _completedMinutes = minutes;
            SetRecordingStatus("录音：历史会议重转完成", "#0F7A2A");
            AppendLog($"重转纪要完成：{minutesPath}");
            RefreshRecentSessions();
        }
        catch (Exception ex)
        {
            SetRecordingStatus("录音：历史会议重转失败", "#B42318");
            AppendLog($"重转纪要失败：{ex.Message}");
            System.Windows.MessageBox.Show(ex.Message, "重转纪要失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            UpdateRecentSelectionState();
        }
    }

    private void UpdateRecentSelectionState()
    {
        var summary = RecentSessionsComboBox.SelectedItem as MeetingSessionSummary;
        OpenRecentFolderButton.IsEnabled = summary is not null;
        LoadRecentButton.IsEnabled = summary is { HasMinutes: true };
        ReprocessRecentButton.IsEnabled = summary is not null;
        RetryFailedDeliveryButton.IsEnabled = summary is { HasMinutes: true, DeliveryStatus: MeetingDeliveryStatus.Failed };
        SendButton.IsEnabled = CanSendMinutes(summary);
        RecentPreviewText.Text = summary is null
            ? "纪要预览：-"
            : BuildRecentPreview(summary);
        RecentDetailText.Text = summary is null
            ? "明细：-"
            : BuildRecentDetails(summary);
    }

    private string BuildRecentPreview(MeetingSessionSummary summary)
    {
        var statusText = $"详情：{summary.StartedAt:yyyy-MM-dd HH:mm}；{summary.MeetingType}；发送：{summary.DeliveryStatusText}；音频：{summary.AudioStatusText}";
        if (!string.IsNullOrWhiteSpace(summary.DeliveryFailureReason))
        {
            statusText += $"；失败原因：{summary.DeliveryFailureReason}";
        }

        if (!summary.HasMinutes)
        {
            return $"{statusText}。纪要预览：{summary.Title} 尚未生成 minutes.md。";
        }

        var session = _sessionStore.LoadSession(summary.Id);
        if (session is null)
        {
            return $"{statusText}。纪要预览：{summary.Title} 的 metadata.json 无法读取。";
        }

        var minutes = _sessionStore.LoadMinutes(session);
        if (minutes is null)
        {
            return $"{statusText}。纪要预览：{summary.Title} 的 minutes.md 无法读取。";
        }

        var compact = string.Join(
            " ",
            minutes.Markdown
                .Split([Environment.NewLine, "\n"], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0));
        if (compact.Length > 180)
        {
            compact = compact[..180].TrimEnd() + "...";
        }

        return $"{statusText}。纪要预览：{compact}";
    }

    private string BuildRecentDetails(MeetingSessionSummary summary)
    {
        var details = _sessionStore.LoadDetails(summary.Id);
        if (details is null)
        {
            return "明细：metadata.json 无法读取。";
        }

        var builder = new StringBuilder();
        builder.Append("明细：");
        builder.Append("音频 ");
        if (details.AudioFiles.Count == 0)
        {
            builder.Append("无记录");
        }
        else
        {
            builder.Append(string.Join("；", details.AudioFiles.Select(audio =>
                $"{audio.FileName} {audio.StatusText}")));
        }

        builder.Append("。发送 ");
        if (details.DeliveryRecords.Count == 0)
        {
            builder.Append("无记录");
        }
        else
        {
            builder.Append(string.Join("；", details.DeliveryRecords.Select(record =>
            {
                var error = string.IsNullOrWhiteSpace(record.Error) ? "" : $"，{record.Error}";
                var sentAt = record.SentAt is null ? "" : $"，{record.SentAt:MM-dd HH:mm}";
                return $"{record.AttemptText} {record.TargetName}/{record.Type} {record.StatusText} {record.PartText}{error}{sentAt}";
            })));
        }

        return builder.ToString();
    }

    private static IReadOnlyList<string> LoadFailedDeliveryTargetNames(MeetingSession session)
    {
        var path = Path.Combine(session.DirectoryPath, "delivery.json");
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            var records = JsonSerializer.Deserialize<List<DeliveryRecord>>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? [];
            var latestAttemptId = records
                .Where(item => !string.IsNullOrWhiteSpace(item.AttemptId))
                .OrderByDescending(item => item.SentAt)
                .FirstOrDefault()
                ?.AttemptId;
            return records
                .Where(item => string.IsNullOrWhiteSpace(latestAttemptId) ||
                    string.Equals(item.AttemptId, latestAttemptId, StringComparison.OrdinalIgnoreCase))
                .Where(item => !item.Success)
                .Select(item => item.TargetName)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    protected override async void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _recordingClockTimer.Stop();
        _recorder.StatusChanged -= Recorder_StatusChanged;
        await _recorder.DisposeAsync();
        _httpClient.Dispose();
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
            .OrderByDescending(item => HasMeetingLikeTitle(item.WindowTitle))
            .ThenByDescending(item => !string.IsNullOrWhiteSpace(item.WindowTitle))
            .ThenBy(item => item.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ProcessId)
            .Take(10)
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

    private static bool HasMeetingLikeTitle(string title) =>
        !string.IsNullOrWhiteSpace(title) &&
        (title.Contains("会议", StringComparison.OrdinalIgnoreCase) ||
         title.Contains("共享屏幕", StringComparison.OrdinalIgnoreCase) ||
         title.Contains("邀请成员", StringComparison.OrdinalIgnoreCase));

    private void LogCandidateChanges(MeetingDetectionSnapshot snapshot)
    {
        var candidateText = BuildCandidateText(snapshot);
        if (candidateText == _lastCandidateLogText)
        {
            return;
        }

        _lastCandidateLogText = candidateText;
        if (snapshot.Windows.Count > 0)
        {
            AppendLog($"检测诊断：{candidateText}");
        }
    }

    private static string FormatLifecycleState(MeetingLifecycleState state) =>
        state switch
        {
            MeetingLifecycleState.Active => "会议进行中",
            MeetingLifecycleState.EndingGracePeriod => "疑似会议结束，等待确认",
            _ => "未检测到会议"
        };

    private static string FormatEnabled(bool enabled) => enabled ? "开启" : "关闭";

    private static string FormatSendMode(bool requireReviewBeforeSend) =>
        requireReviewBeforeSend ? "人工确认后发送" : "自动发送";

    private IASRProvider CreateAsrProvider()
    {
        if (_settings.Asr.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase))
        {
            return new OpenAiCompatibleAsrProvider(_httpClient, _settings.Asr);
        }

        if (_settings.Asr.Provider.Equals("aliyun-nls", StringComparison.OrdinalIgnoreCase))
        {
            return new AliyunDashScopeAsrProvider(_httpClient, _settings.Asr);
        }

        if (_settings.Asr.Provider.Equals("volcengine-asr", StringComparison.OrdinalIgnoreCase))
        {
            return new VolcengineAsrProvider(_httpClient, _settings.Asr);
        }

        if (_settings.Asr.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase))
        {
            return new LocalCommandAsrProvider(_settings.Asr);
        }

        var preset = AsrProviderCatalog.Find(_settings.Asr.Provider);
        if (preset is { IsImplemented: false })
        {
            AppendLog($"ASR Provider {preset.DisplayName} 已配置，但当前版本尚未内置真实转写适配器，暂使用占位 ASR。");
        }

        return new PlaceholderAsrProvider();
    }

    private IMinutesGenerator CreateMinutesGenerator()
    {
        if (_settings.Llm.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_settings.Llm.LocalCommand))
        {
            return new NewEnergyMinutesGenerator(new LocalCommandLlmProvider(_settings.Llm), _settings.Llm);
        }

        if (_settings.Llm.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_settings.Llm.ApiKey))
        {
            return new NewEnergyMinutesGenerator(new OpenAiCompatibleLlmProvider(_httpClient, _settings.Llm), _settings.Llm);
        }

        AppendLog("LLM 未配置真实 ApiKey，使用本地模板生成纪要。");
        return new NewEnergyMinutesGenerator(options: _settings.Llm);
    }

    private async Task<MinutesDocument> GenerateMinutesAsync(MeetingSession session, Transcript transcript)
    {
        try
        {
            return await CreateMinutesGenerator().GenerateAsync(session, transcript);
        }
        catch (Exception ex) when (HasExternalMinutesProviderConfigured())
        {
            AppendLog($"LLM 生成失败，已回退本地模板：{ex.Message}");
            return await new NewEnergyMinutesGenerator(options: _settings.Llm).GenerateAsync(session, transcript);
        }
    }

    private bool HasExternalMinutesProviderConfigured() =>
        (_settings.Llm.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_settings.Llm.ApiKey)) ||
        (_settings.Llm.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_settings.Llm.LocalCommand));

    private async Task SendMinutesAsync(bool requireConfirmation, IReadOnlySet<string>? targetNames = null)
    {
        if (_completedSession is null || _completedMinutes is null)
        {
            AppendLog("没有可发送的纪要。");
            SetRecordingStatus("发送：无可发送纪要", "#B42318");
            return;
        }

        var targets = _settings.Delivery.Targets
            .Where(item => item.Enabled && !string.IsNullOrWhiteSpace(item.WebhookUrl))
            .Where(item => targetNames is null || targetNames.Contains(item.Name))
            .ToList();
        if (targets.Count == 0)
        {
            AppendLog(targetNames is null
                ? "没有启用且配置 webhook 的发送目标。"
                : "没有匹配到启用且配置 webhook 的失败发送目标。");
            LogConfigurationDiagnostics(area: "Delivery", minimumLevel: ConfigurationDiagnosticLevel.Info);
            SendButton.IsEnabled = false;
            SetRecordingStatus("发送：无可用目标", "#B42318");
            return;
        }

        var deliveryErrors = ConfigurationDiagnostics.Validate(_settings)
            .Where(item => item.Area == "Delivery" && item.Level == ConfigurationDiagnosticLevel.Error)
            .ToList();
        if (deliveryErrors.Count > 0)
        {
            foreach (var diagnostic in deliveryErrors)
            {
                AppendLog($"配置错误：{diagnostic.Message}");
            }

            SendButton.IsEnabled = true;
            SetRecordingStatus("发送：配置错误", "#B42318");
            return;
        }

        if (requireConfirmation)
        {
            var result = System.Windows.MessageBox.Show(
                targetNames is null
                    ? $"确认发送纪要到 {targets.Count} 个目标？"
                    : $"确认重试发送到 {targets.Count} 个失败目标？",
                "发送纪要",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
            {
                SetRecordingStatus("发送：已取消", "#586070");
                return;
            }
        }

        SendButton.IsEnabled = false;
        SetRecordingStatus("发送：发送中", "#B45309");
        var markdown = BuildDeliveryBriefMarkdown(_completedSession, _completedMinutes, _settings.Delivery.MaxMarkdownCharacters);
        var attachment = BuildWordAttachment(_completedSession, _completedMinutes);
        var records = new List<DeliveryRecord>();
        var attemptId = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss");

        foreach (var target in targets)
        {
            var sender = CreateWebhookSender(target.Type);
            if (sender is null)
            {
                records.Add(DeliveryRecord.Failed(attemptId, target.Name, target.Type, "不支持的发送类型。"));
                AppendLog($"发送失败：{target.Name}（不支持的类型 {target.Type}）");
                continue;
            }

            var message = BuildTargetDeliveryMessage(_completedMinutes.Title, markdown, target);
            var partCount = sender.SupportsFileAttachments ? 2 : 1;
            try
            {
                await sender.SendAsync(target.WebhookUrl, message, target.Secret);
                records.Add(DeliveryRecord.Succeeded(attemptId, target.Name, target.Type, partIndex: 1, partCount: partCount));
                AppendLog($"简介发送成功：{target.Name}");
            }
            catch (Exception ex)
            {
                records.Add(DeliveryRecord.Failed(attemptId, target.Name, target.Type, partIndex: 1, partCount: partCount, ex.Message));
                AppendLog($"简介发送失败：{target.Name} - {ex.Message}");
                continue;
            }

            if (!sender.SupportsFileAttachments)
            {
                AppendLog($"Word attachment skipped: {target.Name} - {target.Type} webhook does not support direct Word upload.");
                continue;
            }

            if (attachment is null)
            {
                const string error = "Word 文件不存在，无法发送附件。";
                records.Add(DeliveryRecord.Failed(attemptId, target.Name, target.Type, partIndex: 2, partCount: 2, error));
                AppendLog($"Word 附件发送失败：{target.Name} - {error}");
                continue;
            }

            if (!sender.SupportsFileAttachments)
            {
                var error = $"{target.Type} 当前配置为自定义 webhook，不支持直接上传 Word 文件；请改用支持文件上传的机器人或补充应用凭证。";
                records.Add(DeliveryRecord.Failed(attemptId, target.Name, target.Type, partIndex: 2, partCount: 2, error));
                AppendLog($"Word 附件发送失败：{target.Name} - {error}");
                continue;
            }

            try
            {
                await sender.SendFileAsync(target.WebhookUrl, attachment, target.Secret);
                records.Add(DeliveryRecord.Succeeded(attemptId, target.Name, target.Type, partIndex: 2, partCount: 2));
                AppendLog($"Word 附件发送成功：{target.Name}");
            }
            catch (Exception ex)
            {
                records.Add(DeliveryRecord.Failed(attemptId, target.Name, target.Type, partIndex: 2, partCount: 2, ex.Message));
                AppendLog($"Word 附件发送失败：{target.Name} - {ex.Message}");
            }
        }

        SaveDeliveryReport(_completedSession, records);
        var hasFailures = records.Any(item => !item.Success);
        SendButton.IsEnabled = hasFailures;
        SetRecordingStatus(hasFailures ? "发送：发送失败" : "发送：发送成功", hasFailures ? "#B42318" : "#0F7A2A");
        RefreshRecentSessions();
    }

    private async Task TestModelConnectionAsync()
    {
        TestModelButton.IsEnabled = false;
        try
        {
            AppendLog("开始测试模型配置。");
            LogConfigurationDiagnostics(area: "ASR", minimumLevel: ConfigurationDiagnosticLevel.Info);
            LogConfigurationDiagnostics(area: "LLM", minimumLevel: ConfigurationDiagnosticLevel.Info);

            if (_settings.Asr.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(_settings.Asr.Endpoint) || string.IsNullOrWhiteSpace(_settings.Asr.ApiKey))
                {
                    AppendLog("ASR 测试：配置不完整，暂不发起请求。");
                }
                else
                {
                    AppendLog("ASR 测试：配置已具备真实转写条件；为避免误上传会议音频，请通过一次短录音验证。");
                }
            }
            else if (_settings.Asr.Provider.Equals("aliyun-nls", StringComparison.OrdinalIgnoreCase) ||
                     _settings.Asr.Provider.Equals("volcengine-asr", StringComparison.OrdinalIgnoreCase) ||
                     _settings.Asr.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase))
            {
                AppendLog("ASR 测试：当前 Provider 已内置真实转写适配器，请用“测试ASR音频”选择短音频验证。");
            }
            else if (AsrProviderCatalog.Find(_settings.Asr.Provider) is { IsImplemented: false } preset)
            {
                AppendLog($"ASR 测试：{preset.DisplayName} 已可保存配置，但当前版本尚未内置真实转写适配器。{preset.Notes}");
            }
            else
            {
                AppendLog("ASR 测试：当前使用占位实现，不会请求真实转写服务。");
            }

            if (_settings.Llm.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(_settings.Llm.LocalCommand))
                {
                    AppendLog("LLM 测试：local-command 缺少 LocalCommand，暂不发起请求。");
                    return;
                }

                using var localTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(_settings.Llm.TimeoutSeconds, 5, 30)));
                var localProvider = new LocalCommandLlmProvider(_settings.Llm);
                var localResponse = await localProvider.CompleteAsync(
                    [
                        new ChatMessage("system", "你是连接测试探针。"),
                        new ChatMessage("user", "请只回复 OK。")
                    ],
                    localTimeout.Token);
                AppendLog($"LLM 测试成功：{CompactLogText(localResponse, 80)}");
                return;
            }

            if (!_settings.Llm.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase))
            {
                AppendLog($"LLM 测试：不支持的 Provider（{_settings.Llm.Provider}），当前会回退本地模板。");
                return;
            }

            if (string.IsNullOrWhiteSpace(_settings.Llm.ApiKey))
            {
                AppendLog("LLM 测试：ApiKey 为空，暂不发起请求。");
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(_settings.Llm.TimeoutSeconds, 5, 30)));
            var provider = new OpenAiCompatibleLlmProvider(_httpClient, _settings.Llm);
            var response = await provider.CompleteAsync(
                [
                    new ChatMessage("system", "你是连接测试探针。"),
                    new ChatMessage("user", "请只回复 OK。")
                ],
                timeout.Token);
            AppendLog($"LLM 测试成功：{CompactLogText(response, 80)}");
        }
        catch (Exception ex)
        {
            AppendLog($"模型测试失败：{ex.Message}");
        }
        finally
        {
            TestModelButton.IsEnabled = true;
        }
    }

    private async Task TestDeliveryTargetsAsync()
    {
        var targets = _settings.Delivery.Targets
            .Where(item => item.Enabled && !string.IsNullOrWhiteSpace(item.WebhookUrl))
            .ToList();
        if (targets.Count == 0)
        {
            AppendLog("测试发送：没有启用且配置 webhook 的发送目标。");
            LogConfigurationDiagnostics(area: "Delivery", minimumLevel: ConfigurationDiagnosticLevel.Info);
            return;
        }

        var deliveryErrors = ConfigurationDiagnostics.Validate(_settings)
            .Where(item => item.Area == "Delivery" && item.Level == ConfigurationDiagnosticLevel.Error)
            .ToList();
        if (deliveryErrors.Count > 0)
        {
            foreach (var diagnostic in deliveryErrors)
            {
                AppendLog($"测试发送配置错误：{diagnostic.Message}");
            }

            return;
        }

        var result = System.Windows.MessageBox.Show(
            $"确认发送测试消息到 {targets.Count} 个目标？",
            "测试发送",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        TestDeliveryButton.IsEnabled = false;
        try
        {
            foreach (var target in targets)
            {
                var sender = CreateWebhookSender(target.Type);
                if (sender is null)
                {
                    AppendLog($"测试发送失败：{target.Name}（不支持的类型 {target.Type}）");
                    continue;
                }

                try
                {
                    var message = BuildTargetDeliveryMessage(
                        "会议纪要连接测试",
                        $"这是一条会议纪要工具连接测试消息。\n\n时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}",
                        target);
                    await sender.SendAsync(target.WebhookUrl, message, target.Secret);
                    AppendLog($"测试发送成功：{target.Name}");
                }
                catch (Exception ex)
                {
                    AppendLog($"测试发送失败：{target.Name} - {ex.Message}");
                }
            }
        }
        finally
        {
            TestDeliveryButton.IsEnabled = true;
        }
    }

    private async Task TestAsrAudioAsync()
    {
        if (!_settings.Asr.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase) &&
            !_settings.Asr.Provider.Equals("aliyun-nls", StringComparison.OrdinalIgnoreCase) &&
            !_settings.Asr.Provider.Equals("volcengine-asr", StringComparison.OrdinalIgnoreCase) &&
            !_settings.Asr.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase))
        {
            var preset = AsrProviderCatalog.Find(_settings.Asr.Provider);
            AppendLog(preset is { IsImplemented: false }
                ? $"ASR 音频测试：{preset.DisplayName} 当前尚未内置真实转写适配器，暂不能直接上传测试音频。{preset.Notes}"
                : "ASR 音频测试：当前使用占位实现，请先将 Asr.Provider 配置为 openai-compatible。");
            return;
        }

        if (_settings.Asr.Provider.Equals("local-command", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(_settings.Asr.LocalCommand))
            {
                AppendLog("ASR 音频测试：LocalCommand 为空，暂不发起本地转写。");
                LogConfigurationDiagnostics(area: "ASR", minimumLevel: ConfigurationDiagnosticLevel.Info);
                return;
            }
        }
        else if (string.IsNullOrWhiteSpace(_settings.Asr.Endpoint) || string.IsNullOrWhiteSpace(_settings.Asr.ApiKey))
        {
            AppendLog("ASR 音频测试：Endpoint 或 ApiKey 为空，暂不发起请求。");
            LogConfigurationDiagnostics(area: "ASR", minimumLevel: ConfigurationDiagnosticLevel.Info);
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择一段短音频测试 ASR",
            Filter = "音频文件|*.wav;*.mp3;*.m4a;*.webm|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        TestAsrAudioButton.IsEnabled = false;
        try
        {
            AppendLog($"ASR 音频测试：开始上传 {Path.GetFileName(dialog.FileName)}，较长音频可能需要几分钟处理...");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            var transcript = await CreateAsrProvider().TranscribeAsync([dialog.FileName], timeout.Token);
            var preview = CompactLogText(
                string.Join(" ", transcript.Segments.Select(item => item.Text)),
                200);
            AppendLog(string.IsNullOrWhiteSpace(preview)
                ? "ASR 音频测试完成：未返回可读文本。"
                : $"ASR 音频测试成功：{preview}");
        }
        catch (Exception ex)
        {
            AppendLog($"ASR 音频测试失败：{ex.Message}");
        }
        finally
        {
            TestAsrAudioButton.IsEnabled = true;
        }
    }

    private void OpenConfigFile()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                AppendLog($"打开配置失败：文件不存在（{_settingsPath}）。");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = _settingsPath,
                UseShellExecute = true
            });
            AppendLog($"已打开配置文件：{_settingsPath}");
        }
        catch (Exception ex)
        {
            AppendLog($"打开配置失败：{ex.Message}");
        }
    }

    private async Task OpenServiceConfigWindowAsync()
    {
        try
        {
            var window = new ServiceConfigWindow(_settings, _settingsPath)
            {
                Owner = this
            };

            if (window.ShowDialog() != true)
            {
                return;
            }

            ApplyServiceSettings(window.UpdatedSettings);
            SaveSettings(_settingsPath, _settings);
            AppendLog("服务配置已保存。后续“测试模型”“测试ASR音频”和发送纪要将使用新配置。");
            LogConfigurationDiagnostics();

            switch (window.RequestedAction)
            {
                case ServiceConfigRequestedAction.SaveAndTestModel:
                    await TestModelConnectionAsync();
                    break;
                case ServiceConfigRequestedAction.SaveAndTestAsr:
                    await TestAsrAudioAsync();
                    break;
                case ServiceConfigRequestedAction.SaveAndTestDelivery:
                    await TestDeliveryTargetsAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"保存服务配置失败：{ex.Message}");
            System.Windows.MessageBox.Show(ex.Message, "保存服务配置失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplyServiceSettings(AppSettings updatedSettings)
    {
        _settings.Asr = updatedSettings.Asr;
        _settings.Llm = updatedSettings.Llm;
        _settings.Delivery = updatedSettings.Delivery;
        _isInitializingControls = true;
        RequireReviewBeforeSendCheckBox.IsChecked = _settings.Delivery.RequireReviewBeforeSend;
        _isInitializingControls = false;
    }

    private void CopyRedactedDiagnostics()
    {
        try
        {
            var diagnostics = ConfigurationDiagnostics.BuildRedactedSummary(_settings, _settingsPath);
            System.Windows.Clipboard.SetText(diagnostics);
            AppendLog("已复制脱敏诊断信息到剪贴板。");
        }
        catch (Exception ex)
        {
            AppendLog($"复制诊断失败：{ex.Message}");
        }
    }

    private void LogRecordingDevices()
    {
        try
        {
            foreach (var line in RecordingDeviceDiagnostics.Describe(_settings.Recording.MicrophoneDeviceName)
                         .Split([Environment.NewLine, "\n"], StringSplitOptions.RemoveEmptyEntries))
            {
                AppendLog(line);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"录音设备诊断失败：{ex.Message}");
        }
    }

    private IWebhookSender? CreateWebhookSender(string type)
    {
        if (type.Equals("dingtalk", StringComparison.OrdinalIgnoreCase))
        {
            return new DingTalkWebhookSender(_httpClient);
        }

        if (type.Equals("feishu", StringComparison.OrdinalIgnoreCase))
        {
            return new FeishuWebhookSender(_httpClient);
        }

        if (type.Equals("wecom", StringComparison.OrdinalIgnoreCase))
        {
            return new WeComWebhookSender(_httpClient);
        }

        return null;
    }

    private static string BuildDeliveryBriefMarkdown(MeetingSession session, MinutesDocument minutes, int maxCharacters)
    {
        var sections = new[]
        {
            ExtractMarkdownSection(minutes.Markdown, "一页摘要"),
            ExtractMarkdownSection(minutes.Markdown, "决议清单"),
            ExtractMarkdownSection(minutes.Markdown, "待办清单")
        };
        var body = string.Join(
            "\n\n",
            sections.Where(item => !string.IsNullOrWhiteSpace(item)));
        if (string.IsNullOrWhiteSpace(body))
        {
            body = DeliveryMessageFormatter.TruncateMarkdown(RemoveLeadingMarkdownTitle(minutes.Markdown), 1200);
        }

        var markdown = $"""
        ## 会议纪要简介

        - 会议名称：{session.Title}
        - 会议类型：{session.MeetingType}
        - 开始时间：{session.StartedAt:yyyy-MM-dd HH:mm:ss}
        - 结束时间：{session.EndedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "未记录"}

        {body}

        完整会议纪要请查看随消息发送的 Word 文件。
        """;

        return DeliveryMessageFormatter.TruncateMarkdown(markdown, maxCharacters);
    }

    private static DeliveryAttachment? BuildWordAttachment(MeetingSession session, MinutesDocument minutes)
    {
        var path = Path.Combine(session.DirectoryPath, "minutes.docx");
        if (!File.Exists(path))
        {
            return null;
        }

        return new DeliveryAttachment(
            path,
            $"{SanitizeFileName(minutes.Title)}.docx",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
    }

    private static string ExtractMarkdownSection(string markdown, string heading)
    {
        var normalized = markdown.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');
        var start = -1;
        for (var index = 0; index < lines.Length; index++)
        {
            var trimmed = lines[index].Trim();
            if (trimmed.StartsWith("## ", StringComparison.Ordinal) &&
                trimmed[3..].Trim().Equals(heading, StringComparison.OrdinalIgnoreCase))
            {
                start = index;
                break;
            }
        }

        if (start < 0)
        {
            return "";
        }

        var end = lines.Length;
        for (var index = start + 1; index < lines.Length; index++)
        {
            if (lines[index].TrimStart().StartsWith("## ", StringComparison.Ordinal))
            {
                end = index;
                break;
            }
        }

        return string.Join('\n', lines[start..end]).Trim();
    }

    private static string RemoveLeadingMarkdownTitle(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
        {
            lines.RemoveAt(0);
        }

        if (lines.Count > 0 && lines[0].TrimStart().StartsWith("# ", StringComparison.Ordinal))
        {
            lines.RemoveAt(0);
        }

        return string.Join('\n', lines).Trim();
    }

    private static string SanitizeFileName(string fileName)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(fileName.Select(ch => invalidChars.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "会议纪要" : sanitized;
    }

    private static DeliveryMessage BuildTargetDeliveryMessage(
        string title,
        string markdown,
        DeliveryTargetOptions target)
    {
        var keyword = target.Keyword?.Trim();
        if (string.IsNullOrWhiteSpace(keyword) ||
            title.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
            markdown.Contains(keyword, StringComparison.OrdinalIgnoreCase))
        {
            return new DeliveryMessage(title, markdown);
        }

        return new DeliveryMessage(
            $"{keyword} - {title}",
            $"**{keyword}**\n\n{markdown}");
    }

    private static void SaveDeliveryReport(MeetingSession session, IReadOnlyList<DeliveryRecord> records)
    {
        var path = Path.Combine(session.DirectoryPath, "delivery.json");
        var existingRecords = LoadDeliveryRecords(path);
        var allRecords = existingRecords.Concat(records).ToList();
        var json = JsonSerializer.Serialize(allRecords, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        File.WriteAllText(path, json);
    }

    private static IReadOnlyList<DeliveryRecord> LoadDeliveryRecords(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<DeliveryRecord>>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private bool HasEnabledDeliveryTargets() =>
        _settings.Delivery.Targets.Any(item => item.Enabled && !string.IsNullOrWhiteSpace(item.WebhookUrl));

    private bool CanSendMinutes(MeetingSessionSummary? selectedSummary) =>
        _currentSession is null &&
        !_isRecordingOperationInProgress &&
        HasEnabledDeliveryTargets() &&
        (_completedMinutes is not null || selectedSummary is { HasMinutes: true });

    private void LogConfigurationDiagnostics(
        string? area = null,
        ConfigurationDiagnosticLevel minimumLevel = ConfigurationDiagnosticLevel.Info)
    {
        foreach (var diagnostic in ConfigurationDiagnostics.Validate(_settings)
                     .Where(item => area is null || item.Area == area)
                     .Where(item => item.Level >= minimumLevel))
        {
            AppendLog($"配置{FormatDiagnosticLevel(diagnostic.Level)}：[{diagnostic.Area}] {diagnostic.Message}");
        }
    }

    private void LogFirstRunGuide()
    {
        var hasRealAsr = _settings.Asr.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_settings.Asr.Endpoint) &&
            !string.IsNullOrWhiteSpace(_settings.Asr.ApiKey);
        var hasRealLlm = _settings.Llm.Provider.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(_settings.Llm.ApiKey);
        var hasDelivery = HasEnabledDeliveryTargets();

        if (hasRealAsr && hasRealLlm && hasDelivery)
        {
            return;
        }

        AppendLog("配置向导：可参考 appsettings.example.json 填写 ASR、LLM 和群机器人 webhook。");
        AppendLog("配置向导：先点击“测试模型”“测试发送”，再开启自动录音或自动发送。");
    }

    private static string CompactLogText(string text, int maxLength)
    {
        var compact = string.Join(
            " ",
            text.Split([Environment.NewLine, "\n"], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0));
        return compact.Length <= maxLength ? compact : compact[..maxLength].TrimEnd() + "...";
    }

    private static string FormatDiagnosticLevel(ConfigurationDiagnosticLevel level) =>
        level switch
        {
            ConfigurationDiagnosticLevel.Error => "错误",
            ConfigurationDiagnosticLevel.Warning => "警告",
            _ => "提示"
        };

    private sealed record DeliveryRecord(
        string? AttemptId,
        string TargetName,
        string Type,
        bool Success,
        int PartIndex,
        int PartCount,
        string? Error,
        DateTimeOffset SentAt)
    {
        public static DeliveryRecord Succeeded(string attemptId, string targetName, string type, int partIndex = 1, int partCount = 1) =>
            new(attemptId, targetName, type, true, partIndex, partCount, null, DateTimeOffset.Now);

        public static DeliveryRecord Failed(string attemptId, string targetName, string type, string error) =>
            new(attemptId, targetName, type, false, 1, 1, error, DateTimeOffset.Now);

        public static DeliveryRecord Failed(string attemptId, string targetName, string type, int partIndex, int partCount, string error) =>
            new(attemptId, targetName, type, false, partIndex, partCount, error, DateTimeOffset.Now);
    }

    private sealed record WavInfo(
        TimeSpan Duration,
        uint SampleRate,
        ushort Channels,
        ushort BitsPerSample);

    private static AppSettings LoadSettings(out string settingsPath)
    {
        var baseSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(baseSettingsPath))
        {
            settingsPath = baseSettingsPath;
            return ReadSettings(settingsPath);
        }

        var baseExamplePath = Path.Combine(AppContext.BaseDirectory, "appsettings.example.json");
        if (File.Exists(baseExamplePath))
        {
            File.Copy(baseExamplePath, baseSettingsPath);
            settingsPath = baseSettingsPath;
            return ReadSettings(settingsPath);
        }

        var sourceSettingsPath = Path.Combine(Directory.GetCurrentDirectory(), "src", "MeetingMinutes.App", "appsettings.json");
        if (File.Exists(sourceSettingsPath))
        {
            settingsPath = sourceSettingsPath;
            return ReadSettings(settingsPath);
        }

        var sourceExamplePath = Path.Combine(Directory.GetCurrentDirectory(), "src", "MeetingMinutes.App", "appsettings.example.json");
        if (File.Exists(sourceExamplePath))
        {
            File.Copy(sourceExamplePath, sourceSettingsPath);
            settingsPath = sourceSettingsPath;
            return ReadSettings(settingsPath);
        }

        settingsPath = baseSettingsPath;
        return new AppSettings();
    }

    private static AppSettings ReadSettings(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? new AppSettings();
    }

    private static void SaveSettings(string path, AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        File.WriteAllText(path, json);
    }

    private interface IRecorderAdapter : IAsyncDisposable
    {
        event EventHandler<RecordingStatusChangedEventArgs>? StatusChanged;

        bool IsRecording { get; }
        IReadOnlyList<string> Warnings { get; }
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

        public event EventHandler<RecordingStatusChangedEventArgs>? StatusChanged
        {
            add => _recorder.StatusChanged += value;
            remove => _recorder.StatusChanged -= value;
        }

        public bool IsRecording => _recorder.IsRecording;
        public IReadOnlyList<string> Warnings => _recorder.Warnings;
        public Task StartAsync(MeetingSession session) => _recorder.StartAsync(session);
        public Task StopAsync() => _recorder.StopAsync();
        public ValueTask DisposeAsync() => _recorder.DisposeAsync();
    }
}
