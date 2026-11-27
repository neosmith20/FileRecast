// <copyright file="TrackNumberToString.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ValueConverters
{
    using System;
    using System.Globalization;
    using System.Windows.Data;

    /// <summary>
    /// Displays the audio track and burnt-in subtitles settings (parameter: "Audio" or "Subtitle").
    /// </summary>
    public class TrackNumberToString : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is int track))
            {
                return value?.ToString() ?? string.Empty;
            }

            bool subtitle = string.Equals(parameter as string, "Subtitle", StringComparison.OrdinalIgnoreCase);
            if (track == 0)
            {
                return subtitle ? Properties.Resources.SubtitleTrackNone : Properties.Resources.AudioTrackAutomatic;
            }

            if (track < 0)
            {
                return Properties.Resources.AudioTrackAll;
            }

            return string.Format(subtitle ? Properties.Resources.SubtitleTrackNumber : Properties.Resources.AudioTrackNumber, track);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
