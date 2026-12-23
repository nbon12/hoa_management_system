using HOAManagementCompany.Infrastructure.Configuration;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Configuration;

// 035 FR-004
public class DocumentChatOptionsValidatorTests
{
    private static bool IsValid(DocumentChatOptions options) => new DocumentChatOptionsValidator().Validate(options).IsValid;

    [Fact]
    public void Defaults_AreValid_AndUnderTheRequestTimeout()
    {
        var options = new DocumentChatOptions();
        Assert.True(IsValid(options));
        Assert.Equal((true, "claude-opus-5-5", 30, 500, 8), (options.Enabled, options.Model, options.QuestionsPerPersonPerDay, options.QuestionsPerCommunityPerMonth, options.MaxLookups));
    }

    public static TheoryData<Action<DocumentChatOptions>> Bad() => new()
    {
        o => o.Model = "", o => o.QuestionsPerPersonPerDay = 0, o => o.QuestionsPerCommunityPerMonth = 0, o => o.MaxLookups = 0,
        o => o.MaxQuestionCharacters = 0, o => o.MaxHistoryCharacters = -1, o => o.MaxAnswerTokens = 10, o => o.TimeLimitSeconds = 0, o => o.TimeLimitSeconds = 300,
        o => o.KeepAliveSeconds = 0, o => o.KeepAliveSeconds = 61,
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void OutOfRange_IsRefused(Action<DocumentChatOptions> change)
    {
        var options = new DocumentChatOptions();
        change(options);
        Assert.False(IsValid(options));
    }
}
