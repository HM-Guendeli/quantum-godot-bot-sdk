namespace Quantum {
  using System;
  using Godot;
  using Quantum.Core;

  /// <summary>
  /// One command of the state inspector (<see cref="QuantumStateProtocol.Command"/>): destroy an entity, remove one of
  /// its components, or enable or disable a system, on one runner. The editor fills one and sends <see cref="ToArray"/>;
  /// the game reads every command into one reused instance (<see cref="Read"/>) and turns it into one of Quantum's own
  /// <see cref="DebugCommand"/> payloads (<see cref="TryCreatePayload"/>), which checks it against the frame first.
  /// Main thread only.
  /// </summary>
  internal sealed class QuantumStateCommand {
    /// <summary>The runner's index among the running runners.</summary>
    public int Runner { get; set; }

    /// <summary><see cref="QuantumStateProtocol.DestroyEntity"/>, <see cref="QuantumStateProtocol.RemoveComponent"/> or <see cref="QuantumStateProtocol.ToggleSystem"/>.</summary>
    public int Kind { get; set; }

    /// <summary>The entity to destroy or to remove a component from.</summary>
    public EntityRef Entity { get; set; }

    /// <summary>The component id to remove.</summary>
    public int Component { get; set; }

    /// <summary>The system's <see cref="SystemBase.RuntimeIndex"/> to toggle.</summary>
    public int SystemIndex { get; set; }

    /// <summary>The command as the message's data, in <see cref="QuantumStateProtocol"/>'s slot order.</summary>
    public Godot.Collections.Array ToArray() {
      return new Godot.Collections.Array { Runner, Kind, Entity.Index, Entity.Version, Component, SystemIndex };
    }

    /// <summary>Reads a command's data into this instance; false when a slot is missing or not an int, or the kind is unknown.</summary>
    public bool Read(Godot.Collections.Array data) {
      if (data.Count != QuantumStateProtocol.CommandSlots) {
        return false;
      }
      for (var slot = 0; slot < QuantumStateProtocol.CommandSlots; ++slot) {
        if (data[slot].VariantType != Variant.Type.Int) {
          return false;
        }
      }
      Runner = Clamp(data[QuantumStateProtocol.CommandRunner].AsInt64());
      Kind = Clamp(data[QuantumStateProtocol.CommandKind].AsInt64());
      Entity = new EntityRef { Index = Clamp(data[QuantumStateProtocol.CommandEntityIndex].AsInt64()), Version = (int)data[QuantumStateProtocol.CommandEntityVersion].AsInt64() };
      Component = Clamp(data[QuantumStateProtocol.CommandComponent].AsInt64());
      SystemIndex = Clamp(data[QuantumStateProtocol.CommandSystem].AsInt64());
      return Kind is QuantumStateProtocol.DestroyEntity or QuantumStateProtocol.RemoveComponent or QuantumStateProtocol.ToggleSystem;
    }

    /// <summary>
    /// The <see cref="DebugCommand"/> payload of this command, made by Quantum's own factories; false when it does not
    /// apply to <paramref name="frame"/>: the entity is not alive, the component is not registered or not on it, the
    /// system index is out of range, or the system is the debug command system itself, whose loss would stop every
    /// further command.
    /// </summary>
    public bool TryCreatePayload(Frame frame, out DebugCommand.Payload payload) {
      payload = default;
      switch (Kind) {
        case QuantumStateProtocol.DestroyEntity:
          if (!frame.Exists(Entity)) {
            return false;
          }
          payload = DebugCommand.CreateDestroyPayload(Entity);
          return true;
        case QuantumStateProtocol.RemoveComponent:
          if (Component <= 0 || Component >= Math.Min(ComponentTypeId.Count, ComponentSet.MAX_COMPONENTS) || !frame.Exists(Entity)
              || !frame.GetComponentSet(Entity).IsSet(Component)) {
            return false;
          }
          payload = DebugCommand.CreateRemoveComponentPayload(Entity, ComponentTypeId.Type[Component]);
          return true;
        case QuantumStateProtocol.ToggleSystem:
          if (SystemIndex >= frame.SystemsAll.Length || IsCommandSystem(frame.SystemsAll[SystemIndex])) {
            return false;
          }
          payload = DebugCommand.CreateToggleSystemPayload(SystemIndex);
          return true;
        default:
          return false;
      }
    }

    /// <summary>Whether <paramref name="system"/> is the system that runs the <see cref="DebugCommand"/>s.</summary>
    public static bool IsCommandSystem(SystemBase system) => system.GetType().DeclaringType == typeof(DebugCommand);

    static int Clamp(long value) => (int)Math.Clamp(value, 0, int.MaxValue);
  }
}
