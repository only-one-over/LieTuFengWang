using System;
using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Campaign;

namespace RiverMarch.Dialogue
{
    public enum DialogueSpeakerSide
    {
        Narrator = 0,
        Left = 1,   // Player / Protagonist
        Right = 2   // Lord / Companion / Story NPC
    }

    public enum DialogueChoiceTone
    {
        Normal = 0,
        Positive = 1,
        Gold = 2,
        Danger = 3,
        Muted = 4
    }

    /// <summary>
    /// Shared runtime context passed into dialogue conditions, dynamic line builders, and transition actions.
    /// Keeps narrative state cleanly separated from UI widgets (following dialogue-systems architecture).
    /// </summary>
    public sealed class DialogueContext
    {
        public CampaignState State;
        public LordData Lord;
        public string LastFeedback = "";
        public string LastResponseLine = "";
        public bool CloseAllowed = true;
        public readonly Dictionary<string, string> Scratch = new(StringComparer.Ordinal);

        // Optional world/scene hooks supplied by WorldMapController or TownPanelController
        public Action OnStateChanged;
        public Action<LordData> OnEngageLord;
        public Action<LordData> OnChaseLord;
        public Action<string> OnToast;
        public Action OnDialogueEnded;

        public bool HasFlag(string flag) => State != null && State.HasFlag(flag);
        public void SetFlag(string flag) => State?.SetFlag(flag);
    }

    public sealed class DialogueChoice
    {
        public string Id = "";
        public string Badge = "";
        public string Label = "";
        public Func<DialogueContext, string> DynamicLabel;
        public string Subtitle = "";
        public Func<DialogueContext, string> DynamicSubtitle;
        public DialogueChoiceTone Tone = DialogueChoiceTone.Normal;
        public string NextNodeId = "";
        public Func<DialogueContext, string> DynamicNext;
        public Func<DialogueContext, bool> Condition;
        public Action<DialogueContext> OnSelect;
        public bool IsCloseChoice;

        public string ResolveLabel(DialogueContext ctx) =>
            DynamicLabel != null ? DynamicLabel(ctx) : (Label ?? "");

        public string ResolveSubtitle(DialogueContext ctx) =>
            DynamicSubtitle != null ? DynamicSubtitle(ctx) : (Subtitle ?? "");

        public bool IsVisible(DialogueContext ctx) =>
            Condition == null || Condition(ctx);
    }

    public sealed class DialogueNode
    {
        public string Id = "";
        public DialogueSpeakerSide Side = DialogueSpeakerSide.Right;
        public string SpeakerName = "";
        public Func<DialogueContext, string> DynamicSpeakerName;
        public string SpeakerTitle = "";
        public Func<DialogueContext, string> DynamicSpeakerTitle;
        public string RelationTag = "";
        public Func<DialogueContext, string> DynamicRelationTag;
        public FactionId? Faction;
        public string RightPortraitKey = "";
        public ModularHeroRecipe RightPortraitRecipe;
        public string Text = "";
        public Func<DialogueContext, string> DynamicText;
        public string NextNodeId = "";
        public bool IsEnd;
        public Action<DialogueContext> OnEnter;
        public readonly List<DialogueChoice> Choices = new();

        public string ResolveSpeakerName(DialogueContext ctx) =>
            DynamicSpeakerName != null ? DynamicSpeakerName(ctx) : (SpeakerName ?? "");

        public string ResolveSpeakerTitle(DialogueContext ctx) =>
            DynamicSpeakerTitle != null ? DynamicSpeakerTitle(ctx) : (SpeakerTitle ?? "");

        public string ResolveRelationTag(DialogueContext ctx) =>
            DynamicRelationTag != null ? DynamicRelationTag(ctx) : (RelationTag ?? "");

        public string ResolveText(DialogueContext ctx) =>
            DynamicText != null ? DynamicText(ctx) : (Text ?? "");
    }

    /// <summary>
    /// Graph container holding nodes, start ID, and static integrity validation (catches broken links,
    /// missing start node, unreachable nodes, and dead ends before shipping).
    /// </summary>
    public sealed class DialogueGraph
    {
        public string GraphId = "";
        public string StartNodeId = "";
        public bool AllowManualClose = true;
        public string DefaultRightPortraitKey = "";
        public ModularHeroRecipe DefaultRightPortraitRecipe;
        public FactionId? DefaultRightFaction;
        public readonly Dictionary<string, DialogueNode> Nodes = new(StringComparer.Ordinal);

