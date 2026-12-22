// <!-- REPOWISE:START domain=configuration -->
// Upload and conversion limits for the document knowledge base (033 FR-006), and the Claude API key
// and model the converter uses. Bound from "Documents" and "Anthropic" and validated at startup.
// The key is optional: without one (or with the placeholder "unset" that infrastructure writes
// before the owner adds a real key) AI conversion is off and everything else works.
// <!-- REPOWISE:END -->

using FluentValidation;

namespace HOAManagementCompany.Infrastructure.Configuration;

/// <summary>Limits for adding documents and converting them to searchable pages.</summary>
public sealed class DocumentKnowledgeOptions
{
    public const string SectionName = "Documents";

    /// <summary>Largest PDF accepted (default 20 MB). Must leave room under the API's 32 MB request limit after base64.</summary>
    public long MaxFileBytes { get; set; } = 20L * 1024 * 1024;

    /// <summary>Most pages one document may have (default 400).</summary>
    public int MaxPages { get; set; } = 400;

    /// <summary>Kill switch for AI conversion. Text extraction still works when it is off.</summary>
    public bool AiConversionEnabled { get; set; } = true;

    /// <summary>The Claude model that converts pages and drafts summaries.</summary>
    public string ConversionModel { get; set; } = "claude-opus-5-5";

    /// <summary>Pages converted by one step (default 4).</summary>
    public int PagesPerStep { get; set; } = 4;

    /// <summary>Most documents being converted at once in this deployment (default 3).</summary>
    public int MaxConcurrentConversions { get; set; } = 3;

    /// <summary>Consecutive failed steps before a document is marked Failed (default 3).</summary>
    public int MaxStepAttempts { get; set; } = 3;

    /// <summary>How long one step may hold a document (default 280 s, just under the 300 s request timeout).</summary>
    public int StepLeaseSeconds { get; set; } = 280;
}

public sealed class DocumentKnowledgeOptionsValidator : AbstractValidator<DocumentKnowledgeOptions>
{
    // base64 grows a file by a third; the Claude API refuses requests over 32 MB.
    private const long MaxFileBytesCeiling = 23L * 1024 * 1024;

    public DocumentKnowledgeOptionsValidator()
    {
        RuleFor(x => x.MaxFileBytes).InclusiveBetween(1, MaxFileBytesCeiling)
            .WithMessage($"Documents:MaxFileBytes must be between 1 and {MaxFileBytesCeiling}.");
        RuleFor(x => x.MaxPages).InclusiveBetween(1, 2000)
            .WithMessage("Documents:MaxPages must be between 1 and 2000.");
        RuleFor(x => x.ConversionModel).NotEmpty()
            .WithMessage("Documents:ConversionModel is required.");
        RuleFor(x => x.PagesPerStep).InclusiveBetween(1, 20)
            .WithMessage("Documents:PagesPerStep must be between 1 and 20.");
        RuleFor(x => x.MaxConcurrentConversions).InclusiveBetween(1, 50)
            .WithMessage("Documents:MaxConcurrentConversions must be between 1 and 50.");
        RuleFor(x => x.MaxStepAttempts).InclusiveBetween(1, 10)
            .WithMessage("Documents:MaxStepAttempts must be between 1 and 10.");
        RuleFor(x => x.StepLeaseSeconds).InclusiveBetween(30, 900)
            .WithMessage("Documents:StepLeaseSeconds must be between 30 and 900.");
    }
}

/// <summary>Claude API access. The key comes from the managed secret store, never from a committed file.</summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    /// <summary>What infrastructure stores until the owner adds a real key.</summary>
    public const string UnsetPlaceholder = "unset";

    public string? ApiKey { get; set; }

    /// <summary>True when a real key is present.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !string.Equals(ApiKey.Trim(), UnsetPlaceholder, StringComparison.OrdinalIgnoreCase);
}

public sealed class AnthropicOptionsValidator : AbstractValidator<AnthropicOptions>
{
    public AnthropicOptionsValidator()
    {
        // A key of the wrong shape is a misconfiguration worth failing on; an absent one isn't.
        RuleFor(x => x.ApiKey).Must(k => k!.Trim().StartsWith("sk-ant-", StringComparison.Ordinal))
            .When(x => x.IsConfigured)
            .WithMessage("Anthropic:ApiKey must start with 'sk-ant-', or be empty or 'unset' to turn AI features off.");
    }
}
