using HOAManagementCompany.Infrastructure.Configuration;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Configuration;

public class DocumentKnowledgeOptionsValidatorTests
{
    [Fact]
    public void Defaults_AreValid_WithNoKey()
    {
        Assert.True(new DocumentKnowledgeOptionsValidator().Validate(new DocumentKnowledgeOptions()).IsValid);
        Assert.True(new AnthropicOptionsValidator().Validate(new AnthropicOptions()).IsValid);
        Assert.True(new AnthropicOptionsValidator().Validate(new AnthropicOptions { ApiKey = "unset" }).IsValid);
        Assert.False(new AnthropicOptions { ApiKey = "unset" }.IsConfigured);
    }

    [Fact]
    public void AKeyOfTheWrongShape_IsRefused_WithoutBeingRepeated()
    {
        var result = new AnthropicOptionsValidator().Validate(new AnthropicOptions { ApiKey = "hunter2" });

        Assert.False(result.IsValid);
        Assert.DoesNotContain(result.Errors, e => e.ErrorMessage.Contains("hunter2"));
    }

    public static TheoryData<Action<DocumentKnowledgeOptions>> Bad() => new()
    {
        o => o.MaxFileBytes = 0, o => o.MaxPages = 0, o => o.PagesPerStep = 0, o => o.MaxConcurrentConversions = 0,
        o => o.MaxStepAttempts = 0, o => o.StepLeaseSeconds = 5, o => o.ConversionModel = "",
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public void OutOfRangeValues_AreRefused(Action<DocumentKnowledgeOptions> change)
    {
        var options = new DocumentKnowledgeOptions();
        change(options);
        Assert.False(new DocumentKnowledgeOptionsValidator().Validate(options).IsValid);
    }
}
