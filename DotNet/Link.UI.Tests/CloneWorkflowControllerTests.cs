using System.Reflection;
using Automation.UI.Models;
using Automation.UI.Services;
using Automation.UI.Services.Persistence;
using FluentAssertions;
using LantanaGroup.Link.Automation.Link.Configuration;
using Link.UI.Controllers;
using Link.UI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Xunit;

namespace Link.UI.Tests;

/// <summary>
/// Cloning in Measures, Patient Configurations, Query Plans, Scenarios and Normalizations uses the same
/// copy numbering as Facility Templates: the next free "Name (Copy N)" for the source's base name.
/// </summary>
public class CloneWorkflowControllerTests
{
    private static readonly string[] ExistingNames =
        ["Base", "base (copy)", "Base (Copy 2)", "Base (Copy) (Copy)", "Other"];

    public static TheoryData<string, string> CloneCases => new()
    {
        { "Base", "Base (Copy 3)" },
        { "base (copy)", "base (Copy 3)" },
        { "Base (Copy 2)", "Base (Copy 3)" },
        { "Base (Copy) (Copy)", "Base (Copy 3)" },
        { "Other", "Other (Copy)" }
    };

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task Measures_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new MeasureTemplate { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = Store<IMeasureTemplateStore, MeasureTemplate>(items, m => m.Id);
        var sut = Ready(p => new MeasuresController(Engine(), p), (typeof(IMeasureTemplateStore), store));

        var result = await sut.CloneInline(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task PatientConfigurations_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new PatientConfiguration { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = Store<IPatientConfigurationStore, PatientConfiguration>(items, m => m.Id);
        var sut = Ready(p => new PatientConfigurationsController(Engine(), p),
            (typeof(IPatientConfigurationStore), store),
            (typeof(IGenerationCatalogStore), Stub.Create<IGenerationCatalogStore>(new())),
            (typeof(ITerminologyCodeLookup), Stub.Create<ITerminologyCodeLookup>(new())));

        var result = await sut.CloneInline(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task QueryPlans_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new QueryPlanTemplate { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = Store<IQueryPlanTemplateStore, QueryPlanTemplate>(items, m => m.Id);
        var sut = Ready(p => new QueryPlansController(Engine(), p), (typeof(IQueryPlanTemplateStore), store));

        var result = await sut.CloneInline(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task Scenarios_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new TestScenarioDefinition { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = Store<IScenarioStore, TestScenarioDefinition>(items, m => m.Id);
        var options = Options.Create(new AutomationConfig());
        var sut = Ready(p => new ScenariosController(Engine(), p, NullLogger<ScenariosController>.Instance),
            (typeof(IScenarioStore), store),
            (typeof(IQueryPlanTemplateStore), Stub.Create<IQueryPlanTemplateStore>(new())),
            (typeof(INormalizationStore), Stub.Create<INormalizationStore>(new())),
            (typeof(IOrganizationResourceMapTemplateStore), Stub.Create<IOrganizationResourceMapTemplateStore>(new())),
            (typeof(IPatientConfigurationStore), Stub.Create<IPatientConfigurationStore>(new())),
            (typeof(IMeasureTemplateStore), Stub.Create<IMeasureTemplateStore>(new())),
            (typeof(IFacilityTemplateStore), Stub.Create<IFacilityTemplateStore>(new())),
            (typeof(IOptions<AutomationConfig>), options),
            (typeof(IMongoDatabase), Stub.Create<IMongoDatabase>(new() { ["GetCollection"] = _ => null })),
            (typeof(IImportedBundleContentStore), Stub.Create<IImportedBundleContentStore>(new())),
            (typeof(PatientReplacementManager), new PatientReplacementManager(options, NullLogger<PatientReplacementManager>.Instance)));

        var result = await sut.CloneInline(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task Normalization_operations_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new NormalizationOperationDefinition { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = NormalizationStore(operations: items);
        var sut = Ready(p => new NormalizationsController(Engine(), p), (typeof(INormalizationStore), store));

        var result = await sut.CloneOperation(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task Normalization_sequences_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new NormalizationSequenceDefinition { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = NormalizationStore(sequences: items);
        var sut = Ready(p => new NormalizationsController(Engine(), p), (typeof(INormalizationStore), store));

        var result = await sut.CloneSequence(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    [Theory]
    [MemberData(nameof(CloneCases))]
    public async Task Normalization_suites_clone_uses_the_next_copy_number_for_the_base_name(string sourceName, string expected)
    {
        var items = ExistingNames.Select(n => new NormalizationSuiteDefinition { Id = Guid.NewGuid(), Name = n }).ToList();
        var store = NormalizationStore(suites: items);
        var sut = Ready(p => new NormalizationsController(Engine(), p), (typeof(INormalizationStore), store));

        var result = await sut.CloneSuite(new IdRequest { Id = IdOf(items, m => m.Id, m => m.Name, sourceName) }, CancellationToken.None);

        result.Should().BeOfType<JsonResult>();
        AssertCloned(items, m => m.Name, expected);
    }

    private static LinkAutomationEngineStatus Engine() => new() { Ready = true };

    private static Guid IdOf<T>(List<T> items, Func<T, Guid> id, Func<T, string> name, string sourceName) =>
        id(items.Single(i => name(i) == sourceName));

    private static void AssertCloned<T>(List<T> items, Func<T, string> name, string expected)
    {
        items.Should().HaveCount(ExistingNames.Length + 1);
        items.Count(i => name(i) == expected).Should().Be(1);
    }

    private static TController Ready<TController>(Func<IServiceProvider, TController> factory, params (Type Type, object Instance)[] services)
        where TController : Controller
    {
        var collection = new ServiceCollection();
        foreach (var (type, instance) in services)
            collection.AddSingleton(type, instance);
        var provider = collection.BuildServiceProvider();
        var sut = factory(provider);
        var http = new DefaultHttpContext { RequestServices = provider };
        sut.ControllerContext = new ControllerContext { HttpContext = http };
        var context = new ActionExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            sut);
        sut.OnActionExecuting(context);
        context.Result.Should().BeNull();
        return sut;
    }

    private static TStore Store<TStore, TItem>(List<TItem> items, Func<TItem, Guid> id)
        where TStore : class
    {
        return Stub.Create<TStore>(new()
        {
            ["GetAllAsync"] = _ => Task.FromResult(items.ToList()),
            ["GetByIdAsync"] = args => Task.FromResult(items.FirstOrDefault(i => id(i) == (Guid)args![0]!)),
            ["UpsertAsync"] = args =>
            {
                var item = (TItem)args![0]!;
                items.RemoveAll(i => id(i) == id(item));
                items.Add(item);
                return Task.CompletedTask;
            }
        });
    }

    private static INormalizationStore NormalizationStore(
        List<NormalizationOperationDefinition>? operations = null,
        List<NormalizationSequenceDefinition>? sequences = null,
        List<NormalizationSuiteDefinition>? suites = null)
    {
        operations ??= [];
        sequences ??= [];
        suites ??= [];
        return Stub.Create<INormalizationStore>(new()
        {
            ["GetAllOperationsAsync"] = _ => Task.FromResult(operations.ToList()),
            ["GetOperationByIdAsync"] = args => Task.FromResult(operations.FirstOrDefault(o => o.Id == (Guid)args![0]!)),
            ["UpsertOperationAsync"] = args => { Upsert(operations, (NormalizationOperationDefinition)args![0]!, o => o.Id); return Task.CompletedTask; },
            ["GetAllSequencesAsync"] = _ => Task.FromResult(sequences.ToList()),
            ["GetSequenceByIdAsync"] = args => Task.FromResult(sequences.FirstOrDefault(s => s.Id == (Guid)args![0]!)),
            ["UpsertSequenceAsync"] = args => { Upsert(sequences, (NormalizationSequenceDefinition)args![0]!, s => s.Id); return Task.CompletedTask; },
            ["GetAllSuitesAsync"] = _ => Task.FromResult(suites.ToList()),
            ["GetSuiteByIdAsync"] = args => Task.FromResult(suites.FirstOrDefault(s => s.Id == (Guid)args![0]!)),
            ["UpsertSuiteAsync"] = args => { Upsert(suites, (NormalizationSuiteDefinition)args![0]!, s => s.Id); return Task.CompletedTask; }
        });
    }

    private static void Upsert<T>(List<T> items, T item, Func<T, Guid> id)
    {
        items.RemoveAll(i => id(i) == id(item));
        items.Add(item);
    }

    public class Stub : DispatchProxy
    {
        public Dictionary<string, Func<object?[]?, object?>> Methods { get; set; } = new(StringComparer.Ordinal);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is not null && Methods.TryGetValue(targetMethod.Name, out var method))
                return method(args);
            throw new NotSupportedException(targetMethod?.Name);
        }

        public static T Create<T>(Dictionary<string, Func<object?[]?, object?>> methods) where T : class
        {
            var created = DispatchProxy.Create<T, Stub>();
            ((Stub)(object)created).Methods = methods;
            return created;
        }
    }
}
