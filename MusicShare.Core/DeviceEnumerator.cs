namespace MusicShare.Core;

using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using MusicShare.Common;

/// <summary>
/// 音频设备信息
/// </summary>
public class AudioDeviceInfo
{
    public string DeviceId { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string DeviceFriendlyName { get; set; } = "";
    public bool IsDefault { get; set; }
    public DataFlow Flow { get; set; }

    /// <summary>
    /// 用户友好的显示名 — 自动将 VB-Cable/VAIO 等设备名翻译成中文用途标注
    /// </summary>
    public string DisplayName
    {
        get
        {
            var name = FriendlyName;

            // VoiceMeeter VAIO 设备
            if (name.Contains("VoiceMeeter") && name.Contains("Input"))
                return $"🎶 音乐混音出口 — {name}（把混音输出到此处，游戏语音选对应的 Output 端）";
            if (name.Contains("VoiceMeeter") && name.Contains("Output"))
                return $"🎶 音乐混音出口 (录音端) — {name}";
            if (name.Contains("VoiceMeeter"))
                return $"🎶 Voicemeeter — {name}";

            // VB-Cable 设备（录音端点用 Output，播放端点用 Input）
            if (name.Contains("CABLE") && name.Contains("Output"))
                return $"📥 音乐捕获 (无损) — {name}（从录音端点直通捕获，不经音频引擎）";
            if (name.Contains("CABLE") && name.Contains("Input") && !name.Contains("In 16ch"))
                return $"📥 音乐路由目标 — {name}（把音乐 App 的音频路由到此设备）";
            if (name.Contains("CABLE"))
                return $"📥 VB-Cable — {name}";

            // 默认设备标记
            if (IsDefault)
                return $"🔊 {name}（系统默认）";

            return name;
        }
    }

    public override string ToString() => DisplayName;
}

/// <summary>
/// 系统音频设备枚举器
/// </summary>
public static class DeviceEnumerator
{
    /// <summary>
    /// 获取所有输出设备（播放设备）
    /// </summary>
    public static List<AudioDeviceInfo> GetOutputDevices()
    {
        var devices = new List<AudioDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                devices.Add(new AudioDeviceInfo
                {
                    DeviceId = device.ID,
                    FriendlyName = device.FriendlyName,
                    DeviceFriendlyName = device.DeviceFriendlyName,
                    IsDefault = device.ID == defaultDevice?.ID,
                    Flow = DataFlow.Render
                });
            }

            Logger.Info($"找到 {devices.Count} 个输出设备");
        }
        catch (Exception ex)
        {
            Logger.Error($"枚举输出设备失败: {ex.Message}");
        }

        return devices;
    }

    /// <summary>
    /// 获取所有输入设备（录音设备，包括麦克风）
    /// </summary>
    public static List<AudioDeviceInfo> GetInputDevices()
    {
        var devices = new List<AudioDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();

            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                devices.Add(new AudioDeviceInfo
                {
                    DeviceId = device.ID,
                    FriendlyName = device.FriendlyName,
                    DeviceFriendlyName = device.DeviceFriendlyName,
                    IsDefault = false,
                    Flow = DataFlow.Capture
                });
            }

            Logger.Info($"找到 {devices.Count} 个输入设备");
        }
        catch (Exception ex)
        {
            Logger.Error($"枚举输入设备失败: {ex.Message}");
        }

        return devices;
    }

    /// <summary>
    /// 查找VB-Cable设备（CABLE Input）
    /// </summary>
    public static AudioDeviceInfo? FindVBCableInput()
    {
        var outputs = GetOutputDevices();
        return outputs.FirstOrDefault(d =>
            d.FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
            d.FriendlyName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 查找VB-Cable输出设备（CABLE Output，游戏语音应选这个）
    /// </summary>
    public static AudioDeviceInfo? FindVBCableOutput()
    {
        var inputs = GetInputDevices();
        return inputs.FirstOrDefault(d =>
            d.FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
            d.FriendlyName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 获取当前正在播放音频的会话（用于捕获音乐App）
    /// </summary>
    public static List<AudioSessionInfo> GetActiveAudioSessions()
    {
        var sessions = new List<AudioSessionInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            if (defaultDevice != null)
            {
                var sessionManager = defaultDevice.AudioSessionManager;
                var sessions2 = sessionManager.Sessions;

                for (int i = 0; i < sessions2.Count; i++)
                {
                    var session = sessions2[i];
                    var state = session.State;
                    // 包含 Active 和 Inactive 会话，排除已过期的
                    if (state == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive ||
                        state == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateInactive)
                    {
                        sessions.Add(new AudioSessionInfo
                        {
                            ProcessId = (uint)session.GetProcessID,
                            ProcessName = GetProcessName((uint)session.GetProcessID)
                        });
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"获取音频会话失败: {ex.Message}");
        }

        return sessions;
    }

    private static string GetProcessName(uint processId)
    {
        try
        {
            var process = System.Diagnostics.Process.GetProcessById((int)processId);
            return process.ProcessName + ".exe";
        }
        catch
        {
            return $"PID_{processId}";
        }
    }
}

    /// <summary>
    /// 音频会话信息
    /// </summary>
    public class AudioSessionInfo
    {
        public uint ProcessId { get; set; }
        public string ProcessName { get; set; } = "";

        public override string ToString() => ProcessName;
    }