        public DialogueNode AddNode(DialogueNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.Id))
                throw new ArgumentException("DialogueNode must have a non-empty Id.");
            Nodes[node.Id] = node;
            return node;
        }

        public List<string> Validate()
        {
            var problems = new List<string>();
            if (string.IsNullOrEmpty(StartNodeId) || !Nodes.ContainsKey(StartNodeId))
            {
                problems.Add($"Graph '{GraphId}': missing StartNodeId '{StartNodeId}'.");
                return problems;
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            visited.Add(StartNodeId);
            queue.Enqueue(StartNodeId);

            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                DialogueNode n = Nodes[id];
                if (n.IsEnd) continue;

                bool hasNext = !string.IsNullOrEmpty(n.NextNodeId);
                bool hasChoices = n.Choices.Count > 0;
                if (!hasNext && !hasChoices)
                {
                    problems.Add($"Graph '{GraphId}' node '{id}': dead end (no NextNodeId, no Choices, and IsEnd == false).");
                    continue;
                }

                if (hasNext)
                {
                    if (!Nodes.ContainsKey(n.NextNodeId))
                        problems.Add($"Graph '{GraphId}' node '{id}': NextNodeId '{n.NextNodeId}' does not exist.");
                    else if (visited.Add(n.NextNodeId))
                        queue.Enqueue(n.NextNodeId);
                }

                for (int i = 0; i < n.Choices.Count; i++)
                {
                    DialogueChoice c = n.Choices[i];
                    if (c.IsCloseChoice) continue;
                    if (!string.IsNullOrEmpty(c.NextNodeId))
                    {
                        if (!Nodes.ContainsKey(c.NextNodeId))
                            problems.Add($"Graph '{GraphId}' node '{id}' choice '{c.Id}': NextNodeId '{c.NextNodeId}' does not exist.");
                        else if (visited.Add(c.NextNodeId))
                            queue.Enqueue(c.NextNodeId);
                    }
                    else if (c.DynamicNext == null)
                    {
                        problems.Add($"Graph '{GraphId}' node '{id}' choice '{c.Id}': has neither NextNodeId, DynamicNext, nor IsCloseChoice.");
                    }
                }
            }

            foreach (string key in Nodes.Keys)
            {
                if (!visited.Contains(key))
                    problems.Add($"Graph '{GraphId}': node '{key}' is unreachable from '{StartNodeId}'.");
            }
            return problems;
        }
    }

    /// <summary>
    /// Engine-neutral state machine walking a DialogueGraph. Applies transition effects strictly on Choose(),
    /// refreshes visible choices per node entry, and notifies the UI presenter cleanly.
    /// </summary>
    public sealed class DialogueRunner
    {
        public DialogueGraph Graph { get; private set; }
        public DialogueContext Context { get; private set; }
        public DialogueNode CurrentNode { get; private set; }
        public bool IsActive { get; private set; }

        public event Action<DialogueNode, List<DialogueChoice>> OnNodePresented;
        public event Action OnClosed;

        private readonly List<DialogueChoice> _visibleScratch = new(12);

        public void Start(DialogueGraph graph, DialogueContext context)
        {
            Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            Context = context ?? new DialogueContext();
            Context.CloseAllowed = graph.AllowManualClose;
            IsActive = true;
            Goto(graph.StartNodeId);
        }

        public void Advance()
        {
            if (!IsActive || CurrentNode == null) return;
            if (CurrentNode.Choices.Count > 0) return; // Waiting for explicit choice
            if (CurrentNode.IsEnd || string.IsNullOrEmpty(CurrentNode.NextNodeId))
            {
                Close();
                return;
            }
            Goto(CurrentNode.NextNodeId);
        }

        public void Choose(DialogueChoice choice)
        {
            if (!IsActive || choice == null) return;
            choice.OnSelect?.Invoke(Context);
            Context.OnStateChanged?.Invoke();

            if (choice.IsCloseChoice)
            {
                Close();
                return;
            }

            string target = choice.DynamicNext != null ? choice.DynamicNext(Context) : choice.NextNodeId;
            if (string.IsNullOrEmpty(target))
            {
                Close();
                return;
            }
            Goto(target);
        }

        public void Close()
        {
            if (!IsActive) return;
            IsActive = false;
            CurrentNode = null;
            OnClosed?.Invoke();
            Context?.OnDialogueEnded?.Invoke();
        }

        public List<DialogueChoice> GetVisibleChoices()
        {
            _visibleScratch.Clear();
            if (CurrentNode == null) return _visibleScratch;
            for (int i = 0; i < CurrentNode.Choices.Count; i++)
            {
                DialogueChoice c = CurrentNode.Choices[i];
                if (c.IsVisible(Context)) _visibleScratch.Add(c);
            }
            return _visibleScratch;
        }

        private void Goto(string nodeId)
        {
            if (Graph == null || string.IsNullOrEmpty(nodeId) || !Graph.Nodes.TryGetValue(nodeId, out DialogueNode node))
            {
                Close();
                return;
            }

            CurrentNode = node;
            node.OnEnter?.Invoke(Context);
            if (node.IsEnd)
            {
                Close();
                return;
            }

            List<DialogueChoice> shown = GetVisibleChoices();
            OnNodePresented?.Invoke(node, shown);
        }
    }
}
