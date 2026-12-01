namespace HelloAgents.Api;

public static class WorkflowValidation
{
    public static Dictionary<string, string[]> Validate(WorkflowDefinition workflow)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(workflow.Id))
            errors["Workflow.Id"] = ["Workflow ID is required."];

        var nodes = workflow.Nodes;
        if (nodes is null || nodes.Length == 0)
            errors["Workflow.Nodes"] = ["At least one node is required."];

        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        if (nodes is not null)
        {
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                var field = $"Workflow.Nodes[{i}]";
                if (node is null)
                {
                    errors[field] = ["Node is required."];
                    continue;
                }

                if (string.IsNullOrWhiteSpace(node.Id))
                    errors[$"{field}.Id"] = ["Node ID is required."];
                else if (!nodeIds.Add(node.Id))
                    errors[$"{field}.Id"] = ["Node ID must be unique."];

                if (node.Type is not ("agent" or "hitl" or "tool" or "broadcast"))
                    errors[$"{field}.Type"] = ["Unsupported node type."];
                if (node.Type == "agent" && string.IsNullOrWhiteSpace(node.AgentId))
                    errors[$"{field}.AgentId"] = ["Agent ID is required for an agent node."];
                if (node.Type == "tool" && string.IsNullOrWhiteSpace(node.ToolName))
                    errors[$"{field}.ToolName"] = ["Tool name is required for a tool node."];
                if (node.Config is null)
                    errors[$"{field}.Config"] = ["Node configuration is required."];
            }
        }

        var edges = workflow.Edges;
        if (edges is null)
            errors["Workflow.Edges"] = ["Edges are required."];
        else
        {
            var incoming = nodeIds.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
            var outgoing = nodeIds.ToDictionary(id => id, _ => new List<string>(), StringComparer.Ordinal);
            for (var i = 0; i < edges.Length; i++)
            {
                var edge = edges[i];
                var field = $"Workflow.Edges[{i}]";
                if (edge is null)
                {
                    errors[field] = ["Edge is required."];
                    continue;
                }

                var fromValid = edge.FromNodeId is not null && nodeIds.Contains(edge.FromNodeId);
                var toValid = edge.ToNodeId is not null && nodeIds.Contains(edge.ToNodeId);
                if (!fromValid)
                    errors[$"{field}.FromNodeId"] = ["Edge source must identify a node."];
                if (!toValid)
                    errors[$"{field}.ToNodeId"] = ["Edge destination must identify a node."];
                if (!string.IsNullOrEmpty(edge.Condition))
                    errors[$"{field}.Condition"] = ["Edge conditions are not supported."];
                if (fromValid && toValid)
                {
                    outgoing[edge.FromNodeId!].Add(edge.ToNodeId!);
                    incoming[edge.ToNodeId!]++;
                }
            }

            var ready = new Queue<string>(incoming.Where(pair => pair.Value == 0).Select(pair => pair.Key));
            var visited = 0;
            while (ready.TryDequeue(out var id))
            {
                visited++;
                foreach (var successor in outgoing[id])
                {
                    if (--incoming[successor] == 0)
                        ready.Enqueue(successor);
                }
            }
            if (visited != nodeIds.Count)
                errors["Workflow.Edges"] = ["Workflow must be acyclic."];
        }

        if (workflow.Triggers is null)
            errors["Workflow.Triggers"] = ["Triggers are required."];
        else
        {
            for (var i = 0; i < workflow.Triggers.Length; i++)
            {
                if (workflow.Triggers[i]?.Type != "user-message")
                    errors[$"Workflow.Triggers[{i}].Type"] = ["Unsupported trigger type."];
            }
        }

        if (workflow.Concurrency is not (null or "serial" or "parallel"))
            errors["Workflow.Concurrency"] = ["Unsupported concurrency policy."];

        return errors;
    }
}
