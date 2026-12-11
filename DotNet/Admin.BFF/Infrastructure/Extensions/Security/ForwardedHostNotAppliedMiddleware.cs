using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

namespace LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions.Security
{
    /// <summary>
    /// Logs when X-Forwarded-Host is still on the request after the forwarded-headers middleware.
    /// That middleware removes the header only when it applies the value, so a remaining header
    /// means the peer was not trusted or the host was not listed. See dev-docs/link-ui-sign-in.md.
    /// </summary>
    public sealed class ForwardedHostNotAppliedMiddleware
    {
        private const string UnknownRemote = "unknown";

        private readonly RequestDelegate _next;
        private readonly ILogger<ForwardedHostNotAppliedMiddleware> _logger;
        private readonly TimeProvider _time;
        private readonly ForwardedHostTrust _trust;
        private long _nextWarningTicks;

        public ForwardedHostNotAppliedMiddleware(
            RequestDelegate next,
            ILogger<ForwardedHostNotAppliedMiddleware> logger,
            TimeProvider time,
            ForwardedHostTrust trust)
        {
            _next = next;
            _logger = logger;
            _time = time;
            _trust = trust;
        }

        public Task Invoke(HttpContext context)
        {
            if (_trust.AllowedHosts.Count > 0
                && context.Request.Headers.ContainsKey(ForwardedHeadersDefaults.XForwardedHostHeaderName))
            {
                WarnOnce(context);
            }

            return _next(context);
        }

        private void WarnOnce(HttpContext context)
        {
            if (!_logger.IsEnabled(LogLevel.Warning))
                return;

            var nowTicks = _time.GetUtcNow().UtcTicks;
            var due = Volatile.Read(ref _nextWarningTicks);
            if (nowTicks < due)
                return;

            // One warning a minute for this process. The swap keeps two requests from both logging.
            var nextDue = nowTicks + TimeSpan.TicksPerMinute;
            if (Interlocked.CompareExchange(ref _nextWarningTicks, nextDue, due) != due)
                return;

            var remote = context.Connection.RemoteIpAddress;
            var remoteText = remote is null ? UnknownRemote : HtmlInputSanitizer.Sanitize(remote.ToString());
            _logger.LogWarning(
                "X-Forwarded-Host was not applied for remote {RemoteIp}. The peer may not be trusted, or the host may not be in {AllowedHostsKey}. Check {ProxiesKey} and {NetworksKey}.",
                remoteText,
                HtmlInputSanitizer.Sanitize(ForwardedHostTrust.AllowedHostsKey),
                HtmlInputSanitizer.Sanitize(ForwardedHostTrust.ProxiesKey),
                HtmlInputSanitizer.Sanitize(ForwardedHostTrust.NetworksKey));
        }
    }
}
