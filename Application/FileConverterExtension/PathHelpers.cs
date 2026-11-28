// <copyright file="FileConverterExtension.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverterExtension
{
    using System.IO;
    using System;
    using Microsoft.Win32;

    public static class PathHelpers
    {
        private static RegistryKey fileConverterRegistryKey;
        private static string fileConverterPath;

        public static string UserSettingsFilePath => Path.Combine(PathHelpers.GetUserDataFolderPath, "Settings.user.xml");

        public static string DefaultSettingsFilePath
        {
            get
            {
                string pathToFileConverterExecutable = PathHelpers.FileConverterPath;
                if (string.IsNullOrEmpty(pathToFileConverterExecutable))
                {
                    return null;
                }

                return Path.Combine(Path.GetDirectoryName(pathToFileConverterExecutable), "Settings.default.xml");
            }
        }

        public static RegistryKey FileConverterRegistryKey
        {
            get
            {
                if (PathHelpers.fileConverterRegistryKey == null)
                {
                    // May stay null if FileRecast is not (correctly) installed: callers must handle it.
                    PathHelpers.fileConverterRegistryKey = Registry.CurrentUser.OpenSubKey(@"Software\FileRecast")
                        ?? Registry.LocalMachine.OpenSubKey(@"Software\FileRecast");
                }

                return PathHelpers.fileConverterRegistryKey;
            }
        }

        public static string FileConverterPath
        {
            get
            {
                if (string.IsNullOrEmpty(PathHelpers.fileConverterPath))
                {
                    PathHelpers.fileConverterPath = PathHelpers.FileConverterRegistryKey?.GetValue("Path") as string;

                    if (string.IsNullOrEmpty(PathHelpers.fileConverterPath))
                    {
                        // Fallback: FileRecast is installed next to this extension.
                        string extensionDirectory = Path.GetDirectoryName(typeof(PathHelpers).Assembly.Location);
                        string localExecutablePath = Path.Combine(extensionDirectory ?? string.Empty, "FileRecast.exe");
                        if (File.Exists(localExecutablePath))
                        {
                            PathHelpers.fileConverterPath = localExecutablePath;
                        }
                    }
                }

                return PathHelpers.fileConverterPath;
            }
        }

        /// <summary>
        /// Name of the settings file of the user (in <see cref="GetUserDataFolderPath"/>).
        /// </summary>
        public const string UserSettingsFileName = "Settings.user.xml";

        /// <summary>
        /// FileRecast is based on File Converter: the first time FileRecast runs, it copies the presets and settings of File Converter
        /// (if it is installed) so that nothing has to be configured again. File Converter's own files are not modified.
        /// </summary>
        /// <param name="fileConverterFolder">The File Converter data folder (%LOCALAPPDATA%\FileConverter).</param>
        /// <param name="fileRecastFolder">The new FileRecast data folder.</param>
        /// <returns>True if settings were imported.</returns>
        public static bool ImportFileConverterSettings(string fileConverterFolder, string fileRecastFolder)
        {
            try
            {
                string source = Path.Combine(fileConverterFolder, PathHelpers.UserSettingsFileName);
                string destination = Path.Combine(fileRecastFolder, PathHelpers.UserSettingsFileName);
                if (!File.Exists(source) || File.Exists(destination))
                {
                    return false;
                }

                File.Copy(source, destination);
                return true;
            }
            catch (Exception)
            {
                // Not blocking: FileRecast starts with its default presets.
                return false;
            }
        }

        public static string GetUserDataFolderPath
        {
            get
            {
                string localAppData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
                string path = Path.Combine(localAppData, "FileRecast");

                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                    PathHelpers.ImportFileConverterSettings(Path.Combine(localAppData, "FileConverter"), path);
                }

                return path;
            }
        }
    }
}
