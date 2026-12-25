#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System;
  using System.Collections.Generic;
  using System.Globalization;
  using System.IO;
  using System.Linq;
  using System.Reflection;
  using System.Text.RegularExpressions;
  using System.Xml.Linq;
  using Photon.Deterministic;

  /// <summary>
  /// Turns the XML of a Bot SDK document of Unity into a <see cref="BotDocument"/>. The ids stay, and with the Unity
  /// project around the file so do the GUIDs of the compiled assets, so everything that refers to them keeps working.
  /// <para>
  /// Unity stores more nodes than ours: the roots inside states, considerations and behaviour tree nodes, the
  /// containers of a consideration, and one data node per variable. They become slots, graphs and values here, and a
  /// transition's link and node become one <see cref="TransitionNode"/>.
  /// </para>
  /// </summary>
  public sealed class UnityDocumentImporter {
    /// <summary>What an import returns.</summary>
    /// <param name="Warnings">What could not be taken over.</param>
    public sealed record Result(BotDocument Document, List<string> Warnings);

    sealed record Slot(string Id, string Name, int Flags, string Type, string Value);

    sealed record Data(string Name, string Type, XElement Value, bool NextIsTrue);

    sealed class Node {
      public string Id;
      public string Name;
      public string Graph;

      /// <summary>The kind of node (<c>$state</c>, <c>$decision</c>), or the class name of an action or function.</summary>
      public string Root;

      /// <summary>The class name, for the kinds that have classes.</summary>
      public string Class;
      public int Flags;
      public int X;
      public int Y;
      public List<Slot> In;
      public List<Slot> Out;
      public List<Data> Data;

      public string Text(string data) => Data.FirstOrDefault(d => d.Name == data)?.Value?.Value ?? "";

      public string Input(string id) => In.FirstOrDefault(s => s.Id == id)?.Value;
    }

    sealed record Link(string Id, string From, string FromSlot, string To, string ToSlot);

    const int NodeHidden = 8;
    const int NodeDisabled = 0x8000;
    const int NodeAnySet = 0x20000;
    const int SlotDisabled = 0x400;

    static readonly Lazy<QuantumTypeTable> Types = new(() => new QuantumTypeTable());

    readonly UnityProject _project;
    readonly UnityProject.CompiledGuids _guids;
    readonly BotDocument _document = new();
    readonly List<string> _warnings = new();
    readonly Dictionary<string, Node> _nodes = new();
    readonly HashSet<string> _orphans = new();
    readonly List<Link> _links;
    readonly XElement _xml;

    /// <summary>The ids of our graphs by the ids of Unity's.</summary>
    readonly Dictionary<string, string> _graphs = new();

    UnityDocumentImporter(XElement xml, string name, UnityProject project) {
      _xml = xml;
      _project = project;
      _guids = project?.ReadCompiledGuids(name);
      _links = xml.Element("Links")!.Elements("Link").Select(l => new Link(Text(l, "Id"), Text(l, "FromNode"), Text(l, "FromSlot"),
        Text(l, "ToNode"), Text(l, "ToSlot"))).ToList();
      _document.Id = Text(xml, "Id");
      _document.RootGuid = _guids?.ByName.GetValueOrDefault(name) ?? 0;
      _document.BlackboardGuid = _guids?.ByName.GetValueOrDefault(name + "Blackboard") ?? 0;
      _document.BlackboardInitializerGuid = _guids?.ByName.GetValueOrDefault(name + "BlackboardInitializer") ?? 0;
      _document.ConfigGuid = _guids?.ByName.GetValueOrDefault(name + "_DefaultConfig") ?? 0;
    }

    /// <summary>Imports a document's <c>.xml</c>. The files of the Unity project around it are read as well.</summary>
    /// <exception cref="InvalidDataException">The file is not a Bot SDK document.</exception>
    public static Result Import(string file) {
      XElement root;
      try {
        root = Load(file);
      } catch (System.Xml.XmlException e) {
        throw new InvalidDataException($"{file} is not an XML file: {e.Message}", e);
      }
      if (root?.Name != "Document" || root.Element("Nodes") == null || root.Element("Links") == null || root.Element("Vars") == null) {
        throw new InvalidDataException($"{file} is not a Bot SDK document");
      }
      var importer = new UnityDocumentImporter(root, Path.GetFileNameWithoutExtension(file), UnityProject.Around(file));
      importer.Run();
      return new Result(importer._document, importer._warnings);
    }

    /// <summary>Reads as text: Unity's files are UTF-8, although they say they are UTF-16.</summary>
    static XElement Load(string file) => XDocument.Parse(File.ReadAllText(file)).Root;

    void Run() {
      _document.Kind = Text(_xml, "Parent") switch {
        "$statemachine" => BotDocumentKind.HFSM,
        "$bt" => BotDocumentKind.BT,
        "$ut" => BotDocumentKind.UT,
        var other => throw new InvalidDataException($"unknown document kind {other}"),
      };
      var nodes = _xml.Element("Nodes")!.Elements("Node").Select(ReadNode).ToDictionary(n => n.Id);
      foreach (var id in UnityMapOrder.Of(nodes.Keys)) {
        _nodes.Add(id, nodes[id]);
      }
      ReadGraphs();
      ReadVariables();
      // Unity keeps what was inside a node when the node is deleted.
      foreach (var orphan in _nodes.Values.Where(IsOrphan).ToList()) {
        _nodes.Remove(orphan.Id);
        _orphans.Add(orphan.Id);
      }
      foreach (var node in _nodes.Values.OrderBy(TransitionOrder)) {
        if (Convert(node) is { } converted) {
          converted.Id = node.Id;
          converted.Name = converted.Name.Length > 0 ? converted.Name : node.Name;
          converted.Graph = GraphAround(node);
          (converted.X, converted.Y) = (node.X, node.Y);
          converted.Muted |= (node.Flags & NodeDisabled) != 0;
          converted.Guid = _guids?.ByCircuitId.GetValueOrDefault(node.Id) ?? 0;
          _document.Nodes.Add(converted);
        }
      }
      // The node with the action lists. A transition's own node is where Unity has the transition.
      foreach (var root in _nodes.Values.Where(n => n.Root == "$actionRoot")) {
        if (_document.FindNode(GraphOwner(root.Graph)) is StateNode state) {
          (state.EntryX, state.EntryY) = (root.X, root.Y);
        }
      }
      foreach (var root in _nodes.Values.Where(n => n.Root is "$actionRoot" or "$rankRoot" or "$commitmentRoot")) {
        if (_document.FindNode(GraphOwner(root.Graph)) is ConsiderationNode consideration) {
          BotEdits.SetEntry(consideration, Graph(root.Graph), root.X, root.Y);
        }
      }
      // Unity has a node for the decorators and one for the services. Ours is where the upper one is.
      foreach (var root in _nodes.Values.Where(n => n.Root is "$decoratorsRoot" or "$servicesRoot").OrderByDescending(n => n.Y)) {
        if (_document.FindNode(GraphOwner(root.Graph)) is AssetNode node) {
          (node.EntryX, node.EntryY) = (root.X, root.Y);
        }
      }
      foreach (var transition in _document.Nodes.OfType<TransitionNode>()) {
        (transition.EntryX, transition.EntryY, transition.X, transition.Y) = (transition.X, transition.Y, 0, 0);
      }
      var links = _links.Select(ConvertLink).Where(l => l != null).ToList();
      var ids = _document.Nodes.Select(n => n.Id).ToHashSet();
      foreach (var link in links) {
        if (ids.Contains(link.From) && ids.Contains(link.To)) {
          _document.Links.Add(link);
        } else {
          _warnings.Add($"link {link.Id}: one of its nodes is missing; it is left out");
        }
      }
      ReadNotes();
    }

    /// <summary>
    /// Unity takes the transitions of a set in the order of their links, and those of the same priority that have no value
    /// after those with a 0. The order between different kinds of nodes does not matter.
    /// </summary>
    int TransitionOrder(Node node) {
      if (node.Root != "$transition") {
        return 0;
      }
      var link = _links.FindIndex(l => l.Id == node.Graph);
      var fromSet = link >= 0 && _nodes.GetValueOrDefault(_links[link].From)?.Root == "$transitionSet";
      return (node.In.FirstOrDefault(s => s.Name == "Priority")?.Value == null ? _links.Count : 0) + (fromSet ? link : 0);
    }

    bool IsOrphan(Node node) {
      var visited = new HashSet<string>();
      Node owner;
      for (var graph = GraphAround(node); graph != BotGraphs.Root; graph = GraphAround(owner)) {
        if (!_nodes.TryGetValue(graph.Split('/')[0], out owner) || !visited.Add(owner.Id)) {
          return true;
        }
      }
      return false;
    }

    static string Text(XElement parent, string name) => parent.Element(name)?.Value ?? "";

    static int Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

    /// <summary>Our nodes are larger than Unity's, so they need more room.</summary>
    const float Spread = 1.9f;

    static (int X, int Y) Position(string text) {
      var parts = text.Split('|');
      return parts.Length < 2 ? (0, 0) : ((int)(Number(parts[0]) * Spread), (int)(Number(parts[1]) * Spread));
    }

    static Node ReadNode(XElement element) {
      var parent = Text(element, "Parent").Split('/', 2);
      var (x, y) = Position(Text(element, "Position"));
      var data = element.Element("Data")?.Elements("Data").ToList() ?? new List<XElement>();
      return new Node {
        Id = Text(element, "Id"),
        Name = Text(element, "Name"),
        Graph = Text(element, "Graph"),
        Root = parent[0],
        Class = parent[^1],
        Flags = Number(Text(element, "Flags")),
        X = x,
        Y = y,
        In = ReadSlots(element.Element("StaticIn")),
        Out = ReadSlots(element.Element("StaticOut")),
        // Unity writes the declared default of an entry as another entry whose name is the default.
        Data = data.Select((d, i) => new Data(Text(d, "Name"), d.Element("Value")?.Attribute("Type")?.Value, d.Element("Value"),
          i + 1 < data.Count && Text(data[i + 1], "Name") == "True")).ToList(),
      };
    }

    static List<Slot> ReadSlots(XElement slots) {
      return slots?.Elements("Slot").Select(s => {
        var value = s.Element("Value");
        var type = value?.Attribute("Type")?.Value;
        return new Slot(Text(s, "Id"), Text(s, "Name"), Number(Text(s, "Flags")), type, type == null ? null : value.Value);
      }).ToList() ?? new List<Slot>();
    }

    void ReadGraphs() {
      _graphs[_document.Id] = BotGraphs.Root;
      foreach (var node in _nodes.Values) {
        switch (node.Root) {
          case "$transition":
            // The graph of a transition has the id of its link.
            _graphs[node.Graph] = node.Id;
            break;
          case "$consideration":
            _graphs[node.Text("$actionsContainer")] = node.Id + BotGraphs.Actions;
            _graphs[node.Text("$ranksContainer")] = node.Id + BotGraphs.Rank;
            _graphs[node.Text("$commitmentsContainer")] = node.Id + BotGraphs.Commitment;
            _graphs[node.Text("$responseCurvesContainer")] = node.Id + BotGraphs.Curves;
            break;
        }
      }
    }

    string Graph(string id) => _graphs.GetValueOrDefault(id, id);

    /// <summary>The graph a node is drawn in. A transition is where its link is, not in the graph that the link opens.</summary>
    string GraphAround(Node node) {
      var from = node.Root == "$transition" ? _links.FirstOrDefault(l => l.Id == node.Graph)?.From : null;
      return Graph((from == null ? null : _nodes.GetValueOrDefault(from))?.Graph ?? node.Graph);
    }

    /// <summary>The state, node or consideration that a Unity graph is inside of.</summary>
    string GraphOwner(string id) => Graph(id).Split('/')[0];

    Link LinkTo(string node, string slot) => _links.FirstOrDefault(l => l.To == node && l.ToSlot == slot);

    // ---- variables ----

    void ReadVariables() {
      var values = _nodes.Values.Where(n => n.Root is "$constantData" or "$blackboardVarData").GroupBy(n => n.Text("$varId")).ToDictionary(g => g.Key, g => g.First());
      var variables = _xml.Element("Vars")!.Elements("Var").ToDictionary(v => Text(v, "Id"));
      foreach (var element in UnityMapOrder.Of(variables.Keys).Select(id => variables[id])) {
        var variable = new BotVariable { Id = Text(element, "Id"), Name = Text(element, "Name") };
        var type = Text(element, "Type");
        if (type == "$event") {
          variable.Scope = BotVariableScope.Event;
        } else {
          variable.Scope = Text(element, "Scope") switch {
            "Blackboard" => BotVariableScope.Blackboard,
            "Config" => BotVariableScope.Config,
            _ => BotVariableScope.Constant,
          };
          variable.Type = VariableType(type, out variable.AssetClass);
          if (variable.Type == AIConfig.EValueType.None) {
            _warnings.Add($"variable {variable.Name}: its type {type} is not supported");
          }
          if (values.TryGetValue(variable.Id, out var data)) {
            ReadDefault(variable, data);
          }
        }
        _document.Variables.Add(variable);
      }
    }

    static AIConfig.EValueType VariableType(string type, out string assetClass) {
      var asset = Regex.Match(type, @"^Quantum\.AssetRef(?:`1\[\[([^,\]]+))?");
      assetClass = asset.Success ? (asset.Groups[1].Success ? asset.Groups[1].Value : typeof(AssetObject).FullName) : "";
      return asset.Success ? AIConfig.EValueType.AssetRef : type.Split(',')[0] switch {
        "@int32" or "System.Int32" => AIConfig.EValueType.Int,
        "@boolean" or "System.Boolean" => AIConfig.EValueType.Bool,
        "@byte" or "System.Byte" => AIConfig.EValueType.Byte,
        "@string" or "System.String" => AIConfig.EValueType.String,
        "Photon.Deterministic.FP" => AIConfig.EValueType.FP,
        "Photon.Deterministic.FPVector2" => AIConfig.EValueType.FPVector2,
        "Photon.Deterministic.FPVector3" => AIConfig.EValueType.FPVector3,
        "Quantum.EntityRef" => AIConfig.EValueType.EntityRef,
        _ => AIConfig.EValueType.None,
      };
    }

    void ReadDefault(BotVariable variable, Node node) {
      var flag = node.Data.FirstOrDefault(d => d.Name == "$hasDefault");
      variable.HasDefault = flag != null && (flag.Type == null ? flag.NextIsTrue : flag.Value.Value == "True");
      var text = node.Data.FirstOrDefault(d => d.Name == "$default" && d.Type != null)?.Value.Value;
      try {
        switch (variable.Type) {
          case AIConfig.EValueType.AssetRef:
            variable.Default.AssetRef = new AssetRef(AssetGuidOf(node.Text("$assetGuid"), $"variable {variable.Name}"));
            break;
          case AIConfig.EValueType.EntityRef or AIConfig.EValueType.None:
            variable.HasDefault = false;
            break;
          case var _ when text == null:
            break;
          case AIConfig.EValueType.Int:
            variable.Default.Integer = (int)Parse(typeof(int), text);
            break;
          case AIConfig.EValueType.Bool:
            variable.Default.Boolean = (bool)Parse(typeof(bool), text);
            break;
          case AIConfig.EValueType.Byte:
            variable.Default.Byte = (byte)Parse(typeof(byte), text);
            break;
          case AIConfig.EValueType.FP:
            variable.Default.FP = (FP)Parse(typeof(FP), text);
            break;
          case AIConfig.EValueType.FPVector2:
            variable.Default.FPVector2 = (FPVector2)Parse(typeof(FPVector2), text);
            break;
          case AIConfig.EValueType.FPVector3:
            variable.Default.FPVector3 = (FPVector3)Parse(typeof(FPVector3), text);
            break;
          case AIConfig.EValueType.String:
            variable.Default.String = text;
            break;
        }
      } catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) {
        _warnings.Add($"variable {variable.Name}: '{text}' is not a {variable.Type}");
      }
    }

    AssetGuid AssetGuidOf(string unityGuid, string what) {
      if (string.IsNullOrEmpty(unityGuid)) {
        return default;
      }
      var guid = _project?.QuantumGuid(unityGuid) ?? 0;
      if (guid == 0) {
        _warnings.Add($"{what}: the asset with the Unity GUID {unityGuid} was not found; the reference is empty");
      }
      return new AssetGuid(guid);
    }

    // ---- nodes ----

    BotNode Convert(Node node) {
      switch (node.Root) {
        case "$actionRoot" or "$rankRoot" or "$commitmentRoot" or "$decoratorsRoot" or "$servicesRoot"
          or "$actionsContainer" or "$ranksContainer" or "$commitmentsContainer" or "$responseCurvesContainer"
          or "$constantData" or "$blackboardVarData" or "$event":
          return null;
        case "$state":
          return new StateNode { IsDefault = node.Text("$default") == "True" };
        case "$transition":
          return ConvertTransition(node);
        case "$transitionSet": {
          var states = node.Data.FirstOrDefault(d => d.Name == "$excludedNodesIDs")?.Value?.Elements("Item").Select(i => i.Value).ToArray();
          return new TransitionSetNode {
            IsAny = (node.Flags & NodeAnySet) != 0,
            States = states ?? Array.Empty<string>(),
            // Unity ignores the list when there is none.
            OnlyListed = states != null && node.Text("$isExcludedList") == "False",
          };
        }
        case "$portal":
          return new PortalNode { Target = node.Text("$targetNode") };
        case "$root":
          return new RootNode();
        case "$sharedBT":
          return new SharedTreeNode { Document = SharedDocumentId(node) };
        case "$consideration":
          return new ConsiderationNode {
            BaseScore = FP.FromRaw(long.Parse(node.Input("$baseScore") ?? "0", CultureInfo.InvariantCulture)),
            Cooldown = FP.FromRaw(long.Parse(node.Input("$cooldown") ?? "0", CultureInfo.InvariantCulture)),
            CooldownCancelsMomentum = node.Input("$cooldownCancelsMomentum") != "False",
            MomentumAmount = Number(node.Input("$momentumAmount")),
            MomentumDecay = (byte)Number(node.Input("$momentumDecay")),
            UseNestedMomentum = node.Input("$useNestedMomentum") == "True",
          };
        case "$constantRef" or "$blackboardRef":
          return new VariableNode { Variable = node.Text("$varId") };
      }
      if ((node.Flags & NodeHidden) != 0) {
        return null;
      }
      return node.Root == "$responseCurve" ? ConvertCurve(node) : ConvertAsset(node);
    }

    TransitionNode ConvertTransition(Node node) {
      var link = _links.FirstOrDefault(l => l.Id == node.Graph);
      if (link == null) {
        _warnings.Add($"transition {node.Name} ({node.Id}): it has no link; it is left out");
        return null;
      }
      var source = LinkTo(node.Id, "$eventIn")?.From;
      var fromSlot = _nodes.GetValueOrDefault(link.From)?.Out.FirstOrDefault(s => s.Id == link.FromSlot);
      return new TransitionNode {
        From = link.From,
        To = link.To,
        Event = source != null && _nodes.TryGetValue(source, out var trigger) ? trigger.Text("$event") : "",
        Priority = Number(node.In.FirstOrDefault(s => s.Name == "Priority")?.Value),
        Muted = fromSlot != null && (fromSlot.Flags & SlotDisabled) != 0,
      };
    }

    string SharedDocumentId(Node node) {
      var guid = node.Input("$documentAssetBT");
      var file = string.IsNullOrEmpty(guid) ? null : _project?.FindFile(guid);
      var xml = file == null ? null : Path.ChangeExtension(file, ".xml");
      if (xml == null || !File.Exists(xml)) {
        _warnings.Add($"shared tree {node.Name} ({node.Id}): its document was not found; pick it again");
        return "";
      }
      return Text(Load(xml), "Id");
    }

    AssetNode ConvertCurve(Node node) {
      var curve = new ResponseCurve {
        Input = new AIParamFP(),
        Clamp01 = node.Input("$clamp01") != "False",
        MultiplyFactor = Number(node.Input("$factor") ?? "1"),
      };
      if (long.TryParse(node.Input("$input"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw)) {
        curve.Input.DefaultValue = FP.FromRaw(raw);
      }
      var data = node.Data.FirstOrDefault(d => d.Name == nameof(ResponseCurve))?.Value?.Element("AnimationCurve");
      var keys = data?.Element("keys")?.Elements("Keyframe").ToList() ?? new List<XElement>();
      if (keys.Any(k => Text(k, "weightedMode") is not ("None" or ""))) {
        _warnings.Add($"response curve {node.Name} ({node.Id}): weighted tangents are not supported; check the curve");
      }
      curve.Curve = BotCurves.Create(keys.Select(k => new BotCurveKey(Float(k, "time"), Float(k, "value"), Float(k, "inTangent"), Float(k, "outTangent"))).ToArray(),
        WrapMode(Text(data ?? _xml, "preWrapMode")), WrapMode(Text(data ?? _xml, "postWrapMode")));
      return new AssetNode { Asset = curve };
    }

    static float Float(XElement key, string name) => Text(key, name) switch {
      "INF" => float.PositiveInfinity,
      "-INF" => float.NegativeInfinity,
      var text => float.Parse(text, CultureInfo.InvariantCulture),
    };

    /// <summary>The number of a value of Unity's <c>WrapMode</c>.</summary>
    static int WrapMode(string name) => name switch {
      "Once" or "Clamp" => 1,
      "Loop" => 2,
      "PingPong" => 4,
      "ClampForever" => 8,
      _ => 0,
    };

    AssetNode ConvertAsset(Node node) {
      var name = node.Root switch {
        "$decisionAnd" => nameof(HFSMAndDecision),
        "$decisionOr" => nameof(HFSMOrDecision),
        "$decisionNot" => nameof(HFSMNotDecision),
        _ => node.Class,
      };
      var type = Types.Value.GetConcreteTypes(typeof(BotSDKAsset)).FirstOrDefault(t => t.Name == name || t.FullName == name);
      var result = new AssetNode { Caption = node.Text("$actionLabel") };
      if (node.Root is "$decisionAnd" or "$decisionOr" or "$decisionNot" && node.Name.StartsWith("(Logical)", StringComparison.Ordinal)) {
        result.Name = name;
      }
      if (type == null) {
        result.MissingClass = name.Contains('.') ? name : "Quantum." + name;
        _warnings.Add($"node {node.Name} ({node.Id}): the game has no class {name}; its values are lost, so add the class and import again");
        return result;
      }
      result.Asset = AssetObject.Create(type);
      foreach (var slot in node.In) {
        var field = type.GetField(slot.Name, BindingFlags.Instance | BindingFlags.Public);
        if (field == null || !BotObjects.IsEditable(field)) {
          continue;
        }
        try {
          field.SetValue(result.Asset, FieldValue(field.FieldType, slot, $"{node.Name}.{slot.Name}"));
        } catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) {
          _warnings.Add($"node {node.Name} ({node.Id}): the value '{slot.Value}' of {slot.Name} cannot be read; it is left out");
        }
      }
      return result;
    }

    /// <summary>The value of a slot. A slot without one means the default of the type, not the one of the class.</summary>
    object FieldValue(Type type, Slot slot, string what) {
      if (BotObjects.ParamValueType(type) is { } parameter) {
        var param = Activator.CreateInstance(type);
        if (slot.Value != null) {
          var value = FieldValue(parameter, slot, what);
          type.GetField(nameof(AIParamInt.DefaultValue)).SetValue(param, value);
        }
        return param;
      }
      if (BotObjects.IsAssetRef(type)) {
        return BotObjects.NewAssetRef(type, AssetGuidOf(slot.Value, what));
      }
      if (type == typeof(AIBlackboardValueKey) || type == typeof(EntityRef) || type == typeof(BTDataIndex)) {
        // Unity writes only the name of the type.
        return Activator.CreateInstance(type);
      }
      if (slot.Value == null) {
        return type.IsValueType ? Activator.CreateInstance(type) : null;
      }
      return Parse(type, slot.Value);
    }

    static object Parse(Type type, string text) {
      if (type == typeof(string)) {
        return text;
      }
      if (type.IsEnum) {
        return Enum.Parse(type, text);
      }
      if (type == typeof(FP)) {
        return FP.FromRaw(long.Parse(text, CultureInfo.InvariantCulture));
      }
      if (type == typeof(FPVector2) || type == typeof(FPVector3)) {
        var numbers = Regex.Matches(text, @"-?\d+(?:\.\d+)?").Select(m => FP.FromString(m.Value)).ToArray();
        return type == typeof(FPVector2) && numbers.Length == 2 ? new FPVector2(numbers[0], numbers[1])
          : type == typeof(FPVector3) && numbers.Length == 3 ? new FPVector3(numbers[0], numbers[1], numbers[2])
          : throw new FormatException();
      }
      return type.IsPrimitive ? System.Convert.ChangeType(text, type, CultureInfo.InvariantCulture) : throw new FormatException();
    }

    // ---- links ----

    BotLink ConvertLink(Link link) {
      var from = _nodes.GetValueOrDefault(link.From);
      var to = _nodes.GetValueOrDefault(link.To);
      if (_orphans.Contains(link.From) || _orphans.Contains(link.To)) {
        return null;
      }
      if (from == null || to == null) {
        _warnings.Add($"link {link.Id}: one of its nodes is missing; it is left out");
        return null;
      }
      // The link of a transition and of its event are part of the transition node.
      if (link.ToSlot is "$in" && _document.Kind == BotDocumentKind.HFSM || link.ToSlot == "$eventIn") {
        return null;
      }
      var result = new BotLink { Id = link.Id, From = link.From, To = link.To };
      (result.From, result.FromSlot) = from.Root switch {
        "$actionRoot" => (GraphOwner(from.Graph), link.FromSlot switch {
          "$enter" or "$enterActions" => BotSlots.OnEnter,
          "$update" or "$updateActions" => BotSlots.OnUpdate,
          "$exit" or "$exitActions" => BotSlots.OnExit,
          _ => link.FromSlot,
        }),
        "$decoratorsRoot" => (GraphOwner(from.Graph), BotSlots.Decorators),
        "$servicesRoot" => (GraphOwner(from.Graph), BotSlots.Services),
        "$root" or "$composite" => (from.Id, BotSlots.Children),
        "$constantRef" or "$blackboardRef" => (from.Id, link.FromSlot == "$keyOut" ? BotSlots.Key : BotSlots.Value),
        "$event" => (EventNode(from), BotSlots.Value),
        _ => (from.Id, link.FromSlot == "$exec" ? BotSlots.Next : BotSlots.Result),
      };
      (result.To, result.ToSlot) = to.Root switch {
        "$rankRoot" => (GraphOwner(to.Graph), BotSlots.Rank),
        "$commitmentRoot" => (GraphOwner(to.Graph), BotSlots.Commitment),
        "$transition" => (to.Id, BotSlots.Decision),
        "$decisionAnd" or "$decisionOr" or "$decisionNot" => (to.Id, BotSlots.DecisionsPrefix + to.In.FindIndex(s => s.Id == link.ToSlot)),
        _ when from.Root is "$root" or "$composite" or "$decoratorsRoot" or "$servicesRoot" or "$actionRoot" || link.FromSlot == "$exec" => (to.Id, BotSlots.In),
        "$responseCurve" => (to.Id, nameof(ResponseCurve.Input)),
        _ => (to.Id, to.In.FirstOrDefault(s => s.Id == link.ToSlot)?.Name ?? link.ToSlot),
      };
      var slot = from.Out.FirstOrDefault(s => s.Id == link.FromSlot);
      result.Muted = slot != null && (slot.Flags & SlotDisabled) != 0;
      return result;
    }

    /// <summary>An event that feeds a text field becomes a variable node. One that triggers a transition needs none.</summary>
    string EventNode(Node node) {
      if (_document.FindNode(node.Id) == null) {
        _document.Nodes.Add(new VariableNode {
          Id = node.Id, Name = node.Name, Graph = Graph(node.Graph), X = node.X, Y = node.Y, Variable = node.Text("$event"),
        });
      }
      return node.Id;
    }

    // ---- notes ----

    void ReadNotes() {
      var comments = _xml.Element("Comments")?.Elements("Comment").ToList() ?? new List<XElement>();
      foreach (var comment in comments) {
        // A frame in a frame: the outer one contains the nodes of the inner one as well.
        var nodes = new List<string>();
        var ids = new HashSet<string> { Text(comment, "Id") };
        for (var added = true; added;) {
          added = comments.Where(c => ids.Contains(Text(c, "ParentCommentId"))).Aggregate(false, (any, c) => ids.Add(Text(c, "Id")) || any);
        }
        foreach (var inner in comments.Where(c => ids.Contains(Text(c, "Id")))) {
          nodes.AddRange(inner.Element("Nodes")?.Elements("Item").Select(i => i.Value) ?? Array.Empty<string>());
        }
        _document.Notes.Add(new BotNote {
          Id = Text(comment, "Id"), Text = Text(comment, "Text"), Graph = Graph(Text(comment, "Graph")), Nodes = nodes.Distinct().ToArray(),
        });
      }
      foreach (var note in _xml.Element("StickyNotes")?.Elements("StickyNote") ?? Array.Empty<XElement>()) {
        var (x, y) = Position(Text(note, "Position"));
        _document.Notes.Add(new BotNote { Id = Text(note, "Id"), Text = Text(note, "Text"), Graph = Graph(Text(note, "GraphId")), X = x, Y = y });
      }
    }
  }
}
#endif
