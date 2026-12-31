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
    public void ReflectionDisabled()
    {
        new BflatCompilation().Build("""
            try
            {
                System.Console.WriteLine(typeof(int).Name);
            }
            catch (System.NotSupportedException)
            {
                System.Console.WriteLine("Reflection is disabled");
            }
            """, "--no-reflection").Run("Reflection is disabled" + Environment.NewLine);
    }
}