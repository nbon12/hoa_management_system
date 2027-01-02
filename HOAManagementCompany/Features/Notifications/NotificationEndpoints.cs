using System.Security.Claims;
using FastEndpoints;
using FluentValidation;
using HOAManagementCompany.Features.Board;

namespace HOAManagementCompany.Features.Notifications;

// 043 (contracts/notification-settings.md).

public sealed record SetNotificationRequest(string Type, Guid? PlaceId, bool? On);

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
