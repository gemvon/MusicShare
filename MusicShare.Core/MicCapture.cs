namespace MusicShare.Core;

using System;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using MusicShare.Common;

/// <summary>
/// 麦克风音频捕获器
/// </summary>
public class MicCapture : IDisposable
{
    private WasapiCapture? _capture;
    private MMDevice? _device;
    private float _volume = 1.0f;
    private bool _isRunning;

    /// <summary>
    /// 音频数据到达事件（PCM 16bit stereo）
    /// </summary>
    public event Action<byte[]>? DataAvailable;

    /// <summary>
    /// 捕获状态变化事件
    /// </summary>
    public event Action<bool>? StateChanged;

    /// <summary>
    /// 是否正在运行
    /// </summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (_isRunning != value)
            {
                _isRunning = value;
                StateChanged?.Invoke(value);
            }
        }
    }

    /// <summary>
    /// 音量（0.0 ~ 1.0）
    /// </summary>
    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>
    /// 开始捕获（使用指定设备或默认麦克风）
    /// </summary>
    public bool Start(string? deviceId = null)
    {
        if (IsRunning)
            return true;

        try
        {
            var enumerator = new MMDeviceEnumerator();

            if (!string.IsNullOrEmpty(deviceId))
            {
                // 查找指定设备
                foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                {
                    if (dev.ID == deviceId)
                    {
                        _device = dev;
                        break;
                    }
                    dev.Dispose();
                }
            }

            if (_device == null)
            {
                // 使用默认麦克风
                _device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            }

            _capture = new WasapiCapture(_device);
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            _capture.StartRecording();
            IsRunning = true;

            Logger.Info($"麦克风捕获已启动，设备: {_device.FriendlyName}");
            Logger.Info($"格式: {_capture.WaveFormat}");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"启动麦克风捕获失败: {ex.Message}");
            Stop();
            return false;
        }
    }

    /// <summary>
    /// 停止捕获
    /// </summary>
    public void Stop()
    {
        if (!IsRunning)
            return;

        try
        {
            if (_capture != null)
            {
                _capture.StopRecording();
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                _capture.Dispose();
                _capture = null;
            }

            _device?.Dispose();
            _device = null;

            IsRunning = false;
            Logger.Info("麦克风捕获已停止");
        }
        catch (Exception ex)
        {
            Logger.Error($"停止麦克风捕获失败: {ex.Message}");
        }
    }

    private void OnDataAvailable(object? sender, NAudio.Wave.WaveInEventArgs e)
    {
        if (e.BytesRecorded == 0)
            return;

        // 应用音量控制
        var output = new byte[e.BytesRecorded];
        if (Math.Abs(_volume - 1.0f) < 0.001f)
        {
            Buffer.BlockCopy(e.Buffer, 0, output, 0, e.BytesRecorded);
        }
        else
        {
            MusicCapture.ApplyVolume(e.Buffer, output, e.BytesRecorded, _volume);
        }

        DataAvailable?.Invoke(output);
    }

    private void OnRecordingStopped(object? sender, NAudio.Wave.StoppedEventArgs e)
    {
        IsRunning = false;
        if (e.Exception != null)
        {
            Logger.Error($"麦克风捕获异常停止: {e.Exception.Message}");
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
