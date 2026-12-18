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

// WfoProbe - a deliberately simple cBot for testing ctrader-wfo with the original cTrader CLI.
// Moving-average cross on the chart bars: long when the fast average crosses above the slow one, short on the
// opposite cross; always one position of VolumeUnits. Two optimizable integer parameters (FastPeriod, SlowPeriod).
// It also measures its own equity drawdown per tick and, at the end, prints the "[EQDD-CALMAR]" line that the WFO
// engine reads for Calmar/goal ranking; when the environment variable CTRADER_WFO_EQDD_FILE names a file, the line
// is appended there as well (that is the channel the standalone tool offers, because the original CLI writes no
// bot-print file). FullAccess is needed only for that file write.
using System;
using System.Globalization;
using System.IO;
using cAlgo.API;
using cAlgo.API.Indicators;

namespace cAlgo.Robots
{
    [Robot(AccessRights = AccessRights.FullAccess, AddIndicators = false)]
    public class WfoProbe : Robot
    {
        [Parameter("Fast period", DefaultValue = 10, MinValue = 2, MaxValue = 200, Step = 1)]
        public int FastPeriod { get; set; }

        [Parameter("Slow period", DefaultValue = 30, MinValue = 3, MaxValue = 400, Step = 1)]
        public int SlowPeriod { get; set; }

        [Parameter("Volume (units)", DefaultValue = 1000, MinValue = 1, Step = 1000)]
        public double VolumeUnits { get; set; }

        // measurement aid: minutes after UTC midnight at which the first tick's bid/ask of every day is printed as
        // "[MID] <utc> bid=<b> ask=<a>" - the quote a swap charge at that time sees; -1 = off
        [Parameter("Mid log UTC minutes", DefaultValue = -1, MinValue = -1, MaxValue = 1439, Step = 1)]
        public int MidLogUtcMinutes { get; set; }

        private DateTime _midLoggedDay = DateTime.MinValue;

        private const string Label = "WfoProbe";
        private SimpleMovingAverage _fast;
        private SimpleMovingAverage _slow;

        // equity watermark: highest equity so far and the largest fall from it, with data-stream times
        private double _startEquity = double.NaN;
        private double _peak = double.NaN;
        private double _maxFallAbs;
        private DateTime _peakUtc;
        private DateTime _lowUtc;
        private long _samples;

        protected override void OnStart()
        {
            if (FastPeriod >= SlowPeriod)
            {
                Print("[WfoProbe] FastPeriod {0} must be below SlowPeriod {1} - this pass trades nothing", FastPeriod, SlowPeriod);
            }
            _fast = Indicators.SimpleMovingAverage(Bars.ClosePrices, FastPeriod);
            _slow = Indicators.SimpleMovingAverage(Bars.ClosePrices, SlowPeriod);
            _startEquity = Account.Equity;
            _peak = _startEquity;
            _peakUtc = Server.TimeInUtc;
            Print("[WfoProbe] start equity {0:F2} {1}, fast {2}, slow {3}, volume {4}", _startEquity, Account.Asset.Name, FastPeriod, SlowPeriod, VolumeUnits);
        }

        protected override void OnTick()
        {
            double equity = Account.Equity;
            DateTime utc = Server.TimeInUtc;
            _samples++;
            if (MidLogUtcMinutes >= 0 && utc.Date != _midLoggedDay && utc.TimeOfDay >= TimeSpan.FromMinutes(MidLogUtcMinutes))
            {
                _midLoggedDay = utc.Date;
                Print(string.Format(CultureInfo.InvariantCulture, "[MID] {0:yyyy-MM-dd HH:mm:ss.fff} bid={1} ask={2}", utc, Symbol.Bid, Symbol.Ask));
            }
            if (equity > _peak)
            {
                _peak = equity;
                _peakUtc = utc;
            }
            double fall = _peak - equity;
            if (fall > _maxFallAbs)
            {
                _maxFallAbs = fall;
                _lowUtc = utc;
            }
        }

        protected override void OnBar()
        {
            if (FastPeriod >= SlowPeriod) return;
            int last = Bars.Count - 2;     // the bar that just closed
            if (last < SlowPeriod + 1) return;
            double fastNow = _fast.Result[last], fastPrev = _fast.Result[last - 1];
            double slowNow = _slow.Result[last], slowPrev = _slow.Result[last - 1];
            if (double.IsNaN(fastNow) || double.IsNaN(fastPrev) || double.IsNaN(slowNow) || double.IsNaN(slowPrev)) return;
            bool crossUp = fastPrev <= slowPrev && fastNow > slowNow;
            bool crossDown = fastPrev >= slowPrev && fastNow < slowNow;
            if (!crossUp && !crossDown) return;
            TradeType side = crossUp ? TradeType.Buy : TradeType.Sell;
            foreach (Position p in Positions.FindAll(Label, SymbolName))
            {
                if (p.TradeType != side) ClosePosition(p);
            }
            if (Positions.Find(Label, SymbolName, side) == null)
            {
                ExecuteMarketOrder(side, SymbolName, Symbol.NormalizeVolumeInUnits(VolumeUnits), Label);
            }
        }

        protected override void OnStop()
        {
            // the drawdown measured on the START balance: the position sizes here are fixed units, not proportional
            // to the balance, so the largest fall in money is what a start right before it would have lost
            string ccy = Account.Asset.Name;
            string line = string.Format(CultureInfo.InvariantCulture,
                "[EQDD-CALMAR] dd_on_start={0:F2} currency={1} sizes_proportional=false peak={2:F2} peak_utc={3:yyyy-MM-dd HH:mm:ss} low_utc={4:yyyy-MM-dd HH:mm:ss} samples={5}",
                _maxFallAbs, ccy, _peak, _peakUtc, _lowUtc, _samples);
            Print(line);
            string file = Environment.GetEnvironmentVariable("CTRADER_WFO_EQDD_FILE");
            if (!string.IsNullOrEmpty(file))
            {
                try
                {
                    File.AppendAllText(file, line + "\r\n");
                    Print("[WfoProbe] EQDD line appended to {0}", file);
                }
                catch (Exception ex)
                {
                    Print("[WfoProbe] EQDD file {0} not writable: {1}", file, ex.Message);
                }
            }
        }
    }
}
