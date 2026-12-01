using HelloAgents.Api;

namespace HelloAgents.Tests;

public class WorkflowValidationTests
{
    [Test]
    public async Task ValidatesGraphsAndSupportedSchema()
    {
        var valid = new WorkflowDefinition
        {
            Id = "workflow",
            Name = "Workflow",
            Nodes =
            [
                new WorkflowNode { Id = "a", Type = "broadcast" },
                new WorkflowNode { Id = "b", Type = "hitl" },
                new WorkflowNode { Id = "c", Type = "agent", AgentId = "agent" },
                new WorkflowNode { Id = "d", Type = "tool", ToolName = "calculator" }
            ],
            Edges =
            [
                new WorkflowEdge { FromNodeId = "a", ToNodeId = "c", Condition = "" },
                new WorkflowEdge { FromNodeId = "b", ToNodeId = "c" },
                new WorkflowEdge { FromNodeId = "c", ToNodeId = "d" }
            ],
            Triggers = [new WorkflowTrigger { Type = "user-message" }],
            Concurrency = "parallel"
        };
        await Assert.That(WorkflowValidation.Validate(valid).Count).IsEqualTo(0);
        await Assert.That(WorkflowValidation.Validate(WorkflowDefaults.DefaultAnswer()).Count).IsEqualTo(0);

        var cases = new (WorkflowDefinition Workflow, string Field)[]
        {
            (valid with { Id = "" }, "Workflow.Id"),
            (valid with { Nodes = [] }, "Workflow.Nodes"),
            (valid with { Nodes = null! }, "Workflow.Nodes"),
            (valid with { Nodes = [valid.Nodes[0], valid.Nodes[0]] }, "Workflow.Nodes[1].Id"),
            (valid with { Nodes = [null!] }, "Workflow.Nodes[0]"),
            (valid with { Nodes = [new WorkflowNode { Id = "", Type = "broadcast" }] }, "Workflow.Nodes[0].Id"),
            (valid with { Nodes = [new WorkflowNode { Id = "a", Type = "AGENT" }] }, "Workflow.Nodes[0].Type"),
            (valid with { Nodes = [new WorkflowNode { Id = "a", Type = "agent" }] }, "Workflow.Nodes[0].AgentId"),
            (valid with { Nodes = [new WorkflowNode { Id = "a", Type = "tool" }] }, "Workflow.Nodes[0].ToolName"),
            (valid with { Nodes = [new WorkflowNode { Id = "a", Type = "tool", ToolName = "calculator", Config = null! }] }, "Workflow.Nodes[0].Config"),
            (valid with { Edges = null! }, "Workflow.Edges"),
            (valid with { Edges = [null!] }, "Workflow.Edges[0]"),
            (valid with { Edges = [new WorkflowEdge { FromNodeId = "missing", ToNodeId = "a" }] }, "Workflow.Edges[0].FromNodeId"),
            (valid with { Edges = [new WorkflowEdge { FromNodeId = "a", ToNodeId = "missing" }] }, "Workflow.Edges[0].ToNodeId"),
            (valid with { Edges = [new WorkflowEdge { FromNodeId = "a", ToNodeId = "a" }] }, "Workflow.Edges"),
            (valid with { Edges = [new WorkflowEdge { FromNodeId = "b", ToNodeId = "c" }, new WorkflowEdge { FromNodeId = "c", ToNodeId = "b" }] }, "Workflow.Edges"),
            (valid with { Edges = [new WorkflowEdge { FromNodeId = "a", ToNodeId = "b", Condition = " " }] }, "Workflow.Edges[0].Condition"),
            (valid with { Triggers = null! }, "Workflow.Triggers"),
            (valid with { Triggers = [new WorkflowTrigger { Type = "unknown" }] }, "Workflow.Triggers[0].Type"),
            (valid with { Concurrency = "unknown" }, "Workflow.Concurrency")
        };

        foreach (var (workflow, field) in cases)
            await Assert.That(WorkflowValidation.Validate(workflow).ContainsKey(field)).IsTrue();
    }
}
