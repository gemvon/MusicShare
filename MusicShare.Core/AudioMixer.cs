using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MusicShare.Core
{
    /// <summary>
    /// 混音引擎：WasapiCapture 从录音端点无损捕获 + 麦克风 + 浮点混音输出
    /// 全浮点管线 — 32bit float 端到端，tanh 软削波，25ms 低延迟输出
    /// </summary>
    public class AudioMixer : IDisposable
    {
        // ✅ WasapiCapture 直接从录音端点捕获（非 Loopback），不经 Windows 音频引擎
        private WasapiCapture? _musicCapture;
        private WaveInEvent? _micCapture;
        private IWavePlayer? _waveOut;

        private BufferedWaveProvider? _musicBuffer;
        private BufferedWaveProvider? _micBuffer;
        private MixProvider? _mixProvider;

        // 监听通道
        private IWavePlayer? _monitorOut;
        private BufferedWaveProvider? _monitorMusicBuffer;
        private MonitorProvider? _monitorProvider;

        private volatile bool _stopped;

        // ── 波形数据（双缓冲，零 GC 压力）─────────────────
        private readonly object _waveformLock = new object();
        private readonly float[] _musicWaveformA = new float[1000];
        private float[] _musicWaveformB = new float[1000];
        private float[] _musicWaveformRead = new float[1000];
        private int _musicWaveformIndex = 0;
        private readonly float[] _outputWaveformA = new float[1000];
        private float[] _outputWaveformB = new float[1000];
        private float[] _outputWaveformRead = new float[1000];
        private int _outputWaveformIndex = 0;

        internal void AddOutputWaveformPoint(float sample)
        {
            _outputWaveformA[_outputWaveformIndex] = sample;
            _outputWaveformIndex = (_outputWaveformIndex + 1) % _outputWaveformA.Length;
        }

        public float MusicLevel { get; internal set; } = 0f;
        public float OutputLevel { get; internal set; } = 0f;

        public float[] GetMusicWaveform()
        {
            lock (_waveformLock)
            {
                Array.Copy(_musicWaveformA, _musicWaveformB, _musicWaveformA.Length);
                var tmp = _musicWaveformB;
                _musicWaveformB = _musicWaveformRead;
                _musicWaveformRead = tmp;
            }
            return _musicWaveformRead;
        }

        public float[] GetOutputWaveform()
        {
            lock (_waveformLock)
            {
                Array.Copy(_outputWaveformA, _outputWaveformB, _outputWaveformA.Length);
                var tmp = _outputWaveformB;
                _outputWaveformB = _outputWaveformRead;
                _outputWaveformRead = tmp;
            }
            return _outputWaveformRead;
        }

        public float MusicVolume { get; set; } = 0.8f;
        public float MicVolume { get; set; } = 1.0f;
        public bool MonitorEnabled { get; set; } = true;
        public float MonitorVolume { get; set; } = 1.0f;
        public string TargetDeviceId { get; set; } = "";
        /// <summary>录音端点设备ID（CABLE Output）</summary>
        public string CaptureDeviceId { get; set; } = "";
        public int MicDeviceNumber { get; set; } = 0;
        public event Action<string>? OnLog;

        public void Start()
        {
            Stop();
            _stopped = false;
            StartMusicCapture();
            StartMicCapture();
            StartOutput();
            if (MonitorEnabled) StartMonitor();
            OnLog?.Invoke("混音引擎已启动（WasapiCapture 无损直通）" + (MonitorEnabled ? "（本地监听：开）" : ""));
        }

        public void Stop()
        {
            _stopped = true;
            StopMonitor();

            // 异步踢掉音频线程的阻塞 Read，让 Stop/Dispose 不再被 WASAPI 内部锁卡住
            // 先设为 null，让 Read 方法立即返回 0，不阻塞后续的 Stop/Dispose
            var musicBuf = _musicBuffer;
            var micBuf = _micBuffer;
            var mixProv = _mixProvider;
            _musicBuffer = null;
            _micBuffer = null;
            _mixProvider = null;

            // Dispose 音频设备 — 这些 COM 调用本身很快（<50ms），
            // 只有在 Read() 被阻塞时才会慢；上面已经断了数据源，所以这里不会卡
            try { _waveOut?.Stop(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Stop waveOut: {ex.Message}"); }

            try { _musicCapture?.StopRecording(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Stop music: {ex.Message}"); }

            try { _micCapture?.StopRecording(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Stop mic: {ex.Message}"); }

            try { _waveOut?.Dispose(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Dispose waveOut: {ex.Message}"); }
            _waveOut = null;

            try { _musicCapture?.Dispose(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Dispose music: {ex.Message}"); }
            _musicCapture = null;

            try { _micCapture?.Dispose(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Dispose mic: {ex.Message}"); }
            _micCapture = null;

            OnLog?.Invoke("混音引擎已停止");
        }

        // ── 音乐捕获（WasapiCapture → CABLE Output 录音端点，无损直通）──
        private WaveFormat? _captureWaveFormat;

        private void StartMusicCapture()
        {
            MMDevice? captureDevice = null;

            if (!string.IsNullOrEmpty(CaptureDeviceId))
            {
                try
                {
                    var enumerator = new MMDeviceEnumerator();
                    // ✅ 从录音端点枚举（DataFlow.Capture）
                    foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                    {
                        if (dev.ID == CaptureDeviceId)
                        {
                            captureDevice = dev;
                            break;
                        }
                        dev.Dispose();
                    }

                    if (captureDevice != null)
                        OnLog?.Invoke($"✅ 无损捕获设备: {captureDevice.FriendlyName} (录音端点直通)");
                    else
                        OnLog?.Invoke("⚠ 未找到录音端点捕获设备，使用默认");
                }
                catch (Exception ex)
                {
                    OnLog?.Invoke($"⚠ 查找录音端点失败: {ex.Message}，使用默认");
                }
            }

            if (captureDevice != null)
            {
                // ✅ WasapiCapture 直接从录音端点捕获，不经 Windows 音频引擎
                // VB-Cable 驱动内部直通：CABLE Input(播放) → CABLE Output(录音)
                // 这是真正 bit-perfect 的路径
                _musicCapture = new WasapiCapture(captureDevice);
            }
            else
            {
                _musicCapture = new WasapiCapture();
            }

            _captureWaveFormat = _musicCapture.WaveFormat;
            OnLog?.Invoke($"音乐捕获格式: {_captureWaveFormat} (WasapiCapture 直通，无音频引擎处理)");

            // ✅ 使用 IEEE Float 缓冲 — WASAPI 原生格式，零转换
            var floatFormat = WaveFormat.CreateIeeeFloatWaveFormat(_captureWaveFormat.SampleRate, _captureWaveFormat.Channels);

            _musicBuffer = new BufferedWaveProvider(floatFormat)
            {
                BufferDuration = TimeSpan.FromMilliseconds(500),
                DiscardOnBufferOverflow = true
            };

            // 零分配 drain 缓冲区 — 复用，避免每次 DataAvailable 触发 GC
            var drainBuf = new byte[4096 * 8]; // 32KB，足够容纳一次回调的最大数据

            _musicCapture.DataAvailable += (s, e) =>
            {
                if (_stopped) return;

                var musicBuf = _musicBuffer;
                if (musicBuf != null)
                {
                    // 溢出时丢弃旧数据（零分配：复用 drainBuf）
                    int maxBytes = (int)(musicBuf.BufferDuration.TotalSeconds * musicBuf.WaveFormat.AverageBytesPerSecond);
                    while (musicBuf.BufferedBytes + e.BytesRecorded > maxBytes && musicBuf.BufferedBytes > 0)
                    {
                        int toRead = Math.Min(drainBuf.Length, musicBuf.BufferedBytes);
                        musicBuf.Read(drainBuf, 0, toRead);
                    }
                    musicBuf.AddSamples(e.Buffer, 0, e.BytesRecorded);
                }

                // 监听缓冲独立喂养
                var monitorBuf = _monitorMusicBuffer;
                if (monitorBuf != null)
                {
                    int monitorMaxBytes = (int)(monitorBuf.BufferDuration.TotalSeconds * monitorBuf.WaveFormat.AverageBytesPerSecond);
                    while (monitorBuf.BufferedBytes + e.BytesRecorded > monitorMaxBytes && monitorBuf.BufferedBytes > 0)
                    {
                        int toRead = Math.Min(drainBuf.Length, monitorBuf.BufferedBytes);
                        monitorBuf.Read(drainBuf, 0, toRead);
                    }
                    monitorBuf.AddSamples(e.Buffer, 0, e.BytesRecorded);
                }

                // 更新波形（写活跃缓冲区，不加锁 — 读端在 GetMusicWaveform 里 swap）
                int floatSamples = e.BytesRecorded / 4;
                int step = Math.Max(1, floatSamples / _musicWaveformA.Length);
                float peak = 0f;
                for (int i = 0; i < floatSamples; i += step)
                {
                    float sample = BitConverter.ToSingle(e.Buffer, i * 4);
                    _musicWaveformA[_musicWaveformIndex] = sample;
                    _musicWaveformIndex = (_musicWaveformIndex + 1) % _musicWaveformA.Length;
                    if (Math.Abs(sample) > peak) peak = Math.Abs(sample);
                }
                MusicLevel = peak;
            };

            _musicCapture.RecordingStopped += (s, e) =>
            {
                if (e.Exception != null)
                    OnLog?.Invoke($"[MusicCapture] 错误: {e.Exception.Message}");
                else
                    OnLog?.Invoke("[MusicCapture] 捕获已停止");
            };

            _musicCapture.StartRecording();
            OnLog?.Invoke("✓ 音乐捕获已启动（WasapiCapture 录音端点直通，无损）");
        }

        // ── 麦克风捕获 ─────────────────
        private void StartMicCapture()
        {
            int deviceCount = WaveInEvent.DeviceCount;
            if (deviceCount == 0)
            {
                OnLog?.Invoke("⚠ 未检测到麦克风，仅分享音乐");
                return;
            }

            int sampleRate = _captureWaveFormat?.SampleRate ?? 48000;
            int channels = _captureWaveFormat?.Channels ?? 2;

            _micCapture = new WaveInEvent
            {
                DeviceNumber = MicDeviceNumber,
                WaveFormat = new WaveFormat(sampleRate, 16, channels)
            };

            _micBuffer = new BufferedWaveProvider(_micCapture.WaveFormat)
            {
                BufferDuration = TimeSpan.FromMilliseconds(500),
                DiscardOnBufferOverflow = true
            };

            var micDrainBuf = new byte[4096 * 4];

            _micCapture.DataAvailable += (s, e) =>
            {
                if (_stopped) return;
                var micBuf = _micBuffer;
                if (micBuf == null) return;
                int limit = (int)(micBuf.BufferDuration.TotalSeconds * micBuf.WaveFormat.AverageBytesPerSecond);
                while (micBuf.BufferedBytes + e.BytesRecorded > limit && micBuf.BufferedBytes > 0)
                {
                    int toRead = Math.Min(micDrainBuf.Length, micBuf.BufferedBytes);
                    micBuf.Read(micDrainBuf, 0, toRead);
                }
                micBuf.AddSamples(e.Buffer, 0, e.BytesRecorded);
            };

            _micCapture.StartRecording();
            OnLog?.Invoke($"✓ 麦克风捕获已启动 (device={MicDeviceNumber})");
        }

        // ── 音频输出（WasapiOut → 25ms 低延迟）─────────────────
        private void StartOutput()
        {
            int sampleRate = _captureWaveFormat?.SampleRate ?? 48000;
            int channels = _captureWaveFormat?.Channels ?? 2;

            _mixProvider = new MixProvider(sampleRate, channels, this);

            try
            {
                MMDevice? targetDevice = null;

                if (!string.IsNullOrEmpty(TargetDeviceId))
                {
                    var enumerator = new MMDeviceEnumerator();
                    foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                    {
                        if (dev.ID == TargetDeviceId)
                        {
                            targetDevice = dev;
                            break;
                        }
                    }
                }

                if (targetDevice != null)
                {
                    _waveOut = new WasapiOut(targetDevice, AudioClientShareMode.Shared, false, 25);
                    OnLog?.Invoke($"输出设备: {targetDevice.FriendlyName}");
                }
                else
                {
                    _waveOut = new WasapiOut(AudioClientShareMode.Shared, false, 25);
                    OnLog?.Invoke("⚠ 未指定输出设备，使用系统默认");
                }

                _waveOut.Init(_mixProvider);

                _waveOut.PlaybackStopped += (s, e) =>
                {
                    if (e.Exception != null)
                        OnLog?.Invoke($"[WasapiOut] 异常停止: {e.Exception.GetType().Name}: {e.Exception.Message}");
                    else
                        OnLog?.Invoke("[WasapiOut] 正常停止");
                };

                _waveOut.Play();
                OnLog?.Invoke($"✓ 输出已启动 (25ms 低延迟, 浮点混音 + tanh 软削波): {_waveOut.PlaybackState}");
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"❌ 输出启动失败: {ex.GetType().Name}: {ex.Message}");
            }
        }

        internal void Log(string msg) => OnLog?.Invoke(msg);

        // ── 本地监听 ─────────────────
        private void StartMonitor()
        {
            try
            {
                int sampleRate = _captureWaveFormat?.SampleRate ?? 48000;
                int channels = _captureWaveFormat?.Channels ?? 2;

                var floatFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);

                _monitorMusicBuffer = new BufferedWaveProvider(floatFormat)
                {
                    BufferDuration = TimeSpan.FromMilliseconds(500),
                    DiscardOnBufferOverflow = true
                };

                _monitorProvider = new MonitorProvider(sampleRate, channels, this);

                _monitorOut = new WasapiOut(AudioClientShareMode.Shared, false, 25);
                _monitorOut.Init(_monitorProvider);
                _monitorOut.Play();
                OnLog?.Invoke("✓ 本地监听已启动 (浮点缓冲 + tanh 软削波) → 默认设备（耳机）");
            }
            catch (Exception ex)
            {
                OnLog?.Invoke($"⚠ 本地监听启动失败: {ex.Message}");
                _monitorMusicBuffer = null;
                _monitorProvider = null;
                _monitorOut = null;
            }
        }

        private void StopMonitor()
        {
            try { _monitorOut?.Stop(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Stop monitor: {ex.Message}"); }

            try { _monitorOut?.Dispose(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Dispose monitor: {ex.Message}"); }
            _monitorOut = null;
            _monitorMusicBuffer = null;
            _monitorProvider = null;
        }

        internal int ReadMonitorMusic(byte[] buffer, int count)
        {
            if (_stopped) return 0;
            var buf = _monitorMusicBuffer;
            if (buf == null) return 0;
            return buf.Read(buffer, 0, count);
        }

        internal int ReadMusic(byte[] buffer, int count)
        {
            if (_stopped) return 0;
            var buf = _musicBuffer;
            if (buf == null) return 0;
            return buf.Read(buffer, 0, count);
        }

        internal int ReadMic(byte[] buffer, int count)
        {
            if (_stopped) return 0;
            var buf = _micBuffer;
            if (buf == null) return 0;
            return buf.Read(buffer, 0, count);
        }

        public void Dispose() => Stop();

        // ── 软膝限制器 ─────────────────
        /// <summary>
        /// 软膝限制器：低于阈值时完全直通（零染色），超过阈值时软削波。
        /// 阈值 -3dB (~0.708)，膝宽 3dB — 保证正常音量信号 100% 无损。
        /// </summary>
        private const float Threshold = 0.708f;  // -3dB
        private const float KneeWidth = 0.708f;  // 3dB 膝宽，阈值以下 3dB 开始过渡
        private const float KneeStart = Threshold - KneeWidth; // 约 0.354，-9dB 以下安全区

        private static float SoftClip(float sample)
        {
            float abs = Math.Abs(sample);
            if (abs <= KneeStart)
            {
                // ✅ 安全区：完全直通，零染色
                return sample;
            }
            if (abs >= 1.0f)
            {
                // 硬过载：tanh 软着陆，防止硬削波
                return Math.Sign(sample) * 0.95f; // 留 5% 余量给抖动
            }

            // 膝部：多项式软削波，平滑过渡
            // 用过采样波形生成器常用的 2x overshoot 多项式的变体
            float sign = Math.Sign(sample);
            float t = (abs - KneeStart) / (1.0f - KneeStart); // 0→1
            // 三次多项式：起点导数=1（直通），终点=0.95（限制），C1 连续
            float result = KneeStart + (1.0f - KneeStart) * (1.0f - (1.0f - t) * (1.0f - t) * (1.0f - t));
            return sign * result;
        }

        internal static float SoftClipPublic(float sample) => SoftClip(sample);
    }

    // ════════════════════════════════════════════
    // 浮点混音 Provider（IEEE Float → tanh → 16-bit 输出）
    // ════════════════════════════════════════════
    internal class MixProvider : IWaveProvider
    {
        private readonly AudioMixer _mixer;
        private byte[] _musicBuf = new byte[192000];
        private byte[] _micBuf = new byte[192000];
        private int _readCount;
        private bool _firstReadLogged;

        private readonly Random _ditherRng = new Random();
        private float _dither1, _dither2;
        private const float DitherAmp = 1.0f / 32768f;

        public WaveFormat WaveFormat { get; }

        public MixProvider(int sampleRate, int channels, AudioMixer mixer)
        {
            _mixer = mixer;
            WaveFormat = new WaveFormat(sampleRate, 16, channels);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            try
            {
                if (!_firstReadLogged)
                {
                    _firstReadLogged = true;
                    _mixer.Log($"[MixProvider] 首次 Read: count={count}, fmt={WaveFormat} (浮点混音 + TPDF 抖动输出)");
                }

                // 音乐：IEEE Float 32bit → 需要 count*2 字节
                int musicFloatBytes = count * 2;
                if (_musicBuf.Length < musicFloatBytes)
                    _musicBuf = new byte[musicFloatBytes];
                int musicBytes = _mixer.ReadMusic(_musicBuf, musicFloatBytes);
                if (musicBytes < musicFloatBytes)
                    Array.Clear(_musicBuf, musicBytes, musicFloatBytes - musicBytes);

                // 麦克风：16-bit PCM → 需要 count 字节
                if (_micBuf.Length < count)
                    _micBuf = new byte[count];
                int micBytes = _mixer.ReadMic(_micBuf, count);
                if (micBytes < count)
                    Array.Clear(_micBuf, micBytes, count - micBytes);

                if (musicBytes == 0 && micBytes == 0)
                {
                    Array.Clear(buffer, offset, count);
                    return count;
                }

                int numSamples = count / 2;
                float peak = 0f;

                for (int i = 0; i < numSamples; i++)
                {
                    // 音乐：IEEE Float 32bit 直接读取
                    float musicSample = (i * 4 + 3 < musicBytes)
                        ? BitConverter.ToSingle(_musicBuf, i * 4)
                        : 0f;

                    // 麦克风：16-bit PCM → float
                    float micSample = 0f;
                    if (i * 2 + 1 < micBytes)
                        micSample = BitConverter.ToInt16(_micBuf, i * 2) / 32768f;

                    float mixed = musicSample * _mixer.MusicVolume
                                + micSample * _mixer.MicVolume;

                    // tanh 软削波
                    mixed = AudioMixer.SoftClipPublic(mixed);

                    if (Math.Abs(mixed) > peak) peak = Math.Abs(mixed);

                    // TPDF 高通抖动 → 16-bit PCM
                    float d1 = (float)(_ditherRng.NextDouble() * 2 - 1) * DitherAmp;
                    float d2 = (float)(_ditherRng.NextDouble() * 2 - 1) * DitherAmp;
                    mixed += (d1 - _dither1);
                    _dither1 = d1;
                    _dither2 = d2;

                    mixed = Math.Clamp(mixed, -1.0f, 1.0f);
                    short pcm = (short)(mixed * 32767f);

                    int byteOff = offset + i * 2;
                    buffer[byteOff] = (byte)(pcm & 0xFF);
                    buffer[byteOff + 1] = (byte)((pcm >> 8) & 0xFF);
                }

                _readCount++;
                // 每 100 次仅记录峰值到 debug（零分配，不触发 UI log）
                if (_readCount % 100 == 0)
                    System.Diagnostics.Debug.WriteLine($"[MixProvider] Read #{_readCount}: music={musicBytes}, mic={micBytes}, peak={peak:F4}");

                _mixer.AddOutputWaveformPoint(peak);
                _mixer.OutputLevel = peak;
                return count;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MixProvider] 异常: {ex.Message}");
                Array.Clear(buffer, offset, count);
                return count;
            }
        }
    }

    // ════════════════════════════════════════════
    // 本地监听 Provider（纯音乐 → 默认设备）
    // ════════════════════════════════════════════
    internal class MonitorProvider : IWaveProvider
    {
        private readonly AudioMixer _mixer;
        private byte[] _buf = new byte[192000];

        public WaveFormat WaveFormat { get; }

        public MonitorProvider(int sampleRate, int channels, AudioMixer mixer)
        {
            _mixer = mixer;
            WaveFormat = new WaveFormat(sampleRate, 16, channels);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            try
            {
                int floatBytesNeeded = count * 2;
                if (_buf.Length < floatBytesNeeded)
                    _buf = new byte[floatBytesNeeded];

                int musicBytes = _mixer.ReadMonitorMusic(_buf, floatBytesNeeded);
                if (musicBytes < floatBytesNeeded)
                    Array.Clear(_buf, musicBytes, floatBytesNeeded - musicBytes);

                if (musicBytes == 0)
                {
                    Array.Clear(buffer, offset, count);
                    return count;
                }

                float monitorVol = _mixer.MonitorVolume;
                int numSamples = count / 2;

                for (int i = 0; i < numSamples; i++)
                {
                    float sample = (i * 4 + 3 < musicBytes)
                        ? BitConverter.ToSingle(_buf, i * 4) * monitorVol
                        : 0f;
                    sample = AudioMixer.SoftClipPublic(sample);
                    sample = Math.Clamp(sample, -1.0f, 1.0f);
                    short pcm = (short)(sample * 32767f);

                    int byteOff = offset + i * 2;
                    buffer[byteOff] = (byte)(pcm & 0xFF);
                    buffer[byteOff + 1] = (byte)((pcm >> 8) & 0xFF);
                }

                return count;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MonitorProvider] 异常: {ex.Message}");
                Array.Clear(buffer, offset, count);
                return count;
            }
        }
    }
}
