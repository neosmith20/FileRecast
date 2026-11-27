// <copyright file="ConversionJob_Word.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    using System;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Threading.Tasks;

    using FileConverter.Diagnostics;

    using Markdig;

    using Word = NetOffice.WordApi;

    /// <summary>
    /// Converts Word documents (doc, docx, odt) and Markdown documents (md) with Microsoft Word.
    /// </summary>
    public class ConversionJob_Word : ConversionJob_Office
    {
        private static readonly MarkdownPipeline MarkdownPipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

        private Word.Document document;
        private Word.Application application;

        private string intermediateFilePath = string.Empty;
        private string markdownHtmlFilePath = null;
        private ConversionJob pdf2ImageConversionJob = null;

        public ConversionJob_Word() : base()
        {
        }

        public ConversionJob_Word(ConversionPreset conversionPreset, string inputFilePath) : base(conversionPreset, inputFilePath)
        {
        }

        protected override ApplicationName Application => ApplicationName.Word;

        protected override bool IsCancelable() => false;

        private bool IsInputMarkdown => string.Equals(Path.GetExtension(this.InputFilePath), ".md", StringComparison.OrdinalIgnoreCase);

        protected override int GetOutputFilesCount()
        {
            if (this.ConversionPreset.OutputType == OutputType.Pdf || this.ConversionPreset.OutputType == OutputType.Docx)
            {
                return 1;
            }

            if (!this.TryLoadDocumentIfNecessary())
            {
                return 1;
            }

            int pagesCount = this.document.ComputeStatistics(Word.Enums.WdStatistic.wdStatisticPages);
            return pagesCount;
        }

        protected override void Initialize()
        {
            base.Initialize();

            if (this.State == ConversionState.Failed)
            {
                return;
            }

            if (this.ConversionPreset == null)
            {
                throw new System.Exception("The conversion preset must be valid.");
            }

            // Initialize converters.
            if (this.ConversionPreset.OutputType == OutputType.Pdf)
            {
                this.intermediateFilePath = this.OutputFilePath;
            }
            else if (this.ConversionPreset.OutputType == OutputType.Docx)
            {
                this.intermediateFilePath = string.Empty;
            }
            else
            {
                // Generate intermediate file path.
                string fileName = Path.GetFileNameWithoutExtension(this.InputFilePath);
                string tempPath = Path.GetTempPath();
                this.intermediateFilePath = PathHelpers.GenerateUniquePath(tempPath + fileName + ".pdf");

                ConversionPreset intermediatePreset = new ConversionPreset("Pdf to image", this.ConversionPreset, "pdf");
                this.pdf2ImageConversionJob = ConversionJobFactory.Create(intermediatePreset, this.intermediateFilePath);
                this.pdf2ImageConversionJob.IsIntermediateJob = true;
                this.pdf2ImageConversionJob.PrepareConversion(this.OutputFilePaths);
            }
        }

        protected override void Convert()
        {
            if (this.ConversionPreset == null)
            {
                throw new System.Exception("The conversion preset must be valid.");
            }

            this.UserState = Properties.Resources.ConversionStateReadDocument;

            if (!this.TryLoadDocumentIfNecessary())
            {
                this.ConversionFailed(Properties.Resources.ErrorUnableToUseMicrosoftOffice);
                return;
            }

            // Make this document the active document.
            this.document.Activate();

            this.UserState = Properties.Resources.ConversionStateConversion;

            if (this.ConversionPreset.OutputType == OutputType.Docx)
            {
                if (this.IsInputMarkdown)
                {
                    // Documents opened from html (markdown) only link their pictures: embed them so the docx is self-contained.
                    // Indexed access: NetOffice's foreach enumerator needs an initialized type factory.
                    int shapesCount = this.document.InlineShapes.Count;
                    for (int index = 1; index <= shapesCount; index++)
                    {
                        Word.InlineShape shape = this.document.InlineShapes[index];
                        if (shape.LinkFormat != null)
                        {
                            shape.LinkFormat.SavePictureWithDocument = true;
                            shape.LinkFormat.BreakLink();
                        }
                    }

                    // Documents opened from html are displayed in web layout.
                    this.document.ActiveWindow.View.Type = Word.Enums.WdViewType.wdPrintView;
                }

                Debug.Log("Save word document as docx.");
                this.document.SaveAs2(this.OutputFilePath, Word.Enums.WdSaveFormat.wdFormatXMLDocument);

                this.CloseDocument();
                return;
            }

            Debug.Log("Convert word document to pdf.");
            this.ExportDocumentToPdf(this.intermediateFilePath);

            this.CloseDocument();

            if (this.pdf2ImageConversionJob != null)
            {
                try
                {
                    if (!System.IO.File.Exists(this.intermediateFilePath))
                    {
                        this.ConversionFailed(Properties.Resources.ErrorCantFindOutputFiles);
                        return;
                    }

                    Task updateProgress = this.UpdateProgress();
                    Debug.Log("Convert pdf to images.");
                    this.pdf2ImageConversionJob.StartConversion();
                    updateProgress.Wait();

                    if (this.pdf2ImageConversionJob.State != ConversionState.Done)
                    {
                        this.ConversionFailed(this.pdf2ImageConversionJob.ErrorMessage);
                        return;
                    }
                }
                finally
                {
                    Debug.Log($"Delete intermediate file {this.intermediateFilePath}.");
                    PathHelpers.TryDeleteFile(this.intermediateFilePath);
                }
            }
        }

        protected override void OnConversionFailed()
        {
            base.OnConversionFailed();

            this.DeleteMarkdownHtmlFile();
        }

        protected override void InitializeOfficeApplicationInstanceIfNecessary()
        {
            if (this.application != null)
            {
                return;
            }

            // Initialize word application.
            Debug.Log("Instantiate word application via interop.");
            this.application = new Word.Application
            {
                Visible = false,

                // Never display a dialog (compatibility check, ...): nobody can answer it and the conversion would wait forever.
                DisplayAlerts = Word.Enums.WdAlertLevel.wdAlertsNone,
            };
        }

        protected override void ReleaseOfficeApplicationInstanceIfNeeded()
        {
            if (this.document != null)
            {
                try
                {
                    this.document.Close(Word.Enums.WdSaveOptions.wdDoNotSaveChanges);
                }
                catch (Exception exception)
                {
                    Debug.Log($"Can't close word document: {exception.Message}");
                }

                this.document.Dispose();
                this.document = null;
            }

            if (this.application == null)
            {
                return;
            }

            Diagnostics.Debug.Log("Quit word application via interop.");
            try
            {
                this.application.Quit(Word.Enums.WdSaveOptions.wdDoNotSaveChanges);
            }
            catch (Exception exception)
            {
                Debug.Log($"Can't quit word application: {exception.Message}");
            }

            // Release the COM proxies, otherwise WINWORD.EXE may stay alive in the background.
            this.application.Dispose();
            this.application = null;
        }

        private static string MarkdownToHtml(string markdown, string title, string baseDirectory)
        {
            // The html is written in the temp folder: <base> keeps the markdown's relative image paths resolving against its own folder.
            string baseUri = new Uri(baseDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).AbsoluteUri;

            return "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
                   $"<title>{WebUtility.HtmlEncode(title)}</title><base href=\"{WebUtility.HtmlEncode(baseUri)}\">" +
                   "<style>body{font-family:Calibri,sans-serif;font-size:11pt}" +
                   "pre,code{font-family:Consolas,monospace;font-size:10pt;background:#f3f3f3}" +
                   "table{border-collapse:collapse}th,td{border:1px solid #999;padding:4px 8px}" +
                   "blockquote{border-left:3px solid #ccc;margin-left:0;padding-left:12px;color:#555}</style>" +
                   "</head><body>" + Markdown.ToHtml(markdown, MarkdownPipeline) + "</body></html>";
        }

        private void ExportDocumentToPdf(string pdfFilePath)
        {
            try
            {
                this.document.ExportAsFixedFormat(
                    pdfFilePath,
                    Word.Enums.WdExportFormat.wdExportFormatPDF,
                    false,
                    Word.Enums.WdExportOptimizeFor.wdExportOptimizeForPrint,
                    Word.Enums.WdExportRange.wdExportAllDocument,
                    1,
                    1,
                    Word.Enums.WdExportItem.wdExportDocumentContent,
                    true,
                    true,
                    Word.Enums.WdExportCreateBookmarks.wdExportCreateHeadingBookmarks,
                    true);
            }
            catch (Exception exception)
            {
                // Some recent Microsoft 365 builds reject this call (DISP_E_TYPEMISMATCH, github issue #778).
                // Saving as pdf is the other supported way to produce a pdf.
                Debug.Log($"ExportAsFixedFormat failed ({exception.Message}), fall back on SaveAs2.");
                PathHelpers.TryDeleteFile(pdfFilePath);
                this.document.SaveAs2(pdfFilePath, Word.Enums.WdSaveFormat.wdFormatPDF);
            }
        }

        private void CloseDocument()
        {
            Debug.Log($"Close word document '{this.InputFilePath}'.");
            this.ReleaseOfficeApplicationInstanceIfNeeded();
            this.DeleteMarkdownHtmlFile();
        }

        private void DeleteMarkdownHtmlFile()
        {
            if (this.markdownHtmlFilePath != null)
            {
                Debug.Log($"Delete intermediate file {this.markdownHtmlFilePath}.");

                // Word may still hold the file right after a failed conversion; a stray file in the temp folder is harmless.
                PathHelpers.TryDeleteFile(this.markdownHtmlFilePath);
            }

            this.markdownHtmlFilePath = null;
        }

        private async Task UpdateProgress()
        {
            while (this.pdf2ImageConversionJob.State != ConversionState.Done &&
                   this.pdf2ImageConversionJob.State != ConversionState.Failed)
            {
                if (this.pdf2ImageConversionJob.State == ConversionState.InProgress)
                {
                    this.Progress = this.pdf2ImageConversionJob.Progress;
                    this.UserState = this.pdf2ImageConversionJob.UserState;
                }

                await Task.Delay(40).ConfigureAwait(false);
            }
        }

        private bool TryLoadDocumentIfNecessary()
        {
            try
            {
                this.InitializeOfficeApplicationInstanceIfNecessary();
            }
            catch (Exception exception)
            {
                Debug.Log(exception.ToString());
                Debug.Log("Failed to initialize office application.");
            }

            if (this.application == null)
            {
                return false;
            }

            if (this.document == null)
            {
                string documentPath = this.InputFilePath;
                if (this.IsInputMarkdown)
                {
                    // Word can't read markdown: render it to html first (with Markdig), which Word opens natively.
                    this.markdownHtmlFilePath = PathHelpers.GenerateUniquePath(Path.GetTempPath() + Path.GetFileNameWithoutExtension(this.InputFilePath) + ".html");
                    Debug.Log($"Convert markdown '{this.InputFilePath}' to html '{this.markdownHtmlFilePath}'.");

                    string html = MarkdownToHtml(File.ReadAllText(this.InputFilePath), Path.GetFileNameWithoutExtension(this.InputFilePath), Path.GetDirectoryName(Path.GetFullPath(this.InputFilePath)));
                    File.WriteAllText(this.markdownHtmlFilePath, html, new UTF8Encoding(true));
                    documentPath = this.markdownHtmlFilePath;
                }

                Debug.Log($"Load word document '{documentPath}'.");

                this.document = this.application.Documents.Open(documentPath, System.Reflection.Missing.Value, true);
            }

            return this.document != null;
        }
    }
}
