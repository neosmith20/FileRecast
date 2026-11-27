// <copyright file="HardwareEncoderDetector.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Text;

    /// <summary>
    /// Detects which video encoders are available in the bundled ffmpeg and which GPU encoders actually work on this computer.
    /// </summary>
    /// <remarks>
    /// Results are cached for the lifetime of the process: the first conversion pays the detection cost (a few seconds at most),
    /// the next ones reuse the result.
    /// </remarks>
    public static class HardwareEncoderDetector
    {
        /// <summary>
        /// Order in which GPU vendors are tried in Auto mode.
        /// </summary>
        public static readonly Helpers.HardwareAccelerationMode[] AutoDetectionOrder =
        {
            Helpers.HardwareAccelerationMode.CUDA,
            Helpers.HardwareAccelerationMode.AMF,
            Helpers.HardwareAccelerationMode.QSV,
        };

        private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(20);
        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<string, bool> WorkingEncoderCache = new Dictionary<string, bool>();
        private static HashSet<string> availableEncoders;

        /// <summary>
        /// Gets the ffmpeg encoder name used for a codec with a given hardware acceleration mode.
        /// </summary>
        /// <param name="codec">The video codec.</param>
        /// <param name="mode">The hardware acceleration mode (Auto is not accepted).</param>
        /// <returns>The ffmpeg encoder name.</returns>
        public static string GetHardwareEncoderName(VideoCodec codec, Helpers.HardwareAccelerationMode mode)
        {
            string codecPrefix;
            switch (codec)
            {
                case VideoCodec.H265:
                    codecPrefix = "hevc";
                    break;

                case VideoCodec.AV1:
                    codecPrefix = "av1";
                    break;

                default:
                    codecPrefix = "h264";
                    break;
            }

            switch (mode)
            {
                case Helpers.HardwareAccelerationMode.CUDA:
                    return codecPrefix + "_nvenc";

                case Helpers.HardwareAccelerationMode.AMF:
                    return codecPrefix + "_amf";

                case Helpers.HardwareAccelerationMode.QSV:
                    return codecPrefix + "_qsv";

                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, "Not a hardware encoding mode.");
            }
        }

        /// <summary>
        /// Checks if an encoder is compiled in the ffmpeg executable.
        /// </summary>
        /// <param name="ffmpegPath">The ffmpeg executable path.</param>
        /// <param name="encoderName">The encoder name (for example libsvtav1).</param>
        /// <returns>True if the encoder is available.</returns>
        public static bool IsEncoderAvailable(string ffmpegPath, string encoderName)
        {
            lock (SyncRoot)
            {
                if (availableEncoders == null)
                {
                    availableEncoders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (RunFFmpeg(ffmpegPath, "-hide_banner -nostdin -encoders", out string output) == 0)
                    {
                        // Lines look like: " V....D libx264              libx264 H.264 / AVC / MPEG-4 AVC ..."
                        foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] parts = line.Trim().Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
                            if (parts.Length >= 2 && parts[0].Length == 6)
                            {
                                availableEncoders.Add(parts[1]);
                            }
                        }
                    }

                    Diagnostics.Debug.Log($"ffmpeg reports {availableEncoders.Count} available encoders.");
                }

                return availableEncoders.Contains(encoderName);
            }
        }

        /// <summary>
        /// Finds the first GPU encoder able to encode the given codec on this computer.
        /// </summary>
        /// <param name="ffmpegPath">The ffmpeg executable path.</param>
        /// <param name="codec">The video codec.</param>
        /// <returns>The hardware acceleration mode to use, or Off if no GPU encoder works.</returns>
        public static Helpers.HardwareAccelerationMode ResolveAutoMode(string ffmpegPath, VideoCodec codec)
        {
            foreach (Helpers.HardwareAccelerationMode mode in AutoDetectionOrder)
            {
                if (IsHardwareEncoderWorking(ffmpegPath, codec, mode))
                {
                    Diagnostics.Debug.Log($"Automatic hardware acceleration: use {mode} for {codec}.");
                    return mode;
                }
            }

            Diagnostics.Debug.Log($"Automatic hardware acceleration: no working GPU encoder found for {codec}, use software encoding.");
            return Helpers.HardwareAccelerationMode.Off;
        }

        /// <summary>
        /// Checks (once per process) if a GPU encoder can really encode a few frames on this computer.
        /// Having the encoder compiled in ffmpeg is not enough: it also needs a compatible GPU and driver.
        /// </summary>
        /// <param name="ffmpegPath">The ffmpeg executable path.</param>
        /// <param name="codec">The video codec.</param>
        /// <param name="mode">The hardware acceleration mode to test.</param>
        /// <returns>True if the encoder works.</returns>
        public static bool IsHardwareEncoderWorking(string ffmpegPath, VideoCodec codec, Helpers.HardwareAccelerationMode mode)
        {
            string encoderName = GetHardwareEncoderName(codec, mode);

            lock (SyncRoot)
            {
                if (WorkingEncoderCache.TryGetValue(encoderName, out bool isWorking))
                {
                    return isWorking;
                }
            }

            bool result = false;
            if (IsEncoderAvailable(ffmpegPath, encoderName))
            {
                // Encode a few frames of a synthetic 720p video and drop the result.
                string arguments = $"-hide_banner -nostdin -loglevel error -f lavfi -i color=c=black:s=1280x720:r=30 -frames:v 5 -vf format=nv12 -c:v {encoderName} -f null -";
                int exitCode = RunFFmpeg(ffmpegPath, arguments, out string output);
                result = exitCode == 0;

                Diagnostics.Debug.Log($"GPU encoder probe {encoderName}: {(result ? "working" : $"not working (exit code {exitCode})")}.");
                if (!result && !string.IsNullOrWhiteSpace(output))
                {
                    Diagnostics.Debug.Log($"  {output.Trim()}");
                }
            }
            else
            {
                Diagnostics.Debug.Log($"GPU encoder probe {encoderName}: not available in this ffmpeg build.");
            }

            lock (SyncRoot)
            {
                WorkingEncoderCache[encoderName] = result;
            }

            return result;
        }

        private static int RunFFmpeg(string ffmpegPath, string arguments, out string output)
        {
            output = string.Empty;
            if (string.IsNullOrEmpty(ffmpegPath) || !System.IO.File.Exists(ffmpegPath))
            {
                return -1;
            }

            StringBuilder outputBuilder = new StringBuilder();
            object outputLock = new object();

            ProcessStartInfo startInfo = new ProcessStartInfo(ffmpegPath, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            try
            {
                using (Process process = new Process { StartInfo = startInfo })
                {
                    DataReceivedEventHandler onData = (sender, eventArgs) =>
                    {
                        if (eventArgs.Data != null)
                        {
                            lock (outputLock)
                            {
                                outputBuilder.AppendLine(eventArgs.Data);
                            }
                        }
                    };

                    process.OutputDataReceived += onData;
                    process.ErrorDataReceived += onData;
                    process.Start();

                    // Both streams are drained asynchronously so the process can never block on a full pipe.
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    if (!process.WaitForExit((int)ProbeTimeout.TotalMilliseconds))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch (Exception)
                        {
                            // The process may have exited in the meantime.
                        }

                        process.WaitForExit();
                        output = "Timeout.";
                        return -1;
                    }

                    // Wait for the asynchronous readers to flush.
                    process.WaitForExit();

                    lock (outputLock)
                    {
                        output = outputBuilder.ToString();
                    }

                    return process.ExitCode;
                }
            }
            catch (Exception exception)
            {
                output = exception.Message;
                return -1;
            }
        }
    }
}
