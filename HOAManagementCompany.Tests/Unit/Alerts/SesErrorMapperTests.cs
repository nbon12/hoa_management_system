using Amazon.Runtime;
using System.Net;
using System.Net.Sockets;
using Amazon.SimpleEmailV2;
using Amazon.SimpleEmailV2.Model;
using HOAManagementCompany.Infrastructure.Payments.Alerts;
using Xunit;

namespace HOAManagementCompany.Tests.Unit.Alerts;

/// <summary>
/// 026 research R5: SES failures map to a stable "unavailable" (transient) or "rejected" (permanent)
/// reason so the sandbox suite can Skip outages and Fail regressions, and reasons never echo the
/// SDK message (which can carry the recipient or access key ID — FR-009).
/// </summary>
public class SesErrorMapperTests
{
    public static TheoryData<Exception> Transient => new()
    {
        new TooManyRequestsException("throttled"),
        new LimitExceededException("limit"),
        new AmazonSimpleEmailServiceV2Exception("down") { StatusCode = HttpStatusCode.ServiceUnavailable },
        new HttpRequestException("dns"),
        new SocketException(),
        new TimeoutException(),
        new TaskCanceledException(),
        new OperationCanceledException(),
    };

    public static TheoryData<Exception> Permanent => new()
    {
        new MessageRejectedException("rejected"),
        new MailFromDomainNotVerifiedException("unverified"),
        new BadRequestException("bad"),
        new NotFoundException("missing"),
        new AccountSuspendedException("suspended"),
        new SendingPausedException("paused"),
        new AmazonSimpleEmailServiceV2Exception("forbidden") { StatusCode = HttpStatusCode.Forbidden },
        new InvalidOperationException("other"),
    };

    [Theory]
    [MemberData(nameof(Transient))]
    public void Transient_failures_map_to_unavailable(Exception ex) =>
        Assert.StartsWith(SesErrorMapper.UnavailablePrefix, SesErrorMapper.Map(ex));

    [Theory]
    [MemberData(nameof(Permanent))]
    public void Permanent_failures_map_to_rejected(Exception ex) =>
        Assert.StartsWith(SesErrorMapper.RejectedPrefix, SesErrorMapper.Map(ex));

    // 040: only these may be sent again. After a timeout, SES may have taken the message.
    public static TheoryData<Exception, bool> Acceptance => new()
    {
        { new TooManyRequestsException("throttled"), true },
        { new LimitExceededException("limit"), true },
        { new AmazonServiceException("down") { StatusCode = HttpStatusCode.ServiceUnavailable }, true },
        { new HttpRequestException(HttpRequestError.ConnectionError), true },
        { new HttpRequestException(HttpRequestError.NameResolutionError), true },
        { new SocketException((int)SocketError.ConnectionRefused), true },
        { new AmazonServiceException("error") { StatusCode = HttpStatusCode.InternalServerError }, false },
        { new AmazonServiceException("slow") { StatusCode = HttpStatusCode.GatewayTimeout }, false },
        { new SocketException((int)SocketError.ConnectionReset), false },
        { new HttpRequestException(HttpRequestError.ResponseEnded), false },
        { new SocketException((int)SocketError.TimedOut), false },
        { new TimeoutException(), false },
        { new OperationCanceledException(), false },
        { new MessageRejectedException("rejected"), false },
    };

    [Theory]
    [MemberData(nameof(Acceptance))]
    public void Only_failures_before_acceptance_may_be_sent_again(Exception ex, bool safe) =>
        Assert.Equal(safe, SesErrorMapper.IsNotAccepted(ex));

    [Fact]
    public void Reason_includes_http_status_for_service_errors()
    {
        var reason = SesErrorMapper.Map(new MessageRejectedException("x") { StatusCode = HttpStatusCode.BadRequest });

        Assert.Equal("SES rejected: MessageRejectedException (HTTP 400)", reason);
    }

    [Fact]
    public void Reason_never_echoes_the_exception_message()
    {
        var reason = SesErrorMapper.Map(
            new MessageRejectedException("denied for resident@nekohoa.dev with key AKIASECRETVALUE1"));

        Assert.DoesNotContain("resident@nekohoa.dev", reason);
        Assert.DoesNotContain("AKIASECRETVALUE1", reason);
        Assert.Contains(nameof(MessageRejectedException), reason);
    }
}
