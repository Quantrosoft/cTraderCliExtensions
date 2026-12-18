# cTraderCliExtensions

Extensions for [cTrader](https://ctrader.com) cBots that run **on top of Spotware's original `ctrader-cli.exe`** - the
command-line interface installed with cTrader. Nothing here replaces or modifies cTrader: the tools start the original CLI
with its documented commands and options and read the files it writes.

MIT License, Copyright (c) 2026 Quantrosoft Pte. Ltd.

## ctrader-wfo - walk-forward optimization

`ctrader-wfo.exe` runs a walk-forward optimization of a cBot: the whole date range is cut into windows, every window's
in-sample part is optimized with the CLI's own `optimize` (or with one `backtest` per grid point), the best parameters
are then tested out of sample on the following part, and the out-of-sample results of all windows are summarized
(walk-forward efficiency, stitched out-of-sample equity, every trade).

The walk-forward engine is **WfoCore** (Quantrosoft, MIT) - a platform-neutral engine that owns the window geometry,
the ranking rules and the result files. `ctrader-wfo` is its host for the original cTrader CLI.

```
ctrader-wfo <bot.algo> <base.cbotset> --opt=<Name:min:max[:step],Name:A|B,...> --start=DD/MM/YYYY --end=DD/MM/YYYY --wfo-out=<folder>
            [--cli=<path to ctrader-cli.exe>] [--console=quiet|normal|full] [--child-timeout=<span>|0]
            --wfo-is=<span> --wfo-oos=<span> [--wfo-step=<span>] [--wfo-anchored] [--wfo-final]
          | --wfo-cycles=N | --wfo-period=<span> [--wfo-anchored] [--wfo-split=85]
            [--opt-engine=native|backtest] [--optimizer=genetic|grid --parallel=P --population=N --max-iterations=N --stagnation=N --top=N]
            [--criteria=NetProfit:max|ProfitFactor:max|MaxEquityDrawdownPercentages:min|...|fitness|goal]
            <every original backtest option: --symbol --period --data-mode --balance --account --ctid --pwd-file --broker --precise-conversion --commission-auto --full-access ...>
```

Example (EURUSD, hourly bars, tick data, one month in-sample, one month out-of-sample, rolling):

```
ctrader-wfo "C:\Users\me\Documents\cAlgo\Sources\Robots\MyBot\MyBot\bin\Release\net6.0\MyBot.algo" MyBot_base.cbotset ^
  --opt=FastPeriod:5:30:5,SlowPeriod:20:80:10 --start=01/01/2024 --end=30/09/2025 ^
  --wfo-is=6m --wfo-oos=1m --wfo-out=C:\wfo\MyBot --criteria=NetProfit:max --parallel=4 ^
  --symbol=EURUSD --period=h1 --data-mode=ticks --balance=10000 --account=1234567 --ctid=me@example.com ^
  --pwd-file=C:\wfo\pwd.txt --precise-conversion --commission-auto
```

Every run writes into its own folder `<--wfo-out>\run_<yyyyMMdd_HHmmss>_<pid>\`:

| file | content |
|---|---|
| `wfo_summary.json` | everything: settings, windows, best parameters, in-sample and out-of-sample figures, walk-forward efficiency, overfitting measures of the stitched out-of-sample path (`overfit`: attempts counted across runs, Deflated Sharpe ratio) |
| `wfo_windows.csv` | one line per window |
| `wfo_trades.csv` | every out-of-sample trade of every window (best and base configuration), UTC times |
| `wfo_report.html` | the run on one page: window table and the stitched out-of-sample equity of the best configurations |
| `wNN_is_opt.json`, `wNN_is_base.json` | the in-sample passes of window NN (optimized grid, base configuration) |
| `wNN_oos_best.json`, `wNN_oos_base.json` | the CLI's `--report-json` of the out-of-sample tests |
| `wNN_native\` | the CLI's own `optimize` files of window NN: `*.params.json`, `*.optres.json`, per-pass folders with `report.html`, `events.json`, `log.txt`, `parameters.cbotset` |

The user manual [`docs/UserManual.md`](docs/UserManual.md) (rendered to PDF by `deploy/build_package.py`) describes every
option, the result files and the exit codes.

### How the tool finds the CLI

`--cli=<path>`, else the environment variable `CTRADER_CLI`, else the cTrader installation registered in Windows
(its `ctrader-cli.exe` next to `cTrader.exe`, which starts the installation's current build with Spotware's own .NET
runtime). Tested with cTrader 5.10.20, 5.10.22 and 5.10.37 (the same run gives the same passes and trades with all three).
The tested versions are compiled in (`cTraderWfo/TestedCliVersions.cs`); any other installed version, or one whose
`--version` cannot be read, makes the start print `[WFO] WARN: cTrader CLI … is untested …` - the run continues unchanged.

### Ranking criteria

`--criteria` takes the CLI's own indices (`NetProfit`, `ProfitFactor`, `TotalTrades`, `WinningTrades`, `LosingTrades`,
`AverageTrade`, `MaxEquityDrawdownPercentages`, `MaxEquityDrawdown`, `MaxBalanceDrawdownPercentages`,
`MaxBalanceDrawdown`, each `:max` or `:min`, comma-separated), `fitness` (the cBot's `GetFitness`) or `goal`.

A pass with fewer than one trade per month of its optimization window is never ranked. Positions with the same symbol,
direction, label, entry and close time count as one trade (a broker's volume limit can split one order); the CLI's own
optimizer reports only closed positions per pass, so with `--opt-engine=native` the minimum counts those.

`goal` (needs `--opt-engine=backtest`) ranks every pass by three things at once: evenness of the balance curve (Pearson r
against time), Calmar on the equity drawdown the **cBot itself measured**, and winning trades per calendar month. The
drawdown comes from a line the cBot prints at the end of a run and, when the environment variable
`CTRADER_WFO_EQDD_FILE` names a file, appends there:

```
[EQDD-CALMAR] dd_on_start=<largest equity fall in account currency> currency=<ccy> sizes_proportional=<true|false>
```

`probes/WfoProbe/WfoProbe/WfoProbe.cs` shows the measurement (equity watermark per tick) and the line. Without that line
`goal` and Calmar stop with a clear message; nothing is substituted silently.

## Building

* `cTraderWfo/cTraderWfo.csproj` - .NET Framework 4.8 console application (runs on Windows 10/11 without installing a
  runtime); references the `WfoCore` submodule (`WfoCore\WfoCore.csproj`, repository
  [Quantrosoft/WfoCore](https://github.com/Quantrosoft/WfoCore)).
* `probes/WfoProbe` - the test cBot (cTrader.Automate SDK); build with `dotnet build -c Release -p:AlgoPublish=false`.
* `deploy/build_package.py` - builds the binary package (exe, DLLs, README, CLAUDE.md, PDF manual, checksums) into a folder.

```
git clone --recurse-submodules https://github.com/Quantrosoft/cTraderCliExtensions.git
dotnet build cTraderCliExtensions/cTraderWfo/cTraderWfo.csproj -c Release
```

(an existing clone: `git submodule update --init --recursive`)

## What the tool does not do

It does not change the CLI's engine: swap, commission and conversion are the CLI's own; a cBot's print output stays in
the CLI's per-pass `log.txt`; the live `run` command is not covered. Everything the tool knows comes from the command
line, the exit code, the console output and the result files of the original CLI.
