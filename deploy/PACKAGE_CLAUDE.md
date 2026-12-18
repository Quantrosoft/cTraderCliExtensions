# cTraderCliExtensions - notes for an AI assistant (Claude)

You are helping a user run walk-forward optimizations of cTrader cBots with `ctrader-wfo.cmd` from THIS folder (it starts
`cTraderWfo\ctrader-wfo.exe`). `UserManual_cTraderCliExtensions.pdf` in this folder is the user manual (source
`docs\UserManual.md` in the repository: every option, result file and exit code); `README.txt` is the short guide;
`ctrader-wfo.cmd --help` prints the option summary. Read this file
before the first run. `VERSION.txt` names the build and the cTrader version it was tested with; `SHA256SUMS.txt` lets
you check that the files are intact. The section "Testing checklist" at the end is the order in which to try the tool
for the first time.

## What the tool is

* `ctrader-wfo.exe` drives **Spotware's original `ctrader-cli.exe`** (installed with cTrader) through its documented
  `backtest` and `optimize` commands. It never modifies cTrader, never reads anything but the CLI's command line, exit
  code, console output and result files. If the CLI is not installed, nothing works - do not look for workarounds.
* The walk-forward engine is `WfoCore.dll` (Quantrosoft, MIT): window geometry, in-sample optimization, out-of-sample
  tests, walk-forward efficiency, `wfo_summary.json`, `wfo_windows.csv`. `ctrader-wfo` adds `wfo_trades.csv` and
  `wfo_report.html`.
* .NET Framework 4.8 - present on every Windows 10/11; no runtime to install.

## How to run it

1. The cBot must be built as `.algo` (cTrader GUI or `ctrader-cli build`). A base `.cbotset` holds the default values
   of ALL parameters, including the optimized ones (`{"Parameters": {"FastPeriod": 10, ...}}`; the GUI saves this
   format).
2. Credentials go into a text file given as `--pwd-file=<path>` together with `--ctid=<cTID or email>` and
   `--account=<number>` (`--broker=<name>` only when the account number exists at two brokers). Never put a password on
   the command line; never ask the user for it in chat.
3. Minimal command:
   ```
   ctrader-wfo.exe <bot.algo> <base.cbotset> --opt=<Name:min:max:step,...> --start=DD/MM/YYYY --end=DD/MM/YYYY ^
     --wfo-is=<span> --wfo-oos=<span> --wfo-out=<folder> --criteria=NetProfit:max ^
     --symbol=<sym> --period=<tf> --data-mode=ticks --balance=10000 --account=<n> --ctid=<id> --pwd-file=<file> ^
     --precise-conversion --commission-auto
   ```
   `<span>` = N[d|w|m|y]. `--start/--end` are the WHOLE range; the engine sets the dates of every child itself.
4. Start it in its own console window (a `.cmd`, double-clicked or via `explorer.exe`), not inside an IDE terminal.
   The console shows one progress row per child and the CLI's warnings; `--console=normal` adds the cBot's own lines,
   `--console=full` shows the CLI's unfiltered output (hundreds of lines per child). A child that ends with a non-zero
   exit code gets its last withheld lines printed before its `<<<` line - the CLI's own reason is among them.
