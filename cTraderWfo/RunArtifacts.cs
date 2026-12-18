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

// After a walk-forward run: two files for people, built only from what the engine and the original CLI wrote into the
// run folder (wfo_summary.json + the out-of-sample --report-json files, whose history.items[] hold every closed trade).
//   wfo_trades.csv   every out-of-sample trade of every window (best and base configuration), one line per trade
//   wfo_report.html  the run in one page: settings, window table, the stitched out-of-sample equity of the best
//                    configurations as an inline SVG, walk-forward efficiency
// Times are the report's UTC timestamps (milliseconds since 1970), printed as UTC without milliseconds.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;

namespace CtraderWfo
{
    internal static class RunArtifacts
    {
        private sealed class Trade
        {
            public int Window;
            public string Config = "";      // "best" | "base"
            public long Id;
            public string Direction = "";
            public DateTime EntryUtc, CloseUtc;
            public double EntryPrice, ClosePrice, Volume, Net, Gross, Commissions, Swaps, Pips, Balance;
            public string Label = "", Symbol = "";
        }

        // Returns the files written, or an explanation why not.
        public static string Write(string runFolder)
        {
            string summaryPath = Path.Combine(runFolder, "wfo_summary.json");
            if (!File.Exists(summaryPath)) return "no wfo_summary.json in " + runFolder;
            using JsonDocument summary = JsonDocument.Parse(File.ReadAllText(summaryPath));
            JsonElement root = summary.RootElement;
            if (!root.TryGetProperty("windows", out JsonElement windows) || windows.ValueKind != JsonValueKind.Array)
                return "wfo_summary.json has no windows[]";

            List<Trade> trades = new List<Trade>();
            foreach (JsonElement w in windows.EnumerateArray())
            {
                int number = Int(w, "window");
                foreach (string config in new[] { "oosBest", "oosBase" })
                {
                    if (!w.TryGetProperty(config, out JsonElement o) || o.ValueKind != JsonValueKind.Object) continue;
                    string? report = Str(o, "report");
                    if (report == null || !File.Exists(report)) continue;
                    trades.AddRange(ReadTrades(report, number, config == "oosBest" ? "best" : "base"));
                }
            }

            string csv = Path.Combine(runFolder, "wfo_trades.csv");
            WriteCsv(csv, trades);
            string html = Path.Combine(runFolder, "wfo_report.html");
            WriteHtml(html, root, windows, trades);
            return csv + ", " + html + " (" + trades.Count.ToString(CultureInfo.InvariantCulture) + " out-of-sample trades)";
        }

