using MeetingMinutes.Core.Meetings;
using MeetingMinutes.Core.Recording;
using NAudio.Wave;

namespace MeetingMinutes.Infrastructure.Recording;

public sealed class WasapiAudioRecorder : IRecorder
{
    private WasapiLoopbackCapture? _systemCapture;
    private WaveInEvent? _microphoneCapture;
    private WaveFileWriter? _systemWriter;
    private WaveFileWriter? _microphoneWriter;
    private readonly bool _recordSystemAudio;
    private readonly bool _recordMicrophone;
    private readonly string? _microphoneDeviceName;
    private readonly List<string> _warnings = [];
    private readonly object _syncRoot = new();
    private MeetingSession? _currentSession;
    private string? _audioDirectory;
    private int _systemSegmentIndex;
    private int _microphoneSegmentIndex;
    private bool _isStopping;

    public WasapiAudioRecorder(
        bool recordSystemAudio = true,
        bool recordMicrophone = true,
        string? microphoneDeviceName = null)
    {
        _recordSystemAudio = recordSystemAudio;
        _recordMicrophone = recordMicrophone;
        _microphoneDeviceName = microphoneDeviceName;
    }

    public event EventHandler<RecordingStatusChangedEventArgs>? StatusChanged;

    public bool IsRecording { get; private set; }
    public IReadOnlyList<string> Warnings => _warnings;

    public Task StartAsync(MeetingSession session, CancellationToken cancellationToken = default)
    {
        if (IsRecording)
        {
            return Task.CompletedTask;
        }

        _warnings.Clear();
        _currentSession = session;
        _audioDirectory = Path.Combine(session.DirectoryPath, "audio");
        _systemSegmentIndex = 0;
        _microphoneSegmentIndex = 0;
        Directory.CreateDirectory(_audioDirectory);

        if (_recordSystemAudio)
        {
            TryStartSystemAudio(session, _audioDirectory);
        }

        if (_recordMicrophone)
        {
            TryStartMicrophone(session, _audioDirectory);
        }

        if (_systemCapture is null && _microphoneCapture is null)
        {
            DisposeCaptures();
            _currentSession = null;
            _audioDirectory = null;
            throw new InvalidOperationException("录音启动失败：系统声和麦克风都无法捕获。请检查音频设备权限、默认播放设备和麦克风连接。");
        }

        IsRecording = true;
        return Task.CompletedTask;
    }

    private bool TryStartSystemAudio(MeetingSession session, string audioDirectory)
    {
        try
        {
            var systemPath = CreateSegmentPath(audioDirectory, "system", ref _systemSegmentIndex);
            _systemCapture = new WasapiLoopbackCapture();
            _systemWriter = new WaveFileWriter(systemPath, _systemCapture.WaveFormat);
            _systemCapture.DataAvailable += (_, args) =>
            {
                _systemWriter?.Write(args.Buffer, 0, args.BytesRecorded);
                _systemWriter?.Flush();
            };
            _systemCapture.RecordingStopped += (_, args) =>
            {
                if (args.Exception is not null)
                {
                    HandleTrackStopped("系统声", args.Exception, TrackKind.SystemAudio);
                }
            };
            _systemCapture.StartRecording();
            session.AudioFiles.Add(systemPath);
            return true;
        }
        catch (Exception ex)
        {
            _warnings.Add($"系统声捕获不可用：{ex.Message}");
            _systemWriter?.Dispose();
            _systemCapture?.Dispose();
            _systemWriter = null;
            _systemCapture = null;
            return false;
        }
    }

    private bool TryStartMicrophone(MeetingSession session, string audioDirectory)
    {
        try
        {
            if (WaveInEvent.DeviceCount <= 0)
            {
                _warnings.Add("麦克风捕获不可用：未发现可用的麦克风输入设备。");
                return false;
            }

            var micPath = CreateSegmentPath(audioDirectory, "microphone", ref _microphoneSegmentIndex);
            _microphoneCapture = new WaveInEvent
            {
                DeviceNumber = ResolveMicrophoneDeviceNumber()
            };
            _microphoneWriter = new WaveFileWriter(micPath, _microphoneCapture.WaveFormat);
            _microphoneCapture.DataAvailable += (_, args) =>
            {
                _microphoneWriter?.Write(args.Buffer, 0, args.BytesRecorded);
                _microphoneWriter?.Flush();
            };
            _microphoneCapture.RecordingStopped += (_, args) =>
            {
                if (args.Exception is not null)
                {
                    HandleTrackStopped("麦克风", args.Exception, TrackKind.Microphone);
                }
            };
            _microphoneCapture.StartRecording();
            session.AudioFiles.Add(micPath);
            return true;
        }
        catch (Exception ex)
        {
            _warnings.Add($"麦克风捕获不可用：{ex.Message}");
            _microphoneWriter?.Dispose();
            _microphoneCapture?.Dispose();
            _microphoneWriter = null;
            _microphoneCapture = null;
            return false;
        }
    }

