// <copyright file="ApplicationThemeToString.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ValueConverters
{
    using System;
    using System.Globalization;
    using System.Windows.Data;

    public class ApplicationThemeToString : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            switch (value)
            {
                case ApplicationTheme.System:
                    return Properties.Resources.ThemeSystemName;
                case ApplicationTheme.Light:
                    return Properties.Resources.ThemeLightName;
                case ApplicationTheme.Dark:
                    return Properties.Resources.ThemeDarkName;
            }

            return value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
