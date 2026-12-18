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

// One in-sample optimization with the ORIGINAL cTrader CLI's `optimize` command, read back as WfoCore.WfoRawPass.
// WfoEngine scores the passes and writes the passes[] report, identically to its backtest engine.
//
// The original optimize (ctrader-cli --help, 5.10.20):
//   optimize <bot.algo> [<params.cbotset>] --params=<json> --start --end --data-mode=<mode> [--timeframe=<tf>]
//            [--method=<genetic|grid>] [--cores=<count>] [--criteria=<Index:max|min,...>] [--fitness]
//            [--optres=<path>] [--passes-dir=<path>] [--precise-conversion] [--exit-on-stop] --ctid --pwd-file --account ...
//   --params JSON: {"Parameters":[{Name, Optimize, Value, Min/Max/Step | ParameterType=Enum + Values}]}; ParameterType
//     may be omitted for a numeric range (the CLI fills Integer/Double from the algo metadata by Name).
//   --optres JSON (camelCase): results.passes[] with passId + metrics (netProfit, trades, profitFactor,
//     maxEquityDrawdownPercent, maxEquityDrawdownAbsolute, fitness) but NOT the parameter values - those are in
//     --passes-dir\<passId>\parameters.cbotset (every value a string).
//   With --exit-on-stop the optimize exits after saving its results. The child is awaited; only if it is still alive
//   60 s after optres + every pass folder are on disk is it terminated (fallback).
// The code targets net48 and carries no reference to any cTrader assembly.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using WfoCore;

namespace CtraderWfo
{
    internal static class NativeOptimizeTranslator
    {
        public static IReadOnlyList<WfoRawPass> Run(string exePath, WfoOptimizeRequest req, IWfoChildMonitor monitor)
        {
            if (string.IsNullOrEmpty(exePath)) throw new WfoStopException("native optimize: host executable path is null");
            Directory.CreateDirectory(req.WorkDir);
            string paramsFile = Path.Combine(req.WorkDir, req.Tag + ".params.json");
            string optres = Path.Combine(req.WorkDir, req.Tag + ".optres.json");
            string passesDir = Path.Combine(req.WorkDir, req.Tag + "_passes");
            TryDeleteFile(optres);
            TryDeleteDir(passesDir);
            List<OptDim> space = ParseSpace(req.OptSpec);
            WriteParamsFile(paramsFile, space, req);
            List<string> args = BuildArgs(req, paramsFile, optres, passesDir);
            RunChildToCompletion(exePath, args, req.Tag, () => OptresComplete(optres, passesDir), monitor);
            return ReadPasses(optres, passesDir, req.OptNames, IsCustomFitness(req.Criteria), req.Tag);
        }

        // ---- --params file ----

        private sealed class OptDim
        {
            public string Name = "";
            public bool Enum;                 // true: discrete "A|B|C"; false: numeric "min:max[:step]"
            public string Min = "", Max = "", Step = "1";
            public List<string> Values = new List<string>();
        }

        private static List<OptDim> ParseSpace(string optSpec)
        {
            List<OptDim> dims = new List<OptDim>();
            if (string.IsNullOrWhiteSpace(optSpec)) throw new WfoUsageException("native optimize: --opt is empty");
            foreach (string partRaw in optSpec.Split(','))
            {
                string part = partRaw.Trim();
                if (part.Length == 0) continue;
                int colon = part.IndexOf(':');
                if (colon <= 0) throw new WfoUsageException("native optimize: --opt entry '" + part + "' needs Name:min:max[:step] or Name:A|B|C");
                string name = part.Substring(0, colon).Trim();
                string rest = part.Substring(colon + 1).Trim();
                if (name.Length == 0) throw new WfoUsageException("native optimize: --opt entry '" + part + "' has an empty name");
                if (rest == "*") throw new WfoUsageException("native optimize: --opt " + name + ":* (the engine's full range) is not available; give an explicit range");
                OptDim d = new OptDim { Name = name };
                if (rest.IndexOf('|') >= 0)
                {
                    d.Enum = true;
                    d.Values = rest.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
                    if (d.Values.Count == 0) throw new WfoUsageException("native optimize: --opt " + name + " empty value list");
                }
                else
                {
                    string[] f = rest.Split(':');
                    if (f.Length < 2) throw new WfoUsageException("native optimize: --opt " + name + " numeric range needs min:max[:step], got '" + rest + "'");
                    d.Min = f[0].Trim();
                    d.Max = f[1].Trim();
                    d.Step = f.Length >= 3 && f[2].Trim().Length > 0 ? f[2].Trim() : "1";
                }
                dims.Add(d);
            }
            if (dims.Count == 0) throw new WfoUsageException("native optimize: --opt holds no parameter");
            return dims;
        }

