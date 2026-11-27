// <copyright file="Program.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.CodeCheck
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Xml;
    using System.Xml.Linq;

    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;

    /// <summary>
    /// Static checks of the File Converter repository. The real compilation is done on Windows by MSBuild (see .github/workflows/build.yml):
    /// these checks catch the mistakes the compiler does not see (missing project items, missing translations keys, invalid presets...)
    /// and can run on any OS.
    /// </summary>
    public static class Program
    {
        private static readonly List<string> Errors = new List<string>();
        private static readonly List<string> Warnings = new List<string>();

        public static int Main(string[] args)
        {
            string root = Path.GetFullPath(args.Length > 0 ? args[0] : Directory.GetCurrentDirectory());
            if (!File.Exists(Path.Combine(root, "FileConverter.sln")))
            {
                Console.Error.WriteLine($"FileConverter.sln not found in '{root}'. Pass the repository root as first argument.");
                return 2;
            }

            string applicationDirectory = Path.Combine(root, "Application", "FileConverter");
            string extensionDirectory = Path.Combine(root, "Application", "FileConverterExtension");

            Run("C# syntax (C# 7.3)", () => CheckCSharpSyntax(root, applicationDirectory, extensionDirectory));
            Run("XML files", () => CheckXmlFiles(root));
            Run("Project items", () =>
            {
                CheckProjectItems(Path.Combine(applicationDirectory, "FileConverter.csproj"));
                CheckProjectItems(Path.Combine(extensionDirectory, "FileConverterExtension.csproj"));
            });
            Run("Resources", () => CheckResources(applicationDirectory));
            Run("Default settings", () => CheckDefaultSettings(applicationDirectory));
            Run("Installer", () => CheckInstaller(root));

            Console.WriteLine();
            foreach (string warning in Warnings)
            {
                Console.WriteLine($"warning: {warning}");
            }

            foreach (string error in Errors)
            {
                Console.WriteLine($"error: {error}");
            }

            Console.WriteLine();
            Console.WriteLine($"{Errors.Count} error(s), {Warnings.Count} warning(s).");
            return Errors.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action check)
        {
            int errorCount = Errors.Count;
            try
            {
                check();
            }
            catch (Exception exception)
            {
                Errors.Add($"[{name}] check crashed: {exception}");
            }

            Console.WriteLine($"{(Errors.Count == errorCount ? "PASS" : "FAIL")}  {name}");
        }

        private static string Relative(string path)
        {
            return Path.GetRelativePath(Directory.GetCurrentDirectory(), path);
        }

        private static IEnumerable<string> EnumerateSourceFiles(string directory, string searchPattern)
        {
            return Directory.EnumerateFiles(directory, searchPattern, SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                               !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        }

        /// <summary>
        /// Parses every C# file with the language version used by the .NET Framework 4.8 projects (C# 7.3),
        /// so syntax errors and newer language features (that would not compile on the build machine) are reported.
        /// </summary>
        private static void CheckCSharpSyntax(params string[] directories)
        {
            CSharpParseOptions parseOptions = new CSharpParseOptions(LanguageVersion.CSharp7_3, DocumentationMode.Parse, SourceCodeKind.Regular, new[] { "TRACE" });

            foreach (string file in directories.Skip(1).SelectMany(directory => EnumerateSourceFiles(directory, "*.cs")))
            {
                SyntaxTree tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), parseOptions, file);
                foreach (Diagnostic diagnostic in tree.GetDiagnostics())
                {
                    if (diagnostic.Severity == DiagnosticSeverity.Error)
                    {
                        Errors.Add($"{Relative(file)}({diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1}): {diagnostic.Id} {diagnostic.GetMessage()}");
                    }
                }
            }
        }

        private static void CheckXmlFiles(string root)
        {
            string[] patterns = { "*.xaml", "*.resx", "*.csproj", "*.wixproj", "*.wxs", "*.xml", "*.config" };
            foreach (string pattern in patterns)
            {
                foreach (string file in EnumerateSourceFiles(root, pattern).Where(path => !path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}")))
                {
                    try
                    {
                        using (XmlReader reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore }))
                        {
                            while (reader.Read())
                            {
                            }
                        }
                    }
                    catch (XmlException exception)
                    {
                        Errors.Add($"{Relative(file)}: invalid XML: {exception.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// The projects use the old (explicit) MSBuild format: a file that is not listed in the project is silently ignored.
        /// </summary>
        private static void CheckProjectItems(string projectPath)
        {
            string projectDirectory = Path.GetDirectoryName(projectPath);
            XDocument project = XDocument.Load(projectPath);

            HashSet<string> Items(string itemType)
            {
                return new HashSet<string>(
                    project.Descendants().Where(element => element.Name.LocalName == itemType)
                        .Select(element => (string)element.Attribute("Include"))
                        .Where(include => include != null)
                        .Select(include => include.Replace('\\', Path.DirectorySeparatorChar)),
                    StringComparer.OrdinalIgnoreCase);
            }

            HashSet<string> compileItems = Items("Compile");
            HashSet<string> pageItems = Items("Page");
            pageItems.UnionWith(Items("ApplicationDefinition"));
            HashSet<string> resourceItems = Items("EmbeddedResource");

            void CheckFiles(string pattern, HashSet<string> items, string itemType)
            {
                foreach (string file in EnumerateSourceFiles(projectDirectory, pattern))
                {
                    string relativePath = Path.GetRelativePath(projectDirectory, file);
                    if (!items.Contains(relativePath))
                    {
                        Errors.Add($"{Relative(file)} is not included in {Path.GetFileName(projectPath)} (missing <{itemType} Include=\"{relativePath.Replace(Path.DirectorySeparatorChar, '\\')}\" />).");
                    }
                }

                foreach (string item in items.Where(item => item.EndsWith(pattern.TrimStart('*'), StringComparison.OrdinalIgnoreCase)))
                {
                    if (!File.Exists(Path.Combine(projectDirectory, item)))
                    {
                        Errors.Add($"{Path.GetFileName(projectPath)} references '{item}' which does not exist.");
                    }
                }
            }

            CheckFiles("*.cs", compileItems, "Compile");
            CheckFiles("*.xaml", pageItems, "Page");
            CheckFiles("*.resx", resourceItems, "EmbeddedResource");
        }

        private static Dictionary<string, string> LoadResx(string path)
        {
            XDocument document = XDocument.Load(path);
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement data in document.Root.Elements("data"))
            {
                string name = (string)data.Attribute("name");
                if (name == null || data.Attribute("type") != null)
                {
                    continue;
                }

                if (values.ContainsKey(name))
                {
                    Errors.Add($"{Relative(path)}: duplicated resource '{name}'.");
                    continue;
                }

                values[name] = (string)data.Element("value") ?? string.Empty;
            }

            return values;
        }

        private static void CheckResources(string applicationDirectory)
        {
            string propertiesDirectory = Path.Combine(applicationDirectory, "Properties");
            Dictionary<string, string> neutral = LoadResx(Path.Combine(propertiesDirectory, "Resources.resx"));

            // The designer file must expose all the resources (it is not regenerated during the build).
            string designer = File.ReadAllText(Path.Combine(propertiesDirectory, "Resources.Designer.cs"));
            HashSet<string> designerProperties = new HashSet<string>(Regex.Matches(designer, @"GetString\(""(\w+)""").Select(match => match.Groups[1].Value));
            foreach (string key in neutral.Keys.Where(key => !designerProperties.Contains(key)))
            {
                Errors.Add($"Resource '{key}' is missing from Properties/Resources.Designer.cs.");
            }

            foreach (string key in designerProperties.Where(key => !neutral.ContainsKey(key)))
            {
                Errors.Add($"Properties/Resources.Designer.cs exposes '{key}' which is not in Resources.resx.");
            }

            // Every resource used by the code and the views must exist.
            Regex codeUsage = new Regex(@"(?:Properties\.Resources|\bResources)\.(\w+)\b");
            Regex xamlUsage = new Regex(@"project:Resources\.(\w+)");
            HashSet<string> ignored = new HashSet<string> { "ResourceManager", "Culture" };
            foreach (string file in EnumerateSourceFiles(applicationDirectory, "*.cs").Where(path => !path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (Match match in codeUsage.Matches(File.ReadAllText(file)))
                {
                    string key = match.Groups[1].Value;
                    if (!ignored.Contains(key) && !neutral.ContainsKey(key))
                    {
                        Errors.Add($"{Relative(file)} uses the missing resource '{key}'.");
                    }
                }
            }

            foreach (string file in EnumerateSourceFiles(applicationDirectory, "*.xaml"))
            {
                foreach (Match match in xamlUsage.Matches(File.ReadAllText(file)))
                {
                    if (!neutral.ContainsKey(match.Groups[1].Value))
                    {
                        Errors.Add($"{Relative(file)} uses the missing resource '{match.Groups[1].Value}'.");
                    }
                }
            }

            // Translations: file names must follow Resources.<culture>.resx (otherwise they are never loaded),
            // and format placeholders must not reference arguments that the code does not provide.
            Regex placeholder = new Regex(@"\{(\d+)(?:[,:][^}]*)?\}");
            foreach (string file in Directory.EnumerateFiles(propertiesDirectory, "*.resx"))
            {
                string fileName = Path.GetFileName(file);
                if (fileName == "Resources.resx")
                {
                    continue;
                }

                Match cultureMatch = Regex.Match(fileName, @"^Resources\.(?<culture>[A-Za-z]{2,3}(?:-[A-Za-z0-9]+)*)\.resx$");
                if (!cultureMatch.Success)
                {
                    Errors.Add($"Properties/{fileName}: translation files must be named Resources.<culture>.resx to be loaded by the application.");
                    continue;
                }

                try
                {
                    System.Globalization.CultureInfo.GetCultureInfo(cultureMatch.Groups["culture"].Value);
                }
                catch (System.Globalization.CultureNotFoundException)
                {
                    Warnings.Add($"Properties/{fileName}: unknown culture '{cultureMatch.Groups["culture"].Value}'.");
                }

                Dictionary<string, string> translation = LoadResx(file);
                foreach (KeyValuePair<string, string> entry in translation)
                {
                    if (!neutral.TryGetValue(entry.Key, out string neutralValue))
                    {
                        Warnings.Add($"Properties/{fileName}: '{entry.Key}' is not used anymore.");
                        continue;
                    }

                    HashSet<int> neutralArguments = new HashSet<int>(placeholder.Matches(neutralValue).Select(match => int.Parse(match.Groups[1].Value)));
                    foreach (Match match in placeholder.Matches(entry.Value))
                    {
                        if (!neutralArguments.Contains(int.Parse(match.Groups[1].Value)))
                        {
                            Errors.Add($"Properties/{fileName}: '{entry.Key}' uses the placeholder {match.Value} which does not exist in the English text.");
                        }
                    }
                }
            }
        }

        private static void CheckDefaultSettings(string applicationDirectory)
        {
            string helpers = File.ReadAllText(Path.Combine(applicationDirectory, "Helpers.cs"));
            Match extensionsMatch = Regex.Match(helpers, @"CompatibleInputExtensions\s*=\s*\{(?<list>[^}]*)\}", RegexOptions.Singleline);
            HashSet<string> compatibleExtensions = new HashSet<string>(Regex.Matches(extensionsMatch.Groups["list"].Value, "\"(\\w+)\"").Select(match => match.Groups[1].Value));
            if (compatibleExtensions.Count == 0)
            {
                Errors.Add("Can't find Helpers.CompatibleInputExtensions.");
                return;
            }

            string outputTypeSource = File.ReadAllText(Path.Combine(applicationDirectory, "OutputType.cs"));
            Match enumMatch = Regex.Match(outputTypeSource, @"enum OutputType\s*\{(?<values>[^}]*)\}", RegexOptions.Singleline);
            HashSet<string> outputTypes = new HashSet<string>(Regex.Matches(Regex.Replace(enumMatch.Groups["values"].Value, @"//[^\n]*", string.Empty), @"\b([A-Z]\w*)\b").Select(match => match.Groups[1].Value));

            string presetSource = File.ReadAllText(Path.Combine(applicationDirectory, "ConversionPreset", "ConversionPreset.cs"));
            HashSet<string> settingKeys = new HashSet<string>(Regex.Matches(presetSource, @"public const string \w+ = ""(\w+)"";").Select(match => match.Groups[1].Value));

            XDocument settings = XDocument.Load(Path.Combine(applicationDirectory, "Settings.default.xml"));
            HashSet<string> presetNames = new HashSet<string>();
            foreach (XElement preset in settings.Root.Elements("ConversionPreset"))
            {
                string name = (string)preset.Attribute("Name");
                string outputType = (string)preset.Attribute("OutputType");

                if (!presetNames.Add(name))
                {
                    Errors.Add($"Settings.default.xml: duplicated preset name '{name}'.");
                }

                if (!outputTypes.Contains(outputType))
                {
                    Errors.Add($"Settings.default.xml: preset '{name}' has an unknown output type '{outputType}'.");
                }

                foreach (XElement inputType in preset.Elements("InputTypes"))
                {
                    if (!compatibleExtensions.Contains(inputType.Value))
                    {
                        Errors.Add($"Settings.default.xml: preset '{name}' uses the input type '{inputType.Value}' which is not in Helpers.CompatibleInputExtensions.");
                    }
                }

                foreach (XElement setting in preset.Elements("Settings"))
                {
                    string key = (string)setting.Attribute("Key");
                    if (!settingKeys.Contains(key))
                    {
                        Errors.Add($"Settings.default.xml: preset '{name}' uses the unknown setting '{key}'.");
                    }
                }
            }
        }

        private static void CheckInstaller(string root)
        {
            string product = File.ReadAllText(Path.Combine(root, "Installer", "Product.wxs"));

            // Component and file identifiers must be unique.
            foreach (IGrouping<string, Match> group in Regex.Matches(product, @"<File Id=""([^""]+)""").GroupBy(match => match.Groups[1].Value))
            {
                if (group.Count() > 1)
                {
                    Errors.Add($"Installer/Product.wxs: file id '{group.Key}' is used {group.Count()} times.");
                }
            }

            foreach (IGrouping<string, Match> group in Regex.Matches(product, @"<Component Guid=""\{?([0-9A-Fa-f-]+)\}?""").GroupBy(match => match.Groups[1].Value.ToUpperInvariant()))
            {
                if (group.Count() > 1)
                {
                    Errors.Add($"Installer/Product.wxs: component guid '{group.Key}' is used {group.Count()} times.");
                }
            }

            // The middleware files copied by the post build event must exist.
            if (!File.Exists(Path.Combine(root, "Middleware/ffmpeg/ffmpeg.zip")) && !File.Exists(Path.Combine(root, "Middleware/ffmpeg/ffmpeg.exe")))
            {
                Errors.Add("Middleware/ffmpeg/ffmpeg.zip (or ffmpeg.exe) is missing.");
            }

            foreach (string middleware in new[] { "Middleware/gs/gsdll64.dll", "Middleware/gs/gswin64c.exe" })
            {
                if (!File.Exists(Path.Combine(root, middleware)))
                {
                    Errors.Add($"{middleware} is missing.");
                }
            }
        }
    }
}
