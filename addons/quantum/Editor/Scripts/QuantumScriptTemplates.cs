#if TOOLS
namespace Quantum.Editor {
  using System.Collections.Generic;

  /// <summary>
  /// The items of "Create New → Quantum Script", in menu order: Unity's "Create → Quantum" script items
  /// (<c>QuantumEditorMenuCreateAssets</c>) and their templates (<c>Editor/ScriptTemplates/*.cs.txt</c>) in this
  /// repository's C# style, mapped to Godot. The view-side items are Godot scripts: Unity's InputScript is a
  /// <see cref="Godot.Node"/> here, its EntityViewComponent an <see cref="IEntityViewListener"/> node, and the entity view
  /// script, which Unity has no item for, derives from <see cref="QuantumEntityView"/>. Unity's view context items
  /// (no view contexts, DEC-034), Scene and UnityDB Scope have no counterpart; its Asset... item is "Create New → Quantum
  /// Asset" (<see cref="QuantumAssetCreateMenu"/>).
  /// </summary>
  public static class QuantumScriptTemplates {
    /// <summary>Every item; the gameplay items first, then the Godot scripts.</summary>
    public static IReadOnlyList<QuantumScriptTemplate> All { get; } = new[] {
      new QuantumScriptTemplate("Qtn", "A .qtn file: components, structs, signals, events and input in Quantum's DSL", "QuantumDefinition", ".qtn", true,
        """
        // Components, structs, enums, signals, events and input of the game, in Quantum's DSL:
        // addons/quantum/Sdk/docs/manual/quantum-ecs/dsl.md. The code generator turns it into C# when it is saved.

        """),

      new QuantumScriptTemplate("System", "A system that runs on the main thread: SystemMainThread with Update(Frame)", "NewQuantumSystem", ".cs", true,
        """
        namespace Quantum {
          using Photon.Deterministic;

          public unsafe class #SCRIPTNAME# : SystemMainThread {
            public override void Update(Frame frame) {
            }
          }
        }

        """),

      new QuantumScriptTemplate("SystemFilter", "A system that updates each entity of a filter: SystemMainThreadFilter<Filter>", "NewQuantumSystem", ".cs", true,
        """
        namespace Quantum {
          using Photon.Deterministic;

          public unsafe class #SCRIPTNAME# : SystemMainThreadFilter<#SCRIPTNAME#.Filter> {
            public override void Update(Frame frame, ref Filter filter) {
            }

            public struct Filter {
              public EntityRef Entity;
            }
          }
        }

        """),

      new QuantumScriptTemplate("SystemSignalsOnly", "A system that only implements signals: SystemSignalsOnly", "NewQuantumSystem", ".cs", true,
        """
        namespace Quantum {
          using Photon.Deterministic;

          public unsafe class #SCRIPTNAME# : SystemSignalsOnly {
          }
        }

        """),

      new QuantumScriptTemplate("Command", "A command: DeterministicCommand with Serialize(BitStream)", "NewQuantumCommand", ".cs", true,
        """
        namespace Quantum {
          using Photon.Deterministic;

          public class #SCRIPTNAME# : DeterministicCommand {
            public override void Serialize(BitStream stream) {
            }
          }
        }

        """),

      new QuantumScriptTemplate("AssetScript", "An asset type: an AssetObject subclass", "NewQuantumAsset", ".cs", true,
        """
        namespace Quantum {
          using Photon.Deterministic;

          public class #SCRIPTNAME# : AssetObject {
          }
        }

        """),

      new QuantumScriptTemplate("InputScript", "A node that gives the local players' input: it answers CallbackPollInput", "NewQuantumInput", ".cs", false,
        """
        namespace Quantum {
          using Godot;
          using Photon.Deterministic;

          public partial class #SCRIPTNAME# : Node {
            public override void _Ready() {
              QuantumCallback.Subscribe(this, (CallbackPollInput callback) => PollInput(callback));
            }

            public void PollInput(CallbackPollInput callback) {
              var input = new Quantum.Input();
              callback.SetInput(input, DeterministicInputFlags.Repeatable);
            }
          }
        }

        """),

      new QuantumScriptTemplate("EntityView", "An entity view script: QuantumEntityView with OnActivate and OnUpdateView", "NewQuantumEntityView", ".cs", false,
        """
        namespace Quantum {
          using Godot;

          public partial class #SCRIPTNAME# : QuantumEntityView {
            protected override void OnActivate(Frame frame) {
            }

            protected override void OnUpdateView() {
            }
          }
        }

        """),

      new QuantumScriptTemplate("EntityViewListener", "A node of a view scene that gets its view's calls: IEntityViewListener", "NewQuantumEntityViewListener", ".cs", false,
        """
        namespace Quantum {
          using Godot;

          public partial class #SCRIPTNAME# : Node, IEntityViewListener {
            public void OnActivate(QuantumEntityView view, Frame frame) {
            }

            public void OnUpdateView(QuantumEntityView view) {
            }

            public void OnDeactivate(QuantumEntityView view) {
            }

            public void OnGameChanged(QuantumEntityView view) {
            }
          }
        }

        """),
    };
  }
}
#endif
