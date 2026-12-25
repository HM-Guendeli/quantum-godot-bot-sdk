namespace Quantum.Tests {
  using System.Collections.Generic;
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>Comments, the node finder and the values of an AIConfig.</summary>
  public class NoteTests {
    static BotDocument States(params string[] ids) {
      var d = new DocumentBuilder(BotDocumentKind.HFSM);
      foreach (var id in ids) {
        d.State(id, id == ids[0]);
      }
      return d.Document;
    }

    [Test]
    public void FramesNestButNeverCutThroughEachOther() {
      var d = States("a", "b", "c", "e");
      var inner = BotNotes.AddFrame(d, "", new[] { "a", "b" }, "inner");
      var outer = BotNotes.AddFrame(d, "", new[] { "b", "c" }, "outer");
      Assert.That(outer.Nodes, Is.EquivalentTo(new[] { "a", "b", "c" }));
      Assert.That(BotNotes.ParentOf(d, inner), Is.SameAs(outer));
      Assert.That(BotNotes.ParentOf(d, outer), Is.Null);
      Assert.That(BotNotes.FrameOf(d, "", "a"), Is.SameAs(inner));
      Assert.That(BotNotes.FrameOf(d, "", "c"), Is.SameAs(outer));
      Assert.That(BotNotes.FrameOf(d, "", "e"), Is.Null);
      var same = BotNotes.AddFrame(d, "", new[] { "a", "b" }, "same nodes");
      Assert.That(BotNotes.ParentOf(d, same), Is.SameAs(inner));
      Assert.That(BotNotes.ParentOf(d, inner), Is.SameAs(outer));
      Assert.That(BotNotes.FrameOf(d, "", "b"), Is.SameAs(same));
    }

    [Test]
    public void NodesMoveBetweenFrames() {
      var d = States("a", "b", "c", "e");
      var inner = BotNotes.AddFrame(d, "", new[] { "a" }, "inner");
      var outer = BotNotes.AddFrame(d, "", new[] { "a", "b" }, "outer");
      var other = BotNotes.AddFrame(d, "", new[] { "c" }, "other");
      BotNotes.MoveInto(d, inner.Id, new[] { "c", "e" });
      Assert.That(inner.Nodes, Is.EquivalentTo(new[] { "a", "c", "e" }));
      Assert.That(outer.Nodes, Is.EquivalentTo(new[] { "a", "b", "c", "e" }));
      Assert.That(d.Notes, Does.Not.Contain(other), "it has no nodes left");
      BotNotes.TakeOut(d, "", new[] { "a", "c", "e" });
      Assert.That(d.Notes, Is.EqualTo(new[] { outer }));
      Assert.That(outer.Nodes, Is.EqualTo(new[] { "b" }));
    }

    [Test]
    public void CommentsAreCopiedAndDeleted() {
      var d = States("a", "b");
      var nodes = d.Nodes.Count;
      var frame = BotNotes.AddFrame(d, "", new[] { "a", "b" }, "both");
      var sticky = BotNotes.AddSticky(d, "", 10, 20, "note");
      var pasted = BotEdits.Paste(d, BotEdits.Copy(d, new[] { "a", "b", sticky.Id }), "", 5, 5);
      Assert.That(pasted, Has.Count.EqualTo(3));
      Assert.That(d.Notes.Select(n => n.Text), Is.EqualTo(new[] { "both", "note", "both", "note" }));
      Assert.That(d.Notes[2].Nodes, Is.EquivalentTo(pasted.Take(2)));
      Assert.That((d.Notes[3].X, d.Notes[3].Y), Is.EqualTo((15, 25)));
      BotEdits.Delete(d, new[] { frame.Id, sticky.Id });
      Assert.That(d.Notes, Has.Count.EqualTo(2));
      Assert.That(d.Nodes, Has.Count.EqualTo(2 * nodes), "a frame goes without its nodes");
      Assert.That(BotEdits.Copy(d, new[] { "a" }).Notes, Is.Empty);
    }

    [Test]
    public void FinderLooksInAllGraphs() {
      var builder = new DocumentBuilder(BotDocumentKind.HFSM);
      builder.State("Patrol", true);
      builder.State("Rest", graph: "Patrol");
      builder.Asset<EveryFieldAction>("Wait", graph: "Rest");
      builder.Document.FindNode("Wait").Guid = 42;
      builder.Document.Nodes.RemoveAll(n => n is AssetNode && n.Id != "Wait");
      var all = BotFinder.All(builder.Document, n => n.Name);
      Assert.That(all.Select(c => (c.Name, c.Category)), Is.EqualTo(new[] { ("Patrol", "Root"), ("Rest", "Root/Patrol"), ("Wait", "Root/Patrol/Rest") }));
      List<string> Find(string text) => BotFinder.Search(all, text).Select(c => c.Name).ToList();
      Assert.That(Find("rest")[0], Is.EqualTo("Rest"));
      Assert.That(Find("everyfield"), Is.EqualTo(new[] { "Wait" }), "by class");
      Assert.That(Find(" 42 "), Is.EqualTo(new[] { "Wait" }), "by asset GUID");
      Assert.That(Find("PATROL"), Is.EqualTo(new[] { "Patrol" }), "by id");
      Assert.That(Find("xyz"), Is.Empty);
    }

    [Test]
    public void ConfigFollowsItsDefault() {
      AIConfig.KeyValuePair Int(string key, int value) => new() { Key = key, Type = AIConfig.EValueType.Int, Value = new AIConfig.Value { Integer = value } };
      var defaults = new[] { Int("Speed", 1), Int("Armor", 2), new AIConfig.KeyValuePair { Key = "Range", Type = AIConfig.EValueType.FP, Value = new AIConfig.Value { FP = FP._0_50 } } };
      var own = new[] { Int("Speed", 9), Int("Gone", 8), Int("Range", 7) };
      var updated = BotConfigValues.Update(own, defaults);
      Assert.That(updated.Select(v => (v.Key, v.Value.Integer)), Is.EqualTo(new[] { ("Armor", 2), ("Range", 0), ("Speed", 9) }));
      Assert.That(updated[1].Value.FP, Is.EqualTo(FP._0_50), "its type has changed");
      Assert.That(BotConfigValues.Reset(defaults).Select(v => v.Key), Is.EqualTo(new[] { "Speed", "Armor", "Range" }));
      updated[0].Value.Integer = 5;
      Assert.That(defaults[1].Value.Integer, Is.EqualTo(2), "the default config is not changed");
      foreach (var type in System.Enum.GetValues<AIConfig.EValueType>()) {
        Assert.That(BotConfigValues.FieldOf(type) is not { } field || typeof(AIConfig.Value).GetField(field) != null, type.ToString());
      }
    }
  }
}
