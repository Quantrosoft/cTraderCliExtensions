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

// The console view of the original CLI's children. Spotware's ctrader-cli prints every internal log line
// ("2026-10-27 13:38:56.4326|INFO|ContainerCreatedStateStrategy|...", hundreds per run) to its console; a walk-forward
// starts dozens of children, so the engine captures their output (IWfoChildMonitor) and this class decides what the user
// sees:
//   quiet  (default) one overwriting progress row per child, the CLI's WARN/ERROR/FATAL lines, everything on stderr
//   normal quiet + the CLI's plain user-facing lines (connection, bot Print and trade lines)
//   full   no capture at all - the children write to the shared console as they do when started by hand
// A child that ends with a non-zero exit code gets its last withheld lines printed (OnChildExit): the CLI states the
// reason of an aborted run ("Backtesting stopped before it completed, so no report was produced. Algo stop reason: ...")
// as a plain line that carries none of the words the quiet filter lets through, so until 21.11.2026 a failed child showed
// its exit code and no reason.
// Thread-safe: the engine calls OnChildLine from the reader threads of every running child.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CtraderWfo
{
    internal enum ConsoleMode { Quiet, Normal, Full }

    internal sealed class ChildConsole
    {
        // "2026-10-27 13:38:56.4326|INFO|LoggerName|message"
        private static readonly Regex NLogLine = new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d+\|(?<level>[A-Z]+)\|(?<logger>[^|]*)\|(?<msg>.*)$", RegexOptions.Compiled);
        // "Progress | Optimization | 36.77 % |"  /  "Progress | Backtesting | 42.0 %"
        private static readonly Regex ProgressLine = new Regex(@"^Progress \| (?<phase>[A-Za-z ]+?) \| (?<pct>[0-9]+(?:[.,][0-9]+)?) ?%", RegexOptions.Compiled);

        private readonly object _lock = new object();
        private readonly ConsoleMode _mode;
        private string? _progressLabel;      // label whose progress row is on the current console line
        private int _progressShown = -1;
        // The last lines of every running child that the mode withheld: the CLI's plain lines and its internal trace lines,
        // each kind up to WithheldKept, dropped when the child ends (shown first when it ends with a non-zero exit code).
        private const int WithheldKept = 10;
        private readonly Dictionary<string, Queue<string>> _withheldPlain = new Dictionary<string, Queue<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Queue<string>> _withheldTrace = new Dictionary<string, Queue<string>>(StringComparer.Ordinal);

        public ChildConsole(ConsoleMode mode)
        {
            _mode = mode;
        }

        public static ConsoleMode ParseMode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return ConsoleMode.Quiet;
            switch (value!.Trim().ToLowerInvariant())
            {
                case "quiet": return ConsoleMode.Quiet;
                case "normal": return ConsoleMode.Normal;
                case "full": return ConsoleMode.Full;
                default: throw new WfoCore.WfoUsageException("--console must be quiet, normal or full, got '" + value + "'");
            }
        }

        public bool Capture => _mode != ConsoleMode.Full;

        public void OnChildLine(string label, string line, bool stderr)
        {
            if (line.Length == 0) return;
            lock (_lock)
            {
                if (stderr)
                {
                    Emit(label, "stderr: " + line);
                    return;
                }
                Match p = ProgressLine.Match(line);
                if (p.Success)
                {
                    Progress(label, p.Groups["phase"].Value.Trim(), p.Groups["pct"].Value.Replace(',', '.'));
                    return;
                }
                Match n = NLogLine.Match(line);
                if (n.Success)
                {
                    string level = n.Groups["level"].Value;
                    string text = level + " " + n.Groups["logger"].Value + ": " + n.Groups["msg"].Value;
                    if (level == "WARN" || level == "ERROR" || level == "FATAL")
                    {
                        Emit(label, text);
                    }
                    else
                    {
                        Keep(_withheldTrace, label, text);   // INFO/DEBUG/TRACE: the CLI's internal trace, not shown in quiet and normal
                    }
                    return;
                }
                if (line.StartsWith("ctrader-cli.exe ", StringComparison.OrdinalIgnoreCase))
                {
                    return;   // the CLI's echo of its own command line; the engine printed the >>> line already
                }
                if (_mode == ConsoleMode.Normal
                    || line.IndexOf("Error", StringComparison.Ordinal) >= 0
                    || line.IndexOf("Exception", StringComparison.Ordinal) >= 0
                    || line.IndexOf("FAILED", StringComparison.Ordinal) >= 0)
                {
                    Emit(label, line);
                }
                else
                {
                    Keep(_withheldPlain, label, line);
                }
            }
        }

        private static void Keep(Dictionary<string, Queue<string>> store, string label, string line)
        {
            if (!store.TryGetValue(label, out Queue<string>? q))
            {
                q = new Queue<string>(WithheldKept + 1);
                store[label] = q;
            }
            q.Enqueue(line);
            if (q.Count > WithheldKept) q.Dequeue();
        }

        // The child ended (called by the engine and by the native-optimize runner before they print their "<<<" line): the
        // open progress row is finished, and after a non-zero exit code the lines this mode withheld are shown - the CLI's
        // plain lines first (its own statement why the run ended is one of them), then its last trace lines.
        public void OnChildExit(string label, int exitCode)
        {
            lock (_lock)
            {
                _withheldPlain.TryGetValue(label, out Queue<string>? plain);
                _withheldTrace.TryGetValue(label, out Queue<string>? trace);
                _withheldPlain.Remove(label);
                _withheldTrace.Remove(label);
                if (_progressLabel == label)
                {
                    Console.WriteLine();
                    _progressLabel = null;
                    _progressShown = -1;
                }
                if (exitCode == 0) return;
                int shown = (plain?.Count ?? 0) + (trace?.Count ?? 0);
                if (shown == 0) return;
                Emit(label, "exit code " + exitCode.ToString(CultureInfo.InvariantCulture) + " - the CLI's last lines that --console="
                    + (_mode == ConsoleMode.Normal ? "normal" : "quiet") + " did not show:");
                if (plain != null) foreach (string l in plain) Emit(label, "  " + l);
                if (trace != null) foreach (string l in trace) Emit(label, "  " + l);
            }
        }

        // One row per child, rewritten in place while the same child reports; a change of child or a message line
        // ends the row with a newline first.
        private void Progress(string label, string phase, string pctText)
        {
            if (!double.TryParse(pctText, NumberStyles.Float, CultureInfo.InvariantCulture, out double pct)) return;
            int whole = (int)Math.Floor(pct);
            if (_progressLabel == label && whole == _progressShown) return;
            if (_progressLabel != null && _progressLabel != label)
            {
                Console.WriteLine();
            }
            _progressLabel = label;
            _progressShown = whole;
            string row = "[WFO]     " + label + " " + phase + " " + pct.ToString("0.0", CultureInfo.InvariantCulture) + " %";
            Console.Write("\r" + row.PadRight(Math.Max(0, SafeWidth() - 1)));
        }

        private void Emit(string label, string text)
        {
            if (_progressLabel != null)
            {
                Console.WriteLine();
                _progressLabel = null;
                _progressShown = -1;
            }
            Console.WriteLine("[WFO]     " + label + " | " + text);
        }

        // Finish an open progress row before the engine prints its own line (called by the host at child exit).
        public void EndRow()
        {
            lock (_lock)
            {
                if (_progressLabel != null)
                {
                    Console.WriteLine();
                    _progressLabel = null;
                    _progressShown = -1;
                }
            }
        }

        private static int SafeWidth()
        {
            try { return Console.IsOutputRedirected ? 120 : Math.Max(40, Console.WindowWidth); } catch (Exception) { return 120; }
        }
    }
}
