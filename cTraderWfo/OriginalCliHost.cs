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

// The WfoCore host for Spotware's original ctrader-cli.exe: which executable to spawn, that the strategy and its base
// configuration are the two positional arguments <bot.algo> <base.cbotset>, and the base parameter values read from
// the .cbotset. The host consumes three options of its own (--cli, --console, --child-timeout); every other option is
// either a WfoCore option (--wfo-*, --opt, --optimizer, --parallel, --criteria, ...) or passed unchanged to the CLI's
// backtest/optimize.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using WfoCore;

namespace CtraderWfo
{
    internal sealed class OriginalCliHost : IWfoHost, IWfoOptimizeTranslator, IWfoChildMonitor, IWfoChildExitMonitor, IWfoConfigWriter,
        IWfoTrialLedger, IWfoDailySeriesSource
    {
        private readonly string[] _args;
        private readonly DateTime _startUtc = DateTime.UtcNow;
        private string? _cli;
        private string? _baseCbotset;
        private TrialLedgerRow? _ledgerFields;
        private TrialLedgerRecorder? _recorder;

        // args: the tool's command line, for the options the trial ledger's rows name (--symbol, --data-mode, --broker, --account)
        public OriginalCliHost(string[] args)
        {
            _args = args;
        }
        private ChildConsole _console = new ChildConsole(ConsoleMode.Quiet);
        private TimeSpan? _childTimeout = TimeSpan.FromHours(6);

        public string ExePath => _cli ?? throw new WfoUsageException("the cTrader CLI is resolved when the arguments are parsed");

        public string ToolName => "ctrader-wfo";

        public IReadOnlyCollection<string> IdentityKeys => new[] { "cli", "console", "child-timeout" };

        public int PositionalCount => 2;

        // The engine sets this variable on every backtest child and afterwards reads the bot's "[EQDD-CALMAR]
        // dd_on_start=..." line from the named file. The original CLI writes nothing there; a cBot that appends its own
        // measured equity drawdown line to the file named by this variable makes --criteria=goal/Calmar available.
        public string ChildPrintLogEnvVar => "CTRADER_WFO_EQDD_FILE";

        // IWfoChildMonitor
        public bool CaptureOutput => _console.Capture;
        public TimeSpan? ChildTimeout => _childTimeout;
        public void OnChildLine(string label, string line, bool stderr) => _console.OnChildLine(label, line, stderr);

        // IWfoChildExitMonitor: a failed child's withheld last lines are shown (ChildConsole.OnChildExit)
        public void OnChildExit(string label, int exitCode) => _console.OnChildExit(label, exitCode);

        // IWfoConfigWriter: each window's chosen set as a .cbotset that cTrader and the CLI load as it is - the base
        // .cbotset with the optimized parameters replaced, every other parameter kept with the base's value. A value keeps
        // the JSON kind the base file uses for that parameter (number, true/false, string), so the file round-trips through
        // cTrader; a parameter the base does not know is written as the engine's text. Written with the UTF-8 BOM cTrader
        // writes; the engine puts the provenance sidecar next to the returned path.
        public string WriteConfig(IReadOnlyDictionary<string, string> values, string path)
        {
            string basePath = _baseCbotset ?? throw new InvalidOperationException("the base cbotset is known after the arguments are parsed");
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(basePath));
            if (!doc.RootElement.TryGetProperty("Parameters", out JsonElement pars) || pars.ValueKind != JsonValueKind.Object)
            {
                throw new WfoUsageException("base cbotset has no \"Parameters\" object: " + basePath);
            }
            Dictionary<string, object?> parameters = new Dictionary<string, object?>();
            HashSet<string> written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty p in pars.EnumerateObject())
            {
                string? replacement = null;
                foreach (KeyValuePair<string, string> kv in values)
                {
                    if (string.Equals(kv.Key, p.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        replacement = kv.Value;
                        written.Add(kv.Key);
                        break;
                    }
                }
                parameters[p.Name] = replacement == null ? (object?)p.Value : TypedLike(p.Value, replacement, p.Name);
            }
            foreach (KeyValuePair<string, string> kv in values)
            {
                if (!written.Contains(kv.Key)) parameters[kv.Key] = kv.Value;
            }
            Dictionary<string, object?> root = new Dictionary<string, object?>();
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                root[p.Name] = p.Name == "Parameters" ? parameters : (object?)p.Value;
            }
            string file = path + ".cbotset";
            string json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(file + ".tmp", json, new System.Text.UTF8Encoding(true));
            if (File.Exists(file)) File.Delete(file);
            File.Move(file + ".tmp", file);
            return file;
        }

        // The engine's text value in the JSON kind the base file uses for the parameter: a number stays a number, a bool a
        // bool, everything else a string. A text that does not fit the kind fails loud - the file would not load in cTrader.
        private static object TypedLike(JsonElement baseValue, string text, string name)
        {
            switch (baseValue.ValueKind)
            {
                case JsonValueKind.Number:
                    if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return l;
                    if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
                    throw new WfoStopException("winner configuration: parameter " + name + " is a number in the base cbotset, the engine's value '" + text + "' is not");
                case JsonValueKind.True:
                case JsonValueKind.False:
                    if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) return true;
                    if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return false;
                    throw new WfoStopException("winner configuration: parameter " + name + " is true/false in the base cbotset, the engine's value '" + text + "' is not");
                default:
                    return text;
            }
        }
        internal ChildConsole Console => _console;

        // IWfoDailySeriesSource: the original CLI's report carries no daily equity P&L series. WfoCore rebuilds it from the
        // report's native fields - equity.points[] (per chart bar: the balance and the range of the account equity) and
        // history.items[] (the closed trades): at a daily cut (Monday-Friday 17:00 New York) the balance where no position
        // is open (exact), else the middle of the equity range of the bar that holds the cut (EquityPointsSeries).
        public WfoDailySeries DailySeries(string reportPath) => EquityPointsSeries.FromReport(reportPath);

        // IWfoTrialLedger: every parameter set the walk-forward evaluates and its stitched test path are rows of the
        // strategy's trial ledger (%LOCALAPPDATA%\Quantrosoft\OosGuard\trials\<strategy>\<run>.jsonl, kept across runs), and
        // the summary gets the overfitting measures of the stitched path - how many procedures were tried on this strategy
        // and these symbols, the expected maximum Sharpe ratio of that many trials, the Deflated Sharpe ratio (WfoCore
        // TrialLedgerRecorder, TrialLedger, OverfitMath).
        public void Trial(WfoTrial trial) => Recorder().Trial(trial);

        public WfoOverfit? Overfit(WfoTrial stitched) => Recorder().Overfit(stitched);

        private TrialLedgerRecorder Recorder()
        {
            if (_recorder != null) return _recorder;
            TrialLedgerRow fields = _ledgerFields ?? throw new WfoStopException("trial ledger: the run's fields are known after the arguments are resolved");
            _recorder = new TrialLedgerRecorder(fields);
            System.Console.WriteLine("[WFO] trial ledger: strategy " + fields.Bot + " | this run's rows: " + _recorder.File);
            return _recorder;
        }

        // The fields every row of this run carries. The strategy's name and code identity come from the base .cbotset's
        // provenance sidecar when it has one, else the .algo's file name and SHA-256; a name that is no plain folder name
        // and a command line without --symbol are usage errors (before the first child runs).
        private TrialLedgerRow LedgerFields(string algo, string baseCbotset, string? cliVersion)
        {
            ConfigProvenance prov = Provenance.Load(baseCbotset);
            TrialLedgerRow t = new TrialLedgerRow { Level = "set" };
            if (prov.BotName != null)
            {
                t.Bot = prov.BotName;
                foreach (KeyValuePair<string, string> kv in prov.BotTuple) t.Tuple[kv.Key] = kv.Value;
            }
            if (t.Bot.Length == 0)
            {
                t.Bot = Path.GetFileNameWithoutExtension(algo);
                t.Tuple["algoSha256"] = TrialLedger.Sha256Hex(File.ReadAllBytes(algo));
            }
            try
            {
                TrialLedger.Folder(t.Bot);
            }
            catch (ArgumentException)
            {
                throw new WfoUsageException("the strategy name \"" + t.Bot + "\" (the trial ledger's folder) is no plain folder name");
            }
            t.ConfigSha256 = prov.Sha256;
            t.Engine = "ctrader-cli " + (string.IsNullOrEmpty(cliVersion) ? "?" : cliVersion) + " (original) with ctrader-wfo " + Program.ToolVersion;
            t.DataMode = Arg("data-mode") ?? "default";
            string symbol = Arg("symbol") ?? throw new WfoUsageException("--symbol is missing (the CLI's backtest needs it; the trial ledger counts the trials per symbol)");
            t.Symbols = new[] { symbol };
            t.DataSource = (Arg("broker") ?? "?") + " account " + (Arg("account") ?? "?");
            t.RunId = TrialLedger.RunId(_startUtc, System.Diagnostics.Process.GetCurrentProcess().Id);
            return t;
        }

        // --<name>=<value> on the tool's command line (the name without case), the value without surrounding quotes
        private string? Arg(string name)
        {
            string prefix = "--" + name + "=";
            foreach (string a in _args)
            {
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    string v = a.Substring(prefix.Length).Trim('"').Trim();
                    return v.Length > 0 ? v : null;
                }
            }
            return null;
        }

        public string Usage =>
            "ctrader-wfo <bot.algo> <base.cbotset> --opt=<Name:min:max[:step],Name:A|B,...> --start=DD/MM/YYYY --end=DD/MM/YYYY --wfo-out=<folder>\n" +
            "            [--cli=<path to ctrader-cli.exe>] [--console=quiet|normal|full] [--child-timeout=<span>|0] [--wave-gate=<command>] [--wfo-plan] [--wfo-concurrent] [--wfo-resume]\n" +
            "  the CLI: --cli, else the environment variable " + CliLocator.EnvVar + ", else the cTrader installation registered in Windows (its ctrader-cli.exe)\n" +
            "  --console: quiet (default) = one progress row per child + the CLI's warnings/errors; normal = also its plain lines (connection, bot prints,\n" +
            "             trades); full = the children write to this console unfiltered\n" +
            "  --child-timeout: a child alive longer than <span> (N[s|m|h], default 6h) is terminated and its window fails; 0 = no bound\n" +
            "  --wave-gate: run <command> before every wave of CLI runs and wait for it ({n} = how many start together; the CLI's optimize = its\n" +
            "             --parallel); exit 0 starts the wave, anything else stops the run (exit 3) - for a core budget that must hold between the waves\n" +
            "  every run writes into its own <folder>\\run_<yyyyMMdd_HHmmss>_<pid>\\; --wfo-resume continues a run: pass THAT run folder as --wfo-out\n" +
            "  window mode:  --wfo-is=<span> --wfo-oos=<span> [--wfo-step=<span>] [--wfo-anchored] [--wfo-final]\n" +
            "  cycle mode:   --wfo-cycles=N (N>=2 rolling, N<=-2 anchored) | --wfo-period=<span> [--wfo-anchored]   [--wfo-split=85]\n" +
            "  <span> = N[d|w|m|y]: days (default), weeks, calendar months, calendar years\n" +
            "  [--opt-engine=native|backtest]  native (default) = the CLI's own `optimize` per window; backtest = one `backtest` per grid point\n" +
            "  [--optimizer=genetic|grid --parallel=P --population=N --max-iterations=N --stagnation=N --top=N]\n" +
            "  [--criteria=NetProfit:max|ProfitFactor:max|MaxEquityDrawdownPercentages:min|...,fitness|goal]  goal needs --opt-engine=backtest and a cBot that writes its [EQDD-CALMAR] line\n" +
            "  <every original backtest option, passed through unchanged: --symbol --period --data-mode --balance --account --ctid --pwd-file --broker --precise-conversion --commission-auto --full-access ...>\n" +
            "  [--BotParameter=value ...]   --start/--end are the whole WFO range; no --report/--report-json (set per window by the engine)\n" +
            "  exit codes: 0 ok, 2 usage error, 3 a window failed";

        public IReadOnlyList<WfoRawPass> RunOptimization(WfoOptimizeRequest req)
            => NativeOptimizeTranslator.Run(ExePath, req, this);

        public WfoHostContext Resolve(IReadOnlyList<string> positionals, IReadOnlyDictionary<string, string?> identityValues)
        {
            identityValues.TryGetValue("cli", out string? cliOption);
            identityValues.TryGetValue("console", out string? consoleOption);
            identityValues.TryGetValue("child-timeout", out string? timeoutOption);
            _console = new ChildConsole(ChildConsole.ParseMode(consoleOption));
            _childTimeout = ParseTimeout(timeoutOption);
            _cli = CliLocator.Resolve(cliOption);
            CliLocator.CliInfo cliInfo = CliLocator.Probe(_cli);
            System.Console.WriteLine("[WFO] cTrader CLI: " + cliInfo.Description);
            // Versions outside TestedCliVersions (or an unreadable version) get one WARN line; the run is not changed.
            string? versionWarning = TestedCliVersions.Warning(cliInfo.Version, cliInfo.ReadError);
            if (versionWarning != null) System.Console.WriteLine(versionWarning);
            System.Console.WriteLine("[WFO] child console: " + (_console.Capture ? "captured, filtered" : "direct") + " | child time budget: "
                + (_childTimeout.HasValue ? _childTimeout.Value.ToString(@"hh\:mm\:ss") : "none"));

            string algo = Path.GetFullPath(positionals[0]);
            string baseCbotset = Path.GetFullPath(positionals[1]);
            if (!File.Exists(algo)) throw new WfoUsageException("algo not found: " + algo);
            if (!File.Exists(baseCbotset)) throw new WfoUsageException("base cbotset not found: " + baseCbotset);
            _baseCbotset = baseCbotset;
            _ledgerFields = LedgerFields(algo, baseCbotset, cliInfo.Version?.ToString());
            return new WfoHostContext(
                identityArgs: new[] { algo, baseCbotset },
                baseParameters: ReadCbotsetParameters(baseCbotset),
                extraCommonFlags: new[] { "--exit-on-stop" },
                algoField: algo,
                baseConfigField: baseCbotset);
        }

        // "90m", "2h", "3600s", "0" (= none); a bare number is seconds.
        internal static TimeSpan? ParseTimeout(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return TimeSpan.FromHours(6);
            string v = value!.Trim().ToLowerInvariant();
            if (v == "0" || v == "none" || v == "off") return null;
            double factor = 1;
            if (v.EndsWith("h")) { factor = 3600; v = v.Substring(0, v.Length - 1); }
            else if (v.EndsWith("m")) { factor = 60; v = v.Substring(0, v.Length - 1); }
            else if (v.EndsWith("s")) { v = v.Substring(0, v.Length - 1); }
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || n <= 0)
                throw new WfoUsageException("--child-timeout needs N[s|m|h] or 0, got '" + value + "'");
            return TimeSpan.FromSeconds(n * factor);
        }

        // A .cbotset saved by cTrader is JSON {"Parameters": {name: value, ...}} with a UTF-8 BOM; File.ReadAllText
        // strips the BOM (JsonDocument over the raw bytes would reject it).
        private static IReadOnlyDictionary<string, string> ReadCbotsetParameters(string path)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("Parameters", out JsonElement pars) || pars.ValueKind != JsonValueKind.Object)
            {
                throw new WfoUsageException("base cbotset has no \"Parameters\" object: " + path);
            }
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty p in pars.EnumerateObject())
            {
                values[p.Name] = JsonText(p.Value);
            }
            return values;
        }

        internal static string JsonText(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String: return e.GetString() ?? "";
                case JsonValueKind.Number: return e.GetRawText();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                default: return e.GetRawText();
            }
        }
    }
}
