using System.Text.RegularExpressions;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Configuration;

/// <summary>
/// Spec 021 (security hardening, sub-spec E), User Story 4 / FR-E11.
///
/// Covers the "branch-lock workflow is corrected" half of US4-IT: "verify the scanner argument
/// and branch-lock workflow are corrected". FR-E11: the branch-lock workflow MUST be corrected to
/// function with an appropriately privileged credential; it MUST NOT remain a silently failing
/// control. The original defect (#236) was an invalid GITHUB_TOKEN permission scope
/// (<c>administration</c>), which made GitHub reject the whole workflow file.
/// </summary>
public class BranchLockWorkflowTests
{
    // Valid GITHUB_TOKEN permission scopes (GitHub Actions workflow syntax).
    private static readonly HashSet<string> ValidScopes = new(StringComparer.Ordinal)
    {
        "actions", "attestations", "checks", "contents", "deployments", "discussions",
        "id-token", "issues", "models", "packages", "pages", "pull-requests",
        "repository-projects", "security-events", "statuses",
    };

    private static readonly Regex PermissionsHeader =
        new(@"^(?<indent>\s*)permissions:\s*(?<inline>[^#]*?)\s*(#.*)?$", RegexOptions.Compiled);

    private static readonly Regex ScopeLine =
        new(@"^(?<indent>\s*)(?<key>[A-Za-z-]+):", RegexOptions.Compiled);

    private static string WorkflowPath =>
        Path.Combine(FindRepoRoot(), ".github", "workflows", "lock-merged-branch.yml");

    /// <summary>Every permission scope declared anywhere in the workflow (top level and per job).</summary>
    private static List<(int Line, string Scope)> DeclaredScopes(out int permissionBlocks)
    {
        var scopes = new List<(int, string)>();
        var lines = File.ReadAllLines(WorkflowPath);
        permissionBlocks = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var header = PermissionsHeader.Match(lines[i]);
            if (!header.Success) continue;
            permissionBlocks++;
            var inline = header.Groups["inline"].Value.Trim();
            if (inline.Length > 0)
            {
                // Flow form: {} or { contents: read, ... }, or a shorthand like read-all.
                foreach (Match m in Regex.Matches(inline, @"([A-Za-z-]+)\s*:"))
                    scopes.Add((i + 1, m.Groups[1].Value));
                continue;
            }
            var indent = header.Groups["indent"].Value.Length;
            for (var j = i + 1; j < lines.Length; j++)
            {
                if (string.IsNullOrWhiteSpace(lines[j]) || lines[j].TrimStart().StartsWith('#')) continue;
                var s = ScopeLine.Match(lines[j]);
                if (!s.Success || s.Groups["indent"].Value.Length <= indent) break;
                scopes.Add((j + 1, s.Groups["key"].Value));
            }
        }
        return scopes;
    }

    [Fact]
    public void BranchLockWorkflow_DeclaresOnlyValidGithubTokenPermissionScopes()
    {
        Assert.True(File.Exists(WorkflowPath), $"Missing {WorkflowPath}");

        var scopes = DeclaredScopes(out var blocks);

        // Guards against passing vacuously: the workflow must state its permissions explicitly.
        Assert.True(blocks > 0, "lock-merged-branch.yml declares no permissions block.");

        var invalid = scopes
            .Where(s => !ValidScopes.Contains(s.Scope))
            .Select(s => $"line {s.Line}: {s.Scope}")
            .ToList();

        Assert.True(invalid.Count == 0,
            "lock-merged-branch.yml declares permission scopes GitHub rejects (e.g. administration, #236):\n" +
            string.Join("\n", invalid));
    }

    [Fact]
    public void BranchLockWorkflow_UsesTheScopedBranchLockToken_AndFailsLoudlyWhenItIsMissing()
    {
        var text = File.ReadAllText(WorkflowPath);

        // Appropriately privileged credential: the scoped PAT, not GITHUB_TOKEN.
        Assert.Contains("GH_TOKEN: ${{ secrets.BRANCH_LOCK_TOKEN }}", text);
        Assert.DoesNotContain("secrets.GITHUB_TOKEN", text);

        // Not a silently failing control: a missing token is an error, not a no-op.
        Assert.Matches(new Regex(@"if \[ -z ""\$GH_TOKEN"" \]; then\s*\n\s*echo ""::error::[^\n]*\n\s*exit 1"), text);

        // It actually applies branch protection to the merged branch.
        Assert.Contains("/branches/${BRANCH}/protection", text);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HOAManagementCompany.sln")))
                return dir.FullName;
        throw new InvalidOperationException("Could not locate the repository root (HOAManagementCompany.sln).");
    }
}
