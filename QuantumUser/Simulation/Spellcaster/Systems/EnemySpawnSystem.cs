using Photon.Deterministic;
using UnityEngine.Scripting;

namespace Quantum
{
  [Preserve]
  public unsafe class EnemySpawnSystem : SystemMainThread
  {
    // Spawn Enemies based on Commands that comes from Unity
    public override void Update(Frame frame)
    {
      // Quantum Godot: Quantum 3.1.1 logs an error for the overload without an index.
      var spawnCommand = frame.GetPlayerCommand<SpawnEnemyCommand>(0, 0);
      if(spawnCommand != null)
      {
        var newEnemy = frame.Create(spawnCommand.EnemyPrototype);
        var enemyTransform = frame.Unsafe.GetPointer<Transform3D>(newEnemy);
        enemyTransform->Position = spawnCommand.SpawnPosition.XOY;
        enemyTransform->Rotation = FPQuaternion.Euler(0, 180, 0);
      }
    }
  }
}
