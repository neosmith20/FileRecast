// <copyright file="OutputType.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    /// <summary>
    /// Output types supported by File Converter.
    /// </summary>
    /// <remarks>
    /// Values are serialized by name in the settings files, so new values can be inserted anywhere,
    /// but existing names must never be renamed.
    /// </remarks>
    public enum OutputType
    {
        None,

        Aac,
        Alac,
        AnimatedWebp,
        Avi,
        Avif,
        Bmp,
        Docx,
        Flac,
        Gif,
        Ico,
        Jpg,
        Mkv,
        Mp3,
        Mp4,
        Ogg,
        Ogv,
        Pdf,
        Png,
        Tiff,
        Wav,
        Webm,
        Webp,
    }
}
