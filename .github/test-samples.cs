// Builds the samples with a bflat layout and runs the ones that can run unattended.
//
// Usage: dotnet run .github/test-samples.cs -- <path to bflat layout directory> [<path to samples directory>]

using System.Diagnostics;
using System.Runtime.InteropServices;

if (args.Length is < 1 or > 2)
{
    Console.Error.WriteLine("Usage: dotnet run test-samples.cs -- <bflat layout directory> [<samples directory>]");
    return 2;
}

string bflat = Path.GetFullPath(Path.Combine(args[0], OperatingSystem.IsWindows() ? "bflat.exe" : "bflat"));
string samples = Path.GetFullPath(args.Length > 1 ? args[1] : "samples");
if (!File.Exists(bflat))
    throw new FileNotFoundException("bflat not found", bflat);

string hostOS = OperatingSystem.IsWindows() ? "windows" : "linux";
string hostArch = RuntimeInformation.OSArchitecture switch
{
    Architecture.X64 => "x64",
    Architecture.Arm64 => "arm64",
    var a => throw new PlatformNotSupportedException(a.ToString()),
};
string exeSuffix = OperatingSystem.IsWindows() ? ".exe" : "";

string outRoot = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "bflat-samples-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(outRoot);

var failures = new List<string>();
bool isGitHubActions = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

Console.WriteLine($"Testing {bflat} on {hostOS}-{hostArch}");

// Native target: build and run
{
    string dir = NewDir("hello");
    Test("HelloWorld", () =>
    {
        Bflat(dir, Sample("HelloWorld", "hello.cs"));
        Run(dir, "hello", [], "Hello world!");
        Run(dir, "hello", ["CI"], "Hello CI!");
    });
}

Test("MinimalSize", () =>
{
    string dir = NewDir("minimalsize");
    Bflat(dir, Sample("MinimalSize", "minimalsize.cs"), "--no-reflection", "--no-stacktrace-data", "--no-globalization", "--no-exception-messages", "-Os", "--no-pie", "--separate-symbols");
    Run(dir, "minimalsize", [], "Type of boxed integer is equal to typeof(int)");
});

string[] consumerOutput = ["Add(1, 2) = 3", "CountCharacters(\"Hello\") = 5", "TryDivide(1, 0, out _) = False"];

Test("DynamicLibrary (dynamic binding)", () =>
{
    string dir = NewDir("dynlib-dynamic");
    Bflat(dir, Sample("DynamicLibrary", "library.cs"));
    Bflat(dir, Sample("DynamicLibrary", "libraryconsumer.cs"));
    Run(dir, "libraryconsumer", [], consumerOutput);
});

Test("DynamicLibrary (static binding with -i)", () =>
{
    string dir = NewDir("dynlib-static");
    Bflat(dir, Sample("DynamicLibrary", "library.cs"));
    string importLib = OperatingSystem.IsWindows() ? "library.lib" : "liblibrary.so";
    Bflat(dir, Sample("DynamicLibrary", "libraryconsumer.cs"), "-i:library", $"--ldflags:{importLib}");
    Run(dir, "libraryconsumer", [], consumerOutput);
});

// Sokol apps need a display/audio device, so only make sure they build and link.
Test("Sokol triangle", () => Bflat(NewDir("sokol-triangle"), Sample("Sokol", "triangle.cs"), "--target:winexe"));
Test("Sokol triangle (minimal size)", () => Bflat(NewDir("sokol-triangle-min"), Sample("Sokol", "triangle.cs"), "--target:winexe",
    "--no-reflection", "--no-stacktrace-data", "--no-globalization", "--no-exception-messages", "-Os", "--no-pie", "--separate-symbols"));
Test("Sokol saudio", () => Bflat(NewDir("sokol-saudio"), Sample("Sokol", "saudio.cs"), "--target:winexe"));

// Snake is interactive, so only make sure it builds and links.
Test("Snake", () => BflatIn(Sample("Snake"), NewDir("snake"), "snake"));
Test("Snake (zerolib)", () => BflatIn(Sample("Snake"), NewDir("snake-zero"), "snake", "--stdlib:zero"));

