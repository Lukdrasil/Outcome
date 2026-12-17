using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;

// --baseline <Lukdrasil.Outcome.csproj of an older version> runs every benchmark against that version as well, for a before and after comparison.
// Against 0.0.1:
//   git worktree add ../outcome-0.0.1 187d95e
//   dotnet run -c Release --project benchmarks/Lukdrasil.Outcome.Benchmarks -- --baseline ../outcome-0.0.1/src/Lukdrasil.Outcome/Lukdrasil.Outcome.csproj --job short --filter '*Http*'
IConfig? config = null;
if (Take("--baseline") is { } baseline)
{
    Job job = Take("--job")?.ToLowerInvariant() switch
    {
        "dry" => Job.Dry,
        "short" => Job.ShortRun,
        "medium" => Job.MediumRun,
        "long" => Job.LongRun,
        _ => Job.Default,
    };
    config = DefaultConfig.Instance
        .AddJob(job.WithMsBuildArguments($"/p:BaselineProject={Path.GetFullPath(baseline)}").WithId("baseline").AsBaseline())
        .AddJob(job.WithId("current"));
}

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);

string? Take(string name)
{
    int at = Array.IndexOf(args, name);
    if (at < 0)
    {
        return null;
    }

    string value = args[at + 1];
    args = [.. args[..at], .. args[(at + 2)..]];
    return value;
}
