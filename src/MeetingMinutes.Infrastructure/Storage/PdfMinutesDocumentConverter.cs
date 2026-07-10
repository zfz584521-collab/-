using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MeetingMinutes.Infrastructure.Storage;

internal static class PdfMinutesDocumentConverter
{
    private const int WordPdfFormat = 17;

    public static void Convert(string wordPath, string pdfPath)
    {
        if (!File.Exists(wordPath))
        {
            throw new FileNotFoundException("Word document does not exist.", wordPath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(pdfPath) ?? ".");
        if (File.Exists(pdfPath))
        {
            File.Delete(pdfPath);
        }

        if (TryConvertWithLibreOffice(wordPath, pdfPath))
        {
            return;
        }

        if (OperatingSystem.IsWindows() && TryConvertWithWordCom(wordPath, pdfPath))
        {
            return;
        }

        throw new InvalidOperationException(
            "PDF export requires LibreOffice (soffice) or Microsoft Word to be installed. Word output has still been generated.");
    }

    private static bool TryConvertWithLibreOffice(string wordPath, string pdfPath)
    {
        var outputDirectory = Path.GetDirectoryName(pdfPath) ?? ".";
        foreach (var executable in GetLibreOfficeExecutables())
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = $"--headless --convert-to pdf --outdir \"{outputDirectory}\" \"{wordPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                };

                using var process = Process.Start(startInfo);
                if (process is null)
                {
                    continue;
                }

                if (!process.WaitForExit(60_000) || process.ExitCode != 0)
                {
                    continue;
                }

                var generatedPath = Path.Combine(
                    outputDirectory,
                    Path.GetFileNameWithoutExtension(wordPath) + ".pdf");
                if (!File.Exists(generatedPath))
                {
                    continue;
                }

                if (!generatedPath.Equals(pdfPath, StringComparison.OrdinalIgnoreCase))
                {
                    File.Move(generatedPath, pdfPath, overwrite: true);
                }

                return true;
            }
            catch
            {
                // Try the next converter.
            }
        }

        return false;
    }

    private static IEnumerable<string> GetLibreOfficeExecutables()
    {
        yield return "soffice";
        yield return "libreoffice";

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            yield return Path.Combine(programFiles, "LibreOffice", "program", "soffice.exe");
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            yield return Path.Combine(programFilesX86, "LibreOffice", "program", "soffice.exe");
        }
    }

    private static bool TryConvertWithWordCom(string wordPath, string pdfPath)
    {
        Type? wordType = null;
        object? word = null;
        object? documents = null;
        object? document = null;

        try
        {
            wordType = Type.GetTypeFromProgID("Word.Application");
            if (wordType is null)
            {
                return false;
            }

            word = Activator.CreateInstance(wordType);
            if (word is null)
            {
                return false;
            }

            wordType.InvokeMember("Visible", System.Reflection.BindingFlags.SetProperty, null, word, [false]);
            documents = wordType.InvokeMember("Documents", System.Reflection.BindingFlags.GetProperty, null, word, null);
            document = documents?.GetType().InvokeMember(
                "Open",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                documents,
                [Path.GetFullPath(wordPath), false, true]);

            document?.GetType().InvokeMember(
                "SaveAs2",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                document,
                [Path.GetFullPath(pdfPath), WordPdfFormat]);

            return File.Exists(pdfPath);
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseComObject(document, "Close");
            ReleaseComObject(documents);

            if (word is not null && wordType is not null)
            {
                try
                {
                    wordType.InvokeMember("Quit", System.Reflection.BindingFlags.InvokeMethod, null, word, null);
                }
                catch
                {
                    // Ignore cleanup failures.
                }

                ReleaseComObject(word);
            }
        }
    }

    private static void ReleaseComObject(object? instance, string? closeMethod = null)
    {
        if (instance is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(closeMethod))
        {
            try
            {
                instance.GetType().InvokeMember(closeMethod, System.Reflection.BindingFlags.InvokeMethod, null, instance, [false]);
            }
            catch
            {
                // Ignore cleanup failures.
            }
        }

        if (Marshal.IsComObject(instance))
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }
}