        private static void WriteParamsFile(string path, List<OptDim> space, WfoOptimizeRequest req)
        {
            List<Dictionary<string, object>> parameters = new List<Dictionary<string, object>>();
            foreach (OptDim d in space)
            {
                if (d.Enum)
                {
                    List<string> values = req.BaseOnly ? new List<string> { BaseValue(req, d.Name) } : d.Values;
                    parameters.Add(new Dictionary<string, object>
                    {
                        ["Name"] = d.Name,
                        ["ParameterType"] = "Enum",
                        ["Optimize"] = true,
                        ["Value"] = values[0],
                        ["Values"] = values,
                    });
                }
                else
                {
                    // ParameterType omitted -> the CLI fills Integer/Double from the algo metadata by Name.
                    // A base run is one grid point. The original optimizer drops a Max EQUAL to Min and keeps the
                    // parameter's DECLARED range instead (measured 27.10.2026 with ctrader-cli 5.10.20.54346: Min=Max=10 /
                    // 30 ran the declared 2..200 x 3..400 grid; 36 % after 9 minutes instead of one pass),
                    // so the base run is written as
                    // [base, base + step/2]: the only grid point in that range is the base value (with 5.10.22.54872
                    // and 5.10.37.60624 a base run written this way ran exactly one pass with the base values).
                    string min, max;
                    if (req.BaseOnly)
                    {
                        string baseV = BaseValue(req, d.Name);
                        min = baseV;
                        max = HalfStepAbove(baseV, d.Step, d.Name);
                    }
                    else
                    {
                        min = d.Min;
                        max = d.Max;
                    }
                    parameters.Add(new Dictionary<string, object>
                    {
                        ["Name"] = d.Name,
                        ["Optimize"] = true,
                        ["Value"] = min,
                        ["Min"] = min,
                        ["Max"] = max,
                        ["Step"] = d.Step,
                    });
                }
            }
            Dictionary<string, object> root = new Dictionary<string, object> { ["Parameters"] = parameters };
            string json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        // base + step/2 as invariant text, e.g. "10" + "1" -> "10.5", "0.1" + "0.05" -> "0.125".
        private static string HalfStepAbove(string baseValue, string step, string name)
        {
            if (!double.TryParse(baseValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
                throw new WfoStopException("native optimize: base value of '" + name + "' is not numeric: '" + baseValue + "'");
            if (!double.TryParse(step, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) || s <= 0)
                throw new WfoUsageException("native optimize: --opt " + name + " step must be a positive number, got '" + step + "'");
            return (b + s / 2.0).ToString("R", CultureInfo.InvariantCulture);
        }

        private static string BaseValue(WfoOptimizeRequest req, string name)
        {
            if (req.BaseValues.TryGetValue(name, out string? v) && !string.IsNullOrEmpty(v)) return v!;
            throw new WfoStopException("native optimize: the base configuration has no value for '" + name + "' (needed for the base pass)");
        }

        // ---- command line ----

        private static List<string> BuildArgs(WfoOptimizeRequest req, string paramsFile, string optres, string passesDir)
        {
            List<string> args = new List<string> { "optimize" };
            args.AddRange(req.IdentityArgs);
            args.AddRange(TransformCommon(req.CommonArgs));
            args.Add("--params=" + paramsFile);
            args.Add("--method=" + (req.Method.Equals("genetic", StringComparison.OrdinalIgnoreCase) ? "genetic" : "grid"));
            args.Add("--cores=" + Math.Max(1, req.Parallel));
            if (IsCustomFitness(req.Criteria))
            {
                args.Add("--fitness");
            }
            else
            {
                args.Add("--criteria=" + MapCriteria(req.Criteria));
            }
            args.Add("--optres=" + optres);
            args.Add("--passes-dir=" + passesDir);
            args.Add("--start=" + req.IsStart);
            args.Add("--end=" + req.IsEnd);
            args.Add("--exit-on-stop");
            return args;
        }

        // The backtest common options, adapted to optimize: --period -> --timeframe (optimize has no --period); drop
        // --exit-on-stop (added above) and any report/opt flags. Everything else (symbol, account, ctid, pwd-file,
        // broker, data-mode, balance, precise-conversion, commission-auto, full-access, fixed bot-parameter overrides)
        // passes through unchanged.
        private static IEnumerable<string> TransformCommon(IReadOnlyList<string> common)
        {
            foreach (string a in common)
            {
                string low = a.ToLowerInvariant();
                if (low.StartsWith("--period=")) { yield return "--timeframe=" + a.Substring("--period=".Length); continue; }
                if (low == "--period" || low == "-p") continue;
                if (low.StartsWith("-p=")) { yield return "--timeframe=" + a.Substring("-p=".Length); continue; }
                if (low == "--exit-on-stop" || low.StartsWith("--exit-on-stop=")) continue;
                if (low.StartsWith("--opt=")) continue;
                if (low == "--report" || low.StartsWith("--report=") || low.StartsWith("--report-json") || low.StartsWith("--opt-report")) continue;
                yield return a;
            }
        }

        private static string MapCriteria(string? criteria)
        {
            if (string.IsNullOrWhiteSpace(criteria)) return "NetProfit:max";
            List<string> parts = new List<string>();
            foreach (string partRaw in criteria!.Split(','))
            {
                string part = partRaw.Trim();
                if (part.Length == 0) continue;
                string[] f = part.Split(':');
                string key = f[0].Trim().ToLowerInvariant();
                string dir = f.Length >= 2 && f[1].Trim().Equals("min", StringComparison.OrdinalIgnoreCase) ? "min" : "max";
                string index;
                switch (key)
                {
                    case "netprofit": case "net": case "totalnetprofit": index = "NetProfit"; break;
                    case "profitfactor": index = "ProfitFactor"; break;
                    case "trades": case "totaltrades": index = "TotalTrades"; break;
                    case "winningtrades": index = "WinningTrades"; break;
                    case "losingtrades": index = "LosingTrades"; break;
                    case "averagetrade": index = "AverageTrade"; break;
                    case "maxequitydrawdownpercentages": case "maxequitydrawdownpercent": case "equitydrawdownpercent": index = "MaxEquityDrawdownPercentages"; break;
                    case "maxequitydrawdown": case "equitydrawdown": index = "MaxEquityDrawdown"; break;
                    case "maxbalancedrawdownpercentages": case "maxbalancedrawdownpercent": index = "MaxBalanceDrawdownPercentages"; break;
                    case "maxbalancedrawdown": index = "MaxBalanceDrawdown"; break;
                    default:
                        throw new WfoUsageException("native optimize: unknown --criteria '" + f[0]
                            + "' (NetProfit, ProfitFactor, TotalTrades, WinningTrades, LosingTrades, AverageTrade, "
                            + "MaxEquityDrawdownPercentages, MaxEquityDrawdown, MaxBalanceDrawdownPercentages, MaxBalanceDrawdown, or fitness)");
                }
                parts.Add(index + ":" + dir);
            }
            return string.Join(",", parts);
        }

        private static bool IsCustomFitness(string? criteria)
        {
            if (string.IsNullOrWhiteSpace(criteria)) return false;
            foreach (string part in criteria!.Split(','))
            {
                string key = part.Split(':')[0].Trim().ToLowerInvariant();
                if (key == "fitness" || key == "custom") return true;
            }
            return false;
        }

        // ---- run the child, wait for the result ----

        private static void RunChildToCompletion(string exePath, List<string> args, string tag, Func<bool> isDone, IWfoChildMonitor monitor)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exePath) { UseShellExecute = false };
            psi.Arguments = ArgvQuoting.ToCommandLine(args);
            bool capture = monitor.CaptureOutput;
            if (capture)
            {
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
            }
            Console.WriteLine();
            Console.WriteLine("[WFO] >>> " + tag + " native optimize: " + string.Join(" ", args.Select(a => a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a)));
            Stopwatch clock = Stopwatch.StartNew();
            Process p = Process.Start(psi) ?? throw new WfoStopException(tag + ": native optimize did not start");
            string label = tag + " native optimize";
            if (capture)
            {
                p.OutputDataReceived += (object s, DataReceivedEventArgs e) => { if (e.Data != null) monitor.OnChildLine(label, e.Data, false); };
                p.ErrorDataReceived += (object s, DataReceivedEventArgs e) => { if (e.Data != null) monitor.OnChildLine(label, e.Data, true); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            TimeSpan budget = monitor.ChildTimeout ?? TimeSpan.FromDays(365);
            try
            {
                Stopwatch doneSince = new Stopwatch();
                bool killed = false;
                while (!p.HasExited)
                {
                    if (!doneSince.IsRunning && isDone())
                    {
                        doneSince.Start();
                    }
                    if (doneSince.IsRunning && doneSince.Elapsed > TimeSpan.FromSeconds(60))
                    {
                        Console.WriteLine("[WFO] !!! " + tag + ": native optimize still alive 60 s after its results were complete - terminated");
                        KillTree(p);
                        killed = true;
                        break;
                    }
                    if (clock.Elapsed > budget)
                    {
                        KillTree(p);
                        throw new WfoStopException(tag + ": native optimize exceeded its time budget " + budget.ToString(@"hh\:mm\:ss") + " without a result");
                    }
                    Thread.Sleep(1000);
                }
                try { p.WaitForExit(15000); } catch (Exception) { }
                int code = -1;
                try { code = p.ExitCode; } catch (Exception) { }
                if (capture)
                {
                    // the redirected readers hand over the child's last lines a moment after its exit: wait for them, bounded (a
                    // process that inherited the pipe must not hold the run), so that the exit report below sees the whole output
                    try { System.Threading.Tasks.Task.Run(() => { try { p.WaitForExit(); } catch (Exception) { } }).Wait(5000); } catch (Exception) { }
                }
                // a child the tool itself ended after its results were complete is no failure: nothing withheld is shown for it
                if (monitor is IWfoChildExitMonitor exit) exit.OnChildExit(label, killed ? 0 : code);
                else if (monitor is OriginalCliHost host) host.Console.EndRow();
                Console.WriteLine("[WFO] <<< " + tag + " native optimize: exit " + code + " after " + clock.Elapsed.ToString(@"hh\:mm\:ss"));
                if (!killed && code != 0)
                {
                    // faulty input hard-aborts the window (trading rule): the passes are not read as if nothing had happened
                    throw new WfoStopException(tag + ": native optimize exit code " + code + " (see its output above)");
                }
            }
            finally
            {
                try { p.Dispose(); } catch (Exception) { }
            }
        }

        // net48 has no Process.Kill(entireProcessTree): the CLI starts an algohost child that must go with it.
        private static void KillTree(Process p)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using Process k = Process.Start(psi) ?? throw new InvalidOperationException("taskkill did not start");
                k.WaitForExit(15000);
            }
            catch (Exception)
            {
                try { p.Kill(); } catch (Exception) { }
            }
        }

        // optres written AND every pass folder's parameters.cbotset present (optres is saved first, pass files right after).
        private static bool OptresComplete(string optres, string passesDir)
        {
            if (!File.Exists(optres)) return false;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(optres));
                if (!doc.RootElement.TryGetProperty("results", out JsonElement results)) return false;
                if (!results.TryGetProperty("passes", out JsonElement passes) || passes.ValueKind != JsonValueKind.Array) return false;
                if (passes.GetArrayLength() == 0) return false;
                foreach (JsonElement pass in passes.EnumerateArray())
                {
                    if (!pass.TryGetProperty("passId", out JsonElement idEl) || !idEl.TryGetInt32(out int id)) return false;
                    if (!File.Exists(Path.Combine(passesDir, id.ToString(CultureInfo.InvariantCulture), "parameters.cbotset"))) return false;
                }
                return true;
            }
            catch (JsonException)
            {
                return false;   // still being written
            }
            catch (IOException)
            {
                return false;
            }
        }

