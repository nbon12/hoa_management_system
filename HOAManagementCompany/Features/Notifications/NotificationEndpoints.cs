using System.Security.Claims;
using FastEndpoints;
using FluentValidation;
using HOAManagementCompany.Features.Board;

namespace HOAManagementCompany.Features.Notifications;

// 043 (contracts/notification-settings.md).

public sealed record SetNotificationRequest(string Type, Guid? PlaceId, bool? On);

public sealed record UnsubscribeRequest(string Token);

/// <summary>GET /account/notifications — what the caller can turn on and off, and what is always on.</summary>
public class GetNotificationSettingsEndpoint(NotificationSettingsService settings) : EndpointWithoutRequest<NotificationSettingsDto>
{
    public override void Configure()
    {
        Get("/account/notifications");
        Description(x => x.WithName("GetNotificationSettings").WithTags("Notifications"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(await settings.GetAsync(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")!.Value, ct), ct);
    }
}

/// <summary>PUT /account/notifications — turns one kind of email on or off for the caller, for one place.</summary>
public class SetNotificationEndpoint(NotificationSettingsService settings) : Endpoint<SetNotificationRequest, NotificationChoiceDto>
{
    public override void Configure()
    {
        Put("/account/notifications");
        Description(x => x.WithName("SetNotification").WithTags("Notifications").RequireRateLimiting("resident-writes"));
    }

    public override async Task HandleAsync(SetNotificationRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")!.Value;
        await SendOkAsync(await settings.SetAsync(userId, req.Type, req.PlaceId!.Value, req.On!.Value,
            HttpContext.Connection.RemoteIpAddress?.ToString(), ct), ct);
    }
}

public class SetNotificationValidator : Validator<SetNotificationRequest>
{
    public SetNotificationValidator()
    {
        RuleFor(x => x.Type).NotEmpty().OverridePropertyName("type");
        RuleFor(x => x.PlaceId).NotNull().OverridePropertyName("placeId");
        RuleFor(x => x.On).NotNull().OverridePropertyName("on");
    }
}

// The link in an email. Its signature can't be guessed, so these have no limit of their own, only the one that covers
// every route: mail apps send many people's requests from few addresses.

/// <summary>POST /notifications/unsubscribe/check — what the link in an email turns off.</summary>
public class CheckUnsubscribeEndpoint(NotificationSettingsService settings) : Endpoint<UnsubscribeRequest, UnsubscribeDto>
{
    public override void Configure()
    {
        Post("/notifications/unsubscribe/check");
        AllowAnonymous();
        Description(x => x.WithName("CheckUnsubscribe").WithTags("Notifications"));
    }

    public override async Task HandleAsync(UnsubscribeRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(await settings.CheckLinkAsync(req.Token, ct), ct);
    }
}

/// <summary>POST /notifications/unsubscribe — turns it off.</summary>
public class UnsubscribeEndpoint(NotificationSettingsService settings) : Endpoint<UnsubscribeRequest, UnsubscribeDto>
{
    public override void Configure()
    {
        Post("/notifications/unsubscribe");
        AllowAnonymous();
        Description(x => x.WithName("Unsubscribe").WithTags("Notifications"));
    }

    public override async Task HandleAsync(UnsubscribeRequest req, CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await SendOkAsync(await settings.TurnOffAsync(req.Token, HttpContext.Connection.RemoteIpAddress?.ToString(), ct), ct);
    }
}

/// <summary>
/// POST /notifications/unsubscribe/one-click — the address in the List-Unsubscribe header. Mail apps post to it when a
/// person presses their own "Unsubscribe" (RFC 8058).
/// </summary>
public class OneClickUnsubscribeEndpoint(NotificationSettingsService settings) : EndpointWithoutRequest
{
    public override void Configure()
    {
        Post("/notifications/unsubscribe/one-click");
        AllowAnonymous();
        Description(x => x.WithName("OneClickUnsubscribe").WithTags("Notifications"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        await settings.TurnOffAsync(Query<string>("t", isRequired: false) ?? "", HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        await SendOkAsync(ct);
    }
}

/// <summary>GET of the same address: older mail apps open it. It leads to the page and changes nothing.</summary>
public class OpenUnsubscribeEndpoint(NotificationSettingsService settings, NotificationLinks links) : EndpointWithoutRequest
{
    public override void Configure()
    {
        Get("/notifications/unsubscribe/one-click");
        AllowAnonymous();
        Description(x => x.WithName("OpenUnsubscribe").WithTags("Notifications"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var token = Query<string>("t", isRequired: false) ?? "";
        await settings.CheckLinkAsync(token, ct);   // Only a link we signed is passed on.
        await SendRedirectAsync(links.PageLink(token), allowRemoteRedirects: true);
    }
}

public class UnsubscribeValidator : Validator<UnsubscribeRequest>
{
    public UnsubscribeValidator() => RuleFor(x => x.Token).NotEmpty().MaximumLength(500).OverridePropertyName("token");
}
