// <copyright file="VideoCodec.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    /// <summary>
    /// Video codecs available for the MP4 and MKV outputs.
    /// </summary>
    /// <remarks>
    /// Values are serialized by name in the conversion presets: never rename existing values.
    /// </remarks>
    public enum VideoCodec
    {
        /// <summary>H.264 / AVC: the most compatible codec.</summary>
        H264,

        /// <summary>H.265 / HEVC: about half the size of H.264 for the same quality.</summary>
        H265,

        /// <summary>AV1: the most efficient codec, best encoded with a recent GPU.</summary>
        AV1,
    }
}
