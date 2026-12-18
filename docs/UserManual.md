# cTraderCliExtensions – User Manual

**ctrader-wfo** – walk-forward optimization for cTrader cBots with the original cTrader CLI

Copyright © 2026 Quantrosoft Pte. Ltd. – MIT License

---

## 1. What is ctrader-wfo?

`ctrader-wfo.exe` runs a **walk-forward optimization (WFO)** of a cBot:

1. The whole date range (`--start` to `--end`) is cut into **windows**.
2. In every window the **in-sample part (IS)** is optimized – either with the built-in `optimize` of the cTrader CLI
   or with one `backtest` per grid point.
3. The best parameters are then tested in the following **out-of-sample part (OOS)**, which the optimization never
   saw. For comparison the **base configuration** (the values of the `.cbotset` file) runs there as well.
4. At the end the OOS results of all windows stand together: walk-forward efficiency, stitched OOS equity, every
   single trade.

The tool **does not modify cTrader**. It only starts the `ctrader-cli.exe` installed by Spotware with its documented
commands `backtest` and `optimize` and reads the files it writes.

The walk-forward logic is **WfoCore** (Quantrosoft, MIT) – a platform-neutral engine that owns the window geometry,
the ranking and the result files.

## 2. Prerequisites

| What | Why |
|---|---|
| Windows 10 or 11 with .NET Framework 4.8 (part of Windows 10/11) | `ctrader-wfo.exe` is a .NET 4.8 program |
| cTrader (desktop) by Spotware installed | provides the `ctrader-cli.exe`; tested with cTrader 5.10.20, 5.10.22 and 5.10.37 |
| a cTrader ID (cTID) and an account number | the CLI loads the historical data from the broker |
| the cBot as an `.algo` file | built in cTrader or with `ctrader-cli build` |
| a `.cbotset` file with the base values of all parameters | starting configuration and comparison base |

The password lives in a **text file** (only the password, one line) that is passed with `--pwd-file`. A password
never belongs on the command line.

**Every CLI run signs in on its own.** The tool starts the CLI once per step, and every start signs in to the cTrader ID
with the password file. cTrader sends the owner of the cTrader ID an e-mail about a sign-in with the password, so a run
with many CLI starts means as many e-mails. `--opt-engine=native` starts the CLI a few times per window, however large the
grid is (optimization, base pass, out-of-sample tests); `--opt-engine=backtest` starts it once more for every pass.

## 3. Installation

Copy the package folder `cTraderCliExtensions` to any location. There is nothing to install.
Run `ctrader-wfo.cmd` in the package folder (or `cTraderWfo\ctrader-wfo.exe` directly).

**How the tool finds the cTrader CLI** – in this order, the first existing path wins:

1. `--cli=<path to ctrader-cli.exe>` on the command line,
2. the environment variable `CTRADER_CLI`,
3. the cTrader installation registered in Windows: its `ctrader-cli.exe` next to `cTrader.exe`. This launcher calls
   the installation's current build with Spotware's own .NET runtime.

At the start of every run the console says which CLI in which version is used, e.g.
`[WFO] cTrader CLI: C:\Users\…\Spotware\cTrader\…\ctrader-cli.exe (Version: 5.10.37.60624)`.

The tool carries the list of CLI versions it was tested with (`VERSION.txt` of the package repeats it; currently
5.10.20.54346, 5.10.22.54872 and 5.10.37.60624). cTrader updates itself, so sooner or later the installed CLI is a
version this build has not seen. The start then prints one more line and the run continues unchanged:
`[WFO] WARN: cTrader CLI 5.10.40.61000 is untested with this ctrader-wfo build (tested: 5.10.20.54346, 5.10.22.54872,
5.10.37.60624) - the run continues unchanged; report every finding together with this line`. The same line, with the reason, appears
when the version could not be read (`--version` gave no output or failed). Quote it in every finding made with such a
version.

## 4. Quick start

```
ctrader-wfo.cmd "C:\Bots\MyBot.algo" "C:\Bots\MyBot_base.cbotset" ^
  --opt=FastPeriod:5:30:5,SlowPeriod:20:80:10 ^
  --start=01/01/2024 --end=30/09/2025 ^
  --wfo-is=6m --wfo-oos=1m --wfo-out=C:\WFO\MyBot ^
  --criteria=NetProfit:max --parallel=4 ^
  --symbol=EURUSD --period=h1 --data-mode=ticks --balance=10000 ^
  --account=1234567 --ctid=me@example.com --pwd-file=C:\WFO\pwd.txt ^
  --precise-conversion --commission-auto
```

