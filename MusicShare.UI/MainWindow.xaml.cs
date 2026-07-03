using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MusicShare.Core;

namespace MusicShare.UI
{
    public partial class MainWindow : Window
    {
        private AudioMixer? _mixer;
        private bool _isRunning = false;
        private DispatcherTimer? _waveformTimer;
        private readonly StringBuilder _logBuilder = new StringBuilder();
        private const int MaxLogLines = 500;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            LoadCaptureDevices();
            LoadOutputDevices();
            LoadMicDevices();
            UpdateStatus(false);

            _waveformTimer = new DispatcherTimer();
            _waveformTimer.Interval = TimeSpan.FromMilliseconds(33);
            _waveformTimer.Tick += (s, args) => DrawWaveforms();
            _waveformTimer.Start();

            Log("INFO", "MusicShare 已启动");
            Log("INFO", "使用步骤：①②③④ 按序号操作 → 点击开始分享");
        }

        // ── 设备加载 ──────────────────────────
        private string? _lastSelectedCaptureId = null;

        private void LoadCaptureDevices()
        {
            // ✅ 无损：从录音端点捕获（CABLE Output），而不是从播放端点做 Loopback
            // 虚拟声卡驱动内部直通：CABLE Input(播放) → CABLE Output(录音)，不经 Windows 音频引擎
            var allDevices = DeviceEnumerator.GetInputDevices().ToList();
            var virtualDevices = allDevices.Where(d =>
                d.FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
                d.FriendlyName.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)
            ).ToList();

            if (virtualDevices.Count == 0)
            {
                virtualDevices = allDevices;
            }

            CmbCaptureDevice.ItemsSource = virtualDevices;
            CmbCaptureDevice.DisplayMemberPath = "DisplayName";

            if (virtualDevices.Any())
                CmbCaptureDevice.SelectedIndex = 0;

