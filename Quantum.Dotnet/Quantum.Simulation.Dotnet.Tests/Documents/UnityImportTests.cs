namespace Quantum.Tests {
  using System;
  using System.IO;
  using System.Linq;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>The parts of Unity documents that the sample's do not have, in small documents written by hand.</summary>
  public class UnityImportTests {
    string _folder;

    [SetUp]
    public void CreateProject() {
      _folder = Path.Combine(Path.GetTempPath(), "bot-sdk-" + Guid.NewGuid(), "Assets");
      Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void DeleteProject() => Directory.Delete(Path.GetDirectoryName(_folder)!, true);

    static string Slots(string tag, string slots) => $"<{tag}>{slots}</{tag}>";

    static string Slot(string id, string name = "", string value = null, string type = "@int32", int flags = 0) {
      return $"<Slot><Id>{id}</Id><Name>{name}</Name><Flags>{flags}</Flags>{(value == null ? "<Value />" : $"<Value Type=\"{type}\">{value}</Value>")}</Slot>";
    }

    static string Data(string name, string value) => $"<Data><Name>{name}</Name><Value Type=\"@string\">{value}</Value></Data>";

    static string Node(string id, string parent, string graph, string slotsIn = "", string slotsOut = "", string data = "", int flags = 0) {
      return $"<Key>{id}</Key><Node><Id>{id}</Id><Name>{id}</Name><Graph>{graph}</Graph><Parent>{parent}</Parent><Flags>{flags}</Flags><Position>3|-4||0</Position>"
        + $"{Slots("StaticIn", slotsIn)}{Slots("StaticOut", slotsOut)}<Data>{data}</Data></Node>";
    }

    static string Link(string id, string from, string fromSlot, string to, string toSlot) {
      return $"<Link><Id>{id}</Id><FromNode>{from}</FromNode><FromSlot>{fromSlot}</FromSlot><ToNode>{to}</ToNode><ToSlot>{toSlot}</ToSlot></Link>";
    }

    UnityDocumentImporter.Result Import(string name, string kind, string nodes, string links, string vars = "", string notes = "") {
      var file = Path.Combine(_folder, name + ".xml");
      File.WriteAllText(file, $"<?xml version=\"1.0\" encoding=\"utf-16\"?><Document><Id>{name}</Id><Parent>{kind}</Parent><Vars>{vars}</Vars><Nodes>{nodes}</Nodes><Links>{links}</Links>{notes}</Document>");
      return UnityDocumentImporter.Import(file);
    }

    static string State(string id, bool isDefault = false, string outSlots = "") => Node(id, "$state", "doc", Slot("$in"), outSlots, Data("$default", isDefault ? "True" : "False"));

    static string Transition(string id, string link, string priority = null) {
      return Node(id, "$transition", link, Slot("$eventIn") + Slot("$decisionIn") + Slot("Priority", "Priority", priority));
    }

    [Test]
    public void AnyNodesPortalsSetsAndEventsBecomeOurs() {
      var import = Import("doc", "$statemachine",
        State("a", true, Slot("$out") + Slot("$out0", flags: 0x400)) + State("b") + State("c")
        + Node("any", "$transitionSet", "doc", flags: 0x20000,
          data: "<Data><Name>$excludedNodesIDs</Name><Value Type=\"@string\" Count=\"1\"><Item Index=\"0\">b</Item></Value></Data>" + Data("$isExcludedList", "False"))
        + Node("set", "$transitionSet", "doc")
        + Node("portal", "$portal", "doc", data: Data("$targetNode", "c"))
        + Node("event", "$event", "l1", data: Data("$event", "go"))
        + Node("orphan", "SayAction", "deleted")
        + Transition("t1", "l1", "2") + Transition("t2", "l2") + Transition("t3", "l3") + Transition("t4", "l4"),
        Link("l1", "a", "$out", "set", "$in") + Link("l2", "a", "$out0", "b", "$in") + Link("l3", "any", "$out0", "portal", "$in")
        + Link("l4", "set", "$out0", "b", "$in") + Link("l5", "event", "$event", "t1", "$eventIn"),
        "<Key>go</Key><Var><Id>go</Id><Name>Go</Name><Type>$event</Type><Scope>Document</Scope></Var>",
        "<StickyNotes><Key>n</Key><StickyNote><Id>n</Id><Position>7|8||0</Position><Text>Hi</Text><GraphId>a</GraphId></StickyNote></StickyNotes>");
      Assert.That(import.Warnings, Is.Empty);
      var document = import.Document;
      Assert.That(document.Nodes.Select(n => n.Id), Is.EquivalentTo(new[] { "a", "b", "c", "any", "set", "portal", "t1", "t2", "t3", "t4" }));
      Assert.That(document.Links, Is.Empty);
      var first = (TransitionNode)document.FindNode("t1");
      Assert.That((first.From, first.To, first.Event, first.Priority, first.Graph, first.Muted), Is.EqualTo(("a", "set", "go", 2, "", false)));
      Assert.That(document.FindNode("t2").Muted);
      Assert.That((document.Notes.Single().Graph, document.Notes.Single().X, document.Notes.Single().Y), Is.EqualTo(("a", 13, 15)));

      var result = BotCompiler.Compile(document, "doc");
      Assert.That(result.Messages, Is.Empty);
      Assert.That(result.Get<HFSMState>("a").Transitions.Select(t => (t.Id, t.EventKey)), Is.EqualTo(new[] { ("t1", 1) }));
      Assert.That(result.Get<HFSMState>("b").Transitions.Single().StateLink.Id, Is.EqualTo(result.Get<HFSMState>("c").Guid), "only b is listed, and the portal leads to c");
      Assert.That(result.Get<HFSMState>("c").Transitions, Is.Empty);
      Assert.That(result.Get<HFSMTransitionSet>("set").Transitions.Single().Id, Is.EqualTo("t4"));
    }

    [Test]
    public void SharedTreesAndGuidsAreFoundInTheUnityProject() {
      const string Guid = "0123456789abcdef0123456789abcdef";
      File.WriteAllText(Path.Combine(_folder, "Inner.asset"), "--- !u!114 &11400000\n");
      File.WriteAllText(Path.Combine(_folder, "Inner.asset.meta"), $"fileFormatVersion: 2\nguid: {Guid}\n");
      File.WriteAllText(Path.Combine(_folder, "Inner.xml"), "<Document><Id>inner-id</Id></Document>");
      Directory.CreateDirectory(Path.Combine(_folder, "Export"));
      File.WriteAllText(Path.Combine(_folder, "Export", "Outer.asset"),
        "--- !u!114 &5\nMonoBehaviour:\n  m_Name: BTSequence_x\n  Identifier:\n    Path: x\n    Guid:\n      Value: 42\n  CircuitId: s\n"
        + "--- !u!114 &11400000\nMonoBehaviour:\n  m_Name: Outer\n  Identifier:\n    Path: x\n    Guid:\n      Value: 41\n");
      var import = Import("Outer", "$bt",
        Node("root", "$root", "Outer") + Node("s", "$composite/BTSequence", "Outer")
        + Node("use", "$sharedBT", "Outer", Slot("$documentAssetBT", "Doc", Guid, "@string")) + Node("gone", "$leaf/NoSuchLeaf", "Outer"),
        Link("1", "root", "$link", "s", "$in") + Link("2", "s", "$link", "use", "$in") + Link("3", "s", "$link0", "gone", "$in"));
      var document = import.Document;
      Assert.That(((SharedTreeNode)document.FindNode("use")).Document, Is.EqualTo("inner-id"));
      Assert.That(document.RootGuid, Is.EqualTo(41));
      Assert.That(document.FindNode("s").Guid, Is.EqualTo(42));
      Assert.That(document.Links.Select(l => (l.From, l.FromSlot, l.To, l.ToSlot)), Does.Contain(("s", BotSlots.Children, "use", BotSlots.In)));
      Assert.That(((AssetNode)document.FindNode("gone")).MissingClass, Is.EqualTo("Quantum.NoSuchLeaf"));
      Assert.That(import.Warnings.Single(), Does.Contain("no class NoSuchLeaf"));
    }

    [Test]
    public void PrototypeGuidsAreThoseOfQuantum() {
      // A reference that Unity's compiler wrote into the Spellcaster sample.
      Assert.That(UnityProject.DeriveGuid("a2b329e326b03c7468fafa3a50a1c4a9", 3097001405596171208), Is.EqualTo(1529982308678057475));
    }

    [Test]
    public void OtherFilesAreRefused() {
      var file = Path.Combine(_folder, "x.xml");
      foreach (var text in new[] { "no xml", "<Other />" }) {
        File.WriteAllText(file, text);
        Assert.Throws<InvalidDataException>(() => UnityDocumentImporter.Import(file));
      }
    }
  }
}
