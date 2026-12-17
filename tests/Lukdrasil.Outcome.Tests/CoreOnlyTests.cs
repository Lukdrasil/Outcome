using System.Diagnostics;

namespace Lukdrasil.Outcome.Tests;

public class CoreOnlyTests
{
    [Fact]
    public void A_project_referencing_only_the_core_cannot_name_HttpContext()
    {
        string repository = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repository, "Lukdrasil.Outcome.slnx")))
        {
            repository = Path.GetDirectoryName(repository)!;
        }

        string output = Path.Combine(Path.GetTempPath(), "outcome-core-only-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Own output folder, so this build never writes over the build under test. Without build servers, no process outlives the build
            // and keeps its output open.
            ProcessTextOutput build = Process.RunAndCaptureText(
                "dotnet",
                ["build", Path.Combine(repository, "tests", "Probes", "CoreOnly", "CoreOnly.csproj"), "--artifacts-path", output, "--disable-build-servers", "-tl:off"],
                TimeSpan.FromMinutes(5));

            string[] errors = build.StandardOutput.Split('\n').Where(line => line.Contains(": error ")).Distinct().ToArray();
            Assert.NotEqual(0, build.ExitStatus.ExitCode);
            Assert.NotEmpty(errors);
            Assert.All(errors, error =>
            {
                Assert.Contains("error CS0246", error);
                Assert.Contains("'HttpContext'", error);
            });
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }
}
