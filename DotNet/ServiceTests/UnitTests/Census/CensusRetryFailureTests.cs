using System.Reflection;
using System.Text;
using System.Xml;
using Confluent.Kafka;
using LantanaGroup.Link.Census.Application.Services;
using LantanaGroup.Link.Census.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Factories;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Quartz;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using PatientEvent = LantanaGroup.Link.Census.Application.Models.Messages.PatientEvent;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Census;

/// <summary>
/// A database connection failure is retried. A constraint violation and a missing payload are not.
/// The shipped Census appsettings supply the retry durations the retry consumer reads.
/// </summary>
[Trait("Category", "UnitTests")]
public class CensusRetryFailureTests
{
    private const string ConnectionMessage =
        "A network-related or instance-specific error occurred while establishing a connection to SQL Server. " +
        "The server was not found or was not accessible. (provider: TCP Provider, error: 35 - An internal exception was caught)";

    [Fact]
    public async Task Cerner_ConnectionFailure_GoesToRetry()
    {
        var sql = Sql(35, 11, ConnectionMessage);

        var (transient, deadLetter) = await RunCerner(sql);

        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                             It.Is<TransientException>(ex => ex.InnerException == sql),
                             It.IsAny<string>()),
                         Times.Once);
        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                              It.IsAny<Exception>(),
                              It.IsAny<string>()),
                          Times.Never);
    }

    [Fact]
    public async Task Cerner_ConnectionFailureWrappedBySave_GoesToRetry()
    {
        var sql = Sql(-1, 20, ConnectionMessage);
        var save = new DbUpdateException("Save failed", sql);

        var (transient, deadLetter) = await RunCerner(save);

        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                             It.Is<TransientException>(ex => ex.InnerException == save),
                             It.IsAny<string>()),
                         Times.Once);
        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                              It.IsAny<Exception>(),
                              It.IsAny<string>()),
                          Times.Never);
    }

    [Fact]
    public async Task Cerner_NetworkMessageWithAnUnlistedNumber_GoesToRetry()
    {
        var sql = Sql(9999, 14, ConnectionMessage);

        var (transient, _) = await RunCerner(sql);

        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                             It.IsAny<TransientException>(),
                             It.IsAny<string>()),
                         Times.Once);
    }

    [Fact]
    public async Task Cerner_UniqueConstraint_GoesToError()
    {
        var sql = Sql(2627, 14, "Violation of UNIQUE KEY constraint 'PK_PatientEncounter'.");

        var (transient, deadLetter) = await RunCerner(sql);

        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                              It.Is<DeadLetterException>(ex => ex.Message.Contains("UNIQUE KEY", StringComparison.Ordinal)),
                              It.IsAny<string>()),
                          Times.Once);
        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                             It.IsAny<Exception>(),
                             It.IsAny<string>()),
                         Times.Never);
    }

    [Fact]
    public async Task Cerner_MissingPayload_GoesToError()
    {
        var (transient, deadLetter) = await RunCerner(exception: null, value: null);

        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                              It.Is<DeadLetterException>(ex => ex.Message.Contains("value segment missing", StringComparison.Ordinal)),
                              It.IsAny<string>()),
                          Times.Once);
        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(),
                             It.IsAny<Exception>(),
                             It.IsAny<string>()),
                         Times.Never);
    }

    [Fact]
    public async Task Adt_ConnectionFailure_GoesToRetry_AndConstraintGoesToError()
    {
        var connection = Sql(35, 20, ConnectionMessage);
        var (connectionTransient, connectionDeadLetter) = await RunAdt(connection);
        connectionTransient.Verify(handler => handler.HandleException(
                                       It.IsAny<ConsumeResult<string, ADTAcquired>>(),
                                       It.IsAny<TransientException>(),
                                       "facility-a"),
                                   Times.Once);
        connectionDeadLetter.Verify(handler => handler.HandleException(
                                        It.IsAny<ConsumeResult<string, ADTAcquired>>(),
                                        It.IsAny<Exception>(),
                                        It.IsAny<string>()),
                                    Times.Never);

        var constraint = Sql(2627, 14, "Violation of UNIQUE KEY constraint 'PK_PatientEncounter'.");
        var (constraintTransient, constraintDeadLetter) = await RunAdt(constraint);
        constraintDeadLetter.Verify(handler => handler.HandleException(
                                        It.IsAny<ConsumeResult<string, ADTAcquired>>(),
                                        It.Is<DeadLetterException>(ex => ex.Message.Contains("UNIQUE KEY", StringComparison.Ordinal)),
                                        "facility-a"),
                                    Times.Once);
        constraintTransient.Verify(handler => handler.HandleException(
                                       It.IsAny<ConsumeResult<string, ADTAcquired>>(),
                                       It.IsAny<Exception>(),
                                       It.IsAny<string>()),
                                   Times.Never);
    }

    [Fact]
    public async Task Adt_KafkaProduceFailure_GoesToRetry()
    {
        var kafka = new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone"));

        var (transient, deadLetter) = await RunAdt(kafka);

        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, ADTAcquired>>(),
                             It.IsAny<TransientException>(),
                             "facility-a"),
                         Times.Once);
        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, ADTAcquired>>(),
                              It.IsAny<Exception>(),
                              It.IsAny<string>()),
                          Times.Never);
    }

    [Fact]
    public async Task PatientLists_ConnectionFailureGoesToRetry_AndConstraintGoesToError()
    {
        var connection = Sql(35, 11, "A transport-level error has occurred when receiving results from the server.");
        var (connectionTransient, connectionDeadLetter) = await RunPatientLists(connection);
        connectionTransient.Verify(handler => handler.HandleException(
                                       It.IsAny<ConsumeResult<string, PatientListMessage>>(),
                                       It.IsAny<TransientException>(),
                                       "facility-a"),
                                   Times.Once);
        connectionDeadLetter.Verify(handler => handler.HandleException(
                                        It.IsAny<ConsumeResult<string, PatientListMessage>>(),
                                        It.IsAny<Exception>(),
                                        It.IsAny<string>()),
                                    Times.Never);

        var constraint = Sql(2601, 14, "Cannot insert duplicate key row in object 'PatientEncounter'.");
        var (constraintTransient, constraintDeadLetter) = await RunPatientLists(constraint);
        constraintDeadLetter.Verify(handler => handler.HandleException(
                                        It.IsAny<ConsumeResult<string, PatientListMessage>>(),
                                        It.Is<DeadLetterException>(ex => ex.InnerException == constraint),
                                        "facility-a"),
                                    Times.Once);
        constraintTransient.Verify(handler => handler.HandleException(
                                       It.IsAny<ConsumeResult<string, PatientListMessage>>(),
                                       It.IsAny<Exception>(),
                                       It.IsAny<string>()),
                                   Times.Never);
    }

    [Fact]
    public async Task PatientLists_NonDatabaseFailure_StaysOnTheRetryPath()
    {
        var (transient, deadLetter) = await RunPatientLists(new InvalidOperationException("census config missing"));

        transient.Verify(handler => handler.HandleException(
                             It.IsAny<ConsumeResult<string, PatientListMessage>>(),
                             It.IsAny<TransientException>(),
                             "facility-a"),
                         Times.Once);
        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, PatientListMessage>>(),
                              It.IsAny<Exception>(),
                              It.IsAny<string>()),
                          Times.Never);
    }

    [Fact]
    public async Task RetryListener_DatabaseConnectionFailure_StaysUncommittedAndPauses()
    {
        var sql = Sql(35, 11, ConnectionMessage);
        var outage = new JobPersistenceException(
            "Failed to obtain DB connection from data source 'default': " + sql.Message,
            sql);

        var (consumer, deadLetter) = await RunRetryListener(outage);

        consumer.Verify(mock => mock.Commit(It.IsAny<ConsumeResult<string, string>>()), Times.Never);
        consumer.Verify(mock => mock.Seek(It.Is<TopicPartitionOffset>(offset => offset.Offset == 4)), Times.Once);
        consumer.Verify(mock => mock.Pause(It.Is<IEnumerable<TopicPartition>>(partitions => partitions.Count() == 1)), Times.Once);
        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, string>>(),
                              It.IsAny<Exception>(),
                              It.IsAny<string>()),
                          Times.Never);
    }

    [Fact]
    public async Task RetryListener_PermanentDatabaseFailure_IsCommitted()
    {
        var sql = Sql(2627, 14, "Violation of UNIQUE KEY constraint 'PK_PatientEncounter'.");

        var (consumer, deadLetter) = await RunRetryListener(sql);

        consumer.Verify(mock => mock.Commit(It.IsAny<ConsumeResult<string, string>>()), Times.Once);
        consumer.Verify(mock => mock.Seek(It.IsAny<TopicPartitionOffset>()), Times.Never);
        consumer.Verify(mock => mock.Pause(It.IsAny<IEnumerable<TopicPartition>>()), Times.Never);
        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, string>>(),
                              It.IsAny<Exception>(),
                              It.IsAny<string>()),
                          Times.Never);
    }

    [Fact]
    public void ShippedAppsettings_BindsConsumerRetryDurations()
    {
        var path = CensusAppsettingsPath();
        var settings = new ConfigurationBuilder()
            .AddJsonFile(path, optional: false)
            .Build()
            .GetSection(nameof(ConsumerSettings))
            .Get<ConsumerSettings>();

        Assert.NotNull(settings);
        Assert.Equal(["PT20S", "PT60S", "PT120S"], settings.ConsumerRetryDuration);
        Assert.False(settings.DisableRetryConsumer);
        Assert.False(settings.DisableConsumer);
        Assert.All(settings.ConsumerRetryDuration, duration =>
            Assert.True(XmlConvert.ToTimeSpan(duration) > TimeSpan.Zero));
    }

    private static async Task<(Mock<ITransientExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired>> Transient,
                               Mock<IDeadLetterExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired>> DeadLetter)>
        RunCerner(Exception? exception, CernerPatientsAcquired? value = null)
    {
        if (exception != null)
        {
            value ??= new CernerPatientsAcquired { PatientEncounters = [] };
        }

        using var consumer = new ScriptedConsumer<string, CernerPatientsAcquired>();
        consumer.ThenReturn(Record("CernerPatientsAcquired", value));
        var transient = new Mock<ITransientExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired>>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired>>();
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(), It.IsAny<DeadLetterException>(), It.IsAny<string>())).Returns(true);
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>(), It.IsAny<Exception>(), It.IsAny<string>())).Returns(true);
        var cerner = new Mock<ICernerListService>();
        cerner
            .Setup(service => service.ProcessDischarges(It.IsAny<string>(), It.IsAny<CernerPatientsAcquired>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception ?? new InvalidOperationException("not used"));

        var listener = new CernerPatientsAcquiredListener(
            Factory(consumer),
            new CapturingLogger<PatientListsAcquiredListener>(),
            deadLetter.Object,
            transient.Object,
            ScopeFor(cerner.Object),
            Mock.Of<IEventProducerService<PatientEvent>>());

        await consumer.RunAsync(listener);
        consumer.Mock.Verify(mock => mock.Commit(It.IsAny<ConsumeResult<string, CernerPatientsAcquired>>()), Times.Once);
        return (transient, deadLetter);
    }

    private static async Task<(Mock<ITransientExceptionHandler<ADTAcquiredListener, string, ADTAcquired>> Transient,
                               Mock<IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired>> DeadLetter)>
        RunAdt(Exception exception)
    {
        using var consumer = new ScriptedConsumer<string, ADTAcquired>();
        consumer.ThenReturn(Record("ADTAcquired", new ADTAcquired()));
        var transient = new Mock<ITransientExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>();
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, ADTAcquired>>(), It.IsAny<DeadLetterException>(), It.IsAny<string>())).Returns(true);
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, ADTAcquired>>(), It.IsAny<Exception>(), It.IsAny<string>())).Returns(true);
        var adt = new Mock<IAdtEventService>();
        adt
            .Setup(service => service.ProcessEvents(It.IsAny<string>(), It.IsAny<ADTAcquired>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var listener = new ADTAcquiredListener(
            Factory(consumer),
            new CapturingLogger<ADTAcquiredListener>(),
            deadLetter.Object,
            transient.Object,
            ScopeFor(adt.Object),
            Mock.Of<IEventProducerService<PatientEvent>>());

        await consumer.RunAsync(listener);
        consumer.Mock.Verify(mock => mock.Commit(It.IsAny<ConsumeResult<string, ADTAcquired>>()), Times.Once);
        return (transient, deadLetter);
    }

    private static async Task<(Mock<ITransientExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage>> Transient,
                               Mock<IDeadLetterExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage>> DeadLetter)>
        RunPatientLists(Exception exception)
    {
        using var consumer = new ScriptedConsumer<string, PatientListMessage>();
        consumer.ThenReturn(Record("PatientListsAcquired", new PatientListMessage()));
        var transient = new Mock<ITransientExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage>>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage>>();
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, PatientListMessage>>(), It.IsAny<DeadLetterException>(), It.IsAny<string>())).Returns(true);
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, PatientListMessage>>(), It.IsAny<Exception>(), It.IsAny<string>())).Returns(true);
        var lists = new Mock<IPatientListService>();
        lists
            .Setup(service => service.ProcessLists(It.IsAny<string>(), It.IsAny<List<PatientListItem>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        var listener = new PatientListsAcquiredListener(
            new CapturingLogger<PatientListsAcquiredListener>(),
            Factory(consumer),
            Mock.Of<IProducer<string, object>>(),
            deadLetter.Object,
            transient.Object,
            ScopeFor(lists.Object),
            Mock.Of<IEventProducerService<PatientEvent>>());

        await consumer.RunAsync(listener);
        consumer.Mock.Verify(mock => mock.Commit(It.IsAny<ConsumeResult<string, PatientListMessage>>()), Times.Once);
        return (transient, deadLetter);
    }

    private static async Task<(Mock<IConsumer<string, string>> Consumer,
                               Mock<IDeadLetterExceptionHandler<RetryListener, string, string>> DeadLetter)>
        RunRetryListener(Exception schedulerFailure)
    {
        using var scripted = new ScriptedConsumer<string, string>();
        var topic = "CernerPatientsAcquired-Retry";
        scripted.ThenReturn(new ConsumeResult<string, string>
        {
            TopicPartitionOffset = new TopicPartitionOffset(topic, 0, 4),
            Message = new Message<string, string>
            {
                Key = "facility-a",
                Value = "{}",
                Headers = new Headers
                {
                    { KafkaConstants.HeaderConstants.ExceptionService, Encoding.UTF8.GetBytes("Census") },
                    { KafkaConstants.HeaderConstants.RetryCount, Encoding.UTF8.GetBytes("1") }
                }
            }
        });
        scripted.Mock.Setup(mock => mock.Assignment).Returns([]);

        var scheduler = new Mock<IScheduler>();
        scheduler
            .Setup(schedule => schedule.AddJob(It.IsAny<IJobDetail>(), true, It.IsAny<CancellationToken>()))
            .ThrowsAsync(schedulerFailure);
        var schedulerFactory = new Mock<ISchedulerFactory>();
        schedulerFactory
            .Setup(factory => factory.GetScheduler(It.IsAny<CancellationToken>()))
            .ReturnsAsync(scheduler.Object);

        var deadLetter = new Mock<IDeadLetterExceptionHandler<RetryListener, string, string>>();
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, string>>(), It.IsAny<DeadLetterException>(), It.IsAny<string>())).Returns(true);
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, string>>(), It.IsAny<Exception>(), It.IsAny<string>())).Returns(true);
        var listener = new RetryListener(
            NullLogger<RetryListener>.Instance,
            Factory(scripted),
            schedulerFactory.Object,
            Options.Create(new ConsumerSettings
            {
                ConsumerRetryDuration = ["PT1S", "PT60S", "PT120S"],
                DisableRetryConsumer = false,
                DisableConsumer = false
            }),
            new RetryModelFactory(),
            deadLetter.Object,
            new RetryListenerSettings("Census", [topic]),
            new ServiceInformation { ServiceConfigName = "Census" },
            ScopeFor(new object()));

        await scripted.RunAsync(listener);
        return (scripted.Mock, deadLetter);
    }

    private static ConsumeResult<string, TValue> Record<TValue>(string topic, TValue? value)
    {
        return new ConsumeResult<string, TValue>
        {
            TopicPartitionOffset = new TopicPartitionOffset(topic, 0, 3),
            Message = new Message<string, TValue>
            {
                Key = "facility-a",
                Value = value!,
                Headers = new Headers()
            }
        };
    }

    private static IServiceScopeFactory ScopeFor<TService>(TService service)
        where TService : class
    {
        var provider = new Mock<IServiceProvider>();
        provider.Setup(serviceProvider => serviceProvider.GetService(typeof(TService))).Returns(service);
        var scope = new Mock<IServiceScope>();
        scope.Setup(serviceScope => serviceScope.ServiceProvider).Returns(provider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory.Setup(scopeFactory => scopeFactory.CreateScope()).Returns(scope.Object);
        return factory.Object;
    }

    private static IKafkaConsumerFactory<string, TValue> Factory<TValue>(ScriptedConsumer<string, TValue> consumer)
    {
        var factory = new Mock<IKafkaConsumerFactory<string, TValue>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<string>>(),
                                               It.IsAny<IDeserializer<TValue>>()))
            .Returns(consumer.Mock.Object);
        return factory.Object;
    }

    private static SqlException Sql(int number, byte errorClass, string message)
    {
        var errorConstructor = typeof(SqlError).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int), typeof(Exception)],
            modifiers: null);
        Assert.NotNull(errorConstructor);

        var error = errorConstructor!.Invoke(
        [
            number, (byte)1, errorClass, "server", message, string.Empty, 1, null
        ]);

        var errors = Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true);
        Assert.NotNull(errors);
        var add = typeof(SqlErrorCollection).GetMethod(
            "Add",
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [typeof(SqlError)],
            modifiers: null);
        Assert.NotNull(add);
        add!.Invoke(errors, [error]);

        var create = typeof(SqlException).GetMethod(
            "CreateException",
            BindingFlags.Static | BindingFlags.NonPublic,
            binder: null,
            [typeof(SqlErrorCollection), typeof(string)],
            modifiers: null);
        Assert.NotNull(create);

        var sql = (SqlException)create!.Invoke(null, [errors, "15.0.2000.5"])!;
        Assert.Equal(number, sql.Number);
        Assert.Equal(errorClass, sql.Class);
        return sql;
    }

    private static string CensusAppsettingsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "DotNet", "Census", "appsettings.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Census appsettings.json was not found from the test output directory.");
    }
}
