using System.Text;

namespace BilingualItems.DebugHarness.Telemetry;

public static class SmapiLogScanner
{
    public static string GetLogFilePath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "StardewValley",
            "ErrorLogs",
            "SMAPI-latest.txt");

    public static long CaptureOffset()
    {
        string path = GetLogFilePath();
        if (!File.Exists(path))
            return 0;

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return fs.Length;
        }
        catch
        {
            return 0;
        }
    }

    public static SmapiLogDelta ReadDelta(long startOffset)
    {
        var delta = new SmapiLogDelta();
        string path = GetLogFilePath();
        if (!File.Exists(path))
            return delta;

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (startOffset > 0 && startOffset < fs.Length)
                fs.Seek(startOffset, SeekOrigin.Begin);

            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Contains(" ERROR ", StringComparison.Ordinal))
                    delta.NewErrors.Add(line.Trim());
                else if (line.Contains(" WARN ", StringComparison.Ordinal))
                    delta.NewWarnings.Add(line.Trim());
            }
        }
        catch (Exception ex)
        {
            delta.NewWarnings.Add($"[DebugHarness] Failed reading SMAPI log delta: {ex.Message}");
        }

        return delta;
    }
}
