using System.Text.Json;

namespace Kilian.LabelConnector;

/// <summary>
/// Console mode <c>--file &lt;document.json&gt;</c>: encodes a saved job document with the printer profile and writes it to the
/// queue, without contacting KILIAN. It is how the printer spike (T076) and the calibration run without the service.
/// </summary>
public static class ConsoleFileMode
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Returns the process exit code: 0 printed, 1 the document or the printer failed, 2 usage.</summary>
    public static int Run(string path, PrinterProfile profile, IRawPrinter printer, TextWriter output)
    {
        LabelJobDocument document;
        try
        {
            document = JsonSerializer.Deserialize<LabelJobDocument>(File.ReadAllBytes(path), JsonOptions)
                ?? throw new InvalidDataException("The file is empty.");
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            output.WriteLine($"The job document {path} could not be read: {exception.Message}");
            return 1;
        }

        var encoder = new Lw450Encoder(profile);
        try
        {
            encoder.Validate(document);
        }
        catch (Exception exception) when (exception is LabelFormatMismatchException or InvalidDataException)
        {
            output.WriteLine($"The document does not match the printer profile: {exception.Message}");
            return 1;
        }

        var stream = new RawPrinterStream(printer);
        var started = false;
        try
        {
            printer.StartDocument($"KILIAN Etiketten {Path.GetFileNameWithoutExtension(path)}");
            started = true;
            encoder.Encode(document, stream);
            printer.EndDocument();
        }
        catch (Exception exception)
        {
            if (started)
            {
                printer.AbortDocument();
            }

            output.WriteLine($"Printing failed{(stream.BytesWritten ? " after the first byte" : "")}: {exception.Message}");
            return 1;
        }

        output.WriteLine($"Printed {document.Labels.Sum(label => label.Copies)} label(s) from {path}.");
        return 0;
    }
}
