namespace MusicShare.Core;

using System;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using MusicShare.Common;

/// <summary>
/// 音乐音频捕获器（使用WASAPI Loopback捕获系统播放音频）
/// </summary>
public class MusicCapture : IDisposable
{
    private WasapiLoopbackCapture? _capture;
    private MMDevice? _device;
    private float _volume = 0.8f;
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
    /// 开始捕获（使用默认播放设备）
    /// </summary>
    public bool Start()
    {
        if (IsRunning)
            return true;

        try
        {
            var enumerator = new MMDeviceEnumerator();
            _device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            _capture = new WasapiLoopbackCapture(_device);
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            _capture.StartRecording();
            IsRunning = true;

            Logger.Info($"音乐捕获已启动，设备: {_device.FriendlyName}");
            Logger.Info($"格式: {_capture.WaveFormat}");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error($"启动音乐捕获失败: {ex.Message}");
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
            Logger.Info("音乐捕获已停止");
        }
        catch (Exception ex)
        {
            Logger.Error($"停止音乐捕获失败: {ex.Message}");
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
            // 音量=1.0，直接复制
            Buffer.BlockCopy(e.Buffer, 0, output, 0, e.BytesRecorded);
        }
        else
        {
            // 应用音量
            ApplyVolume(e.Buffer, output, e.BytesRecorded, _volume);
        }

        DataAvailable?.Invoke(output);
    }

    private void OnRecordingStopped(object? sender, NAudio.Wave.StoppedEventArgs e)
    {
        IsRunning = false;
        if (e.Exception != null)
        {
            Logger.Error($"音乐捕获异常停止: {e.Exception.Message}");
        }
    }

    /// <summary>
    /// 应用音量控制（16bit PCM）——公共静态方法，供其他类调用
    /// </summary>
    public static void ApplyVolume(byte[] input, byte[] output, int bytesCount, float volume)
    {
        var samples = bytesCount / 2;
        for (int i = 0; i < samples; i++)
        {
            var sample = BitConverter.ToInt16(input, i * 2);
            var scaled = (int)(sample * volume);
            scaled = Math.Clamp(scaled, short.MinValue, short.MaxValue);
            var bytes = BitConverter.GetBytes((short)scaled);
            output[i * 2] = bytes[0];
            output[i * 2 + 1] = bytes[1];
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