    private int ResolveMicrophoneDeviceNumber()
    {
        if (string.IsNullOrWhiteSpace(_microphoneDeviceName))
        {
            return 0;
        }

        for (var index = 0; index < WaveInEvent.DeviceCount; index++)
        {
            var capabilities = WaveInEvent.GetCapabilities(index);
            if (capabilities.ProductName.Contains(_microphoneDeviceName, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        _warnings.Add($"未找到配置的麦克风“{_microphoneDeviceName}”，已改用默认麦克风。");
        return 0;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!IsRecording)
        {
            DisposeCaptures();
            _currentSession = null;
            _audioDirectory = null;
            return Task.CompletedTask;
        }

        _isStopping = true;
        try
        {
            _systemCapture?.StopRecording();
            _microphoneCapture?.StopRecording();
            DisposeCaptures();
            IsRecording = false;
            OnStatusChanged("录音已停止。");
        }
        finally
        {
            _isStopping = false;
            _currentSession = null;
            _audioDirectory = null;
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        DisposeCaptures();
    }

    private void DisposeCaptures()
    {
        _systemWriter?.Dispose();
        _systemCapture?.Dispose();
        _microphoneWriter?.Dispose();
        _microphoneCapture?.Dispose();

        _systemWriter = null;
        _systemCapture = null;
        _microphoneWriter = null;
        _microphoneCapture = null;
    }

    private void HandleTrackStopped(string trackName, Exception exception, TrackKind trackKind)
    {
        var message = $"{trackName}录音中断：{exception.Message}";
        MeetingSession? session;
        string? audioDirectory;
        var shouldTryRecover = false;

        lock (_syncRoot)
        {
            _warnings.Add(message);

            if (trackKind == TrackKind.SystemAudio)
            {
                _systemWriter?.Dispose();
                _systemCapture?.Dispose();
                _systemWriter = null;
                _systemCapture = null;
            }
            else
            {
                _microphoneWriter?.Dispose();
                _microphoneCapture?.Dispose();
                _microphoneWriter = null;
                _microphoneCapture = null;
            }

            session = _currentSession;
            audioDirectory = _audioDirectory;
            shouldTryRecover = !_isStopping && IsRecording && session is not null && audioDirectory is not null;
        }

        if (!shouldTryRecover || session is null || audioDirectory is null)
        {
            OnStatusChanged($"录音提示：{message}");
            return;
        }

        OnStatusChanged($"录音提示：{message}，正在尝试重新打开{trackName}轨道。");

        var recovered = trackKind == TrackKind.SystemAudio
            ? TryStartSystemAudio(session, audioDirectory)
            : TryStartMicrophone(session, audioDirectory);

        if (recovered)
        {
            OnStatusChanged($"{trackName}录音已恢复，后续音频将写入新的分段文件。");
            return;
        }

        var hasActiveTrack = false;
        var stoppedCompletely = false;
        lock (_syncRoot)
        {
            hasActiveTrack = _systemCapture is not null || _microphoneCapture is not null;
            if (!hasActiveTrack && IsRecording)
            {
                IsRecording = false;
                stoppedCompletely = true;
            }
        }

        OnStatusChanged(hasActiveTrack
            ? $"{trackName}录音暂未恢复，其他录音轨道仍在继续。"
            : $"{trackName}录音暂未恢复，当前没有可用录音轨道。");

        if (stoppedCompletely)
        {
            OnStatusChanged("所有录音轨道均已中断，请检查设备后停止本次录音并生成纪要。");
        }
    }

    private void OnStatusChanged(string message) =>
        StatusChanged?.Invoke(this, new RecordingStatusChangedEventArgs(IsRecording, message));

    private static string CreateSegmentPath(string audioDirectory, string baseName, ref int segmentIndex)
    {
        segmentIndex++;
        var fileName = segmentIndex == 1
            ? $"{baseName}.wav"
            : $"{baseName}-{segmentIndex}.wav";

        return Path.Combine(audioDirectory, fileName);
    }

    private enum TrackKind
    {
        SystemAudio,
        Microphone
    }
}
