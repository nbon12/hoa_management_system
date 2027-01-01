using FastEndpoints;
using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Payments.Dues;
using HOAManagementCompany.Features.Payments.Ledger;
using HOAManagementCompany.Features.Payments.Services;
using HOAManagementCompany.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using HOAManagementCompany.Features.Residents;

namespace HOAManagementCompany.Features.Payments.OneTime;

/// <summary>GET /payments/options — balance, next assessment, credit balance, and fee policy (FR-007).</summary>
public class PaymentOptionsEndpoint(ResidentAccess access, LedgerService ledger, PaymentConfigService config, DuesCalendar dues, ApplicationDbContext db)
    : EndpointWithoutRequest<PaymentOptionsResponse>
{
    public override void Configure()
    {
        Get("/payments/options");
        Description(x => x.WithName("GetPaymentOptions").WithTags("Payments"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        // 030 FR-024g: re-check the resident link and the community status on every request.
        var home = await access.RequireAsync(User, ResidentOperation.Read, ct);
        var propertyId = home.PropertyId;
        var property = await db.Properties
            .Where(p => p.Id == propertyId)
            .Select(p => new { p.MonthlyAssessment, Retired = p.Status == PropertyStatuses.Retired })
            .FirstOrDefaultAsync(ct);
        if (property is null) { await SendNotFoundAsync(ct); return; }

        var balance = await ledger.GetCurrentBalanceAsync(propertyId, ct);
        var cfg = await config.GetForPropertyAsync(propertyId, ct);

        await SendOkAsync(new PaymentOptionsResponse(
            CurrentBalance: Math.Max(0m, balance),
            CreditBalance: balance < 0m ? -balance : 0m,
            // 038 FR-010: a retired home is charged no more dues, so there is nothing to pay ahead.
            NextAssessment: property.Retired ? 0m : property.MonthlyAssessment,
            NextAssessmentDueDate: (await dues.NextAsync(propertyId, ct))?.Date,
            CardFeeType: cfg.CardFeeType.ToString(),
            CardFeeValue: cfg.CardFeeValue,
            CardScope: cfg.CardScope.ToString(),
            SurchargingEnabled: cfg.SurchargingEnabled,
            AchFeeValue: cfg.AchFeeValue), ct);
    }
}