This gives rolling windows with 6 months of optimization and 1 month of test, advancing by one month per window. The
result lies in `C:\WFO\MyBot\run_<date>_<time>_<PID>\`; open `wfo_report.html` in the browser first.

Tip: with `--wfo-plan` the tool only shows the windows and starts nothing – good for checking the geometry.

## 5. Command line

```
ctrader-wfo <bot.algo> <base.cbotset> --opt=<ranges> --start=DD/MM/YYYY --end=DD/MM/YYYY --wfo-out=<folder>
            <window options> [optimizer options] [tool options] <backtest options of the cTrader CLI>
```

The first two arguments are positional: the `.algo` file and the base `.cbotset`. Everything else has the form
`--name=value` or `--switch`.

### 5.1 Mandatory arguments

| Option | Meaning |
|---|---|
| `<bot.algo>` | the cBot |
| `<base.cbotset>` | base values of ALL parameters, including the optimized ones (`{"Parameters": {"FastPeriod": 10, …}}`, as cTrader saves them) |
| `--opt=<ranges>` | the parameters to optimize, comma-separated: `Name:min:max:step` (number; without step = 1) or `Name:A\|B\|C` (list of choices) |
| `--start=DD/MM/YYYY` | start of the WHOLE date range (UTC) |
| `--end=DD/MM/YYYY` | end of the WHOLE date range (inclusive) |
| `--wfo-out=<folder>` | output folder; every run creates its own sub-folder in it (not needed with `--wfo-plan` only) |

### 5.2 Windows – two modes

A **span** `<span>` is a whole number with an optional unit: `d` days (default), `w` weeks, `m` calendar months,
`y` calendar years – e.g. `90`, `90d`, `12w`, `6m`, `2y`.

**Window mode** (as in the Strategy Analyzer of NinjaTrader 8):

| Option | Meaning | Default |
|---|---|---|
| `--wfo-is=<span>` | length of the optimization (in-sample) | – (mandatory in window mode) |
| `--wfo-oos=<span>` | length of the test (out-of-sample) that follows | – (mandatory in window mode) |
| `--wfo-step=<span>` | how far both parts advance per window | the test length |
| `--wfo-anchored` | the IS start stays at `--start`, the IS grows per window | rolling |
| `--wfo-final` | one last window without a test whose IS ends at `--end` (parameters for live trading) | off |

Overlapping test windows (`--wfo-step` smaller than `--wfo-oos`) are an error; gaps (`--wfo-step` larger) are
allowed and reported.

**Cycle mode** (a number of equal cycles over the range, each split into a training and a test part):

| Option | Meaning | Default |
|---|---|---|
| `--wfo-cycles=N` | number of cycles: N ≥ 2 rolling, N ≤ −2 anchored | – |
| `--wfo-period=<span>` | length of one cycle, instead of `--wfo-cycles` | – |
| `--wfo-split=S` | training share of a cycle in percent | 85 |
| `--wfo-anchored` | with `--wfo-period`: anchored | rolling |

### 5.3 Flow options

| Option | Meaning |
|---|---|
| `--wfo-plan` | only show the windows, start nothing (exit 0) |
| `--wfo-concurrent` | per window the IS optimization and the base pass run at the same time, then both tests at the same time – same results, shorter wall time |
| `--wfo-resume` | continue an aborted run: pass the **run folder** `…\run_<…>` as `--wfo-out`; steps whose report is complete are skipped (an in-sample optimization report with fewer passes than the grid has is run again). With `--opt-engine=backtest` every finished pass whose report names the pass's parameter values is read instead of run again, so a stopped optimization continues with the passes that are still missing; `--parallel` may differ from the stopped run |
| `--wave-gate=<command>` | run `<command>` before **every wave** of CLI runs and wait for it; `{n}` in the command is replaced by the number of CLI runs that start together (with `--opt-engine=native` the CLI's `optimize` is one run that may use `--parallel` cores, so `{n}` = `--parallel`). Exit 0 starts the wave, any other exit code stops the run with exit 3. For a machine whose cores are shared with other work: a wfo can be admitted only once at its start, but it starts wave after wave for hours - a load check or queue that must hold between the waves goes here. The command runs through `cmd.exe /c` in the tool's console, so its own lines stay visible. Example: `--wave-gate="py gate.py --need {n}"` |

### 5.4 Optimizer

| Option | Meaning | Default |
|---|---|---|
| `--opt-engine=native` | per window the built-in `optimize` of the cTrader CLI (grid or genetic, Spotware's optimizer) | **default** |
| `--opt-engine=backtest` | WfoCore's own optimizer: one `backtest` per grid point or per genetic candidate | – |
| `--optimizer=grid\|genetic` | grid (all combinations) or genetic | `grid` |
| `--parallel=P` | number of concurrent runs (with `native`: the CLI's `--cores`) | 1 |
| `--population=N` | population size (genetic, `backtest` only) | 30 |
| `--max-iterations=N` | at most N generations (genetic, `backtest` only) | 20 |
| `--stagnation=N` | stop after N generations without improvement (genetic, `backtest` only) | 5 |
| `--top=N` | only the best N passes in the report (`backtest` only, 0 = all) | 0 |

Note on `--parallel`: every run of the cTrader CLI occupies about one CPU core. More parallelism than free cores
makes the run longer.

### 5.5 Ranking (`--criteria`)

The value by which the best IS pass is chosen. Several criteria separated by comma, each with `:max` or `:min`.

| Criterion | Meaning | native | backtest |
|---|---|:-:|:-:|
| `NetProfit` | net profit | ✓ | ✓ |
| `ProfitFactor` | profit factor | ✓ | ✓ |
| `TotalTrades`, `WinningTrades`, `LosingTrades` | number of trades | ✓ | ✓ |
| `AverageTrade` | average per trade | ✓ | ✓ |
| `MaxEquityDrawdownPercentages`, `MaxEquityDrawdown` | largest equity drawdown (%, amount) | ✓ | ✓ |
| `MaxBalanceDrawdownPercentages`, `MaxBalanceDrawdown` | largest balance drawdown | ✓ | ✓ |
| `fitness` | the cBot's own `GetFitness` function | ✓ | – |
| `Calmar` | net profit per year / the equity drawdown measured by the bot | – | ✓ |
| `goal` | evenness + Calmar + winning trades per month (section 8) | – | ✓ |

Without `--criteria` the default is `NetProfit:max`. Example: `--criteria=NetProfit:max,MaxEquityDrawdownPercentages:min`.

**Minimum trades.** A pass with fewer than one trade per month of its optimization window is not ranked, whatever the
criterion; a window in which no pass reaches that minimum stops the run. A trade is one decision of the cBot: positions
with the same symbol, direction, label, entry and close time count as **one** trade, because a broker's volume limit
can split one order into several positions. With `--opt-engine=backtest` the tool counts the trades this way from the
trade list of each report and writes them as `tradeSlots` next to the CLI's `totalTrades`. The CLI's own optimizer
(`--opt-engine=native`) reports only the number of closed positions per pass; there the minimum counts those, and the
console says so.

### 5.6 Tool options

| Option | Meaning | Default |
|---|---|---|
| `--cli=<path>` | use this `ctrader-cli.exe` (otherwise `CTRADER_CLI`, otherwise the installed one) | – |
| `--console=quiet` | one progress line per running CLI plus its warnings and errors | **default** |
| `--console=normal` | additionally the normal lines of the CLI (connection, the bot's print output, trades) | – |
| `--console=full` | the unfiltered output of the CLI (several hundred lines per run) | – |
| `--child-timeout=<duration>` | a CLI run that takes longer is terminated and the window fails; `N[s\|m\|h]`, `0` = no limit | `6h` |

When a CLI run ends with an exit code other than 0, the tool prints the last lines of that run which the console mode
had not shown (`exit code N - the CLI's last lines that --console=quiet did not show:`). The CLI states the reason of an
aborted run there, for example `Backtesting stopped before it completed, so no report was produced. Algo stop reason: …`.
The walk-forward then stops with exit code 3; `--wfo-resume` with that run folder as `--wfo-out` continues it and repeats
only the failed run.

