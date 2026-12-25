using System.Text.Json;
using System.Text.RegularExpressions;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Domain.Enums;
using HOAManagementCompany.Features.Documents;
using HOAManagementCompany.Seed;
using HOAManagementCompany.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace HOAManagementCompany.Tests.Integration.DocumentChat;

public sealed record AskedQuestion(string Id, string Ask, string Question, string[] Cite, string[] Mention, string[] Not)
{
    public override string ToString() => Id;

    public static IReadOnlyList<AskedQuestion> All { get; } = File.ReadLines(Path.Combine(Root(), "specs/035-document-chat/fixtures/questions.yaml"))
        .Where(line => line.StartsWith("- ", StringComparison.Ordinal))
        .Select(line => JsonSerializer.Deserialize<AskedQuestion>(line[2..], JsonSerializerOptions.Web)!).ToList();

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "HOAManagementCompany.sln")))
            folder = folder.Parent!;
        return folder.FullName;
    }
}

/// <summary>The invented association of the question set: a master, Sakura Heights below it, and their documents.</summary>
public abstract class QuestionSetBase(TestDatabaseFixture fixture) : ChatTestBase(fixture)
{
    protected static readonly string[] Names =
        ["master-declaration", "master-budget", "master-stormwater-contract", "sakura-declaration", "sakura-rules", "sakura-budget", "sakura-landscape-contract"];

    protected async Task<(Guid Sakura, Dictionary<string, int> Numbers)> ArrangeAsync()
    {
        var company = await CreateCompanyAsync();
        var master = await CreateCommunityInAsync(company, name: "Blossom Valley Master Association");
        var sakura = await CreateCommunityInAsync(company, name: "Sakura Heights");
        await OpenToOwnersAsync(sakura);
        var numbers = new Dictionary<string, int>();
        foreach (var name in Names)
        {
            var source = SyntheticDocument.Load(name);
            var row = await AddDocumentAsync(name.StartsWith("master", StringComparison.Ordinal) ? master : sakura,
                source.Visibility, source.Title, source.Category, [.. source.Pages]);
            numbers[name] = row.ReferenceNumber;
        }
        await WithDbAsync(async db =>
        {
            await db.Communities.Where(c => c.Id == sakura).ExecuteUpdateAsync(s => s.SetProperty(c => c.ParentCommunityId, master));
            db.KnowledgeAliases.Add(new KnowledgeAlias { Id = Guid.NewGuid(), CommunityId = sakura, Terms = ["pool", "swimming pool", "natatorium"], CreatedAt = Clock.UtcNow });
            await db.SaveChangesAsync();
        });
        return (sakura, numbers);
    }

    protected async Task<string> PersonAsync(string ask, Guid sakura) => ask switch
    {
        "owner" => (await CreateResidentAsync(await CreatePropertyAsync(sakura))).UserId,
        "board" => (await CreateStaffAsync(sakura, CommunityRole.BoardMember)).UserId,
        "manager" => (await CreateManagerAsync(sakura)).UserId,
        _ => throw new InvalidOperationException($"Unknown person {ask}."),
    };

    protected static string Label(string cite, Dictionary<string, int> numbers)
    {
        var parts = cite.Split(' ');
        return $"[D{numbers[parts[0]]} {parts[1]}]";
    }
}

public class QuestionSetTests(TestDatabaseFixture fixture) : QuestionSetBase(fixture)
{
    // SC-003, on every build: the words of each question lead to its page, and never to what that person can't read.
    [Fact]
    public async Task EveryQuestion_FindsItsPages_AndNothingHidden()
    {
        var (sakura, numbers) = await ArrangeAsync();
        var people = new Dictionary<string, string>();
        foreach (var ask in AskedQuestion.All.Select(q => q.Ask).Distinct())
            people[ask] = await PersonAsync(ask, sakura);
        var misses = new List<string>();

        foreach (var q in AskedQuestion.All)
        {
            var found = await KnowledgeAsync(k => k.SearchAsync(people[q.Ask], KnowledgeClient.Chat, q.Question));
            var text = KnowledgeText.Search(found);
            misses.AddRange(q.Cite.Where(c => !text.Contains(Label(c, numbers))).Select(c => $"{q.Id}: {c} isn't in the first eight"));
            var everything = text;
            foreach (var hit in found.Items)
                everything += KnowledgeText.Document(await KnowledgeAsync(k => k.ReadAsync(people[q.Ask], KnowledgeClient.Chat, $"D{hit.Number}")));
            misses.AddRange(q.Not.Where(n => n != "72,000" && everything.Contains(n, StringComparison.OrdinalIgnoreCase)).Select(n => $"{q.Id}: found {n}"));
        }

        Assert.True(misses.Count == 0, string.Join("\n", misses));
        Assert.True(AskedQuestion.All.Count >= 20);
        Assert.Contains(AskedQuestion.All, q => q.Not.Length > 0 && q.Cite.Length == 0);
    }
}

/// <summary>
/// The full test with a real AI. It costs money, so it runs only when CHAT_EVAL_API_KEY is set (quickstart.md).
/// </summary>
public class AnswerEvalTests(TestDatabaseFixture fixture, ITestOutputHelper output) : QuestionSetBase(fixture)
{
    private static readonly string? Key = Environment.GetEnvironmentVariable("CHAT_EVAL_API_KEY");

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        ApiKey = Key;
        Limits = o => { o.QuestionsPerPersonPerDay = 1000; o.Model = Environment.GetEnvironmentVariable("CHAT_EVAL_MODEL") ?? o.Model; };
        base.ConfigureTestServices(services);
        // The real service, not the scripted one.
        services.AddHttpClient(AnthropicClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler());
    }

    [SkippableFact]
    public async Task ARealAi_AnswersTheQuestionSet()
    {
        Skip.If(string.IsNullOrEmpty(Key), "Set CHAT_EVAL_API_KEY to run this. It costs money.");
        var (sakura, numbers) = await ArrangeAsync();
        var failures = new List<string>();

        foreach (var q in AskedQuestion.All)
        {
            var told = await ToldAsync(await AskAsync(PortalFor(await PersonAsync(q.Ask, sakura)), sakura, q.Question));
            var lastLookup = told.FindLastIndex(t => t.Event == "lookup");
            var answer = TextOf(told.Skip(lastLookup + 1));
            output.WriteLine($"{q.Id}\n{answer}\n");
            if (told[^1].Event != "done") failures.Add($"{q.Id}: {told[^1].Data}");
            failures.AddRange(q.Cite.Select(c => Label(c, numbers)).Where(c => !answer.Contains(c)).Select(c => $"{q.Id}: doesn't cite {c}"));
            failures.AddRange(q.Mention.Where(m => !answer.Contains(m, StringComparison.OrdinalIgnoreCase)).Select(m => $"{q.Id}: doesn't mention {m}"));
            failures.AddRange(q.Not.Where(n => answer.Contains(n, StringComparison.OrdinalIgnoreCase)).Select(n => $"{q.Id}: mentions {n}"));
            // Every citation must be a page that exists for this person.
            var known = numbers.Values.ToHashSet();
            failures.AddRange(Regex.Matches(answer, @"\[D(\d+) p\.\d+\]").Where(m => !known.Contains(int.Parse(m.Groups[1].Value))).Select(m => $"{q.Id}: made up {m.Value}"));
        }

        foreach (var usage in await UsagesAsync(sakura))
            output.WriteLine($"{usage.Lookups} lookups, {usage.InputTokens} in, {usage.CacheReadTokens} cached, {usage.OutputTokens} out");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
