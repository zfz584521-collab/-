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

    public WasapiAudioRecorder(bool recordSystemAudio = true, bool recordMicrophone = true)
    {
        _recordSystemAudio = recordSystemAudio;
        _recordMicrophone = recordMicrophone;
    }

    public bool IsRecording { get; private set; }

    public Task StartAsync(MeetingSession session, CancellationToken cancellationToken = default)
    {
        if (IsRecording)
        {
            return Task.CompletedTask;
        }

        var audioDirectory = Path.Combine(session.DirectoryPath, "audio");
        Directory.CreateDirectory(audioDirectory);

        if (_recordSystemAudio)
        {
            var systemPath = Path.Combine(audioDirectory, "system.wav");
            _systemCapture = new WasapiLoopbackCapture();
            _systemWriter = new WaveFileWriter(systemPath, _systemCapture.WaveFormat);
            _systemCapture.DataAvailable += (_, args) =>
            {
                _systemWriter?.Write(args.Buffer, 0, args.BytesRecorded);
                _systemWriter?.Flush();
            };
            _systemCapture.StartRecording();
            session.AudioFiles.Add(systemPath);
        }

        if (_recordMicrophone)
        {
            var micPath = Path.Combine(audioDirectory, "microphone.wav");
            _microphoneCapture = new WaveInEvent();
            _microphoneWriter = new WaveFileWriter(micPath, _microphoneCapture.WaveFormat);
            _microphoneCapture.DataAvailable += (_, args) =>
            {
                _microphoneWriter?.Write(args.Buffer, 0, args.BytesRecorded);
                _microphoneWriter?.Flush();
            };
            _microphoneCapture.StartRecording();
            session.AudioFiles.Add(micPath);
        }

        IsRecording = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!IsRecording)
        {
            return Task.CompletedTask;
        }

        _systemCapture?.StopRecording();
        _microphoneCapture?.StopRecording();
        DisposeCaptures();
        IsRecording = false;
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
}