### 5.7 Backtest options of the cTrader CLI

All remaining options go **unchanged** to every `backtest` and `optimize` of the CLI. The most important ones:

| Option | Meaning |
|---|---|
| `--symbol=<name>` | symbol, e.g. `EURUSD` |
| `--period=<tf>` | timeframe, e.g. `m5`, `h1` (for `optimize` the tool derives `--timeframe` from it) |
| `--data-mode=<mode>` | `ticks`, `m1`, `m1-csv`, `tick-csv`, `open` |
| `--balance=<amount>` | starting balance |
| `--account=<number>`, `--ctid=<cTID>`, `--pwd-file=<file>` | login (mandatory) |
| `--broker=<name>` | only needed when the account number exists at two brokers |
| `--precise-conversion` | real historical conversion rates instead of one single rate for the whole run |
| `--commission-auto` | the symbol's real commission |
| `--commission=<n>`, `--commission-type=<t>`, `--spread=<pips>` | fixed costs instead of the real ones |
| `--full-access` | mandatory when the cBot declares full access rights |
| `--<Parameter>=<value>` | fix a bot parameter for all runs (e.g. `--VolumeUnits=2000`) |

**Not allowed** are `--report`, `--report-json` and `--opt-report`: the tool sets them per window itself (otherwise an
error with exit 2). `--start`/`--end` always mean the whole date range.