5. Results: `<--wfo-out>\run_<yyyyMMdd_HHmmss>_<pid>\` - read `wfo_summary.json` (machine) or `wfo_report.html`
   (people). A run that stopped can be continued with `--wfo-resume` by passing THAT run folder as `--wfo-out`.

## Rules for the assistant

* The start prints `[WFO] cTrader CLI: <path> (Version: x.y.z.w)`. A following line `[WFO] WARN: cTrader CLI … is
  untested with this ctrader-wfo build (tested: …)` means cTrader's auto-update installed a version this build was not
  measured with (or the version could not be read). Do not stop the run and do not look for another CLI; put that line
  into every finding, so the maintainers can test the new version (`cTraderWfo/TestedCliVersions.cs` is the list).
* Never pass `--report`, `--report-json` or `--opt-report`: the engine sets them per window (usage error otherwise).
* `--opt-engine=native` (default) uses the CLI's own `optimize` per window; `--opt-engine=backtest` runs one `backtest`
  per grid point through the engine's own optimizer and is the only engine for `--criteria=goal`.
* `--criteria=goal` and any Calmar ranking need the cBot's `[EQDD-CALMAR]` line (see README / manual). If the cBot does
  not print it, say so; do not fall back to the report's drawdown figures and call it Calmar.
* The summary's `overfit` block (manual section 7.1) needs nothing from the cBot. Every evaluated parameter set and the
  stitched out-of-sample path become lines of the strategy's trial ledger
  `%LOCALAPPDATA%\Quantrosoft\OosGuard\trials\<algo name>\<run>.jsonl`, kept across runs: `trialsProcedures` counts the
  distinct procedures tried on that strategy and symbol, so a repeated run does not raise it and a changed option does.
  Report `dsr` (Deflated Sharpe ratio) together with `trialsProcedures` and `dailySeries.estimatedCuts` / `cuts`: the
  daily equity P&L is exact where no position is open at 17:00 New York and an estimate (middle of the bar's equity
  range, at most `maxHalfRange` off) where one is. Never delete or edit the ledger to improve a figure.
* The base configuration of a window is run through the CLI's `optimize` as a one-point grid `[base, base+step/2]`
  because the original optimizer keeps a parameter's DECLARED range when Min equals Max (measured with cTrader
  5.10.20.54346; with 5.10.22.54872 and 5.10.37.60624 the base pass written this way
  ran exactly one pass with the base values). Do not "simplify" this.
* Every CLI run signs in to the cTrader ID with the password file, and cTrader e-mails the owner of the cTrader ID about
  each sign-in with the password. With `--opt-engine=backtest` every pass is one CLI run (2 windows with a 3x3 grid: 22
  runs, with `native` 6). Never start a failed run again in a loop, and prefer `native` unless the ranking needs `backtest`.
* Compare results only between runs of one CLI version: from 5.10.37 on a closed trade carries the commission of its open
  plus that of its close, each converted at its own time (before: twice that of its close) - cents per trade.
* A child that runs longer than `--child-timeout` (default 6h) is terminated and the window fails with exit 3. Raise the
  budget for long tick-data windows instead of disabling it blindly.
* On a machine whose CPU cores are shared with other work, `--wave-gate="<command>"` runs the user's own load check or
  queue script before EVERY wave of CLI runs (`{n}` = how many start together; with `--opt-engine=native` the CLI's
  `optimize` counts as `--parallel`) and waits for it; exit 0 starts the wave, anything else stops the run (exit 3). A
  start-time check alone does not hold for a run of many hours. The command runs in the tool's console, so its lines
  are part of the console text to report.
* Exit codes: 0 ok, 2 usage error (the usage text is printed), 3 a window failed (the reason is in the console and the
  failed child's report set is moved to `_failed_*`). Read the console text before retrying.
* Do not edit or delete files inside a run folder while a run is going; do not run two `--wfo-resume` on one folder.
* Bot-print lines of in-sample passes are in `wNN_native\wNN_is_opt_passes\<pass>\log.txt` (written by the CLI); the
  out-of-sample tests have no print log unless the cBot writes one itself.

## Testing checklist (first evaluation of this package)

Test record of this build: one complete run through `ctrader-wfo` with the original CLI 5.10.20.54346 (27.10.2026) and
the same run with 5.10.22.54872 (29.10.2026; same windows, passes, best parameters and trade counts, nets differ only by
the broker's swap rates of the day) - the probe cBot `probes\WfoProbe` of the repository, EURUSD h1, two windows
(`--wfo-is=1m --wfo-oos=1m`), `--opt-engine=native`, grid 3×3, exit 0 - and `--wfo-plan`. Between those two CLI
versions the help text is identical. 13.12.2026, original CLI 5.10.37.60624: the help text names the same options,
one paragraph (`--full-access`) is reworded -
and the same run with `--opt-engine=native` and with `--opt-engine=backtest` (exit 0 each, 57
out-of-sample trades) equals the runs of 10.12.2026 with 5.10.22.54872 in every pass, window, trade and report figure
(the broker's swap rates were the same on both days); only the attempt counters of the trial ledger differ, they grow
with every run. 30.10.2026 (WfoCore with `expectedPasses`):
the same run again, same figures apart from the swap rates of the day; a run whose optimize child was killed from outside
stopped with exit 3 and no in-sample report, `--wfo-resume` on its run folder ran the window again; a run folder whose
`w01_is_opt.json` held 8 of its 9 passes re-ran only that optimization on `--wfo-resume`, an untouched folder skipped
every step. 30.10.2026, every mode of step 6 with the same run (one mode at a time, exit 0 each): `--opt-engine=backtest`,
`--wfo-concurrent`, `--optimizer=genetic` (the CLI's genetic optimizer delivered the whole 3×3 grid) and
`--criteria=Calmar:max --opt-engine=backtest` chose the same best parameters per window and produced the identical 93
out-of-sample trades as the native grid run (every column, swaps included); `--wfo-anchored --wfo-final` added the live
window (3 windows, live parameters = the base values, percentile 100); `--wfo-cycles=4` ran 4 cycles (training 59 d,
test 10 d, 38 OOS trades, last cycle live); `--criteria=goal --opt-engine=backtest` ranked by goalFitness (window 1 chose
other parameters than NetProfit) with evenness, Calmar and winners per month in every report. `--criteria=goal` with the
native engine and `--opt-engine=backtest --criteria=fitness` end with the usage text and exit 2 before any CLI run (the
latter ran a whole in-sample grid before the stop until 30.10.2026). 01.11.2026, `--wfo-resume` with `--opt-engine=backtest`:
a copy of a finished run folder without its two in-sample aggregate reports continued with 0 CLI runs (every pass read
from its report, `--parallel=1` instead of 2) and rebuilt the reports pass by pass identical; a copy whose pass report
named another parameter value ran exactly that pass again. 02.11.2026, `--wave-gate` with a real load-check script as the
gate: `--opt-engine=backtest --parallel=4 --wfo-concurrent` ran the gate with `{n}` = 1, 4, 4 (in-sample waves), 1 (base
pass), 2 (concurrent test pair) per window, the native engine with `--parallel=2` with 2, 2 (optimize and base child), 1, 1
(serial tests); both runs exit 0 with the same 93 out-of-sample trades as the runs without the option (swaps of the day
apart). Every mode listed in step 6 is the test field. Go through the steps in this order and
change exactly one thing per step.

1. **Start:** `ctrader-wfo.cmd --help` prints the option summary (exit 0). Note the line `[WFO] cTrader CLI: …
   (Version: …)` of every run; a CLI version other than 5.10.37.60624, 5.10.22.54872 or 5.10.20.54346 belongs into every
   finding - the
   tool marks such a version itself with `[WFO] WARN: cTrader CLI … is untested …` right after that line.
2. **Baseline without the tool:** one plain `ctrader-cli backtest` of the cBot with the original CLI over a short range,
   same `--pwd-file`, `--ctid`, `--account`, same `.cbotset`. If that fails, the cause is not ctrader-wfo (login, data,
   bot, access rights). Take the simplest cBot with one or two numeric parameters, not a large strategy.
3. **Windows only:** `--wfo-plan` starts nothing; check the number and the dates of the windows by hand. Two deliberate
   errors: `--wfo-step` smaller than `--wfo-oos` must end with the usage text and exit 2; an optimized parameter that is
   missing from the `.cbotset` must end with "the base configuration has no value for …".
4. **Smallest real run:** two windows, h1, a grid of at most 3×3, `--parallel=1`, `--console=normal`, `--wfo-out` on a
   local disk. Expected: exit 0, the line `[WFO] artifacts: …`, and in the run folder `wfo_windows.csv` (two lines),
   `wfo_trades.csv`, `wfo_summary.json`, `wfo_report.html`, `w01_native\`, `w02_native\`.
5. **Recompute one pass by hand:** take the best parameters of window 1 from `wfo_summary.json`, run the original CLI
   directly with `backtest … --<Name>=<value>` over the OOS range of window 1 and compare its `--report-json` with
   `w01_oos_best.json` (trade count, net). Same day, because the CLI charges today's swap rates and today's swap time
(`usedSymbols[].swapLong/swapShort/swapTime` in the report; the swap time moves with the US clock change, measured
21:00 UTC on 29.10.2026 and 22:00 UTC on 01.11.2026, which shifts the swaps of trades closed between 21:00 and 22:00 UTC).
The pass in
   `w01_is_base.json` must carry exactly the values of the `.cbotset`.
6. **One mode at a time, same run as in step 4:** `--opt-engine=backtest` (same best pass and OOS figures as native);
   `--wfo-concurrent` (same figures, shorter wall time); `--wfo-resume` (close the console during window 2, restart with
   the `run_…` folder as `--wfo-out`: finished steps are skipped, an in-sample optimization whose report holds fewer passes
   than the grid has is run again, exit 0); `--wfo-anchored --wfo-final`; `--wfo-cycles=4`;
   `--optimizer=genetic`; last `--criteria=goal` with `--opt-engine=backtest` - only with a cBot that prints the
   `[EQDD-CALMAR]` line (WfoProbe does); otherwise the run must stop with a clear message, never continue silently.
7. **Size last:** real ranges, tick data, `--parallel` not above the free CPU cores (with `native` the value becomes the
   CLI's `--cores` for its optimize, so the CLI's optimizer uses that many cores; the base pass is one more CLI run, with
   `--wfo-concurrent` at the same time), `--child-timeout` raised for long tick windows.

Report every finding with the complete console text, the exit code, the path of the run folder, `VERSION.txt` and the
CLI version line; leave `_failed_*` folders as they are.
