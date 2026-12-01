"use client";

import { useState, useEffect, useCallback, useRef } from "react";
import { GroupList } from "@/components/GroupList";
import { ChatView } from "@/components/ChatView";
import { AgentRoster } from "@/components/AgentRoster";
import { OrchestratorSidebar } from "@/components/OrchestratorSidebar";
import { StreamDiagnostics } from "@/components/StreamDiagnostics";
import { WorkflowPanel } from "@/components/WorkflowPanel";
import { useEventSource } from "@/hooks/useEventSource";
import * as api from "@/lib/api";
import type { ChatGroupSummary, ChatGroupDetail, AgentInfo, ChatMessage } from "@/lib/types";

export default function HomePage() {
  const [groups, setGroups] = useState<ChatGroupSummary[]>([]);
  const [allAgents, setAllAgents] = useState<AgentInfo[]>([]);
  const [selectedGroupId, setSelectedGroupId] = useState<string | null>(null);
  const [groupDetail, setGroupDetail] = useState<ChatGroupDetail | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [groupAgents, setGroupAgents] = useState<AgentInfo[]>([]);
  const [isDiscussing, setIsDiscussing] = useState(false);
  const [isSending, setIsSending] = useState(false);
  const [isLoadingGroup, setIsLoadingGroup] = useState(false);
  const [isAddingAgent, setIsAddingAgent] = useState(false);
  const [isCreatingAgent, setIsCreatingAgent] = useState(false);
  const [streamEvents, setStreamEvents] = useState<ChatMessage[]>([]);
  const [thinkingAgents, setThinkingAgents] = useState<Map<string, string>>(new Map());
  const [view, setView] = useState<"chat" | "workflow">("chat");
  const [hasWorkflow, setHasWorkflow] = useState(false);
  const selectedGroupRef = useRef<string | null>(null);
  const snapshotVersionRef = useRef(0);
  const appliedSnapshotRef = useRef(0);

  const handleSelectGroup = useCallback((id: string | null) => {
    if (id === selectedGroupId) return;
    selectedGroupRef.current = id;
    snapshotVersionRef.current++;
    setSelectedGroupId(id);
    setThinkingAgents(new Map());
    setIsLoadingGroup(id !== null);
    setGroupDetail(null);
    setMessages([]);
    setGroupAgents([]);
    setStreamEvents([]);
    if (!id) {
      setHasWorkflow(false);
      setView("chat");
    }
  }, [selectedGroupId]);

  // Fetch groups and agents on mount
  const refreshGroups = useCallback(async () => {
    const g = await api.listGroups();
    setGroups(g);
  }, []);

  const refreshAgents = useCallback(async () => {
    const a = await api.listAgents();
    setAllAgents(a);
  }, []);

  useEffect(() => {
    api.listGroups().then(setGroups).catch((err) => console.error("[Groups] Failed to load:", err));
    api.listAgents().then(setAllAgents).catch((err) => console.error("[Agents] Failed to load:", err));
  }, []);

  const refreshGroupSnapshot = useCallback(async (id: string, signal?: AbortSignal) => {
    const version = ++snapshotVersionRef.current;
    const detail = await api.getGroup(id, signal);
    const agents = await Promise.all(detail.agents.map(a => api.getAgent(a.id, signal)));
    if (signal?.aborted || selectedGroupRef.current !== id || version < appliedSnapshotRef.current) return;
    appliedSnapshotRef.current = version;

    setGroupDetail(detail);
    setGroupAgents(agents.filter(Boolean) as AgentInfo[]);
    setMessages((prev) => {
      const merged = new Map(prev.map(m => [m.id, m]));
      for (const message of detail.messages) {
        if (message.eventType !== "Thinking" && message.eventType !== "Streaming") {
          merged.set(message.id, message);
        }
      }
      return [...merged.values()].sort((a, b) => a.timestamp.localeCompare(b.timestamp));
    });
    setIsLoadingGroup(false);
  }, []);

  useEffect(() => {
    if (!selectedGroupId) return;
    const controller = new AbortController();
    refreshGroupSnapshot(selectedGroupId, controller.signal).catch((err) => {
      if (!controller.signal.aborted) {
        console.error("[Group] Failed to load:", err);
        setIsLoadingGroup(false);
      }
    });
    return () => controller.abort();
  }, [selectedGroupId, refreshGroupSnapshot]);

  // Fetch the workflow definition when selected
  useEffect(() => {
    if (!selectedGroupId) return;

    let cancelled = false;
    api.getWorkflow(selectedGroupId)
      .then((wf) => { if (!cancelled) setHasWorkflow(!!wf && (wf.nodes.length > 1 || !wf.id.startsWith("system:"))); })
      .catch((err) => { if (!cancelled) { console.error("[Workflow] Failed to load:", err); setHasWorkflow(false); } });
    return () => { cancelled = true; };
  }, [selectedGroupId]);

  // SSE for real-time messages
  useEventSource(selectedGroupId, (msg) => {
    if (msg.groupId !== selectedGroupRef.current) return;
    // Track stream events for diagnostics
    setStreamEvents((prev) => [...prev.slice(-49), msg]);

    // Handle Thinking events as ephemeral state — don't add to messages
    if (msg.eventType === "Thinking") {
      setThinkingAgents((prev) => new Map(prev).set(msg.senderName, ""));
      return;
    }

    // Handle Streaming events — update partial text for agent
    if (msg.eventType === "Streaming") {
      setThinkingAgents((prev) => new Map(prev).set(msg.senderName, msg.content));
      return;
    }

    // Agent message clears thinking/streaming state for that agent
    if (msg.senderType === "Agent" && msg.eventType === "Message") {
      setThinkingAgents((prev) => {
        const next = new Map(prev);
        next.delete(msg.senderName);
        return next;
      });
    }

    setMessages((prev) => {
      if (prev.some((m) => m.id === msg.id)) return prev;
      return [...prev, msg];
    });

    // Auto-refresh agent roster on join/leave events
    if (msg.eventType === "AgentJoined" || msg.eventType === "AgentLeft") {
      if (selectedGroupId) {
        refreshGroupSnapshot(selectedGroupId).catch((err) => console.error("[SSE] Failed to refresh after join/leave:", err));
        refreshGroups();
        refreshAgents();
      }
    }
  }, (signal) => selectedGroupId ? refreshGroupSnapshot(selectedGroupId, signal) : undefined,
  () => setThinkingAgents(new Map()));

  // Refresh all data (called by orchestrator after actions)
  const refreshAll = useCallback(async () => {
    await refreshGroups();
    await refreshAgents();
    if (selectedGroupId) {
      try {
        await refreshGroupSnapshot(selectedGroupId);
      } catch (err) {
        if (selectedGroupRef.current === selectedGroupId) {
          console.debug("[Refresh] Group may have been deleted:", err);
          handleSelectGroup(null);
        }
      }
    }
  }, [refreshGroups, refreshAgents, selectedGroupId, handleSelectGroup, refreshGroupSnapshot]);

  // ─── Handlers ───────────────────────────────────────────

  const handleCreateGroup = async (name: string, description: string) => {
    const group = await api.createGroup({ name, description });
    await refreshGroups();
    handleSelectGroup(group.id);
  };

  const handleDeleteGroup = async (id: string) => {
    await api.deleteGroup(id);
    if (selectedGroupId === id) handleSelectGroup(null);
    await refreshGroups();
  };

  const handleSendMessage = async (content: string) => {
    if (!selectedGroupId) return;
    setIsSending(true);
    try {
      const msg = await api.sendMessage(selectedGroupId, { senderName: "You", content });
      setMessages((prev) => {
        if (selectedGroupRef.current !== msg.groupId) return prev;
        if (prev.some((m) => m.id === msg.id)) return prev;
        return [...prev, msg];
      });
      await refreshGroups();
    } finally {
      setIsSending(false);
    }
  };

  const handleStartDiscussion = async (topic?: string) => {
    if (!selectedGroupId) return;
    setIsDiscussing(true);
    try {
      await api.startDiscussion(selectedGroupId, topic);
      // Responses arrive via SSE — no need to merge manually
    } finally {
      setIsDiscussing(false);
      await refreshGroups();
    }
  };

  const handleAddAgent = async (agentId: string) => {
    if (!selectedGroupId) return;
    setIsAddingAgent(true);
    try {
      await api.addAgentToGroup(selectedGroupId, agentId);
      // Agent roster updates reactively via SSE AgentJoined event
      await refreshGroups();
      await refreshAgents();
    } finally {
      setIsAddingAgent(false);
    }
  };

  const handleRemoveAgent = async (agentId: string) => {
    if (!selectedGroupId) return;
    await api.removeAgentFromGroup(selectedGroupId, agentId);
    // Agent roster updates reactively via SSE AgentLeft event
    await refreshGroups();
    await refreshAgents();
  };

  const handleCreateAgent = async (name: string, persona: string, emoji: string, modelDeployment?: string) => {
    setIsCreatingAgent(true);
    try {
      const agent = await api.createAgent({
        name,
        personaDescription: persona,
        avatarEmoji: emoji,
        modelDeployment,
      });
      await refreshAgents();
      if (selectedGroupId) {
        await handleAddAgent(agent.id);
      }
    } finally {
      setIsCreatingAgent(false);
    }
  };

  return (
    <>
      <div className="h-screen flex flex-col bg-gray-900 text-white" data-test-id="chat-app-ready">
        <div className="flex min-h-0 flex-1">
          {/* Left: Group list */}
          <div className="w-64 shrink-0 border-r border-white/10 bg-gray-900/80">
            <GroupList
              groups={groups}
              selectedId={selectedGroupId}
              onSelect={handleSelectGroup}
              onCreate={handleCreateGroup}
              onDelete={handleDeleteGroup}
            />
          </div>

          {/* Center: Chat or Workflow */}
          <div className="flex-1 flex flex-col min-h-0 min-w-0">
            {isLoadingGroup ? (
              <div className="flex-1 flex items-center justify-center">
                <div className="text-center text-white/40">
                  <div className="text-4xl mb-3 animate-pulse">💬</div>
                  <p className="text-sm">Loading group...</p>
                </div>
              </div>
            ) : selectedGroupId && groupDetail ? (
              <>
                {/* Tab bar */}
                <div className="flex items-center gap-1 px-3 pt-2 border-b border-white/10 bg-gray-900/60">
                  <button
                    onClick={() => setView("chat")}
                    data-test-id="chat-tab"
                    className={`text-sm px-3 py-1.5 rounded-t ${
                      view === "chat"
                        ? "bg-gray-800 text-white"
                        : "text-white/50 hover:text-white"
                    }`}
                  >
                    💬 Chat
                  </button>
                  {hasWorkflow && (
                    <button
                      onClick={() => setView("workflow")}
                      data-test-id="workflow-tab"
                      className={`text-sm px-3 py-1.5 rounded-t ${
                        view === "workflow"
                          ? "bg-gray-800 text-white"
                          : "text-white/50 hover:text-white"
                      }`}
                    >
                      🔀 Workflow
                    </button>
                  )}
                </div>
                <div className="min-h-0 flex-1">
                  {view === "chat" || !hasWorkflow ? (
                    <ChatView
                      groupId={selectedGroupId}
                      messages={messages}
                      onSendMessage={handleSendMessage}
                      onStartDiscussion={handleStartDiscussion}
                      isDiscussing={isDiscussing}
                      isSending={isSending}
                      groupName={groupDetail.name}
                      thinkingAgents={thinkingAgents}
                    />
                  ) : (
                    <WorkflowPanel
                      groupId={selectedGroupId}
                      groupName={groupDetail.name}
                      agents={groupAgents}
                      onClose={() => setView("chat")}
                    />
                  )}
                </div>
              </>
            ) : (
              <div className="flex-1 flex items-center justify-center">
                <div className="text-center text-white/30">
                  <div className="text-6xl mb-4">💬</div>
                  <h2 className="text-xl font-semibold mb-2">HelloAgents</h2>
                  <p className="text-sm">Select or create a group to start chatting with AI agents</p>
                </div>
              </div>
            )}
          </div>

          {/* Right: Agent roster */}
          {selectedGroupId && groupDetail && (
            <div className="w-64 shrink-0 border-l border-white/10 bg-gray-900/80">
              <AgentRoster
                agents={groupAgents}
                allAgents={allAgents}
                onAddAgent={handleAddAgent}
                onRemoveAgent={handleRemoveAgent}
                onCreateAgent={handleCreateAgent}
                isAddingAgent={isAddingAgent}
                isCreatingAgent={isCreatingAgent}
              />
            </div>
          )}
        </div>

        <StreamDiagnostics events={streamEvents} />
      </div>

      <OrchestratorSidebar onActionComplete={refreshAll} />
    </>
  );
}
