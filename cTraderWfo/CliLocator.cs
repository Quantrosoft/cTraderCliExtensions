// MIT License
//
// Copyright (c) 2026 Quantrosoft Pte. Ltd.
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

// Finds Spotware's original ctrader-cli.exe. Order: --cli=<path> on the command line, the CTRADER_CLI environment
// variable, then the cTrader installation registered under Windows' uninstall keys (DisplayName "cTrader ...",
// InstallLocation\ctrader-cli.exe - the launcher next to cTrader.exe, which starts the installation's current
// app_<version> build with Spotware's own .NET runtime). The first existing file wins; nothing is guessed beyond that.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using WfoCore;

namespace CtraderWfo
{
    internal static class CliLocator
    {
        public const string EnvVar = "CTRADER_CLI";

        public static string Resolve(string? cliOption)
        {
            List<string> tried = new List<string>();
            if (!string.IsNullOrWhiteSpace(cliOption))
            {
                string p = Path.GetFullPath(cliOption!);
                if (File.Exists(p)) return p;
                throw new WfoUsageException("--cli points to no file: " + p);
            }
            string? env = Environment.GetEnvironmentVariable(EnvVar);
            if (!string.IsNullOrWhiteSpace(env))
            {
                string p = Path.GetFullPath(env!);
                if (File.Exists(p)) return p;
                tried.Add(EnvVar + "=" + p);
            }
            foreach (string install in InstalledCtraderLocations())
            {
                string p = Path.Combine(install, "ctrader-cli.exe");
                if (File.Exists(p)) return p;
                tried.Add(p);
            }
            throw new WfoUsageException("no cTrader CLI found - pass --cli=<path to ctrader-cli.exe> or set " + EnvVar
                + (tried.Count == 0 ? " (no cTrader installation registered in the uninstall keys)" : "; tried: " + string.Join(", ", tried)));
        }

        // InstallLocation of every registered program whose DisplayName starts with "cTrader" (HKCU and HKLM, both views).
        private static IEnumerable<string> InstalledCtraderLocations()
        {
            List<string> found = new List<string>();
            foreach ((RegistryHive hive, RegistryView view) in new[]
            {
                (RegistryHive.CurrentUser, RegistryView.Registry64),
                (RegistryHive.LocalMachine, RegistryView.Registry64),
                (RegistryHive.LocalMachine, RegistryView.Registry32),
            })
            {
                try
                {
                    using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
                    using RegistryKey? uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall == null) continue;
                    foreach (string name in uninstall.GetSubKeyNames())
                    {
                        using RegistryKey? k = uninstall.OpenSubKey(name);
                        string? display = k?.GetValue("DisplayName") as string;
                        string? location = k?.GetValue("InstallLocation") as string;
                        if (display != null && display.StartsWith("cTrader", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(location) && !found.Contains(location!, StringComparer.OrdinalIgnoreCase))
                        {
                            found.Add(location!);
                        }
                    }
                }
                catch (Exception)
                {
                    // a hive that cannot be read is simply not a source
                }
            }
            return found;
        }

        // What `ctrader-cli.exe --version` answered: the text for the console line, the parsed version (null when it
        // could not be read) and in that case the reason. TestedCliVersions.Warning turns it into the WARN line.
        public sealed class CliInfo
        {
            public string Path = "";
            public string Description = "";
            public Version? Version;
            public string? ReadError;
        }

        // "<path> (Version: x.y.z.w)" from `ctrader-cli.exe --version`, or "<path> (<reason it could not be read>)".
        public static CliInfo Probe(string cli)
        {
            CliInfo info = new CliInfo { Path = cli };
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(cli, "--version")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                using Process p = Process.Start(psi) ?? throw new InvalidOperationException("did not start");
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch (Exception) { }
                    info.ReadError = "--version gave no answer within 60 s";
                    info.Description = cli + " (" + info.ReadError + ")";
                    return info;
                }
                string? versionLine = null;
                foreach (string line in output.Split('\n'))
                {
                    string t = line.Trim();
                    if (t.StartsWith("Version", StringComparison.OrdinalIgnoreCase)) { versionLine = t; break; }
                }
                if (versionLine == null)
                {
                    info.ReadError = "--version exit " + p.ExitCode + ": " + (output.Trim().Length == 0 ? "no output" : output.Trim());
                    info.Description = cli + " (" + info.ReadError + ")";
                    return info;
                }
                string text = versionLine.Substring("Version".Length).TrimStart(':', ' ', '\t');
                if (Version.TryParse(text, out Version? parsed)) info.Version = parsed;
                else info.ReadError = "version line not understood: " + versionLine;
                info.Description = cli + " (" + versionLine + ")";
                return info;
            }
            catch (Exception ex)
            {
                info.ReadError = "--version failed: " + ex.Message;
                info.Description = cli + " (" + info.ReadError + ")";
                return info;
            }
        }
    }
}
