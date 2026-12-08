using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>What Windows' System File Checker found.</summary>
public enum SfcOutcome { Clean, Repaired, NotRepaired, Failed }

/// <summary>
/// Runs Windows' System File Checker ("sfc /scannow") without a console window, so uninstalling can confirm Windows'
/// own files are intact. Needs administrator rights: the app runs it from its elevated copy ("--sfc &lt;progress file&gt;"),
/// which writes progress lines to a file the app's window shows.
/// </summary>
public static partial class SystemCheck
{
    /// <summary>Runs the scan, writing "percent|line" to <paramref name="progressFile"/> as it goes and the outcome at the end.</summary>
    public static SfcOutcome RunSfc(string progressFile)
    {
        void Write(string text) { try { File.WriteAllText(progressFile, text); } catch (IOException) { } }
        Write("0|Starting the system file check…");
        try
        {
            var sfc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sfc.exe");
            var psi = new ProcessStartInfo(sfc, "/scannow")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                // sfc writes UTF-16 when its output is redirected.
                StandardOutputEncoding = Encoding.Unicode, StandardErrorEncoding = Encoding.Unicode,
            };
            using var p = Process.Start(psi)!;
            _ = p.StandardError.ReadToEndAsync();
            var all = new StringBuilder();
            var line = new StringBuilder();
            var buffer = new char[256];
            int n;
            while ((n = p.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
            {
                all.Append(buffer, 0, n);
                for (var i = 0; i < n; i++)
                {
                    var c = buffer[i];
                    // Progress lines end with '\r' and overwrite each other.
                    if (c is '\r' or '\n')
                    {
                        var text = line.ToString().Trim();
                        line.Clear();
                        if (text.Length == 0) continue;
                        var m = Percent().Match(text);
                        if (m.Success) Write($"{m.Groups[1].Value}|Checking Windows' system files: {m.Groups[1].Value}%");
                    }
                    else line.Append(c);
                }
            }
            p.WaitForExit();
            var outcome = Outcome(all.ToString(), p.ExitCode);
            Write($"100|{outcome}");
            return outcome;
        }
        catch (Exception ex)
        {
            Write($"100|{SfcOutcome.Failed}|{ex.Message}");
            return SfcOutcome.Failed;
        }
    }

    /// <summary>Reads sfc's closing message (English, else by exit code).</summary>
    public static SfcOutcome Outcome(string output, int exitCode)
    {
        var o = Regex.Replace(output, @"\s+", " ");
        if (o.Contains("did not find any integrity violations", StringComparison.OrdinalIgnoreCase)) return SfcOutcome.Clean;
        if (o.Contains("successfully repaired", StringComparison.OrdinalIgnoreCase)) return SfcOutcome.Repaired;
        if (o.Contains("unable to fix", StringComparison.OrdinalIgnoreCase)) return SfcOutcome.NotRepaired;
        if (o.Contains("could not perform", StringComparison.OrdinalIgnoreCase)) return SfcOutcome.Failed;
        return exitCode == 0 ? SfcOutcome.Clean : SfcOutcome.Failed;
    }

    /// <summary>Reads the progress file: percent, and the line to show (or the outcome once done).</summary>
    public static (int Percent, string Text) ReadProgress(string progressFile)
    {
        try
        {
            var parts = File.ReadAllText(progressFile).Split('|', 3);
            return (int.TryParse(parts[0], out var pc) ? pc : 0, parts.Length > 1 ? parts[1] : "");
        }
        catch (Exception) { return (0, ""); }
    }

    /// <summary>What to tell the user about an outcome.</summary>
    public static string Describe(SfcOutcome o) => o switch
    {
        SfcOutcome.Clean => "Windows' system files are intact",
        SfcOutcome.Repaired => "Windows found damaged system files and repaired them",
        SfcOutcome.NotRepaired => "Windows found damaged system files it could not repair. Restart and run the check again; if it still fails, Windows Update's \"Fix problems\" can reinstall them",
        _ => "The system file check could not run. Restart Windows and try again",
    };

    [GeneratedRegex(@"(\d{1,3})\s*%")]
    private static partial Regex Percent();
}
