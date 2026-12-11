using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;

namespace LantanaGroup.Link.Shared.Application.Error.Interfaces
{
    public interface IDeadLetterExceptionHandler<T, K, V>
    {
        /// <summary>
        /// The Topic to use when publishing Retry Kafka events.
        /// </summary>
        public string Topic { get; set; }

        void HandleException(ConsumeResult<K, V> consumeResult, string facilityId, string message = "");
        void HandleException(ConsumeResult<K, V> consumeResult, Exception ex, string facilityId);
        void HandleException(ConsumeResult<K, V> consumeResult, DeadLetterException ex, string facilityId);
        void HandleConsumeException(ConsumeException ex, string facilityId);

        /// <summary>
        /// Publishes the record to the error topic and waits for the broker to acknowledge it. Unlike
        /// <c>HandleException</c>, it throws when the publish fails, so the caller can leave the record
        /// uncommitted. It does not go through <see cref="ProduceDeadLetter"/>, so an override of that does not
        /// run. See dev-docs/kafka-listener-loops.md.
        /// </summary>
        Task HandleExceptionAsync(ConsumeResult<K, V> consumeResult, DeadLetterException ex, string facilityId, CancellationToken cancellationToken);

        /// <summary>
        /// Does the same for a record that could not be deserialized.
        /// </summary>
        Task HandleConsumeExceptionAsync(ConsumeException ex, string facilityId, CancellationToken cancellationToken);

        void ProduceDeadLetter(ConsumeResult<K, V> consumeResult, string exceptionMessage);
    }
}
