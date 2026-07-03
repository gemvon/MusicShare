namespace MusicShare.Common;

/// <summary>
/// 音频格式常量
/// </summary>
public static class AudioConstants
{
    /// <summary>
    /// 采样率：48kHz（游戏语音标准）
    /// </summary>
    public const int SampleRate = 48000;

    /// <summary>
    /// 位深度：16bit
    /// </summary>
    public const int BitDepth = 16;

    /// <summary>
    /// 声道数：立体声
    /// </summary>
    public const int Channels = 2;

    /// <summary>
    /// 每帧字节数
    /// </summary>
    public static int FrameSize => Channels * BitDepth / 8;

    /// <summary>
    /// 缓冲区大小（毫秒），20ms对应960帧
    /// </summary>
    public const int BufferMs = 20;

    /// <summary>
    /// 缓冲区采样数（20ms @ 48kHz）
    /// </summary>
    public static int BufferSamples => SampleRate * BufferMs / 1000;

    /// <summary>
    /// 缓冲区字节数
    /// </summary>
    public static int BufferBytes => BufferSamples * FrameSize;
}

/// <summary>
/// 配置键名常量
/// </summary>
public static class ConfigKeys
{
    public const string MusicAppProcess = "MusicAppProcess";
    public const string MicDeviceId = "MicDeviceId";
    public const string OutputDeviceId = "OutputDeviceId";
    public const string MusicVolume = "MusicVolume";
    public const string MicVolume = "MicVolume";
    public const string AutoStart = "AutoStart";
    public const string MinimizeToTray = "MinimizeToTray";
}

/// <summary>
/// 引擎状态
/// </summary>
public enum EngineState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Error
}