## 6. Examples

**Rolling, 12 months of optimization, 3 months of test, genetic on 8 cores:**

```
ctrader-wfo.cmd MyBot.algo MyBot_base.cbotset --opt=Period:10:200:5,Atr:1:5:0.25 ^
  --start=01/01/2020 --end=30/09/2025 --wfo-is=12m --wfo-oos=3m --wfo-out=C:\WFO\MyBot ^
  --optimizer=genetic --parallel=8 --criteria=NetProfit:max ^
  --symbol=XAUUSD --period=m15 --data-mode=ticks --balance=10000 ^
  --account=1234567 --ctid=me@example.com --pwd-file=C:\WFO\pwd.txt --precise-conversion --commission-auto
```

**Anchored with a final live window (parameters for live trading):**

```
... --wfo-is=1y --wfo-oos=3m --wfo-anchored --wfo-final ...
```

**Cycle mode, 10 rolling cycles, 80 % training:**

```
... --wfo-cycles=10 --wfo-split=80 ...
```

**Goal criterion "goal" (needs the backtest engine and the cBot's EQDD line, section 8):**

```
... --opt-engine=backtest --criteria=goal --parallel=6 ...
```

**Only look at the windows:**

```
... --wfo-plan
```

**Continue an aborted run:**

```
... --wfo-out=C:\WFO\MyBot\run_20261027_135830_79192 --wfo-resume
```

## 7. Results

Every run writes to `<--wfo-out>\run_<YYYYMMDD_hhmmss>_<PID>\` (any number of runs may use the same `--wfo-out` at
the same time):

| File | Content |
|---|---|
| `wfo_report.html` | **for humans:** settings, window table, overfitting measures, stitched OOS equity of the best configurations |
| `wfo_summary.json` | **everything machine-readable:** windows, best parameters, IS and OOS figures, walk-forward efficiency, overfitting measures (`overfit`, section 7.1) |
| `wfo_windows.csv` | one line per window |
| `wfo_trades.csv` | every OOS trade of every window (best and base configuration), times in UTC, separator `;` |
| `wNN_is_opt.json`, `wNN_is_base.json` | the IS passes of window NN (optimized grid and base) |
| `wNN_oos_best.json`, `wNN_oos_base.json` | the CLI's `--report-json` reports of the OOS tests |
| `wNN_native\` | with `--opt-engine=native`: the files of the CLI's `optimize`, one folder per pass with `report.html`, `events.json`, `log.txt` (the bot's print output), `parameters.cbotset` |
| `wNN_is_opt_passes\` | with `--opt-engine=backtest`: the CLI's report per pass |
| `wfo_run.json` | marker of the run folder |

**Walk-forward efficiency** = annualized OOS net profit of the best configurations divided by the mean of the
annualized IS net profits. Values near 1 mean: what the optimization found also held out of sample; values near 0 or
negative point to overfitting.

At the end the console prints a table per window (IS fitness of the best and of the base configuration with their
percentile, OOS net profit of both, best parameters) and the line `[WFO] artifacts: …` with the paths of
`wfo_trades.csv` and `wfo_report.html`.

### 7.1 Overfitting measures (`overfit`)

A result that was picked from many attempts looks better than it is. The tool therefore counts the attempts and says
how much of the out-of-sample result survives them. Nothing is needed from the cBot.

**The trial ledger.** Every parameter set a run evaluates (each in-sample pass, each out-of-sample test) and the
run's stitched out-of-sample path are written as one line each to

```
%LOCALAPPDATA%\Quantrosoft\OosGuard\trials\<strategy>\<run>.jsonl
```

`<strategy>` is the file name of the `.algo` (without extension). The ledger is kept across runs: it is what makes
the count honest. It is yours - plain JSON lines; removing the strategy's folder resets its count.

**What counts as one attempt.** A *procedure* is one walk-forward setup: window geometry, `--opt` ranges,
`--criteria`, optimizer, engine, the backtest options that change the result, the base `.cbotset` and the `.algo`.
Running the same procedure again does not add an attempt; changing any of it does. Procedures are counted per strategy
and symbol.

**The figures** (`overfit` in `wfo_summary.json`, a table in `wfo_report.html`, the console line `[WFO] overfit: …`):

| Key | Meaning |
|---|---|
| `trialsProcedures` | N: the procedures tried on this strategy and symbol so far, this one included |
| `trialsSets` | the parameter sets this run evaluated (information) |
| `periods`, `sharpeDaily`, `skew`, `kurt` | the stitched out-of-sample path as daily equity P&L: number of days, Sharpe ratio **per day** (not annualized), skewness, kurtosis |
| `sharpeVariance` | V: the variance of the N procedures' Sharpe ratios |
| `expectedMaxSharpe` | the best Sharpe ratio N attempts without any skill would be expected to show |
| `psr0` | probabilistic Sharpe ratio: the probability that the true Sharpe ratio is above 0 |
| `dsr` | Deflated Sharpe ratio: the same probability against `expectedMaxSharpe` instead of 0 - the figure to look at; above 0.95 the result holds against the number of attempts |
| `minTrackRecordLength` | the days of track record needed for `psr0` >= 0.95 at this Sharpe ratio |
| `dailySeries` | where the daily P&L comes from and how exact it is (below) |
| `ledger` | the ledger folder, files and lines read for N and V |

For the first procedure of a strategy and symbol N is 1: `expectedMaxSharpe` is 0 and `dsr` equals `psr0`. The
probability of backtest overfitting (`pbo`) is not computed. The formulas are those of Bailey and López de Prado
(2012, 2014); the source is `WfoCore\OverfitMath.cs`.

**The daily equity P&L.** A day ends at 17:00 New York, Monday to Friday. The CLI's report gives the account equity
only as a range per chart bar (`equity.points`), so the equity at a day's end is taken as

* the balance, when no position is open at that moment - exact;
* otherwise the middle of the equity range of the bar that holds that moment - an estimate. The true value lies inside
  that range, so the estimate is off by at most half the range.

`dailySeries` reports it: `cuts` (day ends in the test windows), `estimatedCuts` (those with an open position),
`maxHalfRange` and `meanHalfRange` (the largest and the mean possible error of one estimate, in account currency). A
strategy that is flat at 17:00 New York has `estimatedCuts` 0 and exact figures. A smaller chart period (`--period`)
gives narrower ranges. If a report cannot be used, `overfit` is `null` and `overfitNote` says why; the walk-forward
itself is not affected.

## 8. Goal criterion "goal" and the cBot's EQDD line

`--criteria=goal` scores every pass by three quantities at once, in this order of importance:

1. **Evenness** – Pearson correlation of the balance curve against time (even exponential growth counts as even too),
2. **Calmar** – net profit per year divided by the largest equity drawdown **measured by the cBot itself**,
3. **Winning trades per calendar month**.

Evenness and winning trades come from the trade list of the CLI report, with split positions joined into trades
(section 5.5, "Minimum trades"). The CLI does not measure the equity drawdown
the way it is needed here (on the starting balance, including open positions, tick-exact). So the cBot delivers it: at
the end of a run it writes **one** line into the file whose path is in the environment variable
`CTRADER_WFO_EQDD_FILE` (the tool sets it for every run):

```
[EQDD-CALMAR] dd_on_start=<largest equity drawdown in account currency> currency=<currency> sizes_proportional=<true|false>
```

Minimal example for a cBot (C#, `AccessRights = AccessRights.FullAccess` is needed to write the file):

```csharp
private double _peak = double.NaN, _maxFall;

protected override void OnTick()
{
    double eq = Account.Equity;
    if (double.IsNaN(_peak) || eq > _peak) _peak = eq;
    if (_peak - eq > _maxFall) _maxFall = _peak - eq;
}

protected override void OnStop()
{
    string line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
        "[EQDD-CALMAR] dd_on_start={0:F2} currency={1} sizes_proportional=false", _maxFall, Account.Asset.Name);
    Print(line);
    string file = System.Environment.GetEnvironmentVariable("CTRADER_WFO_EQDD_FILE");
    if (!string.IsNullOrEmpty(file)) System.IO.File.AppendAllText(file, line + "\r\n");
}
```

`dd_on_start` is the amount a run loses that starts with the starting balance right before the largest fall: with
fixed position sizes (lots, contracts) the largest fall in account currency – as in the example –, with position sizes
that follow the balance the largest percentage fall times the starting balance. `sizes_proportional` says which of the
two cases applies; the tool takes `dd_on_start` as it is and notes `sizes_proportional` in the report. If the line is
missing, `goal` (and `Calmar`) stop with a clear message – **nothing** is substituted silently.

## 9. Exit codes and errors

| Code | Meaning |
|---|---|
| 0 | all windows finished |
| 2 | usage error (wrong or missing option); the help text is printed, nothing was started |
| 3 | a window failed: a CLI run ended with a code other than 0, wrote no report, delivered no pass, delivered fewer passes than the grid has (the optimization was cut from outside) or exceeded `--child-timeout`; the reason is in the console |

The files of a failed run are moved into `_failed_<name>_exit<code>_<time>\` (with SHA-256 in `moved.txt`) so that
`--wfo-resume` starts it again. Read the console message before a new attempt.

Common causes:

- **"algo not found" / "base cbotset not found"** – check the path (quotes around paths with spaces).
- **"the base configuration has no value for …"** – the `.cbotset` does not contain the optimized parameter.
- **"no cTrader CLI found"** – cTrader is not installed or not registered: pass `--cli=`.
- **"--opt-engine=native cannot rank by --criteria=goal / Calmar"** – use `--opt-engine=backtest` (refused before the
  first CLI run, exit 2).
- **"--opt-engine=backtest cannot score --criteria=fitness"** – `GetFitness` runs only in the CLI's optimizer:
  `--opt-engine=native` (refused before the first CLI run, exit 2).
- **Timeout** – long tick windows take longer: `--child-timeout=12h`.

## 10. What to know about the cTrader CLI

These points are properties of the original CLI, not of the tool:

- **Swap:** the backtest charges every night with the swap rate the broker reports **today** for the symbol – over
  the whole history. Long ranges therefore carry today's financing. Two runs on different days can differ slightly
  because of it (the rates of a report are listed under `usedSymbols`). The same holds for the broker's swap **time**:
  the CLI applies today's swap time (`usedSymbols[].swapTime`, UTC) to every day of the history, and that time moves
  with the US clock change (measured 21:00 UTC in late October, 22:00 UTC from 1 November 2026), so trades closed
  between 21:00 and 22:00 UTC carry one night more or less than in a run made before the change.
- **Commission:** up to 5.10.22 a closed trade carries twice the commission of its close; from 5.10.37 on it carries the
  commission of its open plus the commission of its close, each converted at its own time. The difference is a matter of
  cents per trade, but compare runs only with runs of the same CLI version.
- **Empty text values:** CLI versions before 5.10.37 refuse a `.cbotset` in which a text parameter of the cBot is empty.
  Give such a parameter a placeholder value the cBot understands.
- **Conversion:** without `--precise-conversion` the CLI converts the whole run into the account currency with one
  single rate. With the switch it follows the real rates; on accounts that are not held in USD use `--data-mode=ticks`
  with it.
- **Base pass:** when minimum equals maximum in the CLI's `optimize`, it takes the range declared in the cBot
  (measured with 5.10.20.54346). The tool therefore writes the base pass as the range
  `[base, base + step/2]`, which contains exactly the base value (with 5.10.22.54872 and 5.10.37.60624 a base pass
  written this way ran exactly one pass with the `.cbotset` values).
- **Console:** the CLI prints every internal log line; `--console=quiet` (default) filters them.
- **The bot's print output** of the IS optimization lies per pass in `wNN_native\…\<pass>\log.txt`.

## 11. License

MIT License, Copyright © 2026 Quantrosoft Pte. Ltd. The software is provided without warranty. cTrader and
`ctrader-cli.exe` are products of Spotware Systems Ltd. and not part of this package.
