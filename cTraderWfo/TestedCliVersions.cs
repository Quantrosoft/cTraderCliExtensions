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

// The cTrader CLI versions this ctrader-wfo build was measured with: on each of them the recorded WfoProbe run (EURUSD
// h1, two windows, native optimize grid 3x3) gives the same passes, best parameters and trade counts. The help text
// names the same options in all three; that of
// 5.10.37.60624 differs in one paragraph (--full-access). Its run through both engines (native optimize, one backtest per
// pass, 13.12.2026) equals the run of 10.12.2026 with 5.10.22.54872 in every pass, window, trade and report figure. What
// 5.10.37.60624 does change: the commission of a closed trade (open side at the open's rate, close side at the close's
// rate; before: twice the close side) and empty text values in a .cbotset (accepted; before: refused).
// deploy/build_package.py collects every quoted
// "x.y.z.w" of this file for VERSION.txt, so the list below is the only place to add a newly tested version.
// Any other version - or a version that cannot be read - makes the start print one "[WFO] WARN: ..." line; the run
// itself is not changed (Spotware updates cTrader automatically, a hard stop would block every user until the next
// test).
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace CtraderWfo
{
    internal static class TestedCliVersions
    {
        public static readonly IReadOnlyList<Version> Versions = new[]
        {
            new Version("5.10.20.54346"),
            new Version("5.10.22.54872"),
            new Version("5.10.37.60624"),
        };

        public static bool Contains(Version v) => Versions.Any(t => t.Equals(v));

        public static string Joined => string.Join(", ", Versions.Select(v => v.ToString()));

        // The warning line for a version outside the list or for a version that could not be read; null when the
        // version is one of the tested ones.
        public static string? Warning(Version? found, string? readError)
        {
            if (found != null && Contains(found)) return null;
            string what = found != null
                ? "cTrader CLI " + found + " is untested with this ctrader-wfo build"
                : "cTrader CLI version could not be read (" + (readError ?? "no version line") + ")";
            return "[WFO] WARN: " + what + " (tested: " + Joined + ") - the run continues unchanged; report every finding together with this line";
        }
    }
}