        private static IEnumerable<Trade> ReadTrades(string reportPath, int window, string config)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(reportPath));
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("history", out JsonElement h) || h.ValueKind != JsonValueKind.Object
                || !h.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
            {
                yield break;
            }
            foreach (JsonElement t in items.EnumerateArray())
            {
                yield return new Trade
                {
                    Window = window,
                    Config = config,
                    Id = (long)Num(t, "id"),
                    Symbol = Str(t, "symbol") ?? "",
                    Direction = Str(t, "direction") ?? "",
                    EntryUtc = Epoch(Num(t, "entryTime")),
                    CloseUtc = Epoch(Num(t, "closeTime")),
                    EntryPrice = Num(t, "entryPrice"),
                    ClosePrice = Num(t, "closePrice"),
                    Volume = Num(t, "volume"),
                    Net = Num(t, "net"),
                    Gross = Num(t, "gross"),
                    Commissions = Num(t, "commissions"),
                    Swaps = Num(t, "swaps"),
                    Pips = Num(t, "pips"),
                    Balance = Num(t, "balance"),
                    Label = Str(t, "label") ?? "",
                };
            }
        }

        private static void WriteCsv(string path, List<Trade> trades)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("window;config;id;symbol;direction;entry_utc;close_utc;entry_price;close_price;volume;net;gross;commissions;swaps;pips;balance_after;label\r\n");
            foreach (Trade t in trades.OrderBy(t => t.Window).ThenBy(t => t.Config).ThenBy(t => t.CloseUtc))
            {
                sb.Append(t.Window).Append(';').Append(t.Config).Append(';').Append(t.Id).Append(';').Append(t.Symbol).Append(';')
                  .Append(t.Direction).Append(';').Append(Utc(t.EntryUtc)).Append(';').Append(Utc(t.CloseUtc)).Append(';')
                  .Append(R(t.EntryPrice)).Append(';').Append(R(t.ClosePrice)).Append(';').Append(R(t.Volume)).Append(';')
                  .Append(F(t.Net)).Append(';').Append(F(t.Gross)).Append(';').Append(F(t.Commissions)).Append(';')
                  .Append(F(t.Swaps)).Append(';').Append(R(t.Pips)).Append(';').Append(F(t.Balance)).Append(';')
                  .Append(t.Label.Replace(';', ',')).Append("\r\n");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        private static void WriteHtml(string path, JsonElement root, JsonElement windows, List<Trade> trades)
        {
            StringBuilder sb = new StringBuilder();
            string algo = Path.GetFileName(Str(root, "algo") ?? "");
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>Walk-forward ").Append(H(algo)).Append("</title>");
            sb.Append("<style>body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#222}table{border-collapse:collapse;margin:12px 0}" +
                      "th,td{border:1px solid #bbb;padding:3px 8px;text-align:right;font-size:13px}th{background:#eee}td.l,th.l{text-align:left}" +
                      ".pos{color:#0a6}.neg{color:#c22}code{font-size:12px}</style></head><body>");
            sb.Append("<h1>Walk-forward optimization: ").Append(H(algo)).Append("</h1>");
            sb.Append("<p><b>Range</b> ").Append(H(Str(root, "range") ?? "")).Append(" &nbsp; <b>Mode</b> ").Append(H(Str(root, "mode") ?? ""))
              .Append("<br><b>Optimized</b> <code>").Append(H(Str(root, "opt") ?? "")).Append("</code> &nbsp; <b>Base</b> <code>")
              .Append(H(Path.GetFileName(Str(root, "baseCbotset") ?? ""))).Append("</code>");
            if (root.TryGetProperty("commonOptions", out JsonElement common) && common.ValueKind == JsonValueKind.Array)
            {
                sb.Append("<br><b>Backtest options</b> <code>").Append(H(string.Join(" ", common.EnumerateArray().Select(e => e.GetString() ?? "")))).Append("</code>");
            }
            sb.Append("</p>");

            // headline numbers
            sb.Append("<table><tr><th class=\"l\">Windows</th><th class=\"l\">Out-of-sample days</th><th class=\"l\">OOS net (best)</th><th class=\"l\">OOS net (base)</th>" +
                      "<th class=\"l\">Walk-forward efficiency</th><th class=\"l\">Failure</th></tr><tr>");
            sb.Append("<td>").Append(Int(root, "windowsDone")).Append(" / ").Append(Int(root, "windowsPlanned")).Append("</td>");
            sb.Append("<td>").Append(Int(root, "oosDays")).Append("</td>");
            sb.Append(Money(Nullable(root, "oosBestNet"))).Append(Money(Nullable(root, "oosBaseNet")));
            double? wfe = Nullable(root, "walkForwardEfficiency");
            sb.Append("<td>").Append(wfe.HasValue ? wfe.Value.ToString("0.00", CultureInfo.InvariantCulture) : "-").Append("</td>");
            sb.Append("<td class=\"l\">").Append(H(Str(root, "failure") ?? "none")).Append("</td></tr></table>");

            // window table
            sb.Append("<h2>Windows</h2><table><tr><th>#</th><th class=\"l\">In-sample</th><th class=\"l\">Out-of-sample</th><th>Passes</th>" +
                      "<th>IS best net</th><th>IS base net</th><th class=\"l\">Best parameters</th><th>OOS best net</th><th>OOS best trades</th>" +
                      "<th>OOS best EQDD</th><th>OOS base net</th><th>OOS base trades</th><th>OOS base EQDD</th></tr>");
            foreach (JsonElement w in windows.EnumerateArray())
            {
                sb.Append("<tr><td>").Append(Int(w, "window")).Append("</td>");
                sb.Append("<td class=\"l\">").Append(H(Str(w, "isStart") ?? "")).Append(" .. ").Append(H(Str(w, "isEnd") ?? "")).Append("</td>");
                sb.Append("<td class=\"l\">").Append(H(Str(w, "oosStart") ?? "")).Append(" .. ").Append(H(Str(w, "oosEnd") ?? "")).Append("</td>");
                sb.Append("<td>").Append(Int(w, "isPasses")).Append("</td>");
                sb.Append(Money(Nullable(w, "isBestNet"))).Append(Money(Nullable(w, "isBaseNet")));
                string pars = "";
                if (w.TryGetProperty("bestParameters", out JsonElement bp) && bp.ValueKind == JsonValueKind.Object)
                    pars = string.Join(", ", bp.EnumerateObject().Select(p => p.Name + "=" + OriginalCliHost.JsonText(p.Value)));
                sb.Append("<td class=\"l\"><code>").Append(H(pars)).Append("</code></td>");
                foreach (string cfg in new[] { "oosBest", "oosBase" })
                {
                    if (w.TryGetProperty(cfg, out JsonElement o) && o.ValueKind == JsonValueKind.Object)
                    {
                        sb.Append(Money(Nullable(o, "netProfitClosed"))).Append("<td>").Append(Int(o, "trades")).Append("</td>")
                          .Append(Money(Nullable(o, "equityDrawdownOnStart")));
                    }
                    else sb.Append("<td>-</td><td>-</td><td>-</td>");
                }
                sb.Append("</tr>");
            }
            sb.Append("</table>");

            // overfitting measures of the stitched test path (the engine's "overfit" block; without it the note says why)
            if (root.TryGetProperty("overfit", out JsonElement ov) && ov.ValueKind == JsonValueKind.Object)
            {
                sb.Append("<h2>Overfitting measures of the stitched out-of-sample path</h2><table><tr><th class=\"l\">Procedures tried (N)</th>" +
                          "<th class=\"l\">Daily periods</th><th class=\"l\">Sharpe per period</th><th class=\"l\">Expected max Sharpe of N</th>" +
                          "<th class=\"l\">PSR against 0</th><th class=\"l\">Deflated Sharpe ratio</th><th class=\"l\">Min track record (periods)</th></tr><tr>");
                sb.Append("<td>").Append(Int(ov, "trialsProcedures")).Append("</td><td>").Append(Int(ov, "periods")).Append("</td>");
                foreach (string key in new[] { "sharpeDaily", "expectedMaxSharpe", "psr0", "dsr", "minTrackRecordLength" })
                {
                    double? v = Nullable(ov, key);
                    sb.Append("<td>").Append(v.HasValue ? v.Value.ToString("0.####", CultureInfo.InvariantCulture) : "-").Append("</td>");
                }
                sb.Append("</tr></table><p style=\"color:#555;font-size:13px\">");
                if (ov.TryGetProperty("dailySeries", out JsonElement ds) && ds.ValueKind == JsonValueKind.Object)
                {
                    double? widest = Nullable(ds, "maxHalfRange");
                    sb.Append("Daily equity P&amp;L from the reports' ").Append(H(Str(ds, "source") ?? "?")).Append(": the equity at ")
                      .Append(Int(ds, "estimatedCuts")).Append(" of ").Append(Int(ds, "cuts"))
                      .Append(" daily cuts is an estimate (a position was open; the middle of the bar's equity range), at most ")
                      .Append(widest.HasValue ? widest.Value.ToString("0.00", CultureInfo.InvariantCulture) : "?").Append(" off. ");
                }
                sb.Append(H(Str(ov, "note") ?? "")).Append("</p>");
            }
            else if (Str(root, "overfitNote") != null)
            {
                sb.Append("<p style=\"color:#555;font-size:13px\">Overfitting measures: none - ").Append(H(Str(root, "overfitNote") ?? "")).Append("</p>");
            }

            // stitched OOS equity of the best configurations
            List<Trade> best = trades.Where(t => t.Config == "best").OrderBy(t => t.Window).ThenBy(t => t.CloseUtc).ToList();
            if (best.Count > 1)
            {
                sb.Append("<h2>Out-of-sample equity, best configurations stitched</h2>");
                sb.Append(Svg(best));
            }
            sb.Append("<p style=\"color:#777;font-size:12px\">ctrader-wfo ").Append(H(Program.ToolVersion)).Append(" / WfoCore ").Append(H(Program.EngineVersion))
              .Append(" - trades: wfo_trades.csv, windows: wfo_windows.csv, everything: wfo_summary.json</p></body></html>");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        // closed-trade net profits accumulated over all windows; x = trade index (time axis would hide the window gaps)
        private static string Svg(List<Trade> best)
        {
            const int W = 960, Hh = 300, pad = 40;
            List<double> curve = new List<double> { 0 };
            double sum = 0;
            foreach (Trade t in best) { sum += t.Net; curve.Add(sum); }
            double min = Math.Min(0, curve.Min()), max = Math.Max(0, curve.Max());
            if (max - min < 1e-9) max = min + 1;
            Func<int, double> X = i => pad + (W - 2 * pad) * i / (double)(curve.Count - 1);
            Func<double, double> Y = v => Hh - pad - (Hh - 2 * pad) * (v - min) / (max - min);
            StringBuilder s = new StringBuilder();
            s.Append("<svg width=\"").Append(W).Append("\" height=\"").Append(Hh).Append("\" style=\"border:1px solid #ccc;background:#fff\">");
            s.Append("<line x1=\"").Append(pad).Append("\" y1=\"").Append(F(Y(0))).Append("\" x2=\"").Append(W - pad).Append("\" y2=\"").Append(F(Y(0))).Append("\" stroke=\"#999\" stroke-dasharray=\"4\"/>");
            // window boundaries
            int idx = 0, lastWindow = best[0].Window;
            foreach (Trade t in best)
            {
                idx++;
                if (t.Window != lastWindow)
                {
                    s.Append("<line x1=\"").Append(F(X(idx - 1))).Append("\" y1=\"").Append(pad).Append("\" x2=\"").Append(F(X(idx - 1))).Append("\" y2=\"").Append(Hh - pad).Append("\" stroke=\"#ddd\"/>");
                    lastWindow = t.Window;
                }
            }
            s.Append("<polyline fill=\"none\" stroke=\"#06c\" stroke-width=\"1.5\" points=\"");
            for (int i = 0; i < curve.Count; i++) s.Append(F(X(i))).Append(',').Append(F(Y(curve[i]))).Append(' ');
            s.Append("\"/>");
            s.Append("<text x=\"").Append(pad).Append("\" y=\"").Append(pad - 10).Append("\" font-size=\"12\" fill=\"#333\">cumulative out-of-sample net, ")
             .Append(best.Count).Append(" trades, end ").Append(F(sum)).Append("; max ").Append(F(max)).Append(", min ").Append(F(min)).Append("</text>");
            s.Append("</svg>");
            return s.ToString();
        }

        // ---- helpers ----

        private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);          // money: cents
        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);             // prices, pips, volume: as in the report
        private static string Utc(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "Z";
        private static string H(string s) => WebUtility.HtmlEncode(s);
        private static DateTime Epoch(double ms) => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
        private static string Money(double? v) => v.HasValue
            ? "<td class=\"" + (v.Value >= 0 ? "pos" : "neg") + "\">" + v.Value.ToString("0.00", CultureInfo.InvariantCulture) + "</td>"
            : "<td>-</td>";
        private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        private static double Num(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        private static double? Nullable(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : (double?)null;
        private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;
    }
}
