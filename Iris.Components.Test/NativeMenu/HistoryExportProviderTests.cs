using Bunit;
using FluentAssertions;
using Iris.Components.History;
using Iris.Components.NativeMenu.Commands;
using Iris.Components.NativeMenu.Consumers;
using Iris.Contracts.Audit.Models;
using Microsoft.Extensions.DependencyInjection;
using Mythetech.Framework.Infrastructure.Files;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;

namespace Iris.Components.Test.NativeMenu;

public class HistoryExportProviderTests : IrisTestContext
{
    private readonly List<AuditRecord> _stored = [];
    private readonly IFileSaveService _files = Substitute.For<IFileSaveService>();
    private readonly HistoryState _state;

    public HistoryExportProviderTests()
    {
        var service = Substitute.For<IHistoryService>();
        service.GetUserHistoryAsync(Arg.Any<int>(), Arg.Any<int>())
            .Returns(call => _stored.Take(call.ArgAt<int>(1)).ToList());
        _state = new HistoryState(service);

        _files.PromptFileSaveAsync("iris-history-export", "json").ReturnsForAnyArgs("/tmp/export.json");

        Services.AddMessageBus(typeof(HistoryExportProviderTests).Assembly);
        Services.AddSingleton(service);
        Services.AddSingleton(_state);
        Services.AddSingleton(_files);
    }

    private static AuditRecord Record(string target) => new() { Action = "MessageSent", Target = target };

    private async Task<string> ExportAsync()
    {
        Render<HistoryExportProvider>();
        await Services.GetRequiredService<IMessageBus>().PublishAsync(new ExportHistoryAsJson());

        return (string)_files.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IFileSaveService.SaveFileAsync)).GetArguments()[1]!;
    }

    [Fact(DisplayName = "An export includes messages sent after the history was first shown")]
    public async Task Export_includes_recent_messages()
    {
        _stored.Add(Record("before"));
        await _state.GetUserHistoryAsync();
        _stored.Add(Record("after"));

        (await ExportAsync()).Should().Contain("before").And.Contain("after");
    }

    [Fact(DisplayName = "An export is not cut off at the number of rows the history page shows")]
    public async Task Export_has_no_row_limit()
    {
        _stored.AddRange(Enumerable.Range(0, HistoryState.DefaultPageSize + 1).Select(i => Record($"queue-{i}")));

        (await ExportAsync()).Should().Contain($"queue-{HistoryState.DefaultPageSize}");
    }
}
