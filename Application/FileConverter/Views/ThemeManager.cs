// <copyright file="ThemeManager.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Views
{
    using System;
    using System.Runtime.InteropServices;
    using System.Windows;
    using System.Windows.Interop;

    using Microsoft.Win32;

    using Debug = FileConverter.Diagnostics.Debug;

    /// <summary>
    /// Applies the light or dark theme to the application windows (github issue #771).
    /// The theme is chosen at startup, before the first window opens: a change in the settings applies the next time File Converter opens.
    /// </summary>
    public static class ThemeManager
    {
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;

        private static bool windowHandlerRegistered;

        /// <summary>
        /// Gets a value indicating whether the dark theme is in use.
        /// </summary>
        public static bool IsDark { get; private set; }

        /// <summary>
        /// Selects the theme. Must be called before the first window is created.
        /// </summary>
        /// <param name="application">The application.</param>
        /// <param name="theme">The theme chosen in the settings.</param>
        public static void Apply(System.Windows.Application application, ApplicationTheme theme)
        {
            bool dark = ThemeManager.ShouldUseDarkTheme(theme);
            if (dark == ThemeManager.IsDark)
            {
                return;
            }

            try
            {
                // The light theme is the one declared in Application.xaml.
                string colors = dark ? "Colors.Dark.xaml" : "Colors.xaml";
                ResourceDictionary applicationResources = application.Resources;
                var dictionaries = applicationResources.MergedDictionaries;
                dictionaries.Clear();
                dictionaries.Add(new ResourceDictionary { Source = ThemeManager.GetResourceUri(colors) });
                dictionaries.Add(new ResourceDictionary { Source = ThemeManager.GetResourceUri("CustomStyles.xaml") });
                if (dark)
                {
                    dictionaries.Add(new ResourceDictionary { Source = ThemeManager.GetResourceUri("DarkControls.xaml") });
                }

                ThemeManager.IsDark = dark;

                if (!ThemeManager.windowHandlerRegistered)
                {
                    EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(ThemeManager.Window_Loaded));
                    ThemeManager.windowHandlerRegistered = true;
                }

                Debug.Log($"Theme: {(dark ? "dark" : "light")} (setting: {theme}).");
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't apply the {(dark ? "dark" : "light")} theme: {exception.Message}");
            }
        }

        private static bool ShouldUseDarkTheme(ApplicationTheme theme)
        {
            // High contrast themes provide their own colors.
            if (SystemParameters.HighContrast)
            {
                return false;
            }

            switch (theme)
            {
                case ApplicationTheme.Dark:
                    return true;

                case ApplicationTheme.Light:
                    return false;

                default:
                    return ThemeManager.IsWindowsAppModeDark();
            }
        }

        private static bool IsWindowsAppModeDark()
        {
            try
            {
                using (RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static Uri GetResourceUri(string fileName)
        {
            return new Uri($"pack://application:,,,/FileConverter;component/Views/Resources/{fileName}", UriKind.Absolute);
        }

        private static void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (!ThemeManager.IsDark || !(sender is Window window))
            {
                return;
            }

            // Dark title bar (Windows 10 version 1809 and newer; ignored by older versions).
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            int enabled = 1;
            if (NativeMethods.DwmSetWindowAttribute(handle, ThemeManager.DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
            {
                NativeMethods.DwmSetWindowAttribute(handle, ThemeManager.DwmwaUseImmersiveDarkModeBefore20H1, ref enabled, sizeof(int));
            }
        }

        private static class NativeMethods
        {
            [DllImport("dwmapi.dll", PreserveSig = true)]
            public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        }
    }
}
