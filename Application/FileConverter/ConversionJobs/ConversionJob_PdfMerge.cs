// <copyright file="ConversionJob_PdfMerge.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using FileConverter.Diagnostics;
    using ImageMagick;

    /// <summary>
    /// Combines several images and pdf files into a single pdf file, in the order of the selection (github issue #769).
    /// The output file is named after the first file.
    /// </summary>
    public class ConversionJob_PdfMerge : ConversionJob
    {
        private const float ImageDpi = 200f;

        private readonly string[] inputFilePaths;

        public ConversionJob_PdfMerge(ConversionPreset conversionPreset, IReadOnlyList<string> inputFilePaths)
            : base(conversionPreset, inputFilePaths[0])
        {
            this.inputFilePaths = inputFilePaths.ToArray();
        }

        /// <summary>
        /// Gets the files combined by this job (the first one is <see cref="ConversionJob.InputFilePath"/>).
        /// </summary>
        public IReadOnlyList<string> InputFilePaths => this.inputFilePaths;

        /// <summary>
        /// Returns whether a file can be part of a merged pdf (images and pdf files).
        /// </summary>
        /// <param name="inputFilePath">The file path.</param>
        /// <returns>True if the file can be merged.</returns>
        public static bool CanMerge(string inputFilePath)
        {
            string extension = System.IO.Path.GetExtension(inputFilePath) ?? string.Empty;
            extension = extension.Length > 0 ? extension.Substring(1).ToLowerInvariant() : string.Empty;
            return extension == "pdf" || Helpers.GetExtensionCategory(extension) == Helpers.InputCategoryNames.Image;
        }

        protected override void Initialize()
        {
            base.Initialize();

            ConversionJob_ImageMagick.SetupGhostscriptDirectory();

            Debug.Log($"Merge {this.inputFilePaths.Length} files into {this.OutputFilePath}: {string.Join(", ", this.inputFilePaths)}");
        }

        protected override void Convert()
        {
            using (MagickImageCollection pages = new MagickImageCollection())
            {
                for (int index = 0; index < this.inputFilePaths.Length; index++)
                {
                    if (this.CancelIsRequested)
                    {
                        return;
                    }

                    string inputFilePath = this.inputFilePaths[index];
                    this.UserState = string.Format(Properties.Resources.ConversionStateMergingFile, index + 1, this.inputFilePaths.Length);
                    this.Progress = 0.9f * index / this.inputFilePaths.Length;

                    if (string.Equals(System.IO.Path.GetExtension(inputFilePath), ".pdf", StringComparison.OrdinalIgnoreCase))
                    {
                        MagickReadSettings settings = new MagickReadSettings { Density = new Density(ImageDpi) };
                        using (MagickImageCollection document = new MagickImageCollection(inputFilePath, settings))
                        {
                            foreach (IMagickImage<ushort> page in document)
                            {
                                pages.Add(ConversionJob_PdfMerge.PreparePage(page.Clone()));
                            }
                        }
                    }
                    else
                    {
                        MagickReadSettings settings = ConversionJob_ImageMagick.CreateImageReadSettings(inputFilePath, outputSupportsTransparency: false);
                        MagickImage image = new MagickImage(inputFilePath, settings);
                        image.Density = new Density(ImageDpi);
                        pages.Add(ConversionJob_PdfMerge.PreparePage(image));
                    }

                    Debug.Log($"Added {inputFilePath} ({pages.Count} pages).");
                }

                if (this.CancelIsRequested)
                {
                    return;
                }

                this.UserState = Properties.Resources.ConversionStateConversion;
                this.Progress = 0.9f;
                pages.Write(this.OutputFilePath, MagickFormat.Pdf);
            }
        }

        protected override void OnConversionSucceed()
        {
            base.OnConversionSucceed();

            if (this.State != ConversionState.Done)
            {
                return;
            }

            // The base class applies the input post conversion action to the first file only.
            InputPostConversionAction action = this.InputPostConversionAction;
            for (int index = 1; index < this.inputFilePaths.Length; index++)
            {
                string inputFilePath = this.inputFilePaths[index];
                try
                {
                    switch (action)
                    {
                        case InputPostConversionAction.MoveInArchiveFolder:
                            string archivePath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(inputFilePath), this.ConversionPreset.ConversionArchiveFolderName);
                            System.IO.Directory.CreateDirectory(archivePath);
                            string newPath = PathHelpers.GenerateUniquePath(System.IO.Path.Combine(archivePath, System.IO.Path.GetFileName(inputFilePath)));
                            System.IO.File.Move(inputFilePath, newPath);
                            Debug.Log($"Input file moved in archive folder: '{newPath}'");
                            break;

                        case InputPostConversionAction.Delete:
                            System.IO.File.Delete(inputFilePath);
                            Debug.Log($"Input file deleted: '{inputFilePath}'");
                            break;
                    }
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't apply the input post conversion action '{action}' on '{inputFilePath}': {exception.Message}");
                }
            }
        }

        private static IMagickImage<ushort> PreparePage(IMagickImage<ushort> page)
        {
            if (page.HasAlpha)
            {
                // Pdf pages have no transparency: white background instead of black (github issue #782).
                page.BackgroundColor = MagickColors.White;
                page.Alpha(AlphaOption.Remove);
            }

            return page;
        }
    }
}
