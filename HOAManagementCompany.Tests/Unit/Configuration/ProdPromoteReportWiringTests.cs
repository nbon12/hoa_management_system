using System.Text.RegularExpressions;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Configuration;

/// <summary>
/// Spec 046 (production environment), User Story 2, AS9 (and the failure reports of AS4 / AS6):
/// "Given everything went well, When the promotion ends, Then the web app is the same commit as
/// the API, and the ops log says which commit is live."
///
/// <c>scripts/prod-report.sh</c> only says "Production is on …" when <c>WEB</c> is <c>success</c>,
/// and names the failed step from <c>FAILED</c> / <c>REASON</c>. Those values reach the script only
/// through the report step's <c>env</c> in <c>prod-promote.yml</c>. The script's own tests set them
/// by hand, so this test checks the workflow wiring itself: every variable the script reads is in
/// the step's env, mapped to the matching job result or output.
/// </summary>
public class ProdPromoteReportWiringTests
{
    private static readonly Regex EnvLine =
        new(@"^(?<indent>\s*)(?<key>[A-Z_][A-Z0-9_]*):\s*(?<value>.*?)\s*$", RegexOptions.Compiled);

    private static readonly Regex ScriptVar =
        new(@"\$\{?(?<name>[A-Z][A-Z0-9_]*)", RegexOptions.Compiled);

    /// <summary>The env block of the report job's step that runs scripts/prod-report.sh.</summary>
    private static Dictionary<string, string> ReportStepEnv()
    {
        var lines = File.ReadAllLines(Path.Combine(FindRepoRoot(), ".github", "workflows", "prod-promote.yml"));
        var job = Array.FindIndex(lines, l => l == "  report:");
        Assert.True(job >= 0, "prod-promote.yml has no report job.");
        var end = Array.FindIndex(lines, job + 1, l => Regex.IsMatch(l, @"^  \S"));
        if (end < 0) end = lines.Length;

        var run = Array.FindIndex(lines, job, end - job, l => l.Trim() == "run: scripts/prod-report.sh");
        Assert.True(run >= 0, "The report job has no step that runs scripts/prod-report.sh.");

        // Walk back from the run line to the start of its step ("- "), then find its env block.
        var stepStart = run;
        while (stepStart > job && !lines[stepStart].TrimStart().StartsWith("- ")) stepStart--;
        var envHeader = Array.FindIndex(lines, stepStart, run - stepStart, l => l.Trim() == "env:");
        Assert.True(envHeader >= 0, "The report step has no env block.");

        var headerIndent = lines[envHeader].Length - lines[envHeader].TrimStart().Length;
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = envHeader + 1; i < end; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var m = EnvLine.Match(lines[i]);
            if (!m.Success || m.Groups["indent"].Value.Length <= headerIndent) break;
            env[m.Groups["key"].Value] = m.Groups["value"].Value;
        }
        return env;
    }

    [Theory]
    [InlineData("WEB", "${{ needs.web.result }}")]
    [InlineData("BUILD", "${{ needs.build-web.result }}")]
    [InlineData("FAILED", "${{ needs.promote.outputs.failed }}")]
    [InlineData("REASON", "${{ needs.promote.outputs.reason }}")]
    [InlineData("GATE", "${{ needs.gate.result }}")]
    [InlineData("PROMOTE", "${{ needs.promote.result }}")]
    [InlineData("FINISH", "${{ needs.finish.result }}")]
    [InlineData("SHA", "${{ needs.gate.outputs.sha }}")]
    public void ReportStep_PassesEachJobOutcomeUnderTheNameTheScriptReads(string name, string expected)
    {
        var env = ReportStepEnv();
        Assert.True(env.TryGetValue(name, out var actual), $"The report step's env has no {name}.");
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ReportStep_GetsEveryVariableProdReportReads()
    {
        var script = File.ReadAllText(Path.Combine(FindRepoRoot(), "scripts", "prod-report.sh"));
        var read = ScriptVar.Matches(script)
            .Select(m => m.Groups["name"].Value)
            .Where(n => !n.StartsWith("GITHUB_", StringComparison.Ordinal)) // set by the runner
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("WEB", read); // guards against passing vacuously

        var env = ReportStepEnv();
        var missing = read.Where(n => !env.ContainsKey(n)).OrderBy(n => n).ToList();
        Assert.True(missing.Count == 0,
            $"prod-report.sh reads variables the report step doesn't set: {string.Join(", ", missing)}");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HOAManagementCompany.sln")))
                return dir.FullName;
        throw new InvalidOperationException("Could not locate the repository root (HOAManagementCompany.sln).");
    }
}
