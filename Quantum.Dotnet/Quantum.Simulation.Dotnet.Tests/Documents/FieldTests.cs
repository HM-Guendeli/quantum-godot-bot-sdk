namespace Quantum.Tests {
  using System.Linq;
  using Photon.Deterministic;
  using Quantum.BotSDK.Editor;
  using Assert = NUnit.Framework.Assert;

  /// <summary>How links, variables and functions get into the fields of an asset.</summary>
  public class FieldTests {
    static DocumentBuilder Action<T>(System.Action<T> init = null) where T : AIAction {
      var d = new DocumentBuilder(BotDocumentKind.HFSM);
      d.Add(new StateNode { IsDefault = true }, "state");
      d.Asset(id: "action", init: init);
      d.Link("state", BotSlots.OnEnter, "action");
      return d;
    }

    static AIConfig.Value Number(int value) => new() { Integer = value };

    [Test]
    public void VariablesFeedParametersByScope() {
      var d = Action<EveryFieldAction>(a => a.List = new[] { 1, 2 });
      d.Variable("Constant", BotVariableScope.Constant, AIConfig.EValueType.Int, Number(3));
      d.Variable("Board", BotVariableScope.Blackboard, AIConfig.EValueType.Int, Number(4));
      d.Variable("Config", BotVariableScope.Config, AIConfig.EValueType.FP, new AIConfig.Value { FP = FP._0_50 });
      d.Variable("Event", BotVariableScope.Event);
      d.Feed("Constant", "action", "Int");
      d.Feed("Constant", "action", "Enum");
      d.Feed("Board", "action", "IntParam");
      d.Feed("Board", "action", "Key");
      d.Feed("Config", "action", "FPParam");
      d.Feed("Event", "action", "Text");
      d.Feed("Event", "action", "TextParam");
      var result = d.CompileWithoutErrors();
      var action = result.Get<EveryFieldAction>("action");
      Assert.That(action.Int, Is.EqualTo(3));
      Assert.That((int)action.Enum, Is.EqualTo(3));
      Assert.That((action.IntParam.Source, action.IntParam.Key, action.IntParam.DefaultValue), Is.EqualTo((AIParamSource.Blackboard, "Board", 4)));
      Assert.That(action.Key.Key, Is.EqualTo("Board"));
      Assert.That((action.FPParam.Source, action.FPParam.Key, action.FPParam.DefaultValue.RawValue), Is.EqualTo((AIParamSource.Config, "Config", FP._0_50.RawValue)));
      Assert.That(action.Text, Is.EqualTo("Event"));
      Assert.That((action.TextParam.Source, action.TextParam.DefaultValue), Is.EqualTo((AIParamSource.Value, "Event")));
      Assert.That(action.List, Is.EqualTo(new[] { 1, 2 }));
      Assert.That(result.Config.KeyValuePairs.Single().Value.FP == FP._0_50);
      Assert.That(result.Config.DefaultConfig.Id, Is.EqualTo(result.Config.Guid));
      Assert.That(result.Blackboard.InitializerRef.Id, Is.EqualTo(result.BlackboardInitializer.Guid));
    }

    [Test]
    public void FunctionsFeedParametersAndLeftoversOfLinksAreCleared() {
      var d = Action<EveryFieldAction>(a => {
        a.FPParam = new AIParamFP { Source = AIParamSource.Blackboard, Key = "Old", DefaultValue = 2 };
      });
      d.Asset<Seven>("seven");
      d.Link("seven", BotSlots.Result, "action", "IntParam");
      var result = d.CompileWithoutErrors();
      var action = result.Get<EveryFieldAction>("action");
      Assert.That(action.IntParam.Source, Is.EqualTo(AIParamSource.Function));
      Assert.That(action.IntParam.FunctionRef.Id, Is.EqualTo(result.Get<Seven>("seven").Guid));
      Assert.That((action.FPParam.Source, action.FPParam.Key, action.FPParam.DefaultValue.RawValue), Is.EqualTo((AIParamSource.Value, (string)null, FP._2.RawValue)));
    }

    [Test]
    public void OnlyDefaultsInitializeTheBlackboard() {
      var d = Action<SayAction>();
      d.Variable("With", BotVariableScope.Blackboard, AIConfig.EValueType.Bool, new AIConfig.Value { Boolean = true, Integer = 9 });
      d.Variable("Without", BotVariableScope.Blackboard, AIConfig.EValueType.EntityRef);
      var result = d.CompileWithoutErrors();
      Assert.That(result.Blackboard.Entries.Select(e => (e.Key.Key, e.Type)), Is.EqualTo(new[] { ("With", AIBlackboardValueType.Boolean), ("Without", AIBlackboardValueType.EntityRef) }));
      var value = result.BlackboardInitializer.InitialValues.Single();
      Assert.That((value.Key, value.Value.AsBoolean, value.Value.AsInteger), Is.EqualTo(("With", true, 0)));
      Assert.That(result.Config, Is.Null);
    }

    [Test]
    public void MistakesAreErrorsOfTheirNode() {
      var required = Action<RequiredAction>(a => (a.Value, a.Linked) = (0, 5));
      Assert.That(required.Compile().Messages.Select(m => m.Text), Is.EqualTo(new[] { "action: Value must have a value or be linked", "action: Linked must be linked" }));

      var type = Action<EveryFieldAction>();
      type.Variable("Flag", BotVariableScope.Constant, AIConfig.EValueType.Bool);
      type.Feed("Flag", "action", "IntParam");
      type.AssertError("action", "IntParam is a Int32, and Flag is a Bool");

      var function = Action<EveryFieldAction>();
      function.Asset<Seven>("seven");
      function.Link("seven", BotSlots.Result, "action", "FPParam");
      function.AssertError("action", "cannot take the result of a Seven");

      var key = Action<EveryFieldAction>();
      key.Variable("Constant", BotVariableScope.Constant, AIConfig.EValueType.Int);
      key.Feed("Constant", "action", "Key");
      key.AssertError("action", "needs a blackboard variable");

      var gone = Action<EveryFieldAction>();
      gone.Feed("Gone", "action", "IntParam");
      gone.AssertError("Gone>action.IntParam", "no longer exists");

      var twice = Action<SayAction>();
      twice.Variable("Same", BotVariableScope.Config, AIConfig.EValueType.Int).Id = "1";
      twice.Variable("Same", BotVariableScope.Config, AIConfig.EValueType.Int).Id = "2";
      twice.AssertError("", "two Config variables");
    }
  }
}