        // ---- read optres + passes-dir ----

        private static IReadOnlyList<WfoRawPass> ReadPasses(string optres, string passesDir, IReadOnlyList<string> optNames, bool custom, string tag)
        {
            if (!File.Exists(optres)) throw new WfoStopException(tag + ": native optimize wrote no result file: " + optres);
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(optres));
            if (!doc.RootElement.TryGetProperty("results", out JsonElement results)
                || !results.TryGetProperty("passes", out JsonElement passes) || passes.ValueKind != JsonValueKind.Array)
            {
                throw new WfoStopException(tag + ": native optimize result has no results.passes[]: " + optres);
            }
            List<WfoRawPass> list = new List<WfoRawPass>();
            foreach (JsonElement pe in passes.EnumerateArray())
            {
                int id = pe.TryGetProperty("passId", out JsonElement idEl) && idEl.TryGetInt32(out int pid) ? pid : 0;
                WfoRawPass rp = new WfoRawPass
                {
                    Pass = id,
                    NetProfit = NullableDouble(pe, "netProfit"),
                    Trades = NullableInt(pe, "trades"),
                    ProfitFactor = NullableDouble(pe, "profitFactor"),
                    MaxEquityDrawdownPercent = NullableDouble(pe, "maxEquityDrawdownPercent"),
                    MaxEquityDrawdownAbsolute = NullableDouble(pe, "maxEquityDrawdownAbsolute"),
                };
                if (custom) rp.CustomFitness = NullableDouble(pe, "fitness");
                string cbotset = Path.Combine(passesDir, id.ToString(CultureInfo.InvariantCulture), "parameters.cbotset");
                if (File.Exists(cbotset))
                {
                    try
                    {
                        using JsonDocument cd = JsonDocument.Parse(File.ReadAllText(cbotset));
                        if (cd.RootElement.TryGetProperty("Parameters", out JsonElement pars) && pars.ValueKind == JsonValueKind.Object)
                        {
                            foreach (string name in optNames)
                            {
                                if (pars.TryGetProperty(name, out JsonElement v)) rp.Parameters[name] = OriginalCliHost.JsonText(v);
                            }
                        }
                    }
                    catch (JsonException) { }
                }
                rp.Crashed = rp.NetProfit == null || optNames.Any(n => !rp.Parameters.ContainsKey(n));
                list.Add(rp);
            }
            if (list.Count == 0) throw new WfoStopException(tag + ": native optimize produced no pass: " + optres);
            return list;
        }

        private static double? NullableDouble(JsonElement parent, string name)
            => parent.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : (double?)null;

        private static int? NullableInt(JsonElement parent, string name)
            => parent.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : (int?)null;

        private static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { } }

        private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception) { } }
    }
}