            _lastSelectedCaptureId = (CmbCaptureDevice.SelectedItem as AudioDeviceInfo)?.DeviceId;
            CmbCaptureDevice.SelectionChanged += (s, e) =>
            {
                _lastSelectedCaptureId = (CmbCaptureDevice.SelectedItem as AudioDeviceInfo)?.DeviceId;
                ValidateDeviceSelection();
            };
        }

        private void LoadOutputDevices()
        {
            var allDevices = DeviceEnumerator.GetOutputDevices().ToList();
            // 只保留混音输出设备（VoiceMeeter），过滤掉音乐捕获设备
            var virtualDevices = allDevices.Where(d =>
                d.FriendlyName.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase) ||
                d.FriendlyName.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase)
            ).ToList();

            if (virtualDevices.Count == 0)
            {
                virtualDevices = allDevices;
            }

            CmbOutputDevice.ItemsSource = virtualDevices;
            CmbOutputDevice.DisplayMemberPath = "DisplayName";

            if (virtualDevices.Any())
            {
                var captureId = (CmbCaptureDevice.SelectedItem as AudioDeviceInfo)?.DeviceId;

                // 优先选另一个虚拟设备（排除捕获设备，防止回环）
                var otherVirtual = virtualDevices.FirstOrDefault(d => d.DeviceId != captureId);
                if (otherVirtual != null)
                    CmbOutputDevice.SelectedItem = otherVirtual;
                else if (virtualDevices.Count >= 2)
                    CmbOutputDevice.SelectedItem = virtualDevices[1];
                else
                    CmbOutputDevice.SelectedItem = virtualDevices[0];
            }

            CmbOutputDevice.SelectionChanged += (s, e) => ValidateDeviceSelection();
            ValidateDeviceSelection();
        }

        private void LoadMicDevices()
        {
            int count = NAudio.Wave.WaveInEvent.DeviceCount;
            var items = new List<string>();
            for (int i = 0; i < count; i++)
            {
                string name = NAudio.Wave.WaveInEvent.GetCapabilities(i).ProductName;
                // 过滤掉虚拟音频设备，只保留物理麦克风
                if (name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                    continue;
                items.Add(name);
            }
            CmbMicDevice.ItemsSource = items;
            if (items.Any())
                CmbMicDevice.SelectedIndex = 0;
        }

        // ── 设置按钮 ──────────────────────────
        private void BtnRouteBefore_Click(object sender, RoutedEventArgs e)
        {
            OpenSoundSettings();
            Log("INFO", "请在打开的设置页中，把音乐 App 的输出改为 👉 📥 音乐捕获 设备");
            Log("INFO", "（如 CABLE Input / VB-Audio Virtual Cable）");
        }

        private void BtnRouteAfter_Click(object sender, RoutedEventArgs e)
        {
            OpenSoundSettings();
            Log("INFO", "请在打开的设置页中，把音乐 App 的输出恢复为默认设备");
        }

        private void OpenSoundSettings()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "ms-settings:apps-volume",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Log("ERROR", $"无法打开设置: {ex.Message}");
            }
        }

        // ── 设备冲突检测 ──────────────────────────
        private void ValidateDeviceSelection()
        {
            var captureId = (CmbCaptureDevice.SelectedItem as AudioDeviceInfo)?.DeviceId;
            var outputId = (CmbOutputDevice.SelectedItem as AudioDeviceInfo)?.DeviceId;

            if (!string.IsNullOrEmpty(captureId) && captureId == outputId)
            {
                BtnStart.IsEnabled = false;
                Log("WARN", "⚠ 捕获设备和输出设备相同！会导致音频回环/重音，请选择不同的设备");
                Log("WARN", "💡 建议方案：捕获用 CABLE，输出用 VoiceMeeter（或反过来）");
            }
            else
            {
                BtnStart.IsEnabled = true;
            }
        }

        // ── 音量滑块 ──────────────────────────
        private void SliderMusicVolume_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (LblMusicVolume != null)
                LblMusicVolume.Text = $"{(int)SliderMusicVolume.Value}%";
            if (_mixer != null)
                _mixer.MusicVolume = (float)(SliderMusicVolume.Value / 100.0);
        }

        private void SliderMicVolume_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (LblMicVolume != null)
                LblMicVolume.Text = $"{(int)SliderMicVolume.Value}%";
            if (_mixer != null)
                _mixer.MicVolume = (float)(SliderMicVolume.Value / 100.0);
        }

        // ── 本地监听 ──────────────────────────
        private void ChkMonitorEnabled_Changed(object sender, RoutedEventArgs e)
        {
            bool enabled = ChkMonitorEnabled.IsChecked == true;
            if (SliderMonitorVolume != null)
                SliderMonitorVolume.IsEnabled = enabled;
            if (_mixer != null)
                _mixer.MonitorEnabled = enabled;
        }

        private void SliderMonitorVolume_ValueChanged(object sender,
            RoutedPropertyChangedEventArgs<double> e)
        {
            if (LblMonitorVolume != null)
                LblMonitorVolume.Text = $"{(int)SliderMonitorVolume.Value}%";
            if (_mixer != null)
                _mixer.MonitorVolume = (float)(SliderMonitorVolume.Value / 100.0);
        }

        private bool _isStarting = false;
        private bool _isStopping = false;

        // ── 开始/停止 ──────────────────────────
        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            if (!_isRunning)
                await StartSharingAsync();
            else
                await StopSharingAsync();
        }

        private async Task StartSharingAsync()
        {
            if (_isStarting || _isRunning) return;

            var capDev = CmbCaptureDevice.SelectedItem as AudioDeviceInfo;
            var outDev = CmbOutputDevice.SelectedItem as AudioDeviceInfo;

            if (capDev == null || outDev == null)
            {
                Log("ERROR", "❌ 请先选择捕获设备和输出设备");
                return;
            }

            if (capDev.DeviceId == outDev.DeviceId)
            {
                Log("ERROR", $"❌ 捕获和输出是同一个设备（{capDev.DisplayName}），拒绝启动以防回环！");
                Log("INFO", "💡 请将捕获和输出设为不同的设备");
                return;
            }

            _isStarting = true;
            BtnStart.IsEnabled = false;
            BtnStart.Content = "⏳ 启动中...";

            var mixer = new AudioMixer();
            mixer.MusicVolume = (float)(SliderMusicVolume.Value / 100.0);
            mixer.MicVolume = (float)(SliderMicVolume.Value / 100.0);
            mixer.MicDeviceNumber = CmbMicDevice.SelectedIndex >= 0 ? CmbMicDevice.SelectedIndex : 0;
            mixer.CaptureDeviceId = capDev.DeviceId;
            mixer.TargetDeviceId = outDev.DeviceId;
            mixer.MonitorEnabled = ChkMonitorEnabled.IsChecked == true;
            mixer.MonitorVolume = (float)(SliderMonitorVolume.Value / 100.0);

            Log("INFO", $"📥 捕获: {capDev.DisplayName}");
            Log("INFO", $"📤 输出: {outDev.DisplayName}");

            mixer.OnLog += (msg) => Log("AUDIO", msg);

            // 🔥 COM 初始化全部后台跑，不阻塞 UI
            await Task.Run(() =>
            {
                try
                {
                    mixer.Start();
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => Log("ERROR", $"启动失败：{ex.Message}"));
                }
            });

            _mixer = mixer;
            _isRunning = true;
            BtnStart.Content = "⏹  停止分享";
            BtnStart.IsEnabled = true;
            _isStarting = false;
            UpdateStatus(true);
            Log("INFO", "▶ 分享已启动");
        }

        private async Task StopSharingAsync()
        {
            if (_isStopping) return;
            _isStopping = true;

            Log("INFO", "正在停止...");

            // 立即更新 UI，防止用户重复点击
            var oldMixer = _mixer;
            _mixer = null;
            _isRunning = false;
            BtnStart.IsEnabled = false;
            BtnStart.Content = "⏳ 停止中...";
            UpdateStatus(false);

            try
            {
                // 🔥 所有耗时清理放到后台线程，不阻塞 UI
                await Task.Run(() =>
                {
                    try { oldMixer?.Stop(); }
                    catch (Exception ex) { Log("ERROR", $"停止异常: {ex.Message}"); }

                    try { oldMixer?.Dispose(); }
                    catch (Exception ex) { Log("ERROR", $"释放异常: {ex.Message}"); }
                });
            }
            catch (Exception ex)
            {
                Log("ERROR", $"停止异常: {ex.Message}");
            }

            BtnStart.Content = "▶  开始分享";
            BtnStart.IsEnabled = true;
            _isStopping = false;
            Log("INFO", "⏹ 分享已停止");
            Log("INFO", "💡 记得点击「停止后：恢复默认设备」把 App 音频切回默认设备");
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _waveformTimer?.Stop();
            _waveformTimer = null;

            // 窗口关闭：直接同步停止，不需要异步（进程马上退出）
            var oldMixer = _mixer;
            _mixer = null;
            _isRunning = false;
            try { oldMixer?.Stop(); } catch { }
            try { oldMixer?.Dispose(); } catch { }

            // 窗口关闭前提醒
            try { OpenSoundSettings(); } catch { }
        }

        // ── 日志 ──────────────────────────────
        private void Log(string level, string message)
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss");
            var logLine = $"[{timestamp}] [{level}] {message}";

            Dispatcher.Invoke(() =>
            {
                _logBuilder.AppendLine(logLine);

                var lines = _logBuilder.ToString().Split('\n');
                if (lines.Length > MaxLogLines)
                {
                    _logBuilder.Clear();
                    for (int i = lines.Length - MaxLogLines; i < lines.Length; i++)
                        if (!string.IsNullOrEmpty(lines[i]))
                            _logBuilder.AppendLine(lines[i]);
                }

                TxtLog.Text = _logBuilder.ToString().TrimEnd();
                TxtLog.ScrollToEnd();
            });
        }

        private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(_logBuilder.ToString());
                Log("INFO", "📋 日志已复制到剪贴板");
            }
            catch (Exception ex)
            {
                Log("ERROR", $"复制失败: {ex.Message}");
            }
        }

        // ── UI 辅助 ────────────────────────────
        private void UpdateStatus(bool running)
        {
            if (running)
            {
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x4e, 0xcd, 0xc4));
                LblStatus.Text = "正在分享";
                LblStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4e, 0xcd, 0xc4));
            }
            else
            {
                StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xff, 0x44, 0x44));
                LblStatus.Text = "未启动";
                LblStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xff, 0x44, 0x44));
            }
        }

        // ── 波形 ──────────────────────────────
        private void DrawWaveforms()
        {
            DrawSingleWaveform(CanvasMusicWaveform,
                _mixer?.GetMusicWaveform(),
                Color.FromRgb(0xe9, 0x45, 0x60));
            DrawSingleWaveform(CanvasOutputWaveform,
                _mixer?.GetOutputWaveform(),
                Color.FromRgb(0x4e, 0xcd, 0xc4));
        }

        private void DrawSingleWaveform(Canvas canvas, float[]? data, Color color)
        {
            canvas.Children.Clear();
            if (data == null) return;

            double w = canvas.ActualWidth;
            double h = canvas.ActualHeight;
            if (w < 1 || h < 1) return;

            var polyline = new Polyline();
            polyline.Stroke = new SolidColorBrush(color);
            polyline.StrokeThickness = 1.5;
            polyline.Opacity = 0.9;

            int len = data.Length;
            for (int i = 0; i < len; i++)
            {
                double x = (double)i / (len - 1) * w;
                double y = h / 2 - data[i] * (h / 2 - 4);
                polyline.Points.Add(new Point(x, y));
            }

            canvas.Children.Add(polyline);
        }
    }
}
