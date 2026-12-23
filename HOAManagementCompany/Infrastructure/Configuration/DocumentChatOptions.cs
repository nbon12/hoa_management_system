// <!-- REPOWISE:START domain=configuration -->
// The portal chat's switch, model and limits (035 FR-004). Bound from "DocumentChat" and validated at
// startup. The Claude API key is Anthropic:ApiKey; without one the chat is off, whatever Enabled says.
// <!-- REPOWISE:END -->

using FluentValidation;

namespace HOAManagementCompany.Infrastructure.Configuration;

public sealed class DocumentChatOptions
{
    public const string SectionName = "DocumentChat";

    /// <summary>Kill switch.</summary>
    public bool Enabled { get; set; } = true;

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>Questions one person may ask in a UTC day, in all communities together.</summary>
    public int QuestionsPerPersonPerDay { get; set; } = 30;

    /// <summary>Questions asked in one community in a UTC month.</summary>
    public int QuestionsPerCommunityPerMonth { get; set; } = 500;

    /// <summary>Most tool calls for one question.</summary>
    public int MaxLookups { get; set; } = 8;

    public int MaxQuestionCharacters { get; set; } = 2_000;

    /// <summary>Earlier questions and answers sent along. Beyond it, the oldest are left out.</summary>
    public int MaxHistoryCharacters { get; set; } = 40_000;

    /// <summary>Most tokens one AI call may write, thinking included.</summary>
    public int MaxAnswerTokens { get; set; } = 16_000;

    /// <summary>Longest a question may take. Must stay under Cloud Run's 300-second request timeout.</summary>
    public int TimeLimitSeconds { get; set; } = 240;

    /// <summary>Longest silence while the AI thinks. Must stay under Cloudflare's timeout of about 100 seconds.</summary>
    public int KeepAliveSeconds { get; set; } = 15;
}

public sealed class DocumentChatOptionsValidator : AbstractValidator<DocumentChatOptions>
{
    public DocumentChatOptionsValidator()
    {
        RuleFor(x => x.Model).NotEmpty().WithMessage("DocumentChat:Model is required.");
        RuleFor(x => x.QuestionsPerPersonPerDay).InclusiveBetween(1, 10_000)
            .WithMessage("DocumentChat:QuestionsPerPersonPerDay must be between 1 and 10000. Use DocumentChat:Enabled to turn the chat off.");
        RuleFor(x => x.QuestionsPerCommunityPerMonth).InclusiveBetween(1, 1_000_000)
            .WithMessage("DocumentChat:QuestionsPerCommunityPerMonth must be between 1 and 1000000. Use DocumentChat:Enabled to turn the chat off.");
        RuleFor(x => x.MaxLookups).InclusiveBetween(1, 30).WithMessage("DocumentChat:MaxLookups must be between 1 and 30.");
        RuleFor(x => x.MaxQuestionCharacters).InclusiveBetween(50, 20_000)
            .WithMessage("DocumentChat:MaxQuestionCharacters must be between 50 and 20000.");
        RuleFor(x => x.MaxHistoryCharacters).InclusiveBetween(0, 400_000)
            .WithMessage("DocumentChat:MaxHistoryCharacters must be between 0 and 400000.");
        RuleFor(x => x.MaxAnswerTokens).InclusiveBetween(1_000, 64_000)
            .WithMessage("DocumentChat:MaxAnswerTokens must be between 1000 and 64000.");
        RuleFor(x => x.TimeLimitSeconds).InclusiveBetween(1, 290)
            .WithMessage("DocumentChat:TimeLimitSeconds must be between 1 and 290.");
        RuleFor(x => x.KeepAliveSeconds).InclusiveBetween(1, 60).WithMessage("DocumentChat:KeepAliveSeconds must be between 1 and 60.");
    }
}
