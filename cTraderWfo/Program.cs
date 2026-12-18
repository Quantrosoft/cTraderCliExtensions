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

// cTrader Wfo - standalone walk-forward optimization for cTrader cBots.
//
// The tool is a host for the WfoCore engine (the WfoCore submodule): WfoCore owns the walk-forward
// (window geometry, in-sample optimization, out-of-sample tests, walk-forward efficiency, wfo_summary.json,
// wfo_windows.csv); this host only says WHICH executable to spawn and HOW the strategy is named. The executable is
// always Spotware's ORIGINAL ctrader-cli.exe (installed with cTrader) and the children are its documented commands:
//   backtest <bot.algo> <params.cbotset> ... --report-json=<file>
//   optimize <bot.algo> <params.cbotset> --params=<json> --method=... --cores=N --criteria=... --optres=<file> --passes-dir=<dir>
// Nothing here depends on cTrader assemblies or on anything but the documented command line and result files.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using WfoCore;

namespace CtraderWfo
{
    internal static class Program
    {
        internal static string ToolVersion
        {
            get
            {
                Version? v = typeof(Program).Assembly.GetName().Version;
                return v == null ? "?" : v.ToString(3);
            }
        }

        internal static string EngineVersion
        {
            get
            {
                Version? v = typeof(WfoEngine).Assembly.GetName().Version;
                return v == null ? "?" : v.ToString(3);
            }
        }

        private static int Main(string[] args)
        {
            Console.WriteLine("ctrader-wfo " + ToolVersion + " - walk-forward optimization with the original cTrader CLI (WfoCore " + EngineVersion + ")");
            OriginalCliHost host = new OriginalCliHost(args);
            if (args.Length == 0 || args.Any(a => a == "-h" || a == "--help" || a == "/?"))
            {
                Console.WriteLine(host.Usage);
                return args.Length == 0 ? 2 : 0;
            }
            if (args.Any(a => a == "-v" || a == "--version"))
            {
                return 0;
            }
            // WfoEngine.Parse skips args[0] (the `wfo` verb of the CLIs it was written for).
            string[] engineArgs = new[] { "wfo" }.Concat(args).ToArray();
            int code;
            try
            {
                code = WfoEngine.Run(engineArgs, host);
            }
            catch (WfoUsageException ex)
            {
                Console.WriteLine("[WFO] usage error: " + ex.Message);
                Console.WriteLine(host.Usage);
                return 2;
            }
            catch (WfoStopException ex)
            {
                Console.WriteLine("[WFO] stopped: " + ex.Message);
                code = 3;
            }
            host.Console.EndRow();
            WriteArtifacts(args);
            return code;
        }

        // The engine's run folder is <--wfo-out>\run_<yyyyMMdd_HHmmss>_<pid> of THIS process (or --wfo-out itself under
        // --wfo-resume); wfo_trades.csv and wfo_report.html are added there when a summary exists.
        private static void WriteArtifacts(string[] args)
        {
            string? outDir = null;
            bool resume = false;
            foreach (string a in args)
            {
                if (a.StartsWith("--wfo-out=", StringComparison.OrdinalIgnoreCase)) outDir = a.Substring("--wfo-out=".Length).Trim('"');
                if (a.Equals("--wfo-resume", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--wfo-resume=", StringComparison.OrdinalIgnoreCase)) resume = true;
            }
            if (outDir == null) return;
            string? runFolder = null;
            if (resume && System.IO.File.Exists(System.IO.Path.Combine(outDir, "wfo_run.json")))
            {
                runFolder = outDir;
            }
            else if (System.IO.Directory.Exists(outDir))
            {
                string suffix = "_" + System.Diagnostics.Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                runFolder = System.IO.Directory.GetDirectories(outDir, "run_*").FirstOrDefault(d => d.EndsWith(suffix, StringComparison.Ordinal));
            }
            if (runFolder == null) return;
            try
            {
                Console.WriteLine("[WFO] artifacts: " + RunArtifacts.Write(runFolder));
            }
            catch (Exception ex)
            {
                Console.WriteLine("[WFO] artifacts not written: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
