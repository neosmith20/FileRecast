// <copyright file="ConversionJob_FFMPEG.Converters.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Globalization;

    using FileConverter.Controls;

    public partial class ConversionJob_FFMPEG
    {
        private static string Encapsulate(string optionName, string args)
        {
            if (string.IsNullOrEmpty(args))
            {
                return string.Empty;
            }

            return $"{optionName} \"{args}\"";
        }

        /// <summary>
        /// Compute the argument needed to change the number of channels in an audio file.
        /// </summary>
        /// <param name="conversionPreset">The conversion preset</param>
        /// <returns>The argument string.</returns>
        /// https://trac.ffmpeg.org/wiki/AudioChannelManipulation
        private static string ComputeAudioChannelArgs(ConversionPreset conversionPreset)
        {
            string channelArgs = string.Empty;
            int channelCount = conversionPreset.GetSettingsValue<int>(ConversionPreset.ConversionSettingKeys.AudioChannelCount);
            if (channelCount > 0)
            {
                channelArgs = $"-ac {channelCount}";
            }

            return channelArgs;
        }

        /// <summary>
        /// Appends a filter to a comma separated filter chain.
        /// </summary>
        /// <param name="filterChain">The existing filter chain (may be empty).</param>
        /// <param name="filter">The filter to append.</param>
        /// <returns>The new filter chain.</returns>
        /// <summary>
        /// Quotes a file path for a filter option inside -vf (for example the subtitles filter).
        /// Two escaping levels: the filter option value (\ ' :) then the filter graph (single quotes).
        /// See https://ffmpeg.org/ffmpeg-filters.html#Notes-on-filtergraph-escaping.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <returns>The quoted value.</returns>
        internal static string EscapeFilterPath(string path)
        {
            string optionValue = path.Replace('\\', '/').Replace("'", "\\'").Replace(":", "\\:");
            return "'" + optionValue.Replace("'", "'\\''") + "'";
        }

        /// <summary>
        /// Computes the stream selection (-map) for the audio track setting, empty to let ffmpeg choose.
        /// </summary>
        /// <param name="audioTrack">0: automatic, -1: all the audio tracks, n: the n-th audio track.</param>
        /// <param name="keepSubtitles">Whether all the subtitle streams are kept (mkv).</param>
        /// <returns>The arguments.</returns>
        internal static string ComputeAudioTrackMapArgs(int audioTrack, bool keepSubtitles)
        {
            if (audioTrack == 0)
            {
                return string.Empty;
            }

            string audioMap = audioTrack < 0 ? "-map 0:a?" : $"-map 0:a:{audioTrack - 1}";
            string subtitleMap = keepSubtitles ? " -map 0:s?" : string.Empty;
            return $"-map 0:v:0 {audioMap}{subtitleMap}";
        }

        private static string AppendFilter(string filterChain, string filter)
        {
            if (string.IsNullOrEmpty(filter))
            {
                return filterChain ?? string.Empty;
            }

            if (string.IsNullOrEmpty(filterChain))
            {
                return filter;
            }

            return filterChain + "," + filter;
        }

        /// <summary>
        /// Compute the scale and rotation filters (run on the CPU, so they work whatever the encoder is).
        /// </summary>
        /// <param name="conversionPreset">The conversion preset.</param>
        /// <returns>The filter chain (without the -vf option).</returns>
        private static string ComputeTransformArgs(ConversionPreset conversionPreset)
        {
            float scaleFactor = conversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoScale);
            if (scaleFactor <= 0f)
            {
                scaleFactor = 1f;
            }

            string scaleFactorString = scaleFactor.ToString("0.###", CultureInfo.InvariantCulture);
            string scaleArgs = string.Empty;

            if (conversionPreset.OutputType == OutputType.Mkv || conversionPreset.OutputType == OutputType.Mp4)
            {
                // These presets use H.264/H.265/AV1 codecs with 4:2:0 chroma subsampling: the size of the video needs to be divisible by 2.
                scaleArgs = string.Format("scale=trunc(iw*{0}/2)*2:trunc(ih*{0}/2)*2", scaleFactorString);
            }
            else if (Math.Abs(scaleFactor - 1f) >= 0.005f)
            {
                scaleArgs = string.Format("scale=iw*{0}:ih*{0}", scaleFactorString);
            }

            float rotationAngleInDegrees = conversionPreset.GetSettingsValue<float>(ConversionPreset.ConversionSettingKeys.VideoRotation);
            string rotationArgs = string.Empty;
            if (Math.Abs(rotationAngleInDegrees - 0f) >= 0.05f)
            {
                // Transpose:
                // 0: 90 CounterClockwise and vertical flip
                // 1: 90 Clockwise
                // 2: 90 CounterClockwise 
                // 3: 90 Clockwise and vertical flip
                if (Math.Abs(rotationAngleInDegrees - 90f) <= 0.05f)
                {
                    rotationArgs = "transpose=2";
                }
                else if (Math.Abs(rotationAngleInDegrees - 180f) <= 0.05f)
                {
                    rotationArgs = "vflip,hflip";
                }
                else if (Math.Abs(rotationAngleInDegrees - 270f) <= 0.05f)
                {
                    rotationArgs = "transpose=1";
                }
                else
                {
                    Diagnostics.Debug.LogError($"Unsupported rotation: {rotationAngleInDegrees}°");
                }
            }

            // Build vf args content (scale=..., transpose=...)
            return ConversionJob_FFMPEG.AppendFilter(scaleArgs, rotationArgs);
        }

        /// <summary>
        /// Compute the video encoder arguments for the MP4 and MKV outputs.
        /// </summary>
        /// <param name="codec">The video codec.</param>
        /// <param name="mode">The hardware acceleration mode (Off for software encoding, Auto must already be resolved).</param>
        /// <param name="quality">The quality setting (0-51, higher is better).</param>
        /// <param name="encodingSpeed">The encoding speed setting.</param>
        /// <param name="inputArgs">Returns the arguments to put before the input file (hardware decoding).</param>
        /// <param name="pixelFormat">Returns the pixel format expected by the encoder.</param>
        /// <returns>The encoder arguments.</returns>
        private string ComputeVideoEncoderArgs(VideoCodec codec, Helpers.HardwareAccelerationMode mode, int quality, VideoEncodingSpeed encodingSpeed, out string inputArgs, out string pixelFormat)
        {
            int h264Crf = this.H264QualityToCRF(quality);
            int av1Crf = ConversionJob_FFMPEG.H264CrfToAV1Crf(h264Crf);

            switch (mode)
            {
                case Helpers.HardwareAccelerationMode.CUDA:
                    {
                        // NVIDIA: decode with NVDEC when possible (ffmpeg silently falls back to software decoding otherwise),
                        // frames are downloaded to system memory so CPU filters (scale, rotate) can be used, then encoded with NVENC.
                        inputArgs = "-hwaccel cuda";
                        pixelFormat = "yuv420p";

                        string encoder = HardwareEncoderDetector.GetHardwareEncoderName(codec, mode);
                        int nvencQuality = Math.Max(1, Math.Min(51, h264Crf));

                        // Constant quality mode (VBR with a target quality and no bitrate limit).
                        return $"-c:v {encoder} -preset {this.H264EncodingSpeedToNVENCPreset(encodingSpeed)} -tune hq -rc vbr -cq {nvencQuality} -b:v 0";
                    }

                case Helpers.HardwareAccelerationMode.AMF:
                    {
                        // AMD: decode with D3D11VA when possible, encode with AMF.
                        inputArgs = "-hwaccel d3d11va";
                        pixelFormat = "nv12";

                        string encoder = HardwareEncoderDetector.GetHardwareEncoderName(codec, mode);
                        string amfQuality = this.H264EncodingSpeedToAMFQuality(encodingSpeed);

                        if (codec == VideoCodec.AV1)
                        {
                            // AV1 AMF quantizers range is 0-255.
                            int amfAv1QP = Math.Max(0, Math.Min(255, av1Crf * 4));
                            return $"-c:v {encoder} -usage transcoding -quality {amfQuality} -rc cqp -qp_i {amfAv1QP} -qp_p {amfAv1QP}";
                        }

                        int amfQP = Math.Max(0, Math.Min(51, h264Crf));
                        if (codec == VideoCodec.H265)
                        {
                            return $"-c:v {encoder} -usage transcoding -quality {amfQuality} -rc cqp -qp_i {amfQP} -qp_p {amfQP}";
                        }

                        int amfBFrameQP = Math.Min(51, amfQP + 2);
                        return $"-c:v {encoder} -usage transcoding -quality {amfQuality} -rc cqp -qp_i {amfQP} -qp_p {amfQP} -qp_b {amfBFrameQP}";
                    }

                case Helpers.HardwareAccelerationMode.QSV:
                    {
                        // Intel: decode with D3D11VA when possible, encode with Quick Sync (oneVPL) in intelligent constant quality mode.
                        inputArgs = "-hwaccel d3d11va";
                        pixelFormat = "nv12";

                        string encoder = HardwareEncoderDetector.GetHardwareEncoderName(codec, mode);
                        int qsvQuality = codec == VideoCodec.AV1 ? Math.Max(1, Math.Min(255, av1Crf * 4)) : Math.Max(1, Math.Min(51, h264Crf));

                        return $"-c:v {encoder} -preset {this.H264EncodingSpeedToQSVPreset(encodingSpeed)} -global_quality {qsvQuality}";
                    }

                default:
                    {
                        inputArgs = string.Empty;
                        pixelFormat = "yuv420p";

                        switch (codec)
                        {
                            case VideoCodec.H265:
                                // x265 CRF 28 is roughly equivalent to x264 CRF 23.
                                int x265Crf = Math.Min(51, h264Crf + 5);
                                return $"-c:v libx265 -preset {this.H264EncodingSpeedToPreset(encodingSpeed)} -crf {x265Crf} -x265-params log-level=error";

                            case VideoCodec.AV1:
                                if (HardwareEncoderDetector.IsEncoderAvailable(this.ffmpegPath, "libsvtav1"))
                                {
                                    return $"-c:v libsvtav1 -preset {ConversionJob_FFMPEG.EncodingSpeedToSvtAv1Preset(encodingSpeed)} -crf {av1Crf}";
                                }

                                // libaom is slower, use multithreading and a fast enough default speed.
                                return $"-c:v libaom-av1 -cpu-used {ConversionJob_FFMPEG.EncodingSpeedToAomCpuUsed(encodingSpeed)} -row-mt 1 -crf {av1Crf} -b:v 0";

                            default:
                                return $"-c:v libx264 -preset {this.H264EncodingSpeedToPreset(encodingSpeed)} -crf {h264Crf}";
                        }
                    }
            }
        }

        /// <summary>
        /// Converts a H.264 constant rate factor (0-51) into an AV1 one (0-63) giving a similar visual quality.
        /// </summary>
        /// <param name="h264Crf">The H.264 CRF.</param>
        /// <returns>The AV1 CRF.</returns>
        private static int H264CrfToAV1Crf(int h264Crf)
        {
            return Math.Max(0, Math.Min(63, (int)Math.Round(h264Crf * 1.3f)));
        }

        private static int EncodingSpeedToSvtAv1Preset(VideoEncodingSpeed encodingSpeed)
        {
            // SVT-AV1 presets range from 0 (slowest) to 13 (fastest).
            switch (encodingSpeed)
            {
                case VideoEncodingSpeed.UltraFast:
                    return 12;
                case VideoEncodingSpeed.SuperFast:
                    return 11;
                case VideoEncodingSpeed.VeryFast:
                    return 10;
                case VideoEncodingSpeed.Faster:
                    return 9;
                case VideoEncodingSpeed.Fast:
                    return 8;
                case VideoEncodingSpeed.Medium:
                    return 7;
                case VideoEncodingSpeed.Slow:
                    return 5;
                case VideoEncodingSpeed.Slower:
                    return 4;
                case VideoEncodingSpeed.VerySlow:
                    return 2;
            }

            throw new ArgumentOutOfRangeException(nameof(encodingSpeed), encodingSpeed, "Unknown encoding speed.");
        }

        private static int EncodingSpeedToAomCpuUsed(VideoEncodingSpeed encodingSpeed)
        {
            // libaom cpu-used ranges from 0 (slowest) to 8 (fastest).
            switch (encodingSpeed)
            {
                case VideoEncodingSpeed.UltraFast:
                case VideoEncodingSpeed.SuperFast:
                    return 8;
                case VideoEncodingSpeed.VeryFast:
                    return 7;
                case VideoEncodingSpeed.Faster:
                case VideoEncodingSpeed.Fast:
                    return 6;
                case VideoEncodingSpeed.Medium:
                    return 5;
                case VideoEncodingSpeed.Slow:
                    return 4;
                case VideoEncodingSpeed.Slower:
                    return 3;
                case VideoEncodingSpeed.VerySlow:
                    return 2;
            }

            throw new ArgumentOutOfRangeException(nameof(encodingSpeed), encodingSpeed, "Unknown encoding speed.");
        }

        /// <summary>
        /// Convert bitrate in <c>mp3</c> encoder quality index.
        /// </summary>
        /// <param name="bitrate">Wanted bitrate value.</param>
        /// <returns>The <c>mp3</c> encoder quality index associated to the given bitrate value.</returns>
        /// https://trac.ffmpeg.org/wiki/Encode/MP3
        private int MP3VBRBitrateToQualityIndex(int bitrate)
        {
            switch (bitrate)
            {
                case 245:
                    return 0;

                case 225:
                    return 1;

                case 190:
                    return 2;

                case 175:
                    return 3;

                case 165:
                    return 4;

                case 130:
                    return 5;

                case 115:
                    return 6;

                case 100:
                    return 7;

                case 85:
                    return 8;

                case 65:
                    return 9;
            }

            throw new Exception("Unknown VBR bitrate.");
        }

        /// <summary>
        /// Convert bitrate in <c>vorbis</c> encoder quality index.
        /// </summary>
        /// <param name="bitrate">Wanted bitrate value.</param>
        /// <returns>The <c>vorbis</c> encoder quality index associated to the given bitrate value.</returns>
        /// http://wiki.hydrogenaud.io/index.php?title=Recommended_Ogg_Vorbis
        private int OGGVBRBitrateToQualityIndex(int bitrate)
        {
            switch (bitrate)
            {
                case 500:
                    return 10;

                case 320:
                    return 9;

                case 256:
                    return 8;

                case 224:
                    return 7;

                case 192:
                    return 6;

                case 160:
                    return 5;

                case 128:
                    return 4;

                case 112:
                    return 3;

                case 96:
                    return 2;

                case 80:
                    return 1;

                case 64:
                    return 0;

                case 48:
                    return -1;

                case 32:
                    return -2;
            }

            throw new Exception("Unknown Ogg VBR bitrate.");
        }

        /// <summary>
        /// Convert video quality index to lib <c>theora</c> video quality level.
        /// </summary>
        /// <param name="quality">The quality index.</param>
        /// <returns>Returns the video quality index.</returns>
        /// The range of the video quality level is 0-10: where 10 is the highest quality/largest filesize, 0 being the lowest quality/smallest filesize.
        /// https://trac.ffmpeg.org/wiki/TheoraVorbisEncodingGuide
        private int OGVTheoraQualityToQualityIndex(int quality)
        {
            return quality;
        }

        /// <summary>
        /// Convert encoding mode setting to <c>ffmpeg</c> argument option.
        /// </summary>
        /// <param name="encoding">The encoding mode setting.</param>
        /// <returns>Returns the <c>ffmpeg</c> argument corresponding to the given encoding mode.</returns>
        /// https://trac.ffmpeg.org/wiki/audio%20types
        private string WAVEncodingToCodecArgument(EncodingMode encoding)
        {
            switch (encoding)
            {
                case EncodingMode.Wav8:
                    return "pcm_s8le";

                case EncodingMode.Wav16:
                    return "pcm_s16le";

                case EncodingMode.Wav24:
                    return "pcm_s24le";

                case EncodingMode.Wav32:
                    return "pcm_s32le";
            }

            throw new Exception("Unknown Wav encoding.");
        }

        /// <summary>
        /// Convert video quality index to MPEG4 video quality level.
        /// </summary>
        /// <param name="quality">The quality index.</param>
        /// <returns>Returns the H264 constant rate factor.</returns>
        /// The range of the video quality level is 1-31: where 1 is the highest quality/largest filesize, 31 being the lowest quality/smallest filesize.
        /// https://trac.ffmpeg.org/wiki/Encode/MPEG-4
        private int MPEG4QualityToQualityIndex(int quality)
        {
            return 31 - quality;
        }

        /// <summary>
        /// Convert video quality index to H264 constant rate factor.
        /// </summary>
        /// <param name="quality">The quality index.</param>
        /// <returns>Returns the H264 constant rate factor.</returns>
        /// The range of the quantizer scale is 0-51: where 0 is lossless, 23 is default, and 51 is worst possible. 
        /// A lower value is a higher quality and a subjectively sane range is 18-28. 
        /// https://trac.ffmpeg.org/wiki/Encode/H.264
        private int H264QualityToCRF(int quality)
        {
            return 51 - quality;
        }

        /// <summary>
        /// Convert image quality index to JPG quality index.
        /// </summary>
        /// <param name="quality">The quality index.</param>
        /// <returns>Returns the JPG quality index.</returns>
        /// The range of the quantizer scale is 1-31: where 1 is better quality, and 31 is worst possible. 
        /// http://superuser.com/questions/318845/improve-quality-of-ffmpeg-created-jpgs
        private int JPGQualityToQualityIndex(int quality)
        {
            return 31 - quality;
        }

        /// <summary>
        /// Convert video encoding speed to H264 preset.
        /// </summary>
        /// <param name="encodingSpeed">The encoding speed.</param>
        /// <returns>The H264 preset.</returns>
        private string H264EncodingSpeedToPreset(VideoEncodingSpeed encodingSpeed)
        {
            switch (encodingSpeed)
            {
                case VideoEncodingSpeed.UltraFast:
                    return "ultrafast";

                case VideoEncodingSpeed.SuperFast:
                    return "superfast";

                case VideoEncodingSpeed.VeryFast:
                    return "veryfast";

                case VideoEncodingSpeed.Faster:
                    return "faster";

                case VideoEncodingSpeed.Fast:
                    return "fast";

                case VideoEncodingSpeed.Medium:
                    return "medium";

                case VideoEncodingSpeed.Slow:
                    return "slow";

                case VideoEncodingSpeed.Slower:
                    return "slower";

                case VideoEncodingSpeed.VerySlow:
                    return "veryslow";
            }

            throw new ArgumentOutOfRangeException(nameof(encodingSpeed), encodingSpeed, "Unknown H264 encoding speed.");
        }

        /// <summary>
        /// Convert video encoding speed to NVENC preset.
        /// </summary>
        /// <param name="encodingSpeed">The encoding speed.</param>
        /// <returns>The NVENC preset.</returns>
        private string H264EncodingSpeedToNVENCPreset(VideoEncodingSpeed encodingSpeed)
        {
            switch (encodingSpeed)
            {
                case VideoEncodingSpeed.UltraFast:
                    return "p1";

                case VideoEncodingSpeed.SuperFast:
                    return "p2";

                case VideoEncodingSpeed.VeryFast:
                    return "p3";

                case VideoEncodingSpeed.Faster:
                case VideoEncodingSpeed.Fast:
                case VideoEncodingSpeed.Medium:
                    return "p4";

                case VideoEncodingSpeed.Slow:
                    return "p5";

                case VideoEncodingSpeed.Slower:
                    return "p6";

                case VideoEncodingSpeed.VerySlow:
                    return "p7";
            }

            throw new ArgumentOutOfRangeException(nameof(encodingSpeed), encodingSpeed, "Unknown H264 encoding speed.");
        }

        /// <summary>
        /// Convert video encoding speed to Intel Quick Sync preset.
        /// </summary>
        /// <param name="encodingSpeed">The encoding speed.</param>
        /// <returns>The QSV preset.</returns>
        private string H264EncodingSpeedToQSVPreset(VideoEncodingSpeed encodingSpeed)
        {
            switch (encodingSpeed)
            {
                case VideoEncodingSpeed.UltraFast:
                case VideoEncodingSpeed.SuperFast:
                case VideoEncodingSpeed.VeryFast:
                    return "veryfast";

                case VideoEncodingSpeed.Faster:
                    return "faster";

                case VideoEncodingSpeed.Fast:
                    return "fast";

                case VideoEncodingSpeed.Medium:
                    return "medium";

                case VideoEncodingSpeed.Slow:
                    return "slow";

                case VideoEncodingSpeed.Slower:
                    return "slower";

                case VideoEncodingSpeed.VerySlow:
                    return "veryslow";
            }

            throw new ArgumentOutOfRangeException(nameof(encodingSpeed), encodingSpeed, "Unknown H264 encoding speed.");
        }

        /// <summary>
        /// Convert video encoding speed to AMF quality mode.
        /// </summary>
        /// <param name="encodingSpeed">The encoding speed.</param>
        /// <returns>The AMF quality mode.</returns>
        private string H264EncodingSpeedToAMFQuality(VideoEncodingSpeed encodingSpeed)
        {
            switch (encodingSpeed)
            {
                case VideoEncodingSpeed.UltraFast:
                case VideoEncodingSpeed.SuperFast:
                case VideoEncodingSpeed.VeryFast:
                case VideoEncodingSpeed.Faster:
                case VideoEncodingSpeed.Fast:
                    return "speed";

                case VideoEncodingSpeed.Medium:
                case VideoEncodingSpeed.Slow:
                    return "balanced";

                case VideoEncodingSpeed.Slower:
                case VideoEncodingSpeed.VerySlow:
                    return "quality";
            }

            throw new ArgumentOutOfRangeException(nameof(encodingSpeed), encodingSpeed, "Unknown H264 encoding speed.");
        }

        /// <summary>
        /// Convert bitrate in <c>aac</c> encoder quality index.
        /// </summary>
        /// <param name="bitrate">Wanted bitrate value.</param>
        /// <returns>The <c>aac</c> encoder quality index associated to the given bitrate value.</returns>
        /// See the file Resources/FFMPEG retro engineering.ods for details.
        private string AACBitrateToQualityIndex(int bitrate)
        {
            switch (bitrate)
            {
                case 460:
                    return "3.9";

                case 340:
                    return "3";

                case 256:
                    return "2.2";

                case 224:
                    return "1.9";

                case 192:
                    return "1.6";

                case 155:
                    return "1.3";

                case 128:
                    return "1";

                case 112:
                    return "0.9";

                case 96:
                    return "0.75";

                case 80:
                    return "0.6";

                case 64:
                    return "0.45";

                case 48:
                    return "0.3";

                case 32:
                    return "0.2";

                case 16:
                    return "0.1";
            }

            throw new Exception("Unknown VBR bitrate.");
        }

        /// <summary>
        /// Convert video quality index to H264 constant rate factor.
        /// </summary>
        /// <param name="quality">The quality index.</param>
        /// <returns>Returns the H264 constant rate factor.</returns>
        /// The range of the quantizer scale is 0-63: lower values mean better quality.
        /// https://trac.ffmpeg.org/wiki/Encode/VP9
        private int WebmQualityToCRF(int quality)
        {
            return 63 - quality;
        }
    }
}
