// <copyright file="ConversionJob_FFMPEG.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    using CommunityToolkit.Mvvm.DependencyInjection;

    using FileConverter.Controls;
    using FileConverter.Services;

    public partial class ConversionJob_FFMPEG : ConversionJob
    {
        /// <summary>
        /// If ffmpeg does not write anything (neither progress nor log) during this delay, it is considered as frozen and is killed.
        /// </summary>
        private static readonly TimeSpan NoOutputTimeout = TimeSpan.FromMinutes(3);

        /// <summary>
        /// If the encoded position does not move during this delay, ffmpeg is considered as stuck and is killed.
        /// The delay is long on purpose: some encoders (AV1 on slow presets) can take a while per frame.
        /// </summary>
        private static readonly TimeSpan NoProgressTimeout = TimeSpan.FromMinutes(15);

        private const int MaximumLogLinesKeptForErrorReport = 12;

        private static readonly Regex DurationRegex = new Regex(@"Duration:\s*(?<hours>[0-9]+):(?<minutes>[0-9]{2}):(?<seconds>[0-9]{2}(?:\.[0-9]+)?)", RegexOptions.Compiled);
        private static readonly Regex StatsTimeRegex = new Regex(@"time=\s*(?<hours>[0-9]+):(?<minutes>[0-9]{2}):(?<seconds>[0-9]{2}(?:\.[0-9]+)?)", RegexOptions.Compiled);

        private readonly List<FFMpegPass> ffmpegArgumentStringByPass = new List<FFMpegPass>();
        private readonly object processLock = new object();

        private ISettingsService settingsService;
        private string ffmpegPath;
        private Process currentProcess;

        // Hardware acceleration state.
        private Helpers.HardwareAccelerationMode currentHardwareAccelerationMode = Helpers.HardwareAccelerationMode.Off;
        private bool softwareFallbackUsed;

        // Progress state of the running pass (updated from the process reader threads).
        private long fileDurationTicks;
        private long lastFrame;
        private long lastOutputTimestampTicks;
        private long lastPositionTicks;
        private long lastPositionChangeTimestampTicks;
        private int currentPassIndex;

        public ConversionJob_FFMPEG() : base()
        {
        }

        public ConversionJob_FFMPEG(ConversionPreset conversionPreset, string inputFilePath) : base(conversionPreset, inputFilePath)
        {
        }

        public static VideoEncodingSpeed[] VideoEncodingSpeeds => new[]
           {
               VideoEncodingSpeed.UltraFast,
               VideoEncodingSpeed.SuperFast,
               VideoEncodingSpeed.VeryFast,
               VideoEncodingSpeed.Faster,
               VideoEncodingSpeed.Fast,
               VideoEncodingSpeed.Medium,
               VideoEncodingSpeed.Slow,
               VideoEncodingSpeed.Slower,
               VideoEncodingSpeed.VerySlow,
           };

        /// <summary>
        /// Gets the choices of the audio track setting: 0 automatic, -1 all the tracks, n the n-th track.
        /// </summary>
        public static int[] AudioTracks => new[] { 0, -1, 1, 2, 3, 4, 5, 6, 7, 8 };

        /// <summary>
        /// Gets the choices of the burnt-in subtitles setting: 0 none, n the n-th subtitle track.
        /// </summary>
        public static int[] SubtitleTracks => new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 };

        public static VideoCodec[] VideoCodecs => new[]
            {
                VideoCodec.H264,
                VideoCodec.H265,
                VideoCodec.AV1,
            };

        protected virtual string FfmpegPath
        {
            get
            {
                string applicationDirectory = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                return System.IO.Path.Combine(applicationDirectory, "ffmpeg.exe");
            }
        }

        private ISettingsService SettingsService
        {
            get
            {
                if (this.settingsService == null)
                {
                    this.settingsService = Ioc.Default.GetRequiredService<ISettingsService>();
                }

                return this.settingsService;
            }
        }

        private bool IsHardwareAccelerationSupportedByOutput
        {
            get
            {
                if (this.ConversionPreset == null)
                {
                    return false;
                }

                if (this.ConversionPreset.OutputType != OutputType.Mp4 && this.ConversionPreset.OutputType != OutputType.Mkv)
                {
                    return false;
                }

                // The custom command line replaces all the encoding settings.
                return !this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableFFMPEGCustomCommand);
            }
        }

        protected override void Initialize()
        {
            base.Initialize();

            if (this.ConversionPreset == null)
            {
                throw new Exception("The conversion preset must be valid.");
            }

            this.ffmpegPath = this.FfmpegPath;
            if (!System.IO.File.Exists(this.ffmpegPath))
            {
                this.ConversionFailed(Properties.Resources.ErrorCantFindFFMPEG);
                Diagnostics.Debug.Log($"Can't find ffmpeg executable ({this.ffmpegPath}). Try to reinstall the application.");
                return;
            }

            this.currentHardwareAccelerationMode = this.ResolveHardwareAccelerationMode();
            this.softwareFallbackUsed = false;

            this.FillFFMpegArgumentsList(this.currentHardwareAccelerationMode);
        }

        protected override void OnCancelRequested()
        {
            base.OnCancelRequested();

            // Kill ffmpeg right away: we must not wait for ffmpeg to write something to notice the cancellation.
            this.KillCurrentProcess();
        }

        protected virtual void FillFFMpegArgumentsList(Helpers.HardwareAccelerationMode hardwareAccelerationMode)
        {
            // -nostdin: ffmpeg must never wait for a key press.
            // -progress pipe:1: machine readable progress on stdout (stdout and stderr are both read asynchronously, see RunFFmpegPass).
            const string baseArgs = "-hide_banner -nostdin -n -progress pipe:1";

            this.ffmpegArgumentStringByPass.Clear();

            bool customCommandEnabled = this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableFFMPEGCustomCommand);
            if (customCommandEnabled)
            {
                // Custom command override other settings.
                string customCommand = this.ConversionPreset.GetSettingsValue<string>(ConversionPreset.ConversionSettingKeys.FFMPEGCustomCommand) ?? string.Empty;

                string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {customCommand} \"{this.OutputFilePath}\"";
                this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));

                return;
            }

            // This option are necessary to be able to read metadata on Windows. src: http://jonhall.info/how_to/create_id3_tags_using_ffmpeg
            const string MP3MetadataArgs = "-id3v2_version 3 -write_id3v1 1";

            // AAC have no standard tag system, use ApeV2 (that are compatible). src: http://eolindel.free.fr/foobar/tags.shtml
            const string AACMetadataArgs = "-write_apetag 1";

            // When an audio file is extracted from a video, ignore the video stream: it would be (slowly) encoded as a cover picture otherwise.
            string dropVideoArgs = this.IsInputVideo() ? "-vn" : string.Empty;

            switch (this.ConversionPreset.OutputType)
            {
                case OutputType.Aac:
                    {
                        string channelArgs = ConversionJob_FFMPEG.ComputeAudioChannelArgs(this.ConversionPreset);

                        // https://trac.ffmpeg.org/wiki/Encode/AAC
                        int audioEncodingBitrate = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);
                        string encoderArgs = $"{dropVideoArgs} -c:a aac -q:a {this.AACBitrateToQualityIndex(audioEncodingBitrate)} {channelArgs} {AACMetadataArgs}";

                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Alac:
                    {
                        // Apple Lossless in a m4a container.
                        string channelArgs = ConversionJob_FFMPEG.ComputeAudioChannelArgs(this.ConversionPreset);
                        string encoderArgs = $"-vn -c:a alac {channelArgs}";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.AnimatedWebp:
                    {
                        int videoEncodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoQuality);
                        string transformArgs = ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset);

                        int framesPerSecond = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoFramesPerSecond);
                        transformArgs = ConversionJob_FFMPEG.AppendFilter(transformArgs, $"fps={Math.Max(1, framesPerSecond)}");

                        string videoFilteringArgs = ConversionJob_FFMPEG.Encapsulate("-vf", transformArgs);
                        string encoderArgs = $"-an -c:v libwebp -lossless 0 -quality {Math.Max(0, Math.Min(100, videoEncodingQuality))} -loop 0 {videoFilteringArgs}";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Avi:
                    {
                        // https://trac.ffmpeg.org/wiki/Encode/MPEG-4
                        int videoEncodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoQuality);
                        int audioEncodingBitrate = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);

                        string transformArgs = ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset);

                        string audioArgs = "-an";
                        if (this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio))
                        {
                            audioArgs = $"-c:a libmp3lame -qscale:a {this.MP3VBRBitrateToQualityIndex(audioEncodingBitrate)}";
                        }

                        // Compute final arguments.
                        string videoFilteringArgs = ConversionJob_FFMPEG.Encapsulate("-vf", transformArgs);
                        string encoderArgs = $"-sn -c:v mpeg4 -vtag xvid -qscale:v {this.MPEG4QualityToQualityIndex(videoEncodingQuality)} {audioArgs} {videoFilteringArgs} {MP3MetadataArgs}";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Flac:
                    {
                        string channelArgs = ConversionJob_FFMPEG.ComputeAudioChannelArgs(this.ConversionPreset);

                        // http://taer-naguur.blogspot.fr/2013/11/flac-audio-encoding-with-ffmpeg.html
                        string encoderArgs = $"{dropVideoArgs} -compression_level 12 {channelArgs}";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Gif:
                    {
                        // http://blog.pkh.me/p/21-high-quality-gif-with-ffmpeg.html
                        string fileName = Path.GetFileName(this.InputFilePath);
                        string tempPath = Path.GetTempPath();
                        string paletteFilePath = PathHelpers.GenerateUniquePath(tempPath + fileName + " - palette.png");

                        string transformArgs = ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset);

                        // fps.
                        int framesPerSecond = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoFramesPerSecond);
                        transformArgs = ConversionJob_FFMPEG.AppendFilter(transformArgs, $"fps={Math.Max(1, framesPerSecond)}");

                        // Generate palette.
                        string encoderArgs = $"-vf \"{transformArgs},palettegen\"";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{paletteFilePath}\"";
                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass("Indexing colors", arguments, paletteFilePath));

                        // Create gif.
                        encoderArgs = $"-i \"{paletteFilePath}\" -lavfi \"{transformArgs}[x];[x][1:v]paletteuse\"";
                        arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";
                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Ico:
                    {
                        // Keep the alpha channel (transparent icons, github PR #808).
                        string encoderArgs = "-pix_fmt bgra";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Jpg:
                    {
                        int encodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.ImageQuality);

                        float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.ImageScale);
                        string scaleArgs = string.Empty;
                        if (Math.Abs(scaleFactor - 1f) >= 0.005f)
                        {
                            scaleArgs = $"-vf scale=iw*{scaleFactor.ToString("#.##", CultureInfo.InvariantCulture)}:ih*{scaleFactor.ToString("#.##", CultureInfo.InvariantCulture)}";
                        }

                        string encoderArgs = $"-q:v {this.JPGQualityToQualityIndex(encodingQuality)} {scaleArgs}";

                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Mp3:
                    {
                        string channelArgs = ConversionJob_FFMPEG.ComputeAudioChannelArgs(this.ConversionPreset);

                        string encoderArgs = string.Empty;
                        EncodingMode encodingMode = this.ConversionPreset.GetSettingsValue<EncodingMode>(ConversionPreset.ConversionSettingKeys.AudioEncodingMode);
                        int encodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);
                        switch (encodingMode)
                        {
                            case EncodingMode.Mp3VBR:
                                encoderArgs = $"{dropVideoArgs} -codec:a libmp3lame -q:a {this.MP3VBRBitrateToQualityIndex(encodingQuality)} {channelArgs} {MP3MetadataArgs}";
                                break;

                            case EncodingMode.Mp3CBR:
                                encoderArgs = $"{dropVideoArgs} -codec:a libmp3lame -b:a {encodingQuality}k {channelArgs} {MP3MetadataArgs}";
                                break;

                            default:
                                break;
                        }

                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Mkv:
                case OutputType.Mp4:
                    {
                        // https://trac.ffmpeg.org/wiki/Encode/H.264
                        // https://trac.ffmpeg.org/wiki/Encode/H.265
                        // https://trac.ffmpeg.org/wiki/Encode/AV1
                        // https://trac.ffmpeg.org/wiki/Encode/AAC
                        VideoCodec videoCodec = this.GetVideoCodec();
                        int videoEncodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoQuality);
                        VideoEncodingSpeed videoEncodingSpeed = this.ConversionPreset.GetSettingsValue<VideoEncodingSpeed>(ConversionPreset.ConversionSettingKeys.VideoEncodingSpeed);
                        int audioEncodingBitrate = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);

                        string inputArgs;
                        string pixelFormat;
                        string videoCodecArgs = this.ComputeVideoEncoderArgs(videoCodec, hardwareAccelerationMode, videoEncodingQuality, videoEncodingSpeed, out inputArgs, out pixelFormat);

                        // Audio track and burnt-in subtitles (github issue #768).
                        int audioTrack = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioTrack);
                        int subtitleTrack = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.SubtitleTrack);

                        // Filters always run on the CPU (decoded frames are downloaded from the GPU if needed), so rotation and scaling work with every encoder.
                        string transformArgs = ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset);
                        if (subtitleTrack > 0)
                        {
                            // Text subtitles (srt, ass, ...) are drawn on the picture.
                            transformArgs = ConversionJob_FFMPEG.AppendFilter(transformArgs, $"subtitles={ConversionJob_FFMPEG.EscapeFilterPath(this.InputFilePath)}:si={subtitleTrack - 1}");
                        }

                        transformArgs = ConversionJob_FFMPEG.AppendFilter(transformArgs, $"format={pixelFormat}");
                        string videoFilteringArgs = ConversionJob_FFMPEG.Encapsulate("-vf", transformArgs);

                        string audioArgs = "-an";
                        string mapArgs = string.Empty;
                        if (this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio))
                        {
                            audioArgs = $"-c:a aac -qscale:a {this.AACBitrateToQualityIndex(audioEncodingBitrate)}";
                            bool keepSubtitles = this.ConversionPreset.OutputType == OutputType.Mkv && subtitleTrack <= 0;
                            mapArgs = ConversionJob_FFMPEG.ComputeAudioTrackMapArgs(audioTrack, keepSubtitles);
                        }

                        string containerArgs;
                        if (this.ConversionPreset.OutputType == OutputType.Mp4)
                        {
                            // MP4 can't store most subtitle formats (they made the whole conversion fail): drop them.
                            // faststart: the file can start playing before being fully downloaded.
                            containerArgs = "-sn -movflags +faststart";
                            if (videoCodec == VideoCodec.H265)
                            {
                                // Required by Apple players to recognize HEVC.
                                containerArgs += " -tag:v hvc1";
                            }
                        }
                        else if (subtitleTrack > 0)
                        {
                            // The subtitles are drawn on the picture: don't keep them as a separate track too.
                            containerArgs = "-sn";
                        }
                        else
                        {
                            // MKV can store any subtitle: keep them as they are.
                            containerArgs = "-c:s copy";
                        }

                        string encoderArgs = $"{mapArgs} {videoCodecArgs} {audioArgs} {videoFilteringArgs} {containerArgs}";

                        string arguments = $"{baseArgs} {inputArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Ogg:
                    {
                        string channelArgs = ConversionJob_FFMPEG.ComputeAudioChannelArgs(this.ConversionPreset);

                        int encodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);
                        string encoderArgs = $"-vn -codec:a libvorbis -qscale:a {this.OGGVBRBitrateToQualityIndex(encodingQuality)} {channelArgs}";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Ogv:
                    {
                        // https://trac.ffmpeg.org/wiki/TheoraVorbisEncodingGuide
                        int videoEncodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoQuality);
                        int audioEncodingBitrate = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);

                        string transformArgs = ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset);
                        string videoFilteringArgs = ConversionJob_FFMPEG.Encapsulate("-vf", transformArgs);

                        string audioArgs = "-an";
                        if (this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio))
                        {
                            audioArgs = $"-codec:a libvorbis -qscale:a {this.OGGVBRBitrateToQualityIndex(audioEncodingBitrate)}";
                        }

                        string encoderArgs = $"-sn -codec:v libtheora -qscale:v {this.OGVTheoraQualityToQualityIndex(videoEncodingQuality)} {audioArgs} {videoFilteringArgs}";

                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Png:
                    {
                        float scaleFactor = this.ConversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.ImageScale);
                        string scaleArgs = string.Empty;
                        if (Math.Abs(scaleFactor - 1f) >= 0.005f)
                        {
                            scaleArgs = $"-vf scale=iw*{scaleFactor.ToString("#.##", CultureInfo.InvariantCulture)}:ih*{scaleFactor.ToString("#.##", CultureInfo.InvariantCulture)}";
                        }

                        // http://www.howtogeek.com/203979/is-the-png-format-lossless-since-it-has-a-compression-parameter/
                        string encoderArgs = $"-compression_level 100 {scaleArgs}";

                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Wav:
                    {
                        string channelArgs = ConversionJob_FFMPEG.ComputeAudioChannelArgs(this.ConversionPreset);

                        EncodingMode encodingMode = this.ConversionPreset.GetSettingsValue<EncodingMode>(ConversionPreset.ConversionSettingKeys.AudioEncodingMode);
                        string encoderArgs = $"-vn -acodec {this.WAVEncodingToCodecArgument(encodingMode)} {channelArgs}";
                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                case OutputType.Webm:
                    {
                        // https://trac.ffmpeg.org/wiki/Encode/VP9
                        int videoEncodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.VideoQuality);
                        int audioEncodingQuality = this.ConversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioBitrate);

                        string encodingArgs = string.Empty;
                        if (videoEncodingQuality == 63)
                        {
                            // Replace maximum quality settings by lossless compression.
                            encodingArgs = $"-lossless 1";
                        }
                        else
                        {
                            encodingArgs = $"-crf {this.WebmQualityToCRF(videoEncodingQuality)} -b:v 0";
                        }

                        string transformArgs = ConversionJob_FFMPEG.ComputeTransformArgs(this.ConversionPreset);
                        string videoFilteringArgs = ConversionJob_FFMPEG.Encapsulate("-vf", transformArgs);

                        string audioArgs = "-an";
                        if (this.ConversionPreset.GetSettingsValue<bool>(ConversionPreset.ConversionSettingKeys.EnableAudio))
                        {
                            audioArgs = $"-c:a libvorbis -qscale:a {this.OGGVBRBitrateToQualityIndex(audioEncodingQuality)}";
                        }

                        // row-mt: use all the CPU cores (libvpx is single threaded per row by default, which is very slow).
                        string encoderArgs = $"-sn -c:v libvpx-vp9 -row-mt 1 {encodingArgs} {audioArgs} {videoFilteringArgs}";

                        string arguments = $"{baseArgs} -i \"{this.InputFilePath}\" {encoderArgs} \"{this.OutputFilePath}\"";

                        this.ffmpegArgumentStringByPass.Add(new FFMpegPass(arguments));
                    }

                    break;

                default:
                    throw new NotImplementedException("Converter not implemented for output file type " +
                                                      this.ConversionPreset.OutputType);
            }

            if (this.ffmpegArgumentStringByPass.Count == 0)
            {
                throw new Exception("No ffmpeg arguments generated.");
            }

            for (int index = 0; index < this.ffmpegArgumentStringByPass.Count; index++)
            {
                if (string.IsNullOrEmpty(this.ffmpegArgumentStringByPass[index].Arguments))
                {
                    throw new Exception("Invalid ffmpeg process arguments.");
                }
            }
        }

        protected override void Convert()
        {
            if (this.ConversionPreset == null)
            {
                throw new Exception("The conversion preset must be valid.");
            }

            FFMpegExecutionResult result = this.ExecuteFFMpegPasses();

            if (!result.IsSuccess && this.CanRetryWithSoftwareEncoding())
            {
                Diagnostics.Debug.Log(string.Empty);
                Diagnostics.Debug.Log($"GPU encoding ({this.currentHardwareAccelerationMode}) failed: {result.ErrorMessage}");
                Diagnostics.Debug.Log("Retry with software (CPU) encoding.");

                this.UserState = Properties.Resources.GpuEncodingFailedRetryingSoftwareEncode;
                this.CleanIntermediateFiles();
                PathHelpers.TryDeleteFile(this.OutputFilePath);

                this.currentHardwareAccelerationMode = Helpers.HardwareAccelerationMode.Off;
                this.FillFFMpegArgumentsList(this.currentHardwareAccelerationMode);
                this.softwareFallbackUsed = true;

                result = this.ExecuteFFMpegPasses();
            }

            this.CleanIntermediateFiles();

            if (this.CancelIsRequested)
            {
                // The job is already marked as canceled.
                return;
            }

            if (!result.IsSuccess)
            {
                this.ConversionFailed(string.IsNullOrEmpty(result.ErrorMessage) ? Properties.Resources.ErrorConversionFailed : result.ErrorMessage);
                return;
            }

            if (this.softwareFallbackUsed)
            {
                this.SetInformationMessage(Properties.Resources.GpuEncodingFailedAndRetriedWithSoftwareEncoding);
            }
        }

        private Helpers.HardwareAccelerationMode ResolveHardwareAccelerationMode()
        {
            if (!this.IsHardwareAccelerationSupportedByOutput)
            {
                return Helpers.HardwareAccelerationMode.Off;
            }

            Helpers.HardwareAccelerationMode mode = this.SettingsService.Settings.HardwareAccelerationMode;
            if (mode == Helpers.HardwareAccelerationMode.Auto)
            {
                mode = HardwareEncoderDetector.ResolveAutoMode(this.ffmpegPath, this.GetVideoCodec());
            }

            return mode;
        }

        private VideoCodec GetVideoCodec()
        {
            string codec = this.ConversionPreset.GetSettingsValue(ConversionPreset.ConversionSettingKeys.VideoCodec);
            if (!string.IsNullOrEmpty(codec) && Enum.TryParse(codec, true, out VideoCodec videoCodec))
            {
                return videoCodec;
            }

            return VideoCodec.H264;
        }

        private bool IsInputVideo()
        {
            string extension = Path.GetExtension(this.InputFilePath);
            if (string.IsNullOrEmpty(extension))
            {
                return false;
            }

            return Helpers.GetExtensionCategory(extension.Substring(1).ToLowerInvariant()) == Helpers.InputCategoryNames.Video;
        }

        private bool CanRetryWithSoftwareEncoding()
        {
            if (this.CancelIsRequested || this.softwareFallbackUsed)
            {
                return false;
            }

            if (this.currentHardwareAccelerationMode == Helpers.HardwareAccelerationMode.Off || !this.IsHardwareAccelerationSupportedByOutput)
            {
                return false;
            }

            return this.SettingsService.Settings.AutoRetrySoftwareEncodingOnGpuFailure;
        }

        private FFMpegExecutionResult ExecuteFFMpegPasses()
        {
            for (int index = 0; index < this.ffmpegArgumentStringByPass.Count; index++)
            {
                if (this.CancelIsRequested)
                {
                    return new FFMpegExecutionResult(false, Properties.Resources.ErrorCanceled);
                }

                this.currentPassIndex = index;
                FFMpegExecutionResult result = this.RunFFmpegPass(this.ffmpegArgumentStringByPass[index]);
                if (!result.IsSuccess)
                {
                    return result;
                }
            }

            return new FFMpegExecutionResult(true, string.Empty);
        }

        private FFMpegExecutionResult RunFFmpegPass(FFMpegPass pass)
        {
            this.UserState = pass.Name;

            Diagnostics.Debug.Log($"Execute command: {this.ffmpegPath} {pass.Arguments}.");
            Diagnostics.Debug.Log(string.Empty);

            // Reset progress tracking for this pass.
            Interlocked.Exchange(ref this.fileDurationTicks, 0);
            Interlocked.Exchange(ref this.lastPositionTicks, -1);
            long now = DateTime.UtcNow.Ticks;
            Interlocked.Exchange(ref this.lastOutputTimestampTicks, now);
            Interlocked.Exchange(ref this.lastPositionChangeTimestampTicks, now);

            Queue<string> lastLogLines = new Queue<string>();
            object logLock = new object();

            ProcessStartInfo startInfo = new ProcessStartInfo(this.ffmpegPath, pass.Arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            string watchdogFailure = null;

            using (Process process = new Process { StartInfo = startInfo })
            {
                // Both streams MUST be read concurrently: ffmpeg writes progress on stdout and logs on stderr.
                // Reading only one of them lets the other pipe buffer fill up, and then ffmpeg blocks forever (github issues #749, #780, #800).
                process.OutputDataReceived += (sender, eventArgs) =>
                {
                    if (eventArgs.Data == null)
                    {
                        return;
                    }

                    Interlocked.Exchange(ref this.lastOutputTimestampTicks, DateTime.UtcNow.Ticks);
                    this.ParseProgressLine(eventArgs.Data);
                };

                process.ErrorDataReceived += (sender, eventArgs) =>
                {
                    if (eventArgs.Data == null)
                    {
                        return;
                    }

                    Interlocked.Exchange(ref this.lastOutputTimestampTicks, DateTime.UtcNow.Ticks);
                    Diagnostics.Debug.Log($"ffmpeg output: {eventArgs.Data}");
                    this.ParseLogLine(eventArgs.Data);

                    if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                    {
                        lock (logLock)
                        {
                            lastLogLines.Enqueue(eventArgs.Data);
                            while (lastLogLines.Count > MaximumLogLinesKeptForErrorReport)
                            {
                                lastLogLines.Dequeue();
                            }
                        }
                    }
                };

                try
                {
                    process.Start();
                }
                catch (Exception exception)
                {
                    Diagnostics.Debug.Log($"Failed to start ffmpeg: {exception}");
                    return new FFMpegExecutionResult(false, Properties.Resources.ErrorFailedToLaunchFFMPEG);
                }

                lock (this.processLock)
                {
                    this.currentProcess = process;
                }

                try
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    // Poll instead of blocking, to react to cancellation and to detect a frozen ffmpeg.
                    while (!process.WaitForExit(250))
                    {
                        if (this.CancelIsRequested)
                        {
                            this.KillCurrentProcess();
                            continue;
                        }

                        DateTime utcNow = DateTime.UtcNow;
                        TimeSpan silenceDuration = utcNow - new DateTime(Interlocked.Read(ref this.lastOutputTimestampTicks), DateTimeKind.Utc);
                        TimeSpan noProgressDuration = utcNow - new DateTime(Interlocked.Read(ref this.lastPositionChangeTimestampTicks), DateTimeKind.Utc);
                        if (watchdogFailure == null && (silenceDuration > NoOutputTimeout || noProgressDuration > NoProgressTimeout))
                        {
                            TimeSpan stalledDuration = silenceDuration > noProgressDuration ? silenceDuration : noProgressDuration;
                            watchdogFailure = string.Format(Properties.Resources.ErrorFFMPEGStoppedResponding, (int)stalledDuration.TotalMinutes);
                            Diagnostics.Debug.Log($"ffmpeg does not progress anymore (no output for {silenceDuration}, no progress for {noProgressDuration}): kill it.");
                            this.KillCurrentProcess();
                        }
                    }

                    // The parameterless overload also waits for the end of the asynchronous stream readers.
                    process.WaitForExit();
                }
                finally
                {
                    lock (this.processLock)
                    {
                        this.currentProcess = null;
                    }
                }

                if (this.CancelIsRequested)
                {
                    return new FFMpegExecutionResult(false, Properties.Resources.ErrorCanceled);
                }

                if (watchdogFailure != null)
                {
                    return new FFMpegExecutionResult(false, watchdogFailure);
                }

                int exitCode = process.ExitCode;
                Diagnostics.Debug.Log($"ffmpeg exited with code {exitCode}.");

                if (exitCode != 0)
                {
                    string errorMessage;
                    lock (logLock)
                    {
                        errorMessage = ConversionJob_FFMPEG.FindMostRelevantErrorLine(lastLogLines, this.InputFilePath, this.OutputFilePath);
                    }

                    if (string.IsNullOrEmpty(errorMessage))
                    {
                        errorMessage = string.Format(Properties.Resources.ErrorFFMPEGExitCode, exitCode);
                    }

                    return new FFMpegExecutionResult(false, errorMessage);
                }

                string passOutputPath = string.IsNullOrEmpty(pass.FileToDelete) ? this.OutputFilePath : pass.FileToDelete;
                if (!File.Exists(passOutputPath) || new FileInfo(passOutputPath).Length == 0)
                {
                    return new FFMpegExecutionResult(false, Properties.Resources.ErrorCantFindOutputFiles);
                }
            }

            this.ReportPassProgress(1f);
            return new FFMpegExecutionResult(true, string.Empty);
        }

        private static string FindMostRelevantErrorLine(IEnumerable<string> lines, string inputFilePath, string outputFilePath)
        {
            string lastLine = null;
            string lastErrorLine = null;
            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();
                if (trimmedLine.Length == 0)
                {
                    continue;
                }

                lastLine = trimmedLine;

                // Remove file names from log to avoid false positives when some words like 'Error' are in file name (github issue #247).
                string lineWithoutFileNames = trimmedLine;
                if (!string.IsNullOrEmpty(inputFilePath))
                {
                    lineWithoutFileNames = lineWithoutFileNames.Replace(inputFilePath, string.Empty);
                }

                if (!string.IsNullOrEmpty(outputFilePath))
                {
                    lineWithoutFileNames = lineWithoutFileNames.Replace(outputFilePath, string.Empty);
                }

                if (lineWithoutFileNames.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("invalid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("unsupported", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("not supported", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("No such file", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("cannot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lineWithoutFileNames.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // "Conversion failed!" is the generic last line printed by ffmpeg: keep the more specific line printed before.
                    if (lastErrorLine == null || trimmedLine.IndexOf("Conversion failed", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        lastErrorLine = trimmedLine;
                    }
                }
            }

            return lastErrorLine ?? lastLine;
        }

        private static bool TryParseTimeSpan(Match match, out long ticks)
        {
            ticks = 0;
            if (!match.Success)
            {
                return false;
            }

            if (!int.TryParse(match.Groups["hours"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours) ||
                !int.TryParse(match.Groups["minutes"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes) ||
                !double.TryParse(match.Groups["seconds"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
            {
                return false;
            }

            ticks = TimeSpan.FromHours(hours).Ticks + TimeSpan.FromMinutes(minutes).Ticks + (long)(seconds * TimeSpan.TicksPerSecond);
            return true;
        }

        private void ParseLogLine(string line)
        {
            // The input duration is printed in the header: "  Duration: 00:01:23.45, start: 0.000000, bitrate: 1234 kb/s".
            // The first one found is the duration of the main input.
            if (Interlocked.Read(ref this.fileDurationTicks) <= 0)
            {
                if (TryParseTimeSpan(DurationRegex.Match(line), out long durationTicks) && durationTicks > 0)
                {
                    Interlocked.Exchange(ref this.fileDurationTicks, durationTicks);
                }

                return;
            }

            // Fallback for custom commands that would disable -progress: use the stats line ("frame=... time=00:00:12.34 bitrate=...").
            if (line.StartsWith("frame=", StringComparison.Ordinal) || line.StartsWith("size=", StringComparison.Ordinal))
            {
                if (TryParseTimeSpan(StatsTimeRegex.Match(line), out long positionTicks))
                {
                    this.OnPositionUpdated(positionTicks);
                }
            }
        }

        private void ParseProgressLine(string line)
        {
            // -progress output is a list of key=value lines. See https://ffmpeg.org/ffmpeg.html#Advanced-options (-progress).
            int separatorIndex = line.IndexOf('=');
            if (separatorIndex <= 0)
            {
                return;
            }

            string key = line.Substring(0, separatorIndex).Trim();
            string value = line.Substring(separatorIndex + 1).Trim();

            switch (key)
            {
                case "out_time_us":
                case "out_time_ms": // Despite its name, this value is also in microseconds.
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long microseconds) && microseconds >= 0)
                    {
                        this.OnPositionUpdated(microseconds * 10);
                    }

                    break;

                case "frame":
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long frame))
                    {
                        // Frames are progress too (useful when there is no timestamp, like for images).
                        this.OnActivity(frame);
                    }

                    break;

                case "progress":
                    if (value == "end")
                    {
                        this.ReportPassProgress(1f);
                    }

                    break;
            }
        }

        private void OnActivity(long frame)
        {
            if (frame != Interlocked.Exchange(ref this.lastFrame, frame))
            {
                Interlocked.Exchange(ref this.lastPositionChangeTimestampTicks, DateTime.UtcNow.Ticks);
            }
        }

        private void OnPositionUpdated(long positionTicks)
        {
            if (positionTicks != Interlocked.Exchange(ref this.lastPositionTicks, positionTicks))
            {
                Interlocked.Exchange(ref this.lastPositionChangeTimestampTicks, DateTime.UtcNow.Ticks);
            }

            long durationTicks = Interlocked.Read(ref this.fileDurationTicks);
            if (durationTicks > 0)
            {
                this.ReportPassProgress(positionTicks / (float)durationTicks);
            }
        }

        private void ReportPassProgress(float passProgress)
        {
            int passCount = Math.Max(1, this.ffmpegArgumentStringByPass.Count);
            passProgress = Math.Max(0f, Math.Min(1f, passProgress));
            float progress = (this.currentPassIndex + passProgress) / passCount;

            // Never go backward (for example when a pass restarts).
            if (progress > this.Progress || passProgress >= 1f)
            {
                this.Progress = Math.Max(0f, Math.Min(1f, progress));
            }
        }

        private void KillCurrentProcess()
        {
            Process process;
            lock (this.processLock)
            {
                process = this.currentProcess;
            }

            if (process == null)
            {
                return;
            }

            try
            {
                if (!process.HasExited)
                {
                    Diagnostics.Debug.Log("Kill ffmpeg process.");
                    process.Kill();
                }
            }
            catch (Exception exception)
            {
                // The process may have exited in the meantime.
                Diagnostics.Debug.Log($"Can't kill ffmpeg process: {exception.Message}");
            }
        }

        private void CleanIntermediateFiles()
        {
            for (int index = 0; index < this.ffmpegArgumentStringByPass.Count; index++)
            {
                FFMpegPass currentPass = this.ffmpegArgumentStringByPass[index];

                if (string.IsNullOrEmpty(currentPass.FileToDelete) || !File.Exists(currentPass.FileToDelete))
                {
                    continue;
                }

                Diagnostics.Debug.Log($"Delete intermediate file {currentPass.FileToDelete}.");
                PathHelpers.TryDeleteFile(currentPass.FileToDelete);
            }
        }

        private struct FFMpegExecutionResult
        {
            public readonly bool IsSuccess;
            public readonly string ErrorMessage;

            public FFMpegExecutionResult(bool isSuccess, string errorMessage)
            {
                this.IsSuccess = isSuccess;
                this.ErrorMessage = errorMessage;
            }
        }

        private struct FFMpegPass
        {
            public string Name;
            public string Arguments;
            public string FileToDelete;

            public FFMpegPass(string name, string arguments, string fileToDelete)
            {
                this.Name = name;
                this.Arguments = arguments;
                this.FileToDelete = fileToDelete;
            }

            public FFMpegPass(string arguments)
            {
                this.Name = Properties.Resources.ConversionStateConversion;
                this.Arguments = arguments;
                this.FileToDelete = string.Empty;
            }
        }
    }
}
