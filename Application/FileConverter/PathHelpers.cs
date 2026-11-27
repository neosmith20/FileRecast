// <copyright file="PathHelpers.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    using FileConverter.Diagnostics;

    public static class PathHelpers
    {
        private static Regex driveLetterRegex = new Regex(@"[a-zA-Z]:\\");
        private static Regex cdaTrackNumberRegex = new Regex(@"[a-zA-Z]:\\Track([0-9]+)\.cda");
        private static Regex pathRegex = new Regex(@"^(?:\\\\[^\\/:*?""<>|\r\n]+\\|[a-zA-Z]:\\)(?:[^\\/:*?""<>|\r\n]+\\)*[^\.\\/:*?""<>|\r\n][^\\/:*?""<>|\r\n]*$");
        private static Regex filenameRegex = new Regex(@"[^\\]*", RegexOptions.RightToLeft);
        private static Regex directoryRegex = new Regex(@"^(?<drive>\\\\[^\\/:*?""""<>|\r\n]+\\|[A-Za-z]:\\)(?:(?<folders>[^\\]*)\\)*");
        private static Regex templateTokenRegex = new Regex(@"\((?:path|p|filename|f|F|outputext|o|O|inputext|i|I|p:(?:d|documents|m|music|v|videos|p|pictures)|[dD][0-9]+|n:[ic])\)|\(d:(?<format>[^)]*)\)");

        public static bool IsPathDriveLetterValid(string path)
        {
            return PathHelpers.driveLetterRegex.IsMatch(path);
        }

        public static string GetPathDriveLetter(string path)
        {
            return PathHelpers.driveLetterRegex.Match(path).Groups[0].Value;
        }

        public static bool IsOnCDDrive(string path)
        {
            string pathDriveLetter = GetPathDriveLetter(path);
            if (string.IsNullOrEmpty(pathDriveLetter))
            {
                return false;
            }

            char driveLetter = pathDriveLetter[0];

            char[] driveLetters = Ripper.CDDrive.GetCDDriveLetters();
            for (int index = 0; index < driveLetters.Length; index++)
            {
                if (driveLetters[index] == driveLetter)
                {
                    return true;
                }
            }

            return false;
        }

        public static int GetCDATrackNumber(string path)
        {
            Match match = PathHelpers.cdaTrackNumberRegex.Match(path);
            string stringNumber = match.Groups[1].Value;
            return int.Parse(stringNumber);
        }

        public static bool IsPathValid(string path)
        {
            return PathHelpers.pathRegex.IsMatch(path);
        }

        public static string GetFileName(string path)
        {
            MatchCollection matchCollection = PathHelpers.filenameRegex.Matches(path);
            Match filenameMatch = matchCollection.Count > 0 ? matchCollection[0] : null;
            return filenameMatch?.Groups[0].Value;
        }

        public static string GetDrive(string path)
        {
            MatchCollection matchCollection = PathHelpers.directoryRegex.Matches(path);
            Match match = matchCollection.Count > 0 ? matchCollection[0] : null;

            Group matchGroup = match?.Groups["drive"];
            return matchGroup?.Captures[0].Value;
        }

        public static IEnumerable<string> GetDirectories(string path)
        {
            MatchCollection matchCollection = PathHelpers.directoryRegex.Matches(path);
            Match match = matchCollection.Count > 0 ? matchCollection[0] : null;

            Group matchGroup = match?.Groups["folders"];
            if (matchGroup == null)
            {
                yield break;
            }

            for (int index = 0; index < matchGroup.Captures.Count; index++)
            {
                yield return matchGroup.Captures[index].Value;
            }
        }

        /// <summary>
        /// Deletes a file if it exists, without throwing (the failure is logged).
        /// </summary>
        /// <param name="path">The path of the file to delete.</param>
        /// <returns>True if the file does not exist anymore.</returns>
        public static bool TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            try
            {
                if (System.IO.File.Exists(path))
                {
                    System.IO.File.Delete(path);
                }

                return true;
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't delete file '{path}': {exception.Message}");
                return false;
            }
        }

        public static string GenerateUniquePath(string path, params string[] blacklist)
        {
            string baseExtension = System.IO.Path.GetExtension(path);
            string basePath = path.Substring(0, path.Length - baseExtension.Length);
            int index = 2;
            while (System.IO.File.Exists(path) ||
                (blacklist != null && System.Array.Exists(blacklist, match => match == path)))
            {
                path = $"{basePath} ({index}){baseExtension}";
                index++;
            }

            return path;
        }

        public static bool CreateFolders(string filePath)
        {
            // Create output folders that doesn't already exist.
            StringBuilder path = new StringBuilder(filePath.Length);
            string drive = PathHelpers.GetDrive(filePath);
            path.Append(drive);

            foreach (string directory in PathHelpers.GetDirectories(filePath))
            {
                path.Append(directory);
                path.Append('\\');

                if (!System.IO.Directory.Exists(path.ToString()))
                {
                    try
                    {
                        System.IO.Directory.CreateDirectory(path.ToString());
                    }
                    catch (Exception)
                    {
                        Debug.Log($"Can't create directories for path {filePath}");
                        return false;
                    }
                }
            }

            return true;
        }

        public static string GenerateFilePathFromTemplate(string inputFilePath, OutputType outputFileExtension, string outputFilePathTemplate, int numberIndex, int numberMax)
        {
            if (string.IsNullOrEmpty(inputFilePath))
            {
                return "Invalid input file path (argument 0).";
            }

            string inputExtension = System.IO.Path.GetExtension(inputFilePath);
            inputExtension = string.IsNullOrEmpty(inputExtension) ? string.Empty : inputExtension.Substring(1);
            string inputPathWithoutExtension = inputExtension.Length > 0 ? inputFilePath.Substring(0, inputFilePath.Length - inputExtension.Length - 1) : inputFilePath;
            string outputExtension = Helpers.GetOutputTypeExtension(outputFileExtension);

            if (string.IsNullOrEmpty(outputFilePathTemplate))
            {
                // Default output path.
                return inputPathWithoutExtension + "." + outputExtension;
            }

            string fileName = System.IO.Path.GetFileName(inputPathWithoutExtension);
            string parentDirectory = System.IO.Path.GetDirectoryName(inputPathWithoutExtension) ?? string.Empty;
            if (!parentDirectory.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString()))
            {
                parentDirectory += System.IO.Path.DirectorySeparatorChar;
            }

            string[] directories = parentDirectory.Substring(0, parentDirectory.Length - 1).Split(System.IO.Path.DirectorySeparatorChar);

            Dictionary<string, string> replacements = new Dictionary<string, string>
            {
                { "(path)", parentDirectory },
                { "(p)", parentDirectory },
                { "(filename)", fileName },
                { "(f)", fileName },
                { "(F)", fileName.ToUpperInvariant() },
                { "(outputext)", outputExtension },
                { "(o)", outputExtension },
                { "(O)", outputExtension.ToUpperInvariant() },
                { "(inputext)", inputExtension },
                { "(i)", inputExtension },
                { "(I)", inputExtension.ToUpperInvariant() },
                { "(n:i)", numberIndex.ToString() },
                { "(n:c)", numberMax.ToString() },
            };

            string myDocumentsFolder = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments) + "\\";
            replacements["(p:d)"] = myDocumentsFolder;
            replacements["(p:documents)"] = myDocumentsFolder;

            string myMusicFolder = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyMusic) + "\\";
            replacements["(p:m)"] = myMusicFolder;
            replacements["(p:music)"] = myMusicFolder;

            string myVideoFolder = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyVideos) + "\\";
            replacements["(p:v)"] = myVideoFolder;
            replacements["(p:videos)"] = myVideoFolder;

            string myPictureFolder = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyPictures) + "\\";
            replacements["(p:p)"] = myPictureFolder;
            replacements["(p:pictures)"] = myPictureFolder;

            for (int index = 0; index < directories.Length; index++)
            {
                replacements[$"(d{directories.Length - index - 1})"] = directories[index];
                replacements[$"(D{directories.Length - index - 1})"] = directories[index].ToUpperInvariant();
            }

            // Generate output path from template in a single pass: only tokens written in the template are replaced.
            // Text inserted from file and folder names is kept literally, even if it looks like a token (github issue #797).
            string outputPath = PathHelpers.templateTokenRegex.Replace(outputFilePathTemplate, match =>
            {
                if (match.Groups["format"].Success)
                {
                    return DateTime.Now.ToString(match.Groups["format"].Value).Replace('/', '-').Replace(':', '\'');
                }

                return replacements.TryGetValue(match.Value, out string replacement) ? replacement : match.Value;
            });

            outputPath += "." + outputExtension;

            return outputPath;
        }
    }
}