// Cross-compilation: build only
(string OS, string Arch, string? Libc)[] targets =
[
    ("windows", "x64", null),
    ("windows", "arm64", null),
    ("windows", "x86", null),
    ("linux", "x64", "glibc"),
    ("linux", "arm64", "glibc"),
    ("linux", "arm64", "bionic"),
];

foreach (var (os, arch, libc) in targets)
{
    if (os == hostOS && arch == hostArch && libc is null or "glibc")
        continue;

    string name = libc is null ? $"{os}-{arch}" : $"{os}-{libc}-{arch}";
    string[] targetArgs = libc is null
        ? [$"--os:{os}", $"--arch:{arch}"]
        : [$"--os:{os}", $"--arch:{arch}", $"--libc:{libc}"];

    // x86 only supports zerolib. Bionic currently fails to link the full runtime
    // (undefined __aarch64_* outline atomics helpers).
    if (arch != "x86" && libc != "bionic")
        Test($"HelloWorld ({name})", () => Bflat(NewDir($"hello-{name}"), [Sample("HelloWorld", "hello.cs"), .. targetArgs]));

    Test($"Snake (zerolib, {name})", () => BflatIn(Sample("Snake"), NewDir($"snake-zero-{name}"), "snake", ["--stdlib:zero", .. targetArgs]));
}

try
{
    Directory.Delete(outRoot, recursive: true);
}
catch (IOException)
{
}

Console.WriteLine();
if (failures.Count > 0)
{
    Console.WriteLine($"{failures.Count} test(s) failed:");
    foreach (string f in failures)
        Console.WriteLine($"  {f}");
    return 1;
}

Console.WriteLine("All tests passed.");
return 0;

string Sample(params string[] parts) => Path.Combine([samples, .. parts]);

string NewDir(string name)
{
    string dir = Path.Combine(outRoot, name);
    Directory.CreateDirectory(dir);
    return dir;
}

void Test(string name, Action action)
{
    if (isGitHubActions)
        Console.WriteLine($"::group::{name}");
    else
        Console.WriteLine($"=== {name}");

    string? error = null;
    try
    {
        action();
    }
    catch (Exception ex)
    {
        error = ex.Message;
    }

    if (isGitHubActions)
        Console.WriteLine("::endgroup::");

    if (error is null)
    {
        Console.WriteLine($"PASS: {name}");
    }
    else
    {
        failures.Add(name);
        Console.WriteLine(isGitHubActions ? $"::error title={name}::{error}" : $"FAIL: {name}: {error}");
    }
}

// Builds in the output directory; output file name is derived by bflat from the first source file.
void Bflat(string workDir, params string[] bflatArgs) => Exec(workDir, bflat, ["build", .. bflatArgs]);

// Builds all sources in sourceDir (the way a user would run "bflat build" in a sample directory).
void BflatIn(string sourceDir, string outDir, string outName, params string[] bflatArgs)
    => Exec(sourceDir, bflat, ["build", .. bflatArgs, $"-o:{Path.Combine(outDir, outName)}"]);

void Run(string workDir, string program, string[] programArgs, params string[] expectedLines)
{
    string output = Exec(workDir, Path.Combine(workDir, program + exeSuffix), programArgs);
    string[] lines = output.ReplaceLineEndings("\n").Split('\n');
    foreach (string expected in expectedLines)
    {
        if (!lines.Contains(expected))
            throw new Exception($"'{program}' output is missing line '{expected}'");
    }
}

string Exec(string workDir, string fileName, string[] arguments)
{
    var psi = new ProcessStartInfo(fileName, arguments)
    {
        WorkingDirectory = workDir,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };

    Console.WriteLine($"> {fileName} {string.Join(' ', arguments)}");

    using var process = Process.Start(psi)!;
    var stderr = process.StandardError.ReadToEndAsync();
    string stdout = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    string output = stdout + stderr.Result;
    Console.Write(output);

    if (process.ExitCode != 0)
        throw new Exception($"'{Path.GetFileName(fileName)}' exited with code {process.ExitCode}");

    return output;
}
