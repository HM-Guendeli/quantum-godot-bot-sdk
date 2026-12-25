#if TOOLS
namespace Quantum.BotSDK.Editor {
  using System.Collections.Generic;
  using System.Linq;

  /// <summary>Compiles a <see cref="BotDocumentKind.UT"/> document.</summary>
  sealed class UtCompiler : BotCompiler {
    readonly HashSet<string> _created = new();

    public UtCompiler(BotDocument document, string name) : base(document, name) {
    }

    protected override void CompileDocument() {
      var root = CreateMain<UTRoot>(DocumentName, Main.Document.RootGuid, "Root");
      Result.Root = root;
      CreateFunctions(Main);
      var considerations = Main.Nodes.OfType<ConsiderationNode>().ToList();
      root.ConsiderationsRefs = considerations.Where(n => !n.Muted && Main.Source(n, BotSlots.In) == null)
        .Select(n => (AssetRef<Consideration>)Create(n, 1)).ToArray();
      if (root.ConsiderationsRefs.Length == 0) {
        Main.Error(null, "there is no consideration at the top level");
      }
      CreateVariables(new[] { Main });
    }

    Consideration Create(ConsiderationNode node, byte depth) {
      _created.Add(node.Id);
      var asset = AddNodeAsset(Main, node, AssetObject.Create<Consideration>(), "Consideration_" + node.Name);
      asset.Label = node.Name;
      asset.Depth = depth;
      asset.BaseScore = node.BaseScore;
      asset.Cooldown = node.Cooldown;
      asset.CooldownCancelsMomentum = node.CooldownCancelsMomentum;
      asset.MomentumData = new UTMomentumData { Value = node.MomentumAmount, DecayAmount = node.MomentumDecay };
      asset.UseNestedMomentum = node.UseNestedMomentum;
      asset.RankRef = Function<int>(node, BotSlots.Rank);
      asset.CommitmentRef = Function<bool>(node, BotSlots.Commitment);
      asset.OnEnterActionsRefs = CreateActions(Main, node, BotSlots.OnEnter);
      asset.OnUpdateActionsRefs = CreateActions(Main, node, BotSlots.OnUpdate);
      asset.OnExitActionsRefs = CreateActions(Main, node, BotSlots.OnExit);
      asset.ResponseCurvePacks = Main.Nodes.OfType<AssetNode>()
        .Where(n => n.Graph == node.Id + BotGraphs.Curves && n.Asset is ResponseCurve && !n.Muted)
        .Select(n => new ResponseCurvePack { ResponseCurveRef = Main.Functions[n.Id] }).ToArray();

      foreach (var curve in Main.Nodes.OfType<AssetNode>().Where(n => n.Graph == node.Id + BotGraphs.Curves && !n.Muted)) {
        if (curve.Asset is ResponseCurve { Curve.Keys: { Length: > 0 } keys } && keys[^1].Time == 0) {
          // The simulation divides by the end of the curve.
          Main.Error(curve, "its curve must not end at 0");
        }
      }

      var nested = new List<AssetRef<Consideration>>();
      foreach (var next in Main.Targets(node, BotSlots.Next)) {
        if (next is not ConsiderationNode child) {
          Main.Error(next, "it is linked where a consideration is expected");
        } else if (_created.Contains(child.Id)) {
          Main.Error(child, "it has several parents");
        } else if (!child.Muted) {
          nested.Add(Create(child, (byte)(depth + 1)));
        }
      }
      asset.NextConsiderationsRefs = nested.ToArray();
      return asset;
    }

    AssetRef<AIFunction> Function<T>(BotNode node, string slot) {
      var source = Main.Source(node, slot);
      if (source == null) {
        return default;
      }
      if (Main.Functions.TryGetValue(source.Id, out var function) && function is AIFunction<T>) {
        return function;
      }
      Main.Error(node, $"{slot} needs a function that returns {typeof(T).Name}");
      return default;
    }
  }
}
#endif
