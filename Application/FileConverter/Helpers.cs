// <copyright file="Helpers.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Reflection;
    using System.Threading;

    using FileConverter.ConversionJobs;
    using FileConverter.Services;


    using Microsoft.Win32;
    using CommunityToolkit.Mvvm.DependencyInjection;

    public static class Helpers
    {
        public static readonly string[] CompatibleInputExtensions = {
            "3gp","3gpp","aac","aiff","amr","ape","arw","avi","avif","bik","bmp","cda","cr2","dds","dng","doc","docx",
            "exr","flac","flv","gif","heic","ico","jfif","jpg","jpeg","m2ts","m4a","m4b","m4v","md","mkv","mov","mp3","mp4",
            "mpg","mpeg","mts","nef","odp","ods","odt","oga","ogg","ogv","opus","pdf","png","ppt","pptx","psd",
            "raf", "rm","svg","tga","tif","tiff", "ts", "vob","wav","webm","webp","wma","wmv","xcf","xls","xlsx"
        };

        /// <summary>
        /// Gets the file extension (without the leading dot) used for files generated with the given output type.
        /// </summary>
        /// <param name="outputType">The output type.</param>
        /// <returns>The lowercase file extension.</returns>
        public static string GetOutputTypeExtension(OutputType outputType)
        {
            switch (outputType)
            {
                case OutputType.Alac:
                    // Apple Lossless audio is stored in an MPEG-4 audio container.
                    return "m4a";

                case OutputType.AnimatedWebp:
                    return "webp";

                default:
                    return outputType.ToString().ToLowerInvariant();
            }
        }

        /// <summary>
        /// Gets the input category an output type belongs to (used to group output types in the settings).
        /// </summary>
        /// <param name="outputType">The output type.</param>
        /// <returns>The category name.</returns>
        public static string GetOutputTypeCategory(OutputType outputType)
        {
            switch (outputType)
            {
                case OutputType.AnimatedWebp:
                    return InputCategoryNames.AnimatedImage;

                default:
                    return Helpers.GetExtensionCategory(Helpers.GetOutputTypeExtension(outputType));
            }
        }

        public static string GetExtensionCategory(string extension)
        {
            switch (extension)
            {
                case "aac":
                case "aiff":
                case "amr":
                case "ape":
                case "cda":
                case "flac":
                case "mp3":
                case "m4a":
                case "m4b":
                case "oga":
                case "ogg":
                case "opus":
                case "wav":
                case "wma":
                    return InputCategoryNames.Audio;

                case "3gp":
                case "3gpp":
                case "avi":
                case "bik":
                case "flv":
                case "m4v":
                case "mp4":
                case "mpg":
                case "mpeg":
                case "mov":
                case "mkv":
                case "mts":
                case "m2ts":
                case "ogv":
                case "rm":
                case "ts":
                case "vob":
                case "webm":
                case "wmv":
                    return InputCategoryNames.Video;

                case "arw":
                case "avif":
                case "bmp":
                case "cr2":
                case "dds":
                case "dng":
                case "exr":
                case "heic":
                case "ico":
                case "jfif":
                case "jpg":
                case "jpeg":
                case "nef":
                case "png":
                case "psd":
                case "raf":
                case "tga":
                case "tif":
                case "tiff":
                case "svg":
                case "xcf":
                case "webp":
                    return InputCategoryNames.Image;

                case "gif":
                    return InputCategoryNames.AnimatedImage;

                case "pdf":
                case "doc":
                case "docx":
                case "md":
                case "ppt":
                case "pptx":
                case "odp":
                case "ods":
                case "odt":
                case "xls":
                case "xlsx":
                    return InputCategoryNames.Document;
            }

            return InputCategoryNames.Misc;
        }

        /// <summary>
        /// Name of the sparse package that gives FileRecast its Windows 11 context menu (see Application/FileConverterShell/Package).
        /// </summary>
        public const string ExplorerPackageName = "FileRecast.ContextMenu";

        /// <summary>
        /// CLSID of the former .NET (SharpShell) explorer extension, replaced by the native FileConverterShell.dll in version 2.4.
        /// </summary>
        private const string LegacyShellExtensionClsid = "{AF9B72B5-F4E4-44B0-A3D9-B55B748EFE90}";

        /// <summary>
        /// Removes the registration of the former .NET explorer extension (registered with RegAsm by File Converter 2.3.1 and older, before the project became FileRecast).
        /// The previous installers did not remove it during upgrades, so the new installer cleans it.
        /// </summary>
        /// <returns>True if nothing is left.</returns>
        public static bool CleanupLegacyShellExtension()
        {
            if (!Application.IsInAdmininstratorPrivileges)
            {
                // No message box: this runs during the installation.
                Diagnostics.Debug.Log("FileRecast needs administrator privileges to remove the former shell extension.");
                return false;
            }

            bool success = true;
            using (RegistryKey classes = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"Software\Classes", true))
            {
                if (classes == null)
                {
                    return true;
                }

                // Context menu handlers pointing to the former extension (whatever their name).
                using (RegistryKey handlers = classes.OpenSubKey(@"*\shellex\ContextMenuHandlers", true))
                {
                    if (handlers != null)
                    {
                        foreach (string handlerName in handlers.GetSubKeyNames())
                        {
                            string clsid;
                            using (RegistryKey handler = handlers.OpenSubKey(handlerName))
                            {
                                clsid = handler?.GetValue(string.Empty) as string;
                            }

                            if (string.Equals(clsid, LegacyShellExtensionClsid, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(handlerName, LegacyShellExtensionClsid, StringComparison.OrdinalIgnoreCase))
                            {
                                success &= Helpers.TryDeleteRegistryTree(handlers, handlerName);
                            }
                        }
                    }
                }

                // COM registration and ProgId written by RegAsm.
                using (RegistryKey clsidRoot = classes.OpenSubKey("CLSID", true))
                {
                    if (clsidRoot?.OpenSubKey(LegacyShellExtensionClsid) != null)
                    {
                        success &= Helpers.TryDeleteRegistryTree(clsidRoot, LegacyShellExtensionClsid);
                    }
                }

                if (classes.OpenSubKey("FileConverterExtension.FileConverterExtension") != null)
                {
                    success &= Helpers.TryDeleteRegistryTree(classes, "FileConverterExtension.FileConverterExtension");
                }
            }

            using (RegistryKey approved = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved", true))
            {
                if (approved?.GetValue(LegacyShellExtensionClsid) != null)
                {
                    approved.DeleteValue(LegacyShellExtensionClsid, false);
                }
            }

            Diagnostics.Debug.Log(success ? "Former shell extension registration removed." : "The former shell extension registration could not be completely removed.");
            return success;
        }

        /// <summary>
        /// Registers the sparse package that adds FileRecast to the Windows 11 context menu, for the current user.
        /// Without code signing, the package is registered as an unsigned package (supported by Windows 11).
        /// </summary>
        /// <param name="installationDirectory">The directory that contains FileRecast.exe and FileConverterShell.msix.</param>
        /// <returns>True on success, false if the package could not be registered (the classic context menu still works).</returns>
        public static bool RegisterExplorerPackage(string installationDirectory)
        {
            if (!Helpers.IsWindows11OrNewer())
            {
                Diagnostics.Debug.Log("Windows 11 context menu package not registered: requires Windows 11.");
                return true;
            }

            string packagePath = Path.Combine(installationDirectory, "FileConverterShell.msix");
            if (!File.Exists(packagePath))
            {
                Diagnostics.Debug.Log($"Windows 11 context menu package not found: {packagePath}.");
                return false;
            }

            // A signed package (release built with code signing) is registered normally, otherwise as an unsigned package.
            string package = Helpers.EscapePowerShellString(packagePath);
            string externalLocation = Helpers.EscapePowerShellString(installationDirectory.TrimEnd('\\'));
            string script = $"$ErrorActionPreference = 'Stop'; " +
                            $"Get-AppxPackage -Name '{ExplorerPackageName}' | Remove-AppxPackage; " +
                            $"if ((Get-AuthenticodeSignature -LiteralPath '{package}').Status -eq 'Valid') {{ Add-AppxPackage -Path '{package}' -ExternalLocation '{externalLocation}' }} " +
                            $"else {{ Add-AppxPackage -Path '{package}' -ExternalLocation '{externalLocation}' -AllowUnsigned }}";
            return Helpers.RunPowerShell(script, "register the Windows 11 context menu package");
        }

        /// <summary>
        /// Removes the Windows 11 context menu package for all the users (requires administrator privileges).
        /// </summary>
        /// <returns>True on success.</returns>
        public static bool UnregisterExplorerPackage()
        {
            if (!Helpers.IsWindows11OrNewer())
            {
                return true;
            }

            string script = $"$ErrorActionPreference = 'Stop'; Get-AppxPackage -AllUsers -Name '{ExplorerPackageName}' | Remove-AppxPackage -AllUsers";
            return Helpers.RunPowerShell(script, "remove the Windows 11 context menu package");
        }

        private static bool TryDeleteRegistryTree(RegistryKey parent, string subKeyName)
        {
            try
            {
                parent.DeleteSubKeyTree(subKeyName, false);
                Diagnostics.Debug.Log($"Registry key removed: {parent.Name}\\{subKeyName}.");
                return true;
            }
            catch (Exception exception)
            {
                Diagnostics.Debug.Log($"Can't remove registry key {parent.Name}\\{subKeyName}: {exception.Message}");
                return false;
            }
        }

        private static bool IsWindows11OrNewer()
        {
            // Environment.OSVersion is not reliable without an application manifest declaring Windows 10 support.
            using (RegistryKey currentVersion = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                string build = currentVersion?.GetValue("CurrentBuildNumber") as string;
                return int.TryParse(build, out int buildNumber) && buildNumber >= 22000;
            }
        }

        private static string EscapePowerShellString(string value)
        {
            return value.Replace("'", "''");
        }

        private static bool RunPowerShell(string script, string description)
        {
            string powerShellPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo(powerShellPath)
            {
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            try
            {
                using (System.Diagnostics.Process process = System.Diagnostics.Process.Start(startInfo))
                {
                    System.Threading.Tasks.Task<string> output = process.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> error = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(120000))
                    {
                        process.Kill();
                        Diagnostics.Debug.Log($"Timeout while trying to {description}.");
                        return false;
                    }

                    process.WaitForExit();
                    if (process.ExitCode != 0)
                    {
                        Diagnostics.Debug.Log($"Failed to {description}: {error.Result.Trim()} {output.Result.Trim()}");
                        return false;
                    }

                    Diagnostics.Debug.Log($"Succeeded to {description}.");
                    return true;
                }
            }
            catch (Exception exception)
            {
                Diagnostics.Debug.Log($"Failed to {description}: {exception.Message}");
                return false;
            }
        }

        public static IEnumerable<CultureInfo> GetSupportedCultures()
        {
            // Get all cultures.
            CultureInfo[] cultures = CultureInfo.GetCultures(CultureTypes.AllCultures);

            // Find the location where application installed.
            string exeLocation = Path.GetDirectoryName(Uri.UnescapeDataString(new UriBuilder(Assembly.GetExecutingAssembly().CodeBase).Path));

            // Return all culture for which satellite folder found with culture code.
            foreach (CultureInfo cultureInfo in cultures)
            {
                if (!string.IsNullOrEmpty(cultureInfo.Name) && Directory.Exists(Path.Combine(exeLocation, "Languages", cultureInfo.Name)))
                {
                    yield return cultureInfo;
                }
            }
        }

        public static bool IsOutputTypeCompatibleWithCategory(OutputType outputType, string category)
        {
            if (category == InputCategoryNames.Misc)
            {
                // Misc category contains unsorted input extensions, so we consider that they are compatible to be tolerant.
                return true;
            }

            switch (outputType)
            {
                case OutputType.Aac:
                case OutputType.Alac:
                case OutputType.Flac:
                case OutputType.Mp3:
                case OutputType.Ogg:
                case OutputType.Wav:
                    return category == InputCategoryNames.Audio || category == InputCategoryNames.Video;

                case OutputType.Avi:
                case OutputType.Mkv:
                case OutputType.Mp4:
                case OutputType.Ogv:
                case OutputType.Webm:
                case OutputType.AnimatedWebp:
                    return category == InputCategoryNames.Video || category == InputCategoryNames.AnimatedImage;

                case OutputType.Avif:
                case OutputType.Bmp:
                case OutputType.Ico:
                case OutputType.Jpg:
                case OutputType.Png:
                case OutputType.Tiff:
                case OutputType.Webp:
                    return category == InputCategoryNames.Image || category == InputCategoryNames.Document || category == InputCategoryNames.AnimatedImage;

                case OutputType.Gif:
                    return category == InputCategoryNames.Image || category == InputCategoryNames.Video || category == InputCategoryNames.AnimatedImage;

                case OutputType.Pdf:
                    return category == InputCategoryNames.Image || category == InputCategoryNames.Document;

                case OutputType.Docx:
                    return category == InputCategoryNames.Document;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Checks whether a specific input extension can be converted to the given output type.
        /// This is stricter than <see cref="IsOutputTypeCompatibleWithCategory"/> for output types that only support a part of a category.
        /// </summary>
        /// <param name="outputType">The output type.</param>
        /// <param name="extension">The input extension (lowercase, without dot).</param>
        /// <returns>True if the extension can be converted.</returns>
        public static bool IsOutputTypeCompatibleWithExtension(OutputType outputType, string extension)
        {
            if (outputType == OutputType.Docx)
            {
                // Only Word is able to produce docx documents.
                return Helpers.GetOfficeApplicationCompatibleWithExtension(extension) == ConversionJob_Office.ApplicationName.Word;
            }

            return Helpers.IsOutputTypeCompatibleWithCategory(outputType, Helpers.GetExtensionCategory(extension));
        }

        public static Thread InstantiateThread(string name, ThreadStart threadStart)
        {
            ISettingsService settingsService = Ioc.Default.GetRequiredService<ISettingsService>();
            CultureInfo currentCulture = settingsService?.Settings?.ApplicationLanguage;

            Thread thread = new Thread(threadStart);
            thread.Name = name;

            if (currentCulture != null)
            {
                thread.CurrentCulture = currentCulture;
                thread.CurrentUICulture = currentCulture;
            }

            return thread;
        }

        public static Thread InstantiateThread(string name, ParameterizedThreadStart parameterizedThreadStart)
        {
            ISettingsService settingsService = Ioc.Default.GetRequiredService<ISettingsService>();
            CultureInfo currentCulture = settingsService?.Settings?.ApplicationLanguage;

            Thread thread = new Thread(parameterizedThreadStart);
            thread.Name = name;

            if (currentCulture != null)
            {
                thread.CurrentCulture = currentCulture;
                thread.CurrentUICulture = currentCulture;
            }

            return thread;
        }

        /// <summary>
        /// Check whether Microsoft office is available or not.
        /// </summary>
        /// <param name="application">The office application name.</param>
        /// <returns>Returns true if Office is installed on the computer.</returns>
        /// source: http://stackoverflow.com/questions/3266675/how-to-detect-installed-version-of-ms-office/3267832#3267832
        /// source: http://www.codeproject.com/Articles/26520/Getting-Office-s-Version
        public static bool IsMicrosoftOfficeApplicationAvailable(ConversionJobs.ConversionJob_Office.ApplicationName application)
        {
            string registryKeyPattern = @"Software\Microsoft\Windows\CurrentVersion\App Paths\";
            switch (application)
            {
                case ConversionJob_Office.ApplicationName.Word:
                    registryKeyPattern += "winword.exe";
                    break;

                case ConversionJob_Office.ApplicationName.PowerPoint:
                    registryKeyPattern += "powerpnt.exe";
                    break;

                case ConversionJob_Office.ApplicationName.Excel:
                    registryKeyPattern += "excel.exe";
                    break;

                case ConversionJob_Office.ApplicationName.None:
                    return false;
            }

            // Looks inside CURRENT_USER.
            // Note: the default value may be missing, so it must not be dereferenced blindly.
            using (RegistryKey winwordKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(registryKeyPattern, false))
            {
                if (!string.IsNullOrEmpty(winwordKey?.GetValue(string.Empty) as string))
                {
                    return true;
                }
            }

            // If not found, looks inside LOCAL_MACHINE.
            using (RegistryKey winwordKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(registryKeyPattern, false))
            {
                if (!string.IsNullOrEmpty(winwordKey?.GetValue(string.Empty) as string))
                {
                    return true;
                }
            }

            return false;
        }

        public static ConversionJob_Office.ApplicationName GetOfficeApplicationCompatibleWithExtension(string extension)
        {
            switch (extension)
            {
                case "doc":
                case "docx":
                case "md":
                case "odt":
                    return ConversionJob_Office.ApplicationName.Word;

                case "ppt":
                case "pptx":
                case "odp":
                    return ConversionJob_Office.ApplicationName.PowerPoint;

                case "ods":
                case "xls":
                case "xlsx":
                    return ConversionJob_Office.ApplicationName.Excel;
            }

            return ConversionJob_Office.ApplicationName.None;
        }

        public static class InputCategoryNames
        {
            public const string Audio = "Audio";
            public const string Video = "Video";
            public const string Image = "Image";
            public const string AnimatedImage = "Animated Image";
            public const string Document = "Document";

            public const string Misc = "Misc";
        }

        /// <summary>
        /// Video encoder selection for H.264, H.265 and AV1 outputs.
        /// </summary>
        /// <remarks>
        /// Values are serialized by name in the user settings: never rename existing values.
        /// </remarks>
        public enum HardwareAccelerationMode
        {
            /// <summary>Software (CPU) encoding.</summary>
            Off,

            /// <summary>NVIDIA NVENC encoding (with NVDEC decoding).</summary>
            CUDA,

            /// <summary>AMD Advanced Media Framework encoding.</summary>
            AMF,

            /// <summary>Intel Quick Sync Video encoding (oneVPL).</summary>
            QSV,

            /// <summary>Use the first GPU encoder that works on this computer, or the CPU if none works.</summary>
            Auto,
        }
    }
}
