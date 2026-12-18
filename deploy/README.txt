cTraderCliExtensions - walk-forward optimization for cTrader cBots
==================================================================

What is this?
  ctrader-wfo runs a walk-forward optimization of a cTrader cBot: the date range is cut into windows, each window's
  in-sample part is optimized, the best parameters are tested on the following out-of-sample part, and the results of
  all windows are summarized (walk-forward efficiency, stitched out-of-sample equity, every trade).

  It drives ONLY Spotware's original ctrader-cli.exe (installed with cTrader) through its documented "backtest" and
  "optimize" commands. Nothing in cTrader is changed.

User manual: UserManual_cTraderCliExtensions.pdf in this folder (source docs\UserManual.md in the repository) - every
  option, result file and exit code, with examples. "ctrader-wfo.cmd --help" prints the option summary.

Requirements:
  - Windows 10/11 (.NET Framework 4.8 is part of it)
  - cTrader installed (tested with 5.10.20, 5.10.22 and 5.10.37); the tool finds its ctrader-cli.exe, or pass --cli=<path>;
    any other CLI version is reported at start as "[WFO] WARN: cTrader CLI ... is untested ..." and the run continues
  - a cTrader ID, an account number and a text file with the password (--pwd-file)
  - the cBot as .algo and a .cbotset with the base value of every parameter

Start:
  ctrader-wfo.cmd <bot.algo> <base.cbotset> --opt=<Name:min:max:step,...> --start=DD/MM/YYYY --end=DD/MM/YYYY ^
    --wfo-is=6m --wfo-oos=1m --wfo-out=<folder> --criteria=NetProfit:max --parallel=4 ^
    --symbol=EURUSD --period=h1 --data-mode=ticks --balance=10000 ^
    --account=<n> --ctid=<cTID> --pwd-file=<file> --precise-conversion --commission-auto

  Results: <folder>\run_<date>_<time>_<pid>\ - open wfo_report.html first; wfo_summary.json holds everything,
  wfo_trades.csv every out-of-sample trade.

Exit codes: 0 ok, 2 usage error, 3 a window failed (reason in the console).

Files:
  ctrader-wfo.cmd                          starter
  cTraderWfo\ctrader-wfo.exe               the tool (with WfoCore.dll and the System.* libraries it needs)
  UserManual_cTraderCliExtensions.pdf      user manual
  CLAUDE.md                               notes for an AI assistant
  VERSION.txt, SHA256SUMS.txt              version and checksums of every file

MIT License, Copyright (c) 2026 Quantrosoft Pte. Ltd. cTrader and ctrader-cli.exe are products of Spotware Systems Ltd.
