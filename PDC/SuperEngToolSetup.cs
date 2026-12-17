using System;
using System.Diagnostics;
using System.IO;

namespace PDC
{
    /// <summary>
    /// Sets a new project up for Super Eng Tool, the engineering program (its own repo:
    /// csmiley-dev/Super-Eng-Tool). Super Eng Tool does the work: run with --new-project it writes
    /// the project's database (SuperEngTool.db) and launcher (Super Eng Tool.bat) into the folder,
    /// stores the project number, name and client, and exits without showing anything. So the
    /// database layout lives in one program, and PDC needn't change when Super Eng Tool's does.
    /// </summary>
    public static class SuperEngToolSetup
    {
        public const string ExePath = @"X:\BMS\Programs\Super Eng Tool\SuperEngTool.exe";

        /// <summary>
        /// Returns null when it's done, or when Super Eng Tool isn't installed yet (nothing to do).
        /// Otherwise returns why it couldn't be set up. Never throws: the project itself is already made.
        /// </summary>
        public static string SetUp(string exePath, string projectFolder, string projectNumber, string projectName,
            string clientName, int timeoutMs = 60000)
        {
            if (!File.Exists(exePath))
                return null;

            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("--new-project");
            psi.ArgumentList.Add(projectFolder);
            psi.ArgumentList.Add("--number");
            psi.ArgumentList.Add(projectNumber);
            psi.ArgumentList.Add("--name");
            psi.ArgumentList.Add(projectName);
            psi.ArgumentList.Add("--client");
            psi.ArgumentList.Add(clientName);

            try
            {
                using var process = Process.Start(psi);
                var error = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch { /* it may have just finished */ }
                    return "Super Eng Tool took too long to set the project up.";
                }
                if (process.ExitCode == 0)
                    return null;
                string message = error.Result.Trim();
                return message.Length > 0 ? message : $"Super Eng Tool stopped with exit code {process.ExitCode}.";
            }
            catch (Exception ex)
            {
                return $"Couldn't run Super Eng Tool: {ex.Message}";
            }
        }
    }
}
