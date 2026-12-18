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

// CliVersionStub - stands in for ctrader-cli.exe when ctrader-wfo's CLI version check is tested (pass it as --cli=<path>
// together with --wfo-plan, so no child run is started). It answers `--version` like the original launcher, two lines
// "ctrader-cli.exe --version" and "Version: x.y.z.w", with the version from the environment variable CLI_STUB_VERSION
// (default 9.9.9.9). CLI_STUB_VERSION=none prints nothing and exits 0; CLI_STUB_VERSION=fail prints an error and exits
// 1. Every other command line ends with exit 1 - the stub runs no backtest and no optimization.
// For testing what ctrader-wfo shows of a failed child: CLI_STUB_CHILD_LINES holds lines (separated by ";;") the stub
// writes to stdout before it ends such a command line, CLI_STUB_CHILD_EXIT its exit code then (default 1).
using System;

namespace CliVersionStub
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length != 1 || args[0] != "--version")
            {
                string lines = Environment.GetEnvironmentVariable("CLI_STUB_CHILD_LINES");
                if (!string.IsNullOrEmpty(lines))
                {
                    foreach (string line in lines.Split(new[] { ";;" }, StringSplitOptions.None)) Console.WriteLine(line);
                }
                Console.Error.WriteLine("CliVersionStub: only --version is answered; got: " + string.Join(" ", args));
                string exit = Environment.GetEnvironmentVariable("CLI_STUB_CHILD_EXIT");
                return int.TryParse(exit, out int code) ? code : 1;
            }
            string version = Environment.GetEnvironmentVariable("CLI_STUB_VERSION") ?? "9.9.9.9";
            if (version == "none") return 0;
            if (version == "fail")
            {
                Console.Error.WriteLine("CliVersionStub: simulated failure of --version");
                return 1;
            }
            Console.WriteLine("ctrader-cli.exe --version");
            Console.WriteLine("Version: " + version);
            return 0;
        }
    }
}
