using Serilog.Core;
using Serilog.Events;

namespace UnitTests.Shared;

internal sealed class CaptureSink(Action<LogEvent> capture) : ILogEventSink
{
    public void Emit(LogEvent logEvent) => capture(logEvent);
}
