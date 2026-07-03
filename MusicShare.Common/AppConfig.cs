namespace MusicShare.Common;

using System;
using System.IO;
using System.Text.Json;

/// <summary>
/// 应用配置管理
/// </summary>
public class AppConfig
{
    private static readonly string ConfigPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "MusicShare", "config.json");

    private static AppConfig? _instance;
    public static AppConfig Instance => _instance ??= Load();

    public string MusicAppProcess { get; set; } = "";
    public string MicDeviceId { get; set; } = "";
    public string OutputDeviceId { get; set; } = "";
    public float MusicVolume { get; set; } = 0.8f;
    public float MicVolume { get; set; } = 1.0f;
    public bool AutoStart { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;

    private AppConfig() { }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(ConfigPath)!;
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }
        catch (Exception ex)
        {
            Logger.Error($"保存配置失败: {ex.Message}");
        }
    }

    private static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var config = JsonSerializer.Deserialize<AppConfig>(json);
                if (config != null)
                    return config;
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"加载配置失败: {ex.Message}");
        }

        return new AppConfig();
    }
}
