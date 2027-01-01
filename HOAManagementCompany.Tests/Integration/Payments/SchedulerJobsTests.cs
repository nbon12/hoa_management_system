using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HOAManagementCompany.Features.Payments.Recurring;
using HOAManagementCompany.Tests.Fixtures;
using Xunit;

namespace HOAManagementCompany.Tests.Integration.Payments;

/// <summary>
/// US2 scenario 7: deployed environments run the payment jobs with nobody asking. The jobs are declared in
/// infra/modules/environment/scheduler.tf, so this reads that file and calls each declared URL on the real
/// app: a missing job, a wrong path or a wrong secret header fails here, not silently in Dev.
/// </summary>
public class SchedulerJobsTests(TestDatabaseFixture fixture) : PaymentTestBase(fixture)
{
    private sealed record Job(string Schedule, string Method, string Path, bool SendsOperatorSecret);

    private static Dictionary<string, Job> DeclaredJobs([CallerFilePath] string thisFile = "")
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));
        var hcl = File.ReadAllText(Path.Combine(root, "infra", "modules", "environment", "scheduler.tf"));
        return Regex.Matches(hcl, "^resource \"google_cloud_scheduler_job\" \"(\\w+)\" \\{(.*?)^\\}",
                RegexOptions.Multiline | RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[1].Value, m =>
            {
                var body = m.Groups[2].Value;
                string Value(string pattern) => Regex.Match(body, pattern).Groups[1].Value;
                return new Job(
                    Value("schedule\\s*=\\s*\"([^\"]+)\""),
                    Value("http_method\\s*=\\s*\"([^\"]+)\""),
                    Value("uri\\s*=\\s*\"\\$\\{google_cloud_run_v2_service\\.api\\.uri\\}([^\"]+)\""),
                    Regex.IsMatch(body, "\"X-Scheduler-Secret\"\\s*=\\s*google_secret_manager_secret_version\\.operator\\[\"scheduler-secret\"\\]\\.secret_data"));
            });
    }

    // The auto-pay page says when the next draft is, so it must know when the day's last run was.
    [Fact]
    public void LastDraftRun_IsTheTimeTheAppTellsResidentsBy()
    {
        var fields = DeclaredJobs()["payments_run_drafts"].Schedule.Split(' ');
        var last = new TimeOnly(int.Parse(fields[1].Split(',')[^1]), int.Parse(fields[0]));
        Assert.Equal(last, RecurringDraftService.LastRunUtc);

        var day = new DateTimeOffset(2026, 7, 15, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 7, 15), RecurringDraftService.FirstDraftDate(day + last.ToTimeSpan() - TimeSpan.FromMinutes(1)));
        Assert.Equal(new DateOnly(2026, 7, 16), RecurringDraftService.FirstDraftDate(day + last.ToTimeSpan()));
    }

    [Theory]
    [InlineData("payments_run_drafts", "^\\d+ 1[4-9],22 \\* \\* \\*$")]   // US morning and evening
    [InlineData("payments_reconcile", "^\\d+ \\* \\* \\* \\*$")]        // once an hour
    [InlineData("community_send_posts", "^1,31 \\* \\* \\* \\*$")]      // 040 FR-010: just after each hour and half hour
    public async Task PaymentJob_IsScheduled_AndItsRequestIsAccepted(string resource, string cadence)
    {
        var job = Assert.Contains(resource, (IReadOnlyDictionary<string, Job>)DeclaredJobs());
        Assert.Matches(cadence, job.Schedule);
        Assert.True(job.SendsOperatorSecret);

        var request = new HttpRequestMessage(new HttpMethod(job.Method), job.Path);
        request.Headers.Add("X-Scheduler-Secret", "test-scheduler-secret");
        var accepted = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var refused = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(job.Method), job.Path));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
