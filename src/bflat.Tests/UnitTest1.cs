using System;
using Xunit;

namespace bflat.Tests;

public class UnitTest1
{
    [Fact]
    public void Test1()
    {
        new BflatCompilation().Build("System.Console.WriteLine(\"Hello\");").Run("Hello" + Environment.NewLine);
    }

    [Fact]
    public void ConsoleTitleAndEnvironmentExitWorkWithReflectionDisabled()
    {
        new BflatCompilation().Build("""
            using System;

            public static class Program
            {
                public static void Main() => FailFast("Done", 0);

                private static void FailFast(string msg, int code)
                {
                    Console.WriteLine(msg);
                    _ = Console.Title;
                    Environment.Exit(code);
                }
            }
            """, "--no-reflection --no-stacktrace-data --no-globalization --no-exception-messages --optimize-space --no-debug-info")
            .Run("Done" + Environment.NewLine);
    }

}
