using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HelloAgents.Api;

namespace HelloAgents.Tests;

public abstract class WorkflowTests(HttpClient client)
{
    private readonly HelloAgentsApi _api = new(client);

    [Test]
    [Timeout(120_000)]
    public async Task HitlResponseIsBoundToExecutionAndGroup(CancellationToken cancellationToken)
    {
        var group = await _api.CreateGroup("HITL ownership");
        var other = await _api.CreateGroup("Other group");
        var workflow = new WorkflowDefinition
        {
            Id = "hitl-ownership",
            Name = "HITL ownership",
            Nodes =
            [
                new WorkflowNode { Id = "__input__", Type = "tool", ToolName = "calculator", Config = new() { ["input"] = "2+2" } },
                new WorkflowNode { Id = "review", Type = "hitl", Config = new() { ["prompt"] = "Review" } },
            ],
            Edges = [new WorkflowEdge { FromNodeId = "__input__", ToNodeId = "review" }]
        };
        (await _api.SetWorkflow(group.Id, workflow)).EnsureSuccessStatusCode();

        async Task<string> StartAsync()
        {
            using var response = await _api.StartWorkflow(group.Id, null);
            response.EnsureSuccessStatusCode();
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
            return body!.RootElement.GetProperty("executionId").GetString()!;
        }

        var first = await StartAsync();
        await Assert.That(async () => (await _api.GetGroup(group.Id)).Messages.Any(m => m.Hitl?.ExecutionId == first))
            .Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(30));
        var second = await StartAsync();
        await Assert.That(async () => (await _api.GetGroup(group.Id)).Messages.Any(m => m.Hitl?.ExecutionId == second))
            .Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(30));

        var messages = (await _api.GetGroup(group.Id)).Messages.Where(m => m.Hitl is not null).ToArray();
        await Assert.That(messages.Single(m => m.Hitl!.ExecutionId == first).GroupId).IsEqualTo(group.Id);
        await Assert.That(messages.Single(m => m.Hitl!.ExecutionId == first).Hitl!.NodeId).IsEqualTo("review");
        await Assert.That(messages.Single(m => m.Hitl!.ExecutionId == first).Hitl!.PredecessorNodeIds).Contains("__input__");

        var wrongRead = await client.GetAsync(new Uri(Routes.GroupExecutionDetail(other.Id, first), UriKind.Relative), cancellationToken);
        await Assert.That(wrongRead.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        var wrongSubmit = await client.PostAsJsonAsync($"/api/groups/{other.Id}/executions/{first}/hitl/review", new HitlResponseRequest("wrong"), cancellationToken);
        await Assert.That(wrongSubmit.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        var missingRead = await client.GetAsync(new Uri(Routes.GroupExecutionDetail(group.Id, "missing"), UriKind.Relative), cancellationToken);
        await Assert.That(missingRead.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        var ambiguous = await _api.SubmitHitlResponse(group.Id, "review", "ambiguous");
        await Assert.That(ambiguous.StatusCode).IsEqualTo(HttpStatusCode.Conflict);

        var submit = await client.PostAsJsonAsync($"/api/groups/{group.Id}/executions/{first}/hitl/review", new HitlResponseRequest("first"), cancellationToken);
        await Assert.That(submit.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(async () =>
        {
            var view = await client.GetFromJsonAsync<WorkflowExecutionView>(Routes.GroupExecutionDetail(group.Id, first), cancellationToken);
            return view?.NodeStates["review"].Result == "first";
        }).Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(30));
        var secondView = await client.GetFromJsonAsync<WorkflowExecutionView>(Routes.GroupExecutionDetail(group.Id, second), cancellationToken);
        await Assert.That(secondView!.NodeStates["review"].Status).IsEqualTo("awaiting_hitl");
        await Assert.That(async () => (await _api.GetExecutions(group.Id))!.Active.Length)
            .Eventually(assert => assert.IsEqualTo(1), timeout: TimeSpan.FromSeconds(30));
        var legacy = await _api.SubmitHitlResponse(group.Id, "review", "second");
        await Assert.That(legacy.StatusCode).IsEqualTo(HttpStatusCode.OK);

        var third = await StartAsync();
        await Assert.That(async () => (await _api.GetGroup(group.Id)).Messages.Any(m => m.Hitl?.ExecutionId == third))
            .Eventually(assert => assert.IsTrue(), timeout: TimeSpan.FromSeconds(30));
        await _api.DeleteGroup(group.Id);
        var deletedSubmit = await client.PostAsJsonAsync($"/api/groups/{group.Id}/executions/{third}/hitl/review", new HitlResponseRequest("deleted"), cancellationToken);
        await Assert.That(deletedSubmit.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    [Timeout(120_000)]
    public async Task JokeAnalysisWorkflowReachesHitlAndCompletes(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 1. Group with two agents
        var group = await _api.CreateGroup("Joke Workflow", "joke pipeline");
        var joker = await _api.CreateAgent("Joker", "You tell concise jokes.", "🤡");
        var critic = await _api.CreateAgent("Critic", "You critique jokes briefly.", "🧐");
        await _api.AddAgentToGroup(group.Id, joker.Id);
        await _api.AddAgentToGroup(group.Id, critic.Id);

        // 2. Define workflow: joker → critic → hitl
        var workflow = new WorkflowDefinition
        {
            Id = "wf-joke",
            Name = "Joke Analysis",
            Nodes =
            [
                new WorkflowNode { Id = "joker",  Type = "agent", AgentId = joker.Id },
                new WorkflowNode { Id = "critic", Type = "agent", AgentId = critic.Id },
                new WorkflowNode
                {
                    Id = "hitl",
                    Type = "hitl",
                    Config = new Dictionary<string, string> { ["prompt"] = "Rate the joke (1-5 stars)" }
                },
            ],
            Edges =
            [
                new WorkflowEdge { FromNodeId = "joker",  ToNodeId = "critic" },
                new WorkflowEdge { FromNodeId = "critic", ToNodeId = "hitl"   },
            ]
        };

        var setResp = await _api.SetWorkflow(group.Id, workflow);
        await Assert.That(setResp.StatusCode).IsEqualTo(HttpStatusCode.OK);

        // 3. Start execution
        var startResp = await _api.StartWorkflow(group.Id, "cats");
        await Assert.That(startResp.StatusCode).IsEqualTo(HttpStatusCode.Accepted);

        // 4. Poll until hitl is awaiting_hitl
        await Assert.That(async () =>
        {
            var view = await _api.GetWorkflowExecution(group.Id);
            return view is not null
                && view.NodeStates.TryGetValue("hitl", out var s)
                && s.Status == "awaiting_hitl";
        }).Eventually(
            assert => assert.IsTrue(),
            timeout: TimeSpan.FromSeconds(60));

        // Joker and critic should be done by then
        var midView = await _api.GetWorkflowExecution(group.Id);
        await Assert.That(midView).IsNotNull();
        await Assert.That(midView!.NodeStates["joker"].Status).IsEqualTo("done");
        await Assert.That(midView.NodeStates["critic"].Status).IsEqualTo("done");
        await Assert.That(midView.Completed).IsFalse();

        // 5. Submit HITL response
        var hitlResp = await _api.SubmitHitlResponse(group.Id, "hitl", "5 stars");
        await Assert.That(hitlResp.StatusCode).IsEqualTo(HttpStatusCode.OK);

        // 6. Poll until completed
        await Assert.That(async () =>
        {
            var view = await _api.GetWorkflowExecution(group.Id);
            return view is not null && view.Completed;
        }).Eventually(
            assert => assert.IsTrue(),
            timeout: TimeSpan.FromSeconds(30));

        // 7. All nodes done
        var finalView = await _api.GetWorkflowExecution(group.Id);
        await Assert.That(finalView).IsNotNull();
        await Assert.That(finalView!.NodeStates["joker"].Status).IsEqualTo("done");
        await Assert.That(finalView.NodeStates["critic"].Status).IsEqualTo("done");
        await Assert.That(finalView.NodeStates["hitl"].Status).IsEqualTo("done");
        await Assert.That(finalView.NodeStates["hitl"].Result).IsEqualTo("5 stars");
    }
}
