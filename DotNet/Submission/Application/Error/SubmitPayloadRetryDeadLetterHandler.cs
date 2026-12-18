using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Submission.KafkaProducers;

namespace LantanaGroup.Link.Submission.Application.Error;

/// <summary>
/// Retries that are used up are dead-lettered here, not in <c>SubmitPayloadListener</c>.
/// That is the other place a patient submission finally fails.
/// </summary>
public sealed class SubmitPayloadRetryDeadLetterHandler : IDeadLetterExceptionHandler<RetryListener, string, string>
{
    public const string ErrorTopic = "SubmitPayload-Error";

    private readonly DeadLetterExceptionHandler<RetryListener, string, string> _inner;
    private readonly SubmissionPatientStatusPublisher _patientStatus;

    public SubmitPayloadRetryDeadLetterHandler(
        DeadLetterExceptionHandler<RetryListener, string, string> inner,
        SubmissionPatientStatusPublisher patientStatus)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _patientStatus = patientStatus ?? throw new ArgumentNullException(nameof(patientStatus));
    }

    public string Topic
    {
        get => _inner.Topic;
        set => _inner.Topic = value;
    }

    public bool HandleException(ConsumeResult<string, string> consumeResult, string facilityId, string message = "")
    {
        PublishIfTerminal(consumeResult, failure: null, message);
        return _inner.HandleException(consumeResult, facilityId, message);
    }

    public bool HandleException(ConsumeResult<string, string> consumeResult, Exception ex, string facilityId)
    {
        PublishIfTerminal(consumeResult, ex, ex.Message);
        return _inner.HandleException(consumeResult, ex, facilityId);
    }

    public bool HandleException(ConsumeResult<string, string> consumeResult, DeadLetterException ex, string facilityId)
    {
        PublishIfTerminal(consumeResult, ex, ex.Message);
        return _inner.HandleException(consumeResult, ex, facilityId);
    }

    public void HandleConsumeException(ConsumeException ex, string facilityId)
    {
        _inner.HandleConsumeException(ex, facilityId);
    }

    public Task HandleExceptionAsync(ConsumeResult<string, string> consumeResult,
                                     DeadLetterException ex,
                                     string facilityId,
                                     CancellationToken cancellationToken)
    {
        PublishIfTerminal(consumeResult, ex, ex.Message, cancellationToken);
        return _inner.HandleExceptionAsync(consumeResult, ex, facilityId, cancellationToken);
    }

    public Task HandleConsumeExceptionAsync(ConsumeException ex, string facilityId, CancellationToken cancellationToken)
    {
        return _inner.HandleConsumeExceptionAsync(ex, facilityId, cancellationToken);
    }

    public void ProduceDeadLetter(ConsumeResult<string, string> consumeResult, string exceptionMessage)
    {
        PublishIfTerminal(consumeResult, failure: null, exceptionMessage);
        _inner.ProduceDeadLetter(consumeResult, exceptionMessage);
    }

    private void PublishIfTerminal(ConsumeResult<string, string>? consumeResult,
                                   Exception? failure,
                                   string? fallbackError,
                                   CancellationToken cancellationToken = default)
    {
        if (!string.Equals(Topic, ErrorTopic, StringComparison.Ordinal) || consumeResult?.Message == null)
        {
            return;
        }

        if (!SubmissionPatientStatus.TryReadPayload(consumeResult.Message.Key, consumeResult.Message.Value, out var key, out var value))
        {
            return;
        }

        _patientStatus.PublishTerminalFailure(key, value, consumeResult.Message.Headers, failure, fallbackError, cancellationToken);
    }
}
