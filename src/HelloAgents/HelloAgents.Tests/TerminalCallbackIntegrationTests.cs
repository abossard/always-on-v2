using System.Net;
using System.Net.Http.Json;
using HelloAgents.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Hosting;

namespace HelloAgents.Tests;

public class TerminalCallbackIntegrationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [NotInParallel]
    [Timeout(90_000)]
    public async Task FailedCallbacksRetryAndReleaseSerialExecution(bool failAfterDelivery, CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var failures = new CallbackFailures(failAfterDelivery);
        builder.Services.AddSingleton(failures);
        builder.Services.AddSingleton<DeploymentRegistry>();
        builder.Services.AddScoped<GroupLifecycleService>();
        builder.Services.AddScoped<OrchestratorService>();
        builder.UseOrleans(silo =>
        {
            silo.UseLocalhostClustering();
            silo.AddMemoryGrainStorage("Default");
            silo.AddMemoryGrainStorage("PubSubStore");
            silo.AddMemoryStreams("ChatMessages");
            silo.AddIncomingGrainCallFilter(failures);
        });

        await using var app = builder.Build();
        app.MapAllEndpoints();
        app.MapWorkflowEndpoints();
        await app.StartAsync(cancellationToken);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var api = new HelloAgentsApi(client);

        var group = await api.CreateGroup("Callback retry", "serial HITL");
        var workflow = new WorkflowDefinition
        {
            Id = "retry",
            Name = "Retry",
            Nodes = [new WorkflowNode { Id = "approval", Type = "hitl" }],
            Edges = [],
            Triggers = [new WorkflowTrigger { Type = "user-message" }],
            Concurrency = "serial"
        };
        (await api.SetWorkflow(group.Id, workflow)).EnsureSuccessStatusCode();
        (await api.SendMessage(group.Id, "User", "first")).EnsureSuccessStatusCode();

        await Assert.That(async () => (await api.GetExecutions(group.Id))?.Active.Length == 1)
            .Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(15));
        var firstId = (await api.GetExecutions(group.Id))!.Active[0].ExecutionId;
        (await api.SendMessage(group.Id, "User", "second")).EnsureSuccessStatusCode();

        await SubmitWhenReady(api, group.Id, "approved", cancellationToken);

        await Assert.That(async () =>
        {
            var executions = await api.GetExecutions(group.Id);
            return executions is not null && executions.History.Any(e => e.ExecutionId == firstId)
                && executions.Active.Length == 1 && executions.Active[0].ExecutionId != firstId
                && failures.NodeAttempts >= 2 && failures.GroupAttempts >= 2;
        }).Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(35));

        var first = await client.GetFromJsonAsync<WorkflowExecutionView>(
            $"/api/groups/{group.Id}/executions/{firstId}", cancellationToken);
        await Assert.That(first!.Completed).IsTrue();
        await Assert.That(first.NodeStates["approval"].Result).IsEqualTo("approved");

        var grains = app.Services.GetRequiredService<IGrainFactory>();
        await grains.GetGrain<IChatGroupGrain>(group.Id).OnExecutionCompletedAsync(firstId);
        var afterDuplicate = await api.GetExecutions(group.Id);
        await Assert.That(afterDuplicate!.History.Count(e => e.ExecutionId == firstId)).IsEqualTo(1);
        await Assert.That(afterDuplicate.Active.Length).IsEqualTo(1);

        await SubmitWhenReady(api, group.Id, "approved again", cancellationToken);
        await Assert.That(async () => (await api.GetExecutions(group.Id))?.History.Length == 2)
            .Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(15));
        await Assert.That(failures.NodeFailures).IsEqualTo(1);
        await Assert.That(failures.GroupFailures).IsEqualTo(1);

        failures.ResetGroup();
        var failedGroup = await api.CreateGroup("Failed workflow callback", "terminal failure");
        var failedWorkflow = workflow with
        {
            Nodes = [new WorkflowNode { Id = "unsupported", Type = "unsupported" }]
        };
        (await api.SetWorkflow(failedGroup.Id, failedWorkflow)).EnsureSuccessStatusCode();
        (await api.SendMessage(failedGroup.Id, "User", "fail")).EnsureSuccessStatusCode();
        await Assert.That(async () =>
        {
            var executions = await api.GetExecutions(failedGroup.Id);
            return executions is not null && executions.History.Length == 1
                && executions.Active.Length == 0 && failures.GroupAttempts >= 2;
        }).Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(20));
        var failedExecution = await api.GetWorkflowExecution(failedGroup.Id);
        await Assert.That(failedExecution!.Completed).IsTrue();
        await Assert.That(failedExecution.NodeStates["unsupported"].Status).IsEqualTo("failed");
    }

    private static async Task SubmitWhenReady(HelloAgentsApi api, string groupId, string response, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        do
        {
            using var result = await api.SubmitHitlResponse(groupId, "approval", response);
            if (result.StatusCode == HttpStatusCode.OK)
                return;
            await Task.Delay(100, cancellationToken);
        } while (DateTimeOffset.UtcNow < deadline);
        throw new TimeoutException("HITL executor did not start.");
    }

    private sealed class CallbackFailures(bool failAfterDelivery) : IIncomingGrainCallFilter
    {
        private int _nodeFailures;
        private int _groupFailures;
        private int _nodeAttempts;
        private int _groupAttempts;
        public int NodeFailures => _nodeFailures;
        public int GroupFailures => _groupFailures;
        public int NodeAttempts => _nodeAttempts;
        public int GroupAttempts => _groupAttempts;

        public void ResetGroup()
        {
            Interlocked.Exchange(ref _groupFailures, 0);
            Interlocked.Exchange(ref _groupAttempts, 0);
        }

        public async Task Invoke(IIncomingGrainCallContext context)
        {
            var node = context.InterfaceMethod.Name == nameof(IWorkflowExecutionGrain.OnNodeCompletedAsync);
            var group = context.InterfaceMethod.Name == nameof(IChatGroupGrain.OnExecutionCompletedAsync);
            if (node) Interlocked.Increment(ref _nodeAttempts);
            if (group) Interlocked.Increment(ref _groupAttempts);
            var fail = node && Interlocked.CompareExchange(ref _nodeFailures, 1, 0) == 0
                || group && Interlocked.CompareExchange(ref _groupFailures, 1, 0) == 0;
            if (fail && !failAfterDelivery)
                throw new InvalidOperationException("Injected callback failure before delivery");
            await context.Invoke();
            if (fail)
                throw new InvalidOperationException("Injected callback failure after delivery");
        }
    }
}
